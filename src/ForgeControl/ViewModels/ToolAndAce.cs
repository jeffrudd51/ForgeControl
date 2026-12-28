using System.Collections.ObjectModel;
using System.Text.Json.Nodes;
using System.Windows.Media;
using ForgeControl.Services;

namespace ForgeControl.ViewModels;

/// <summary>One U1 toolhead (T0–T3): temperature and the filament the printer has assigned to it.</summary>
public sealed class ToolViewModel(string label) : ObservableObject
{
    public string Label { get; } = label;

    string _temp = "—", _target = "", _filament = "", _filamentDetail = "";
    bool _isActive, _isHeating, _hasFilament;
    Brush? _filamentBrush;

    public string TempText { get => _temp; private set => Set(ref _temp, value); }
    public string TargetText { get => _target; private set => Set(ref _target, value); }
    Nozzle? _nozzle;
    /// <summary>The nozzle the printer reports for this head; null until it says.</summary>
    public Nozzle? Nozzle
    {
        get => _nozzle;
        private set { if (Set(ref _nozzle, value)) OnPropertyChanged(nameof(NozzleText)); }
    }
    /// <summary>"0.4", "0.4 HF" or "0.8"; empty when the printer doesn't say.</summary>
    public string NozzleText => _nozzle?.Text ?? "";
    public bool IsActive { get => _isActive; private set => Set(ref _isActive, value); }
    public bool IsHeating { get => _isHeating; private set => Set(ref _isHeating, value); }
    public bool HasFilament { get => _hasFilament; private set => Set(ref _hasFilament, value); }
    public Brush? FilamentBrush { get => _filamentBrush; private set => Set(ref _filamentBrush, value); }
    public string FilamentText { get => _filament; private set => Set(ref _filament, value); }
    public string FilamentDetail { get => _filamentDetail; private set => Set(ref _filamentDetail, value); }
    string _filamentGrams = "";
    /// <summary>"499 g left" for a tracked spool, else empty.</summary>
    public string FilamentGrams { get => _filamentGrams; private set => Set(ref _filamentGrams, value); }
    bool _filamentLow;
    /// <summary>The spool feeding this head is running low: the grams line turns amber.</summary>
    public bool FilamentLow { get => _filamentLow; private set => Set(ref _filamentLow, value); }

    double _filamentLeft = 1;
    /// <summary>How full the spool is, 0 to 1: the drawn spool shrinks with it. A spool nobody weighs shows full.</summary>
    public double FilamentLeft { get => _filamentLeft; private set => Set(ref _filamentLeft, value); }
    bool _isPrinting;
    /// <summary>This head is laying plastic now: its spool gets the glowing ring.</summary>
    public bool IsPrinting { get => _isPrinting; internal set => Set(ref _isPrinting, value); }

    /// <summary>The filament the printer reports for this head (its own record, without an ACE).</summary>
    public LoadedFilament PrinterFilament { get; private set; } = new(-1, 0, true, "", "Empty", null);

    public void Update(JsonObject? extruder, bool active, JsonObject? taskConfig, int index, bool highFlowAllowed = true)
    {
        var temp = J.Num(extruder?["temperature"]);
        var target = J.Num(extruder?["target"]) ?? 0;
        TempText = Fmt.Temp(temp);
        IsHeating = target > 0;
        TargetText = target > 0 ? $"→ {target:0}°" : "off";
        IsActive = active;
        var nozzle = Services.Nozzle.Read(extruder);
        // A Kobra's nozzle is never High Flow.
        if (!highFlowAllowed && nozzle is { HighFlow: true }) nozzle = nozzle with { HighFlow = false };
        Nozzle = nozzle;

        var exists = J.Bool(J.At(taskConfig?["filament_exist"], index));
        var type = J.Str(J.At(taskConfig?["filament_type"], index)) ?? "";
        var sub = J.Str(J.At(taskConfig?["filament_sub_type"], index)) ?? "";
        var vendor = J.Str(J.At(taskConfig?["filament_vendor"], index)) ?? "";
        var rgba = J.Str(J.At(taskConfig?["filament_color_rgba"], index));

        // What the printer itself has recorded for this head (used when no ACE feeds it).
        PrinterFilament = exists && type.Length > 0
            ? new LoadedFilament(-1, index, false, type, string.Join(" ", new[] { vendor, type, sub is "Basic" ? "" : sub }.Where(x => x.Length > 0)), Colors2.FromHex(rgba))
            : new LoadedFilament(-1, index, true, "", "Empty", null);

        // Without an ACE feeding this head, show what the printer itself has recorded.
        if (Slot != null) return;
        HasFilament = exists && type.Length > 0;
        FilamentBrush = HasFilament ? Colors2.FromHex(rgba) : null;
        FilamentText = HasFilament ? $"{type} {(sub is "Basic" ? "" : sub)}".Trim() : "No filament";
        FilamentDetail = HasFilament ? vendor : "";
    }

    // ---- the ACE slot feeding this toolhead (one tile shows both) ----------------------

    AceSlotViewModel? _slot;
    string _slotLabel = "";

    /// <summary>The ACE slot that feeds this head; clicking the tile opens it (filament info, RFID, load/unload).</summary>
    public AceSlotViewModel? Slot { get => _slot; private set => Set(ref _slot, value); }
    public string SlotLabel { get => _slotLabel; private set => Set(ref _slotLabel, value); }

    public void AttachSlot(AceSlotViewModel? slot, bool severalAces, bool loadFailed = false)
    {
        Slot = slot;
        if (slot == null) { SlotLabel = ""; FilamentGrams = ""; FilamentLow = false; FilamentLeft = 1; return; }
        SlotLabel = (severalAces ? $"ACE {slot.AceIndex + 1} · slot {slot.SlotIndex + 1}" : $"Slot {slot.SlotIndex + 1}") + (slot.Locked ? " 🔒" : "");
        HasFilament = !slot.IsEmpty;
        FilamentBrush = slot.ColorBrush;
        FilamentText = slot.Material;
        // MultiACE marks a head whose last load didn't make it to the toolhead.
        FilamentDetail = loadFailed ? "⚠ Last load failed" : slot.Detail;
        FilamentGrams = slot.GramsText;
        FilamentLow = slot.IsLow;
        FilamentLeft = slot.Left;
    }
}

/// <summary>One ACE 2 Pro unit and its four slots.</summary>
public sealed class AceUnitViewModel : ObservableObject
{
    public PrinterViewModel Owner { get; }
    public int Index { get; }
    public RelayCommand DryerCommand { get; }

    public AceUnitViewModel(PrinterViewModel owner, int index)
    {
        Owner = owner;
        Index = index;
        DryerCommand = new RelayCommand(() =>
        {
            if (!Owner.Features.MultiAce) { Owner.SayNotOffered(); return; }
            Views.DryerWindow.Open(Owner, Index);
        });
        UnloadAllCommand = new RelayCommand(() => Owner.UnloadAll());
        EjectAllCommand = new RelayCommand(() => Owner.EjectAll(Index));
    }

    public RelayCommand UnloadAllCommand { get; }
    public RelayCommand EjectAllCommand { get; }

    bool _canMove, _canEject;
    /// <summary>Online and not printing: the buttons work.</summary>
    public bool CanMove { get => _canMove; private set => Set(ref _canMove, value); }
    /// <summary>The firmware can eject spools (newer MultiACE).</summary>
    public bool CanEject { get => _canEject; private set => Set(ref _canEject, value); }
    /// <summary>Unload all is for the whole printer: shown once, with the first ACE.</summary>
    public bool IsFirst => Index == 0;
    /// <summary>Dryer, Unload all and Eject all are MultiACE's: a Kobra's slots are read-only.</summary>
    public bool ShowControls => Owner.Features.MultiAce;
    public bool ShowUnloadAll => Owner.Features.MultiAce && IsFirst;
    public bool ShowEjectAll => Owner.Features.MultiAce && CanEject;
    void NotifyShown()
    {
        OnPropertyChanged(nameof(ShowControls));
        OnPropertyChanged(nameof(ShowUnloadAll));
        OnPropertyChanged(nameof(ShowEjectAll));
    }

    string _title = "ACE", _climate = "", _dryer = "", _error = "", _aceTemp = "", _humidity = "", _ttg = "";
    public string Title { get => _title; private set => Set(ref _title, value); }
    /// <summary>A Kobra: the ttg_map lines for this unit's slots ("T0 → ACE 1 slot 1").</summary>
    public string TtgText { get => _ttg; private set => Set(ref _ttg, value); }
    public string ClimateText { get => _climate; private set => Set(ref _climate, value); }
    /// <summary>"ACE 49°" (or "ACE 2 49°" with several units).</summary>
    public string TempText { get => _aceTemp; private set => Set(ref _aceTemp, value); }
    /// <summary>"22% Humidity".</summary>
    public string HumidityText { get => _humidity; private set => Set(ref _humidity, value); }
    public string DryerText { get => _dryer; private set => Set(ref _dryer, value); }
    public string ErrorText { get => _error; private set => Set(ref _error, value); }
    public ObservableCollection<AceSlotViewModel> Slots { get; } = new();

    /// <summary>Fills this unit of 4 gates from a Kobra's mmu object (read-only).</summary>
    public void UpdateMmu(MmuState mmu, int unitIndex, int unitCount)
    {
        Title = unitCount > 1 ? $"ACE {unitIndex + 1}" : "ACE";
        TempText = Title;
        ClimateText = "";
        HumidityText = "";
        DryerText = "";
        ErrorText = "";
        CanMove = false;
        CanEject = false;
        TtgText = mmu.TtgTextForUnit(unitIndex, Owner.Tools.Count);
        var first = unitIndex * 4;
        var count = Math.Clamp(mmu.NumGates - first, 0, 4);
        while (Slots.Count < count) Slots.Add(new AceSlotViewModel(Owner, Index, Slots.Count));
        while (Slots.Count > count) Slots.RemoveAt(Slots.Count - 1);
        for (var i = 0; i < count; i++)
            Slots[i].UpdateMmu(mmu.Gates[first + i], mmu.FeedsText(first + i, Owner.Tools.Count), unitCount > 1);
        NotifyShown();
    }

    public void Update(JsonObject unit, int unitIndex, int unitCount, JsonObject? headSource, Func<int, JsonObject?>? spoolFor = null)
    {
        var model = J.Str(unit["model"]) ?? "ACE";
        Title = unitCount > 1 ? $"{model} #{unitIndex + 1}" : model;
        CanMove = Owner.CanMoveFilament && Owner.Features.MultiAce;
        CanEject = Owner.CanEject;
        TtgText = "";
        NotifyShown();

        var connected = J.Bool(unit["connected"]);
        ErrorText = connected ? "" : "Not connected" + (J.Str(unit["connect_error"]) is { Length: > 0 } e ? $": {e}" : "");

        var temp = J.Num(unit["temp"]);
        var rh = J.Num(unit["humidity_effective"]) ?? J.Num(unit["humidity"]);
        ClimateText = string.Join(" · ", new[]
        {
            temp is { } t ? $"{t:0}°" : null,
            rh is { } hum ? $"{hum:0}% RH" : null,
        }.Where(x => x != null));
        // A disconnected ACE reports 0° and no humidity: show just its name, next to "Not connected".
        TempText = (unitCount > 1 ? $"ACE {unitIndex + 1}" : "ACE") + (!connected ? "" : temp is { } at ? $" {at:0}°" : " —");
        HumidityText = connected && rh is { } h2 ? $"{h2:0}% Humidity" : "";

        var dryer = unit["dryer_status"] as JsonObject;
        var dstate = J.Str(dryer?["status"]) ?? "stop";
        if (dstate is "stop" or "idle" or "")
            DryerText = "";
        else
        {
            var dt = J.Num(dryer?["target_temp"]);
            var remain = J.Num(dryer?["remain_time"]);
            DryerText = $"Drying {Fmt.Temp(dt)}" + (remain is > 0 ? $" · {Fmt.Duration(remain.Value)} left" : "");
        }

        var slots = unit["slots"] as JsonArray;
        var gates = unit["gate_status"] as JsonArray;
        var count = slots?.Count ?? 4;
        while (Slots.Count < count) Slots.Add(new AceSlotViewModel(Owner, Index, Slots.Count));
        while (Slots.Count > count) Slots.RemoveAt(Slots.Count - 1);

        for (var i = 0; i < count; i++)
        {
            // Which toolheads this slot feeds, and what MultiACE has recorded for it (manual entries live here)
            var feeds = new List<int>();
            JsonObject? recorded = null;
            if (headSource != null)
                foreach (var (head, src) in headSource)
                    if (src is JsonObject so && (int)(J.Num(so["ace_index"]) ?? -1) == unitIndex && (int)(J.Num(so["slot"]) ?? -1) == i)
                    {
                        if (int.TryParse(head, out var h)) feeds.Add(h);
                        recorded ??= so;
                    }

            Slots[i].Update(J.At(slots, i) as JsonObject, J.Num(J.At(gates, i)), recorded, feeds, spoolFor?.Invoke(i));
            Slots[i].Locked = Owner.IsEjectLocked(unitIndex, i);
        }
    }
}

public sealed class AceSlotViewModel(PrinterViewModel owner, int aceIndex, int index) : ObservableObject
{
    string _label = $"Slot {index + 1}";
    public string Label => _label;
    public PrinterViewModel Owner { get; } = owner;
    public int AceIndex { get; } = aceIndex;
    public int SlotIndex { get; } = index;
    public RelayCommand OpenCommand { get; } = new(() => Views.SlotWindow.Open(owner, aceIndex, index));

    string _material = "", _detail = "", _feeds = "";
    bool _isEmpty;
    Brush? _brush;

    public string Material { get => _material; private set => Set(ref _material, value); }
    /// <summary>The parts behind <see cref="Material"/> and <see cref="Detail"/> (empty for an empty slot), for editing it.</summary>
    public string Type { get; private set; } = "";
    public string Brand { get; private set; } = "";
    public string Subtype { get; private set; } = "";
    public string Detail { get => _detail; private set => Set(ref _detail, value); }
    public string FeedsText { get => _feeds; private set => Set(ref _feeds, value); }
    public bool IsEmpty { get => _isEmpty; private set => Set(ref _isEmpty, value); }
    bool _unknown;
    /// <summary>A spool is in the slot, but its filament isn't known (no tag, nothing set by hand).</summary>
    public bool Unknown { get => _unknown; private set => Set(ref _unknown, value); }
    public Brush? ColorBrush { get => _brush; private set => Set(ref _brush, value); }

    double? _grams;
    /// <summary>Grams left on the spool MultiACE has bound to this slot (its estimate), or null.</summary>
    public double? GramsLeft { get => _grams; private set { Set(ref _grams, value); OnPropertyChanged(nameof(Caption)); } }
    /// <summary>"Slot 3 · 612 g".</summary>
    public string Caption => (GramsLeft is { } g ? $"{Label} · {g:0} g" : Label) + (Locked ? " 🔒" : "");

    bool _locked;
    /// <summary>Locked against eject: Eject all leaves it in (shown as 🔒).</summary>
    public bool Locked { get => _locked; set { if (Set(ref _locked, value)) OnPropertyChanged(nameof(Caption)); } }

    /// <summary>"499 g left" (its own line under the brand), "85 g left · running low", or empty.</summary>
    public string GramsText => GramsLeft is { } g ? $"{g:0} g left" + (IsLow ? " · running low" : "") : "";

    bool _low;
    /// <summary>The tracked spool is running low (same rule as the Spools tab): the tile shows its grams in amber.</summary>
    public bool IsLow { get => _low; private set => Set(ref _low, value); }

    double _left = 1;
    /// <summary>How full the tracked spool is, 0 to 1 (1 when nothing tracks it).</summary>
    public double Left { get => _left; private set => Set(ref _left, value); }

    public void Update(JsonObject? slot, double? gate, JsonObject? recorded, List<int> feeds, JsonObject? spool = null)
    {
        SetLabel($"Slot {SlotIndex + 1}");
        var grams = PrinterViewModel.GramsLeft(spool);
        // A tracked spool's own record first (it has the type, which OpenSpool tags can't carry), then what MultiACE uses
        // (head_source: a hand-set entry wins over the RFID tag), else the ACE's own slot data.
        string material, sub, brand;
        Brush? color;
        if (gate != 0 && spool != null && J.Str(spool["material"]) is { Length: > 0 } sm)
        {
            material = sm;
            sub = J.Str(spool["subtype"]) ?? "";
            brand = J.Str(spool["vendor"]) is { } v0 && v0 != "Generic" ? v0 : "";
            color = Colors2.FromHex("#" + (J.Str(spool["color"]) ?? "").TrimStart('#')) ?? Colors2.FromRgbArray(slot?["color"]);
        }
        else if (recorded != null && J.Str(recorded["type"]) is { Length: > 0 } rt)
        {
            material = rt;
            sub = J.Str(recorded["subtype"]) ?? "";
            brand = J.Str(recorded["brand"]) ?? "";
            color = Colors2.FromHex(J.Str(recorded["color"])) ?? Colors2.FromRgbArray(slot?["color"]);
        }
        else
        {
            material = J.Str(slot?["material"]) ?? "";
            sub = J.Str(slot?["subtype"]) ?? "";
            brand = J.Str(slot?["brand"]) ?? "";
            color = material.Length > 0 ? Colors2.FromRgbArray(slot?["color"]) : null;
        }

        // A spool with no tag and nothing set by hand is still a spool: the ACE's sensor says so.
        IsEmpty = gate is { } gs ? gs == 0 : material.Length == 0;
        Unknown = !IsEmpty && material.Length == 0;
        Material = IsEmpty ? "Empty" : Unknown ? "Unknown filament" : $"{material} {sub}".Trim();
        // Anycubic's own tags leave the brand blank: take it from the tracked spool, or from the tag's format.
        if (brand.Length == 0 && !IsEmpty)
            brand = J.Str(spool?["vendor"]) is { Length: > 0 } v && v != "Generic" ? v
                  : J.Str(slot?["tag_format"]) == "anycubic" ? "Anycubic" : "";
        GramsLeft = IsEmpty ? null : grams;
        // The spool's size when new comes from the Spools tab's record (1 kg when it isn't there).
        var code = SpoolBook.Codes(J.Str(spool?["sku"])).FirstOrDefault(SpoolBook.OwnCode)
                   ?? (J.Str(slot?["uid"]) is { } uid && SpoolBook.OwnCode(uid) ? uid : null);
        var size = code != null ? App.Spools?.Find(code)?.SizeG ?? 1000 : 1000;
        IsLow = GramsLeft is { } left && SpoolRecord.IsLow(left, size);
        Left = GramsLeft is { } l && size > 0 ? Math.Clamp(l / size, 0, 1) : 1;
        OnPropertyChanged(nameof(GramsText));
        Detail = IsEmpty ? "" : Unknown ? "No tag: set it in the slot" : brand;
        ColorBrush = IsEmpty ? null : color;
        (Type, Brand, Subtype) = (IsEmpty ? "" : material, IsEmpty ? "" : brand, IsEmpty ? "" : sub);
        FeedsText = feeds.Count == 0 ? "" : "→ " + string.Join(", ", feeds.Order().Select(h => $"T{h}"));
    }

    void SetLabel(string label)
    {
        if (_label == label) return;
        _label = label;
        OnPropertyChanged(nameof(Label));
        OnPropertyChanged(nameof(Caption));
    }

    /// <summary>Fills this slot from a Kobra's mmu gate (read-only: no load, unload, lock or hand-set info).</summary>
    public void UpdateMmu(MmuGate gate, string feedsText, bool severalUnits)
    {
        SetLabel(severalUnits ? $"ACE {AceIndex + 1} · slot {SlotIndex + 1}" : $"Slot {SlotIndex + 1}");
        IsEmpty = gate.Empty;
        Unknown = gate.Unknown;
        Material = gate.Empty ? "Empty" : gate.UnknownStatus ? "Unknown" : gate.Unknown ? "Unknown filament" : gate.Display;
        Detail = gate.Empty || gate.Unknown || gate.Vendor.Length == 0 ? "" : gate.Vendor;
        (Type, Brand, Subtype) = gate.Empty || gate.Unknown ? ("", "", "") : (gate.Material, gate.Vendor, gate.Sub);
        ColorBrush = gate.Empty || gate.Unknown ? null : Colors2.FromHex(gate.ColorHex);
        FeedsText = feedsText;
        GramsLeft = null;
        Locked = false;
        IsLow = false;
        Left = 1;
        OnPropertyChanged(nameof(GramsText));
    }
}
