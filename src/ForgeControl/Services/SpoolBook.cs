using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using ForgeControl.ViewModels;

namespace ForgeControl.Services;

/// <summary>One tracked spool: known by the code on its tag (its chip's UID, written by ForgeControl).</summary>
public sealed class SpoolRecord
{
    public string Code { get; set; } = "";
    public string Material { get; set; } = "";
    public string Brand { get; set; } = "";
    public string Subtype { get; set; } = "";
    /// <summary>"RRGGBB".</summary>
    public string Color { get; set; } = "";
    public double Grams { get; set; }
    /// <summary>What it held when new (1 kg unless set when it was tagged).</summary>
    public int SizeG { get; set; } = 1000;
    /// <summary>What the spool cost (0 = not set: the default price per kg is used).</summary>
    public double Price { get; set; }
    /// <summary>Where the price came from: "last spool" (copied from the last one of this filament), or empty when typed in.</summary>
    public string PriceSource { get; set; } = "";
    /// <summary>The printer it was last in, and where in it ("ACE 1 · slot 2").</summary>
    public string? Printer { get; set; }
    public string? Where { get; set; }
    /// <summary>In a printer right now (else on the shelf).</summary>
    public bool Loaded { get; set; }
    public DateTime Added { get; set; } = DateTime.Now;
    public DateTime Seen { get; set; } = DateTime.Now;
    /// <summary>Pressure advance per nozzle ("0.4_standard" = 0.032), as the printer stores it on the spool.</summary>
    public Dictionary<string, double> Pa { get; set; } = new();

    /// <summary>The printer is measuring its pressure advance right now (Measure PA).</summary>
    public bool Measuring { get; set; }

    public string Name => string.Join(" ", new[] { Brand, Material, Subtype is "Basic" ? "" : Subtype }.Where(x => x.Length > 0));
    public double Fraction => SizeG > 0 ? Math.Clamp(Grams / SizeG, 0, 1) : 0;
    public bool Low => IsLow(Grams, SizeG);
    /// <summary>Running low: under 100 g, or under 15% of what the spool held when new. The Spools tab and the printer tiles share it.</summary>
    public static bool IsLow(double grams, int sizeG) => grams < 100 || (sizeG > 0 && grams / sizeG < 0.15);
}

/// <summary>An edit from the Spools tab (a client sends it to the server): "grams" (Grams, and Size when given), "price"
/// (Price) or "remove".</summary>
public sealed record SpoolEdit(string Code, string Action, double Grams = 0, int Size = 0, double Price = 0);

/// <summary>
/// ForgeControl's own spool list, kept on the server. Each printer's MultiACE spool table counts grams down as it prints;
/// the book follows it, and carries a spool to another printer: when a tracked tag shows up on a printer that doesn't know
/// it (or knows an old count), that printer gets the book's grams and pressure advance values.
/// </summary>
public sealed class SpoolBook
{
    static string FilePath => Path.Combine(AppSettings.LocalFolder, "spools.json");
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    readonly List<SpoolRecord> _spools;
    readonly Dictionary<PrinterViewModel, string> _lastKey = new();
    readonly HashSet<string> _busy = new();
    /// <summary>Sizes picked in the slot window for spools the printer hasn't reported yet (code to grams when new).</summary>
    readonly Dictionary<string, int> _sizes = new(StringComparer.OrdinalIgnoreCase);

    public event Action? Changed;

    /// <summary>What each filament (brand, material, type) last cost per kg: a new spool of it starts with that price.</summary>
    readonly Dictionary<string, double> _pricePerKg;
    static string PricesPath => Path.Combine(AppSettings.LocalFolder, "spools-prices.json");

    /// <summary>"anycubic|pla|silk": spools of the same filament share a price.</summary>
    public static string FilamentKey(string brand, string material, string subtype) =>
        $"{brand.Trim()}|{material.Trim()}|{(subtype.Trim() is { Length: > 0 } s ? s : "Basic")}".ToLowerInvariant();

    void RememberPrice(SpoolRecord r)
    {
        if (r.Price <= 0 || r.SizeG <= 0 || r.Material.Length == 0) return;
        _pricePerKg[FilamentKey(r.Brand, r.Material, r.Subtype)] = Math.Round(r.Price / r.SizeG * 1000, 2);
        try { WriteSafely(PricesPath, JsonSerializer.Serialize(_pricePerKg)); }
        catch (Exception e) { Log.Warn("Spools: couldn't save the prices", e); }
    }

    /// <summary>The price a new spool of this filament likely cost (the last one's per kg, for its size), or 0.</summary>
    public double PriceLike(SpoolRecord r) =>
        _pricePerKg.TryGetValue(FilamentKey(r.Brand, r.Material, r.Subtype), out var perKg) ? Math.Round(perKg * r.SizeG / 1000, 2) : 0;

    /// <summary>Codes of spools that ran out: never tracked again from a printer's leftover entry.</summary>
    readonly HashSet<string> _gone;
    static string GonePath => Path.Combine(AppSettings.LocalFolder, "spools-used-up.json");

    public SpoolBook(ObservableCollection<PrinterViewModel> printers)
    {
        _spools = Load();
        try { _gone = new(File.Exists(GonePath) ? JsonSerializer.Deserialize<List<string>>(File.ReadAllText(GonePath)) ?? new() : new(), StringComparer.OrdinalIgnoreCase); }
        catch (Exception e) { Log.Warn("Spools: couldn't read the used-up list", e); _gone = new(StringComparer.OrdinalIgnoreCase); }
        try { _pricePerKg = File.Exists(PricesPath) ? JsonSerializer.Deserialize<Dictionary<string, double>>(File.ReadAllText(PricesPath)) ?? new() : new(); }
        catch (Exception e) { Log.Warn("Spools: couldn't read the prices", e); _pricePerKg = new(); }
        foreach (var s in _spools.Where(s => s.Price > 0 && !_pricePerKg.ContainsKey(FilamentKey(s.Brand, s.Material, s.Subtype)))) RememberPrice(s);
        foreach (var p in printers) Watch(p);
        printers.CollectionChanged += (_, e) =>
        {
            if (e.Action == NotifyCollectionChangedAction.Add)
                foreach (PrinterViewModel p in e.NewItems!) Watch(p);
        };
    }

    public IReadOnlyList<SpoolRecord> All => _spools;

    /// <summary>A printer was renamed: the spools loaded in it stay loaded in it.</summary>
    public void RenamePrinter(string from, string to)
    {
        var changed = false;
        foreach (var r in _spools.Where(r => string.Equals(r.Printer, from, StringComparison.OrdinalIgnoreCase))) { r.Printer = to; changed = true; }
        if (!changed) return;
        Save();
        Changed?.Invoke();
    }
    public SpoolRecord? Find(string code) => _spools.FirstOrDefault(s => string.Equals(s.Code, code, StringComparison.OrdinalIgnoreCase));

    void Watch(PrinterViewModel p)
    {
        p.Changed += () => { if (!App.Settings.IsClient) Sync(p); };
        p.RanOut += (pr, head) =>
        {
            if (App.Settings.IsClient) return;
            System.Windows.Application.Current?.Dispatcher.InvokeAsync(() => UsedUp(pr, head));
        };
    }

    /// <summary>
    /// A head ran out mid-print. When the ACE slot that fed it is empty too (the spool's end went past the slot's
    /// sensor), that spool is used up: it leaves the list, and the printer's entry goes to 0 g. A filament that broke
    /// or tangled leaves the slot loaded, so that spool stays.
    /// </summary>
    internal void UsedUp(PrinterViewModel p, int head)
    {
        var units = (p.Ace?["aces"] as JsonArray)?.Count ?? 1;
        string? InSlot(string key) => _spools.FirstOrDefault(r => r.Loaded && string.Equals(r.Printer, p.Name, StringComparison.OrdinalIgnoreCase)
                                                               && r.Where == WhereIn(key, units))?.Code;
        if (EmptiedSpool(p.Ace, head, InSlot) is not { } hit)
        {
            Log.Info($"Spools: T{head} ran out on {p.Name}, but its slot still has filament (or no tracked spool): nothing marked used up");
            return;
        }
        var (id, code) = hit;
        if (Find(code) is not { } rec) return;

        _spools.Remove(rec);
        _gone.Add(rec.Code);
        _lastKey.Remove(p);
        Save();
        Changed?.Invoke();
        Log.Info($"Spools: {rec.Code} ({rec.Name}) ran out on {p.Name} T{head}: used up, off the list (it had {rec.Grams:0} g on the books)");
        _ = ZeroAsync(p, id);
    }

    /// <summary>
    /// The spool (printer's id and tag code) that fed a head which just ran out, when its ACE slot reports empty too;
    /// null when the slot still holds filament (broken or tangled, not used up) or no tracked spool is bound there.
    /// </summary>
    public static (string Id, string Code)? EmptiedSpool(JsonObject? ace, int head, Func<string, string?>? bySlot = null)
    {
        if (ace?["spools"] is not JsonObject spools || ace["spool_binding"] is not JsonObject binding) return null;
        if ((ace["head_source"] as JsonObject)?[head.ToString(CultureInfo.InvariantCulture)] is not JsonObject src) return null;
        var a = (int)(J.Num(src["ace_index"]) ?? -1);
        var s = (int)(J.Num(src["slot"]) ?? -1);
        if (a < 0 || s < 0) return null;
        var gate = J.Num(J.At(((ace["aces"] as JsonArray)?.ElementAtOrDefault(a) as JsonObject)?["gate_status"], s));
        if (gate is not 0) return null;
        if (binding[$"{a}_{s}"]?.ToString() is not { Length: > 0 } id || spools[id] is not JsonObject sp) return null;
        // An entry with only the product code: the spool tracked in that slot (its chip can't be read once it's out).
        return (Codes(J.Str(sp["sku"])).FirstOrDefault(OwnCode) ?? bySlot?.Invoke($"{a}_{s}")) is { } code ? (id, code) : null;
    }

    static async Task ZeroAsync(PrinterViewModel p, string id)
    {
        try { await p.GcodeAsync($"ACE_SPOOL_SET ID={id} WEIGHT=0"); }
        catch (Exception e) { Log.Warn($"Spools: couldn't set spool #{id} to 0 g on {p.Name}", e); }
    }

    public void NoteSize(string code, int size)
    {
        // Tracked again on purpose (a tag moved to a new spool): no longer used up.
        if (_gone.Remove(code)) Save();
        if (Find(code) is { } r) { r.SizeG = size; Save(); Changed?.Invoke(); }
        else _sizes[code] = size;
    }

    // ---- following the printers --------------------------------------------------------------------

    /// <summary>One printer's report: its spool table, which slot holds which spool, and tags it doesn't know yet.</summary>
    internal void Sync(PrinterViewModel p)
    {
        var ace = p.Ace;
        if (ace?["spools"] is not JsonObject spools || ace["spool_binding"] is not JsonObject binding) return;
        var aces = ace["aces"] as JsonArray;
        var slotCodes = SlotCodes(aces);
        // Printers report several times a second: only look again when the table, the binding or the tags change.
        var key = spools.ToJsonString() + binding.ToJsonString() + string.Join(",", slotCodes.Select(kv => kv.Key + "=" + kv.Value));
        if (_lastKey.TryGetValue(p, out var last) && last == key) return;
        _lastKey[p] = key;

        var changed = false;
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (slotKey, idNode) in binding)
        {
            var id = idNode?.ToString();
            if (string.IsNullOrEmpty(id) || spools[id] is not JsonObject sp) continue;
            // Only spools known by a chip's UID: MultiACE keeps a list of codes ("53783ABF020001,AHPLMP-107", a taken one
            // as "…_2"). A factory code ("AHPEBK-102") is the same on every spool of that product, and an entry without
            // grams has nothing to track.
            // An entry MultiACE made from a tag on its own carries only the product code: then it's known by the chip's
            // own ID that its slot reads.
            var code = Codes(J.Str(sp["sku"])).FirstOrDefault(OwnCode) ?? SlotChip(slotKey, slotCodes) ?? "";
            if (code.Length == 0 || J.Num(sp["weight_g"]) == null) continue;
            seen.Add(code);
            var where = WhereIn(slotKey, aces?.Count ?? 1);
            var grams = J.Num(sp["weight_g"]);
            var rec = Find(code);
            var isNew = rec == null;
            // Used up: the printer may still hold its entry (and count) until a new spool goes in that slot.
            if (rec == null && _gone.Contains(code)) continue;
            if (rec == null)
            {
                rec = new SpoolRecord
                {
                    Code = code,
                    Grams = grams ?? 0,
                    SizeG = _sizes.Remove(code, out var size) ? size : (int)Math.Max(1000, Math.Ceiling((grams ?? 0) / 250) * 250),
                };
                _spools.Add(rec);
                Log.Info($"Spools: {code} tracked ({J.Str(sp["material"])}, {grams:0} g) on {p.Name}");
            }
            else if (!string.Equals(rec.Printer, p.Name, StringComparison.OrdinalIgnoreCase) && grams is { } g && Math.Abs(g - rec.Grams) > 1)
            {
                // Back on a printer that has an old count for it: it was used elsewhere since.
                _ = PushAsync(p, id, rec);
                grams = rec.Grams;
            }
            rec.Material = J.Str(sp["material"]) ?? rec.Material;
            rec.Brand = J.Str(sp["vendor"]) ?? rec.Brand;
            rec.Subtype = J.Str(sp["subtype"]) ?? rec.Subtype;
            rec.Color = (J.Str(sp["color"]) ?? rec.Color).TrimStart('#');
            // A new spool of a filament you've priced before: the same price per kg, for its size.
            if (isNew && rec.Price == 0 && PriceLike(rec) is > 0 and var like)
            {
                rec.Price = like;
                rec.PriceSource = "last spool";
                Log.Info($"Spools: {code} priced at {like} like the last {rec.Name}");
            }            if (grams is { } gr) rec.Grams = Math.Round(gr, 1);
            if (sp["pa_matrix"] is JsonObject pa)
                foreach (var (k, v) in pa) if (J.Num(v) is { } x) rec.Pa[k] = x;
            rec.Printer = p.Name;
            rec.Where = where;
            rec.Loaded = true;
            rec.Seen = DateTime.Now;
            changed = true;
        }
        // Taken out of this printer: on the shelf now.
        foreach (var r in _spools.Where(r => r.Loaded && string.Equals(r.Printer, p.Name, StringComparison.OrdinalIgnoreCase) && !seen.Contains(r.Code)))
        { r.Loaded = false; changed = true; }

        // A tracked tag this printer has no entry for at all (it was tracked on another printer): give it one, once.
        // Never when the slot already has a spool bound, or any entry carries this code in any form (a list, "…_2").
        var known = spools.SelectMany(kv => Codes(J.Str((kv.Value as JsonObject)?["sku"]))).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (slot, code) in slotCodes)
            if (!known.Contains(code) && binding[$"{slot.Ace}_{slot.Slot}"] == null && Find(code) is { } rec
                && p.PrintState is not ("printing" or "paused") && _adopted.Add(p.Name + "|" + code))
                _ = AdoptAsync(p, slot.Ace, slot.Slot, rec);

        if (!changed) return;
        // Grams tick down all through a print: write the file now and then, not on every report.
        if (_spools.Count != _savedCount || DateTime.Now - _saved > TimeSpan.FromSeconds(30)) Save();
        Changed?.Invoke();
    }

    DateTime _saved = DateTime.MinValue;
    int _savedCount = -1;
    /// <summary>Printer|code pairs already given an entry this run: never twice (a printer that renames the code
    /// must not set off a new entry every report).</summary>
    readonly HashSet<string> _adopted = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A spool entry's codes: MultiACE keeps a comma list, and makes a taken code unique as "code_2".</summary>
    public static IEnumerable<string> Codes(string? sku) =>
        (sku ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                   .Select(c => System.Text.RegularExpressions.Regex.Replace(c, @"_\d+$", ""));

    /// <summary>A chip's own UID as tag code (7- or 4-byte NFC UID in hex), not a product code.</summary>
    public static bool OwnCode(string code) => System.Text.RegularExpressions.Regex.IsMatch(code, "^[0-9A-Fa-f]{8,20}$");

    /// <summary>The tag code each loaded slot reports: (ace, slot) to code.</summary>
    public static Dictionary<(int Ace, int Slot), string> SlotCodes(JsonArray? aces)
    {
        var d = new Dictionary<(int, int), string>();
        if (aces == null) return d;
        for (var a = 0; a < aces.Count; a++)
            if ((aces[a] as JsonObject)?["slots"] is JsonArray slots)
                for (var s = 0; s < slots.Count; s++)
                    // Tracked spools are known by their chip's ID (uid); a tag ForgeControl wrote carries it as its code too.
                    if (slots[s] is JsonObject so && (J.Str(so["uid"]) is { Length: > 0 } u ? u : J.Str(so["sku"])) is { Length: > 0 } code
                        && (J.Num(J.At((aces[a] as JsonObject)?["gate_status"], s)) ?? 0) != 0)
                        d[(a, s)] = code;
        return d;
    }

    /// <summary>The chip ID the slot behind a binding key ("0_3") reads, when it's a chip's own ID.</summary>
    public static string? SlotChip(string slotKey, Dictionary<(int Ace, int Slot), string> slotCodes)
    {
        var parts = slotKey.Split('_');
        return parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var s)
               && slotCodes.TryGetValue((a, s), out var c) && OwnCode(c) ? c : null;
    }

    public static string WhereIn(string slotKey, int units)
    {
        if (slotKey.StartsWith('h') && int.TryParse(slotKey[1..], out var h)) return $"T{h}, by hand";
        var parts = slotKey.Split('_');
        if (parts.Length == 2 && int.TryParse(parts[0], out var a) && int.TryParse(parts[1], out var s))
            return units > 1 ? $"ACE {a + 1} · slot {s + 1}" : $"Slot {s + 1}";
        return slotKey;
    }

    async Task PushAsync(PrinterViewModel p, string id, SpoolRecord rec)
    {
        if (!_busy.Add(p.Name + id)) return;
        try
        {
            await p.GcodeAsync(FormattableString.Invariant($"ACE_SPOOL_SET ID={id} WEIGHT={rec.Grams:0.#}"));
            await PushPaAsync(p, id, rec);
            Log.Info($"Spools: {rec.Code} back on {p.Name}, its count set to {rec.Grams:0} g");
        }
        catch (Exception e) { Log.Warn($"Spools: couldn't update {rec.Code} on {p.Name}", e); _lastKey.Remove(p); }
        finally { _busy.Remove(p.Name + id); }
    }

    async Task AdoptAsync(PrinterViewModel p, int ace, int slot, SpoolRecord rec)
    {
        if (!_busy.Add(p.Name + rec.Code)) return;
        try
        {
            static string Q(string s, string none) => s.Replace("\"", "") is { Length: > 0 } q ? q : none;
            await p.MultiAce.MacroAsync("ACE_SPOOL_ADD", new Dictionary<string, object>
            {
                ["MATERIAL"] = Q(rec.Material, "PLA"), ["VENDOR"] = Q(rec.Brand, "Generic"), ["SUBTYPE"] = Q(rec.Subtype, "Basic"),
                ["COLOR"] = rec.Color, ["WEIGHT"] = Math.Round(rec.Grams), ["SKU"] = rec.Code, ["ACE"] = ace, ["SLOT"] = slot,
            });
            await p.RefreshAceAsync();
            if (p.SpoolIdForSlot(ace, slot) is { } id) await PushPaAsync(p, id, rec);
            Log.Info($"Spools: {rec.Code} added to {p.Name} with {rec.Grams:0} g");
        }
        catch (Exception e) { Log.Warn($"Spools: couldn't add {rec.Code} to {p.Name}", e); }
        finally { _busy.Remove(p.Name + rec.Code); _lastKey.Remove(p); }
    }

    static async Task PushPaAsync(PrinterViewModel p, string id, SpoolRecord rec)
    {
        foreach (var (k, v) in rec.Pa)
            await p.SetSpoolPressureAdvanceAsync(id, k, v);
    }

    // ---- edits from the Spools tab --------------------------------------------------------------

    /// <summary>Applies an edit (on the server). The printer that holds the spool gets the new count too.</summary>
    public async Task<string> EditAsync(SpoolEdit e, IEnumerable<PrinterViewModel> printers)
    {
        var rec = Find(e.Code) ?? throw new InvalidOperationException("That spool isn't in the list any more.");
        var holders = printers.Where(p => p.Ace?["spools"] is JsonObject).ToList();
        switch (e.Action)
        {
            case "grams":
                if (e.Size > 0) rec.SizeG = e.Size;
                rec.Grams = Math.Round(Math.Max(0, e.Grams), 1);
                foreach (var p in holders)
                    if (IdOn(p, rec.Code) is { } id && p.IsOnline)
                        await p.GcodeAsync(FormattableString.Invariant($"ACE_SPOOL_SET ID={id} WEIGHT={rec.Grams:0.#}"));
                Save(); Changed?.Invoke();
                return $"{rec.Name}: about {rec.Grams:0} g left.";
            case "price":
                rec.Price = Math.Round(Math.Max(0, e.Price), 2);
                rec.PriceSource = "";
                RememberPrice(rec);
                Save(); Changed?.Invoke();
                return rec.Price > 0 ? $"{rec.Name}: cost {Costing.Money(rec.Price)} ({Costing.Money(rec.Price / Math.Max(1, rec.SizeG) * 1000)} per kg)."
                                     : $"{rec.Name}: no price, so the default per kg is used.";
            case "measure_pa":
                return StartMeasure(rec, holders);
            case "remove":
                foreach (var p in holders)
                    if (IdOn(p, rec.Code) is { } id && p.IsOnline)
                        await p.GcodeAsync($"ACE_SPOOL_DELETE ID={id} FORCE=1");
                _spools.Remove(rec);
                _gone.Add(rec.Code);
                Save(); Changed?.Invoke();
                Log.Info($"Spools: {rec.Code} ({rec.Name}) removed, used up");
                return $"{rec.Name} is off the list.";
            default:
                throw new InvalidOperationException("Unknown change.");
        }
    }

    // ---- pressure advance measured by the printer --------------------------------------------------

    readonly Dictionary<string, SemaphoreSlim> _measureLocks = new();

    /// <summary>
    /// Starts the printer's own flow calibration (MultiACE's ACE_PA_CALIBRATE) on the toolhead this spool is loaded in;
    /// the result lands on the spool (and in this list on the next report). One at a time per printer: more wait their turn.
    /// </summary>
    string StartMeasure(SpoolRecord rec, List<PrinterViewModel> printers)
    {
        if (rec.Measuring) return $"{rec.Name} is being measured already.";
        var p = printers.FirstOrDefault(x => string.Equals(x.Name, rec.Printer, StringComparison.OrdinalIgnoreCase) && rec.Loaded)
                ?? throw new InvalidOperationException("Put the spool in a printer first: it's measured on the toolhead it feeds.");
        if (!p.IsOnline) throw new InvalidOperationException($"{p.Name} is offline.");
        if (p.PrintState is "printing" or "paused") throw new InvalidOperationException($"{p.Name} is printing: measure when it's done.");
        var head = HeadFor(p, rec.Code)
                   ?? throw new InvalidOperationException($"{rec.Name} isn't loaded into a toolhead on {p.Name}. Load it first: the printer measures it in the nozzle.");
        rec.Measuring = true;
        Changed?.Invoke();
        _ = MeasureAsync(p, head, rec);
        return $"Measuring {rec.Name} on {p.Name} T{head}: the printer heats it and runs its flow calibration (a few minutes). The result appears on the spool.";
    }

    async Task MeasureAsync(PrinterViewModel p, int head, SpoolRecord rec)
    {
        if (!_measureLocks.TryGetValue(p.Name, out var gate)) _measureLocks[p.Name] = gate = new SemaphoreSlim(1, 1);
        await gate.WaitAsync();
        try
        {
            Log.Info($"Spools: measuring pressure advance of {rec.Code} on {p.Name} T{head}");
            await p.GcodeAsync($"ACE_PA_CALIBRATE HEAD={head} FORCE=1", timeoutSeconds: 30 * 60);
            await p.RefreshAceAsync();
            _lastKey.Remove(p);
            Sync(p);
            Log.Info($"Spools: pressure advance of {rec.Code} measured: {string.Join(", ", rec.Pa.Select(kv => $"{kv.Key} {kv.Value}"))}");
        }
        catch (Exception e) { Log.Warn($"Spools: measuring {rec.Code} on {p.Name} T{head} failed", e); }
        finally
        {
            rec.Measuring = false;
            gate.Release();
            Save();
            Changed?.Invoke();
        }
    }

    /// <summary>The toolhead the spool with this code is loaded into on that printer (its slot feeds it), or null.</summary>
    static int? HeadFor(PrinterViewModel p, string code)
    {
        var ace = p.Ace;
        if (ace == null) return null;
        // The printer's spool table may list a spool by its product code only (e.g. AHPEBK-102), not its chip ID,
        // so also look for the slot whose reader sees this chip.
        var slotKey = ace["spool_binding"] is JsonObject binding && ace["spools"] is JsonObject spools
            ? binding.FirstOrDefault(kv => kv.Value?.ToString() is { } id && spools[id] is JsonObject sp
                                           && Codes(J.Str(sp["sku"])).Contains(code, StringComparer.OrdinalIgnoreCase)).Key
            : null;
        slotKey ??= SlotCodes(ace["aces"] as JsonArray).Where(kv => string.Equals(kv.Value, code, StringComparison.OrdinalIgnoreCase))
                                                        .Select(kv => $"{kv.Key.Ace}_{kv.Key.Slot}").FirstOrDefault();
        if (slotKey == null) return null;
        if (slotKey.StartsWith('h') && int.TryParse(slotKey[1..], out var hh)) return hh;
        if (ace["head_source"] is JsonObject hs)
            foreach (var (h, src) in hs)
                if (src is JsonObject so && $"{(int)(J.Num(so["ace_index"]) ?? -1)}_{(int)(J.Num(so["slot"]) ?? -1)}" == slotKey && int.TryParse(h, out var head))
                    return head;
        return null;
    }

    /// <summary>The id a printer's spool table gives this code, or null.</summary>
    static string? IdOn(PrinterViewModel p, string code)
    {
        if ((p.Ace?["spools"] as JsonObject)?.FirstOrDefault(kv => Codes(J.Str((kv.Value as JsonObject)?["sku"])).Contains(code, StringComparer.OrdinalIgnoreCase)).Key is { } id)
            return id;
        // An entry with only the product code: the one bound to the slot whose reader sees this chip.
        var slotCodes = SlotCodes(p.Ace?["aces"] as JsonArray);
        return (p.Ace?["spool_binding"] as JsonObject)?.FirstOrDefault(kv => string.Equals(SlotChip(kv.Key, slotCodes), code, StringComparison.OrdinalIgnoreCase)).Value?.ToString();
    }

    // ---- file ---------------------------------------------------------------------------------------

    static List<SpoolRecord> Load()
    {
        try { return File.Exists(FilePath) ? JsonSerializer.Deserialize<List<SpoolRecord>>(File.ReadAllText(FilePath)) ?? new() : new(); }
        catch (Exception e) { Log.Warn("Spools: couldn't read the list", e); return new(); }
    }

    /// <summary>Writes what's not saved yet (when ForgeControl closes).</summary>
    public void Flush() { if (!App.Settings.IsClient) Save(); }

    void Save()
    {
        try
        {
            WriteSafely(FilePath, JsonSerializer.Serialize(_spools, Json));
            WriteSafely(GonePath, JsonSerializer.Serialize(_gone.ToList()));
            _saved = DateTime.Now;
            _savedCount = _spools.Count;
        }
        catch (Exception e) { Log.Warn("Spools: couldn't save the list", e); }
    }

    /// <summary>
    /// Writes a JSON file so a hard stop can't leave it half written: the used-up list once came back as zero bytes and
    /// was lost. A temp file next to it, then a replace (a move when there is nothing to replace yet). The temp file is
    /// flushed to the disk before the replace, so a power cut can't leave the new file empty.
    /// </summary>
    public static void WriteSafely(string path, string json)
    {
        if (Path.GetDirectoryName(path) is { Length: > 0 } dir) Directory.CreateDirectory(dir);
        var tmp = path + ".tmp";
        var bytes = new UTF8Encoding(false).GetBytes(json);
        using (var file = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            file.Write(bytes, 0, bytes.Length);
            file.Flush(flushToDisk: true);
        }
        if (File.Exists(path)) File.Replace(tmp, path, null, ignoreMetadataErrors: true);
        else File.Move(tmp, path);
    }

    public static string Grams(double g) => g >= 1000 ? (g / 1000).ToString("0.##", CultureInfo.InvariantCulture) + " kg" : $"{g:0} g";
}
