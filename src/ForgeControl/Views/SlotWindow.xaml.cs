using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// One ACE slot: set what's in it by hand (MultiACE slot override), read its RFID tag, and
/// load it into / unload it from its toolhead. Same commands the MultiACE page uses.
/// </summary>
public partial class SlotWindow : Window
{
    /// <summary>One Filament window per printer; clicking another slot reuses it.</summary>
    static readonly Dictionary<PrinterViewModel, SlotWindow> OpenWindows = new();

    static readonly string[] CommonBrands =
        { "Generic", "Anycubic", "Snapmaker", "Sunlu", "Biqu", "Bambu Lab", "Polymaker", "eSun", "Elegoo",
          "Creality", "Flashforge", "Overture", "Kingroon", "iSANMATE" };
    static readonly string[] CommonSubtypes =
        { "Basic", "Matte", "Silk", "High Speed", "Rapid", "SnapSpeed", "HF", "CF", "Plus", "Plus 2.0", "Galaxy", "Marble",
          "Metal", "Wood", "Glow", "Translucent", "Rainbow", "95A", "90A" };
    static readonly string[] SwatchColors =
        { "#FFFFFF", "#000000", "#808080", "#C0C0C0", "#E02020", "#FF7A00", "#FFD400", "#22A03C",
          "#1E88E5", "#3949AB", "#8E24AA", "#F06292", "#8D6E63", "#D4AF37" };

    readonly PrinterViewModel _p;
    int _ace, _slot;
    bool? _lockWanted;
    DateTime _lockAt;
    JsonObject? _db;
    string _color = "#FFFFFF";
    bool _hasOverride, _busy, _moving, _readingTag;
    int? _head;

    public static void Open(PrinterViewModel p, int ace, int slot)
    {
        if (OpenWindows.TryGetValue(p, out var w))
        {
            w.Select(ace, slot);
            w.Activate();
            return;
        }
        w = new SlotWindow(p, ace, slot) { Owner = Application.Current.MainWindow };
        OpenWindows[p] = w;
        w.Closed += (_, _) => OpenWindows.Remove(p);
        w.Show();
    }

    SlotWindow(PrinterViewModel p, int ace, int slot)
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        _p = p;
        _ace = ace;
        _slot = slot;
        Title = $"{p.Name} · Filament";
        MaxHeight = SystemParameters.WorkArea.Height - 40;
        QueueList.ItemsSource = p.Moves;
        if (p.IsKobra)
        {
            // Read-only: what Rinkhals' mmu object says. No MultiACE commands, no editing.
            WhatGroup.Visibility = PresetGrid.Visibility = InfoGrid.Visibility = Visibility.Collapsed;
            GramsLabel.Visibility = GramsRow.Visibility = Visibility.Collapsed;
            EditButtons.Visibility = Visibility.Collapsed;
            PathGroup.Visibility = PathInfo.Visibility = PathButtons.Visibility = Visibility.Collapsed;
            LockBox.Visibility = Visibility.Collapsed;
            InfoStatus.Visibility = Visibility.Collapsed;
            UnloadCheckedButton.Visibility = LoadCheckedButton.Visibility = UnloadAllButton.Visibility = Visibility.Collapsed;
            KobraToolText.Visibility = KobraNote.Visibility = Visibility.Visible;
        }

        if (!p.IsKobra) FillCurrent();
        BuildSwatches();
        BuildTiles();
        Refresh();
        void OnChanged() { BuildTiles(); Refresh(); }
        p.Changed += OnChanged;
        Closed += (_, _) => p.Changed -= OnChanged;
        if (!p.IsKobra) Loaded += async (_, _) => await LoadListsAsync();
    }

    // ---- what MultiACE currently says about this slot ----------------------------------

    JsonObject? Unit => (_p.Ace?["aces"] as JsonArray)?.ElementAtOrDefault(_ace) as JsonObject;
    JsonObject? SlotState => (Unit?["slots"] as JsonArray)?.ElementAtOrDefault(_slot) as JsonObject;
    bool GateLoaded => (J.Num(J.At(Unit?["gate_status"], _slot)) ?? 0) != 0;

    /// <summary>The toolhead this slot feeds: MultiACE's head_source, or in multi mode slot N → head N.</summary>
    int? HeadForSlot()
    {
        if (_p.Ace?["head_source"] is JsonObject hs)
            foreach (var (h, src) in hs)
                if (src is JsonObject s && (int)(J.Num(s["ace_index"]) ?? -1) == _ace && (int)(J.Num(s["slot"]) ?? -1) == _slot
                    && int.TryParse(h, out var head))
                    return head;
        return J.Str(_p.Ace?["mode"]) == "multi" && _slot < 4 ? _slot : null;
    }

    JsonObject? Recorded()
    {
        if (_p.Ace?["head_source"] is JsonObject hs)
            foreach (var (_, src) in hs)
                if (src is JsonObject s && (int)(J.Num(s["ace_index"]) ?? -1) == _ace && (int)(J.Num(s["slot"]) ?? -1) == _slot)
                    return s;
        return null;
    }

    void FillCurrent()
    {
        var s = SlotState;
        var rec = Recorded();
        string material, brand, sub;
        string? color = null;
        var another = SlotSpool.IsAnother(_p.SpoolForSlot(_ace, _slot), J.Str(s?["uid"])) && J.Str(s?["material"]) is { Length: > 0 };   // a new spool's tag was read
        // A tracked spool's own record first, then what MultiACE uses (a hand-set entry wins over the RFID tag), then the
        // ACE's slot data.
        if (!another && GateLoaded && _p.SpoolForSlot(_ace, _slot) is { } sp && J.Str(sp["material"]) is { Length: > 0 } sm)
        {
            material = sm;
            sub = J.Str(sp["subtype"]) ?? "";
            brand = J.Str(sp["vendor"]) ?? "";
            color = J.Str(sp["color"]) is { Length: >= 6 } sc ? "#" + sc.TrimStart('#')[..6].ToUpperInvariant() : null;
        }
        else if (!another && rec != null && J.Str(rec["type"]) is { Length: > 0 } rt)
        {
            material = rt;
            sub = J.Str(rec["subtype"]) ?? "";
            brand = J.Str(rec["brand"]) ?? "";
            color = J.Str(rec["color"]) is { Length: >= 6 } c ? "#" + c[..6].ToUpperInvariant() : null;
        }
        else
        {
            material = J.Str(s?["material"]) ?? "";
            brand = J.Str(s?["brand"]) ?? "";
            sub = J.Str(s?["subtype"]) ?? "";
            if (material.Length > 0 && s?["color"] is JsonArray rgb && rgb.Count >= 3)
                color = $"#{(int)(J.Num(rgb[0]) ?? 0):X2}{(int)(J.Num(rgb[1]) ?? 0):X2}{(int)(J.Num(rgb[2]) ?? 0):X2}";
        }

        MaterialBox.Text = material.Length > 0 ? material : "PLA";
        BrandBox.Text = brand.Length > 0 ? brand : "Generic";
        SubtypeBox.Text = sub;
        SetColor(color ?? "#FFFFFF");
        FillGrams();
        FillPresets();
    }

    // ---- grams left (MultiACE's spool table, newer firmware) ---------------------------------

    // Only spools with a tag of their own are tracked: the tag's code is its chip's UID, so MultiACE knows the spool
    // again in any slot, any time. A factory tag carries the product's code (the same on every spool of it), so it gets
    // rewritten once; a spool without a chip isn't tracked.

    static readonly (string Text, int Grams)[] SpoolSizes = { ("1 kg", 1000), ("250 g", 250), ("500 g", 500), ("750 g", 750), ("2 kg", 2000), ("3 kg", 3000) };
    bool _tracking;

    string TagUid => J.Str(SlotState?["uid"]) ?? "";

    /// <summary>The printer still has the last spool here, and what's shown is another one.</summary>
    bool AnotherSpool => _p.LooksLikeAnotherSpool(_ace, _slot, MaterialBox.Text, BrandBox.Text, SubtypeBox.Text, _color);
    const string ReadFirst = "The printer still has the last spool down for this slot. Click Read RFID tag, then pick how full this one is.";

    void FillGrams()
    {
        if (SpoolSizeBox.Items.Count == 0)
        {
            foreach (var (t, g) in SpoolSizes) SpoolSizeBox.Items.Add(new ComboBoxItem { Content = t, Tag = g });
            SpoolSizeBox.SelectedIndex = 0;
        }
        GramsNote.Text = "";
        RefreshTracking();
    }

    /// <summary>The Filament left row: tracked (grams, and fullness buttons to correct it), ready to track (has a chip),
    /// or not tracked (no chip). Hidden on older MultiACE (no spool table) and for an empty slot.</summary>
    void RefreshTracking()
    {
        var show = _p.Ace?["spools"] is JsonObject && GateLoaded;
        GramsLabel.Visibility = GramsRow.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        if (!show) return;
        var idle = _p.IsOnline && _p.PrintState is not ("printing" or "paused") && !_p.AceMoving && !_readingTag && !_tracking;
        var grams = PrinterViewModel.GramsLeft(_p.SpoolForSlot(_ace, _slot));
        var tracked = _p.SpoolIdForSlot(_ace, _slot) != null;
        if (tracked && AnotherSpool)
        {
            TrackText.Text = ReadFirst;
            TrackPanel.Visibility = Visibility.Collapsed;
        }
        else if (tracked)
        {
            TrackText.Text = grams is { } g ? $"About {g:0} g left. The printer counts it down as it prints." : "Tracked.";
            TrackPanel.Visibility = Visibility.Visible;
            TrackPanel.ToolTip = "Way off? Set how full it is now.";
        }
        else if (TagUid.Length > 0)
        {
            TrackText.Text = "Not tracked yet. Pick how full it is: ForgeControl remembers this spool by its tag's chip ID (with what's shown above) " +
                             "and tracks it from then on, in any slot. Nothing is written to the tag.";
            TrackPanel.Visibility = Visibility.Visible;
            TrackPanel.ToolTip = null;
        }
        else
        {
            TrackText.Text = "No tag on this spool, so it isn't tracked. To track it, stick a blank NFC tag (NTAG215) on the side of the spool, " +
                             "then Read RFID tag.";
            TrackPanel.Visibility = Visibility.Collapsed;
        }
        foreach (var b in TrackPanel.Children.OfType<Button>()) b.IsEnabled = tracked ? _p.IsOnline && !_tracking : idle;
    }

    async void Fullness_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string t } || !double.TryParse(t, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var part)) return;
        var size = (SpoolSizeBox.SelectedItem as ComboBoxItem)?.Tag as int? ?? 1000;
        var grams = (int)Math.Round(size * part);
        if (AnotherSpool) { GramsNote.Text = ReadFirst; return; }   // not onto the last spool's record
        _tracking = true; RefreshTracking();
        try
        {
            if (_p.SpoolIdForSlot(_ace, _slot) is { } id)
            {
                await _p.MultiAce.MacroAsync("ACE_SPOOL_SET", new Dictionary<string, object> { ["ID"] = id, ["WEIGHT"] = grams });
                GramsNote.Text = $"Set to about {grams} g.";
            }
            else
            {
                await StartTrackingAsync(grams);
                GramsNote.Text = $"Tracked from now on, starting at {grams} g. It's in the Spools tab.";
            }
            // The spool list remembers what it held when new (for "612 g of 1 kg").
            await _p.RefreshAceAsync();
            var code = J.Str(_p.SpoolForSlot(_ace, _slot)?["sku"]) is { Length: > 0 } sku ? sku : TagUid;
            try { if (App.Settings.IsClient) await HubClient.SpoolSizeAsync(code, size); else App.Spools.NoteSize(code, size); }
            catch (Exception ex) { Log.Warn("Slot: couldn't note the spool size", ex); }
            Log.Info($"Slot: {_p.Name} ACE {_ace + 1} slot {_slot + 1} spool at {grams} g");
        }
        catch (Exception ex) { GramsNote.Text = PlainError.Text(ex); }
        finally { _tracking = false; await _p.RefreshAceAsync(); RefreshTracking(); }
    }

    /// <summary>
    /// A spool entry bound to this slot whose code is the tag chip's own ID (UID), and the UID learned for it, so MultiACE
    /// knows the spool again in any slot. Nothing is written to the tag: factory tags (Anycubic) are locked anyway,
    /// and a blank sticker works the same way.
    /// </summary>
    async Task StartTrackingAsync(int grams)
    {
        var uid = TagUid;
        if (uid.Length == 0) throw new MoonrakerException("No tag found on this spool.");
        var material = MaterialBox.Text.Trim().ToUpperInvariant() is { Length: > 0 } m ? m : "PLA";
        var brand = BrandBox.Text.Trim() is { Length: > 0 } b ? b : "Generic";
        var sub = SubtypeBox.Text.Trim() is { Length: > 0 } s ? s : "Basic";
        GramsNote.Text = "Adding the spool…";
        await _p.MultiAce.MacroAsync("ACE_SPOOL_ADD", new Dictionary<string, object>
        {
            ["MATERIAL"] = Q(material), ["VENDOR"] = Q(brand), ["SUBTYPE"] = Q(sub), ["COLOR"] = _color.TrimStart('#'),
            ["WEIGHT"] = grams, ["SKU"] = uid, ["ACE"] = _ace, ["SLOT"] = _slot,
        });
        await _p.RefreshAceAsync();
        var id = _p.SpoolIdForSlot(_ace, _slot) ?? throw new MoonrakerException("The printer didn't add the spool.");
        // The chip's ID goes on the spool's list of card IDs: any slot reading this chip binds it by itself.
        try
        {
            await _p.MultiAce.MacroAsync("ACE_SPOOL_ASSIGN", new Dictionary<string, object>
                { ["ACE"] = _ace, ["SLOT"] = _slot, ["ID"] = id, ["LEARN_UID"] = 1 });
        }
        catch (Exception ex) { Log.Warn("Slot: couldn't add the chip ID to the spool (its code is the ID already)", ex); }
        RememberColor(_color);
    }

    // ---- "This spool is": the slicer preset -------------------------------------------------------

    bool _fillingPresets;

    /// <summary>Your slicer filament presets, yours first; the one that best fits what's shown is marked, not picked.</summary>
    void FillPresets()
    {
        _fillingPresets = true;
        try
        {
            PresetBox.Items.Clear();
            PresetBox.Items.Add(new ComboBoxItem { Content = "Pick the slicer preset you slice it with…", Tag = null, Foreground = (Brush)FindResource("TextFillColorSecondaryBrush") });
            List<string> names;
            try { names = ProjectConverter.Filaments().ToList(); } catch { names = new(); }
            var mine = SlicerProfiles.UserNames("filament");
            foreach (var n in names.OrderByDescending(n => mine.Contains(n)).ThenBy(n => SlicerProfiles.Pretty(n)))
                PresetBox.Items.Add(new ComboBoxItem { Content = SlicerProfiles.Pretty(n), Tag = n });
            PresetBox.SelectedIndex = 0;
            PresetNote.Text = names.Count == 0 ? $"No {SlicerProfiles.SlicerName} filament presets on this PC." : "";
        }
        finally { _fillingPresets = false; }
    }

    void Preset_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingPresets || (PresetBox.SelectedItem as ComboBoxItem)?.Tag is not string preset) return;
        try
        {
            var l = PresetLabel.For(preset);
            MaterialBox.Text = l.Material;
            BrandBox.Text = l.Brand;
            SubtypeBox.Text = l.Subtype;
            if (l.Color != null) SetColor(l.Color);
            FillBrands();
            PresetNote.Text = l.Color != null
                ? "Filled in from the preset. Save to tell the printer."
                : "Filled in from the preset; it has no color, so pick the spool's color below. Then Save to tell the printer.";
        }
        catch (Exception ex) { PresetNote.Text = "Couldn't read that preset: " + PlainError.Text(ex); }
    }

    async Task LoadListsAsync()
    {
        var materials = new List<string> { "PLA", "PETG", "ABS", "ASA", "TPU", "PLA-CF", "PETG-CF", "PA", "PA-CF", "PC", "PVA" };
        try
        {
            var (list, db) = await _p.MultiAce.MaterialsAsync();
            if (list.Count > 0) materials = list;
            _db = db;
        }
        catch { /* MultiACE unreachable: keep the built-in list */ }
        var current = MaterialBox.Text;
        MaterialBox.ItemsSource = SlotMaterial.WithPlus(materials);
        MaterialBox.Text = current;
        FillBrands();

        await CheckOverrideAsync();
    }

    void FillBrands()
    {
        var brands = new List<string>();
        if (_db?[MaterialBox.Text.Trim()] is JsonObject byBrand) brands.AddRange(byBrand.Select(kv => kv.Key));
        brands.AddRange(CommonBrands);
        var current = BrandBox.Text;
        BrandBox.ItemsSource = brands.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        BrandBox.Text = current;
        FillSubtypes();
    }

    void FillSubtypes()
    {
        var subs = new List<string>();
        if (_db?[MaterialBox.Text.Trim()] is JsonObject byBrand)
        {
            var match = byBrand.FirstOrDefault(kv => string.Equals(kv.Key, BrandBox.Text.Trim(), StringComparison.OrdinalIgnoreCase));
            if (match.Value is JsonArray a) subs.AddRange(a.Select(x => x?.ToString() ?? "").Where(x => x.Length > 0));
        }
        subs.AddRange(CommonSubtypes);
        var current = SubtypeBox.Text;
        SubtypeBox.ItemsSource = subs.Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        SubtypeBox.Text = current;
    }

    void Material_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Dispatcher.BeginInvoke(() => { SplitPlus(); FillBrands(); }); }

    /// <summary>"PLA+ 2.0" picked or typed as the material: shown as the printer keeps it, PLA with the type Plus 2.0.</summary>
    void SplitPlus()
    {
        var (material, sub) = SlotMaterial.Split(MaterialBox.Text, SubtypeBox.Text);
        if (material == MaterialBox.Text.Trim()) return;
        MaterialBox.Text = material;
        SubtypeBox.Text = sub;
        Status(InfoStatus, $"The printer calls this PLA, so it's kept as PLA with the type {sub}. Pick the color, then Save.");
    }

    void Brand_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Dispatcher.BeginInvoke(FillSubtypes); }

    // ---- live state: header, which buttons can be used ---------------------------------

    void RefreshKobra()
    {
        var gate = _p.Mmu?.Gates.ElementAtOrDefault(_ace * 4 + _slot);
        var slot = _p.AceUnits.ElementAtOrDefault(_ace)?.Slots.ElementAtOrDefault(_slot);
        HeaderTitle.Text = $"ACE {_ace + 1} · Slot {_slot + 1}";
        HeaderSub.Text = $"{_p.Name}  ·  " + (gate == null ? "not reported"
            : gate.Empty ? "empty"
            : gate.UnknownStatus ? "unknown"
            : gate.Unknown ? "unknown filament"
            : gate.Display + (gate.Vendor.Length > 0 ? $"  ·  {gate.Vendor}" : ""));
        HeaderColor.Color = slot?.ColorBrush;
        HeaderColor.IsEmpty = slot?.ColorBrush == null;
        HeaderColor.Left = slot?.Left ?? 1;
        KobraToolText.Text = slot?.FeedsText is { Length: > 0 } f ? f : "No tool points at this slot.";
    }

    void Refresh()
    {
        if (_p.IsKobra) { RefreshKobra(); return; }
        _head = HeadForSlot();
        var state = _p.PrintState;
        _moving = _p.AceMoving;
        var tagOp = _p.Ace?["tag_op"] as JsonObject;
        var tagBusy = J.Bool(tagOp?["busy"]);
        var gate = GateLoaded;

        var model = J.Str(Unit?["model"]) ?? "ACE";
        HeaderTitle.Text = $"{model} · Slot {_slot + 1}";
        var nozzle = _head is { } nh && nh < _p.Tools.Count && _p.Tools[nh].NozzleText is { Length: > 0 } nt ? $"  ·  {nt}" : "";
        HeaderSub.Text = $"{_p.Name}  ·  " + (_head is { } h ? $"feeds T{h}{nozzle}" : "not wired to a toolhead")
                         + (gate ? "" : "  ·  no spool detected");
        RefreshTracking();
        EjectText.Text = _p.EjectNote;
        EjectBanner.Visibility = _p.EjectNote.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

        var printing = state == "printing";
        var online = _p.IsOnline;
        SaveButton.IsEnabled = online && !_busy;
        UseTagButton.Visibility = _hasOverride ? Visibility.Visible : Visibility.Collapsed;
        UseTagButton.IsEnabled = online && !_busy;
        // A tag read turns the spool to find the tag: not while it feeds a print or a swap is running.
        RfidButton.IsEnabled = online && !_busy && !_readingTag && gate && !printing && !_moving && !tagBusy;
        RfidButton.ToolTip = !gate ? "No spool in this slot" : printing || _moving ? "Wait until the printer and MultiACE are idle"
                           : "The ACE turns the spool to find its tag";
        // Writing turns the spool the same way.
        WriteTagButton.IsEnabled = RfidButton.IsEnabled;
        WriteTagButton.ToolTip = !gate ? "No spool in this slot" : printing || _moving ? "Wait until the printer and MultiACE are idle"
                               : "Writes the material, brand and color above onto the spool's tag (OpenSpool NTAG tags; Bambu and Snapmaker tags can't be written)";

        LoadButton.Content = _head is { } lh ? $"Load into T{lh}" : "Load";
        UnloadButton.Content = _head is { } uh ? $"Unload T{uh}" : "Unload";
        // Moves queue up (one at a time), so another move running doesn't block adding one.
        var canMove = online && !_busy && _head != null && !printing;
        LoadButton.IsEnabled = canMove && gate;
        UnloadButton.IsEnabled = canMove;
        // Eject needs the firmware's eject command (newer MultiACE) and a spool in the slot.
        EjectButton.Visibility = _p.Ace?["eject_lock"] != null ? Visibility.Visible : Visibility.Collapsed;
        // A locked spool stays in: Eject skips it, so unlock it first (the box below).
        var locked = _p.IsEjectLocked(_ace, _slot);
        // Just changed here: show the new state until the printer's status catches up.
        if (_lockWanted is { } want) { if (locked == want || DateTime.Now - _lockAt > TimeSpan.FromSeconds(15)) _lockWanted = null; else locked = want; }
        EjectButton.IsEnabled = online && !_busy && !printing && gate && !locked;
        EjectButton.ToolTip = locked ? "This spool is locked against eject: untick Lock against eject first"
            : "Wind the filament out of this slot so you can take the spool out (a toolhead it feeds is unloaded first)";
        LockBox.Visibility = EjectButton.Visibility;
        if (!_busy) LockBox.IsChecked = locked;
        LockBox.IsEnabled = online && !_busy;
        var anyChecked = _checked.Count > 0;
        UnloadCheckedButton.IsEnabled = LoadCheckedButton.IsEnabled = online && !printing && anyChecked;
        UnloadAllButton.IsEnabled = online && !printing;
        UnloadCheckedButton.Content = anyChecked ? $"Unload checked ({_checked.Count})" : "Unload checked";
        LoadCheckedButton.Content = anyChecked ? $"Load checked ({_checked.Count})" : "Load checked";
        PathInfo.Text = !online ? "The printer is offline."
            : printing ? "Load and unload are available when the print is paused or finished."
            : _head == null ? "This slot isn't wired to a toolhead in MultiACE."
            : state == "paused" ? "The print is paused: this is the time to change filament."
            : "Moves run one after another (a swap takes a few minutes). Closing this window doesn't stop them.";
    }

    // ---- color --------------------------------------------------------------------------

    void BuildSwatches()
    {
        Swatches.Children.Clear();
        foreach (var c in SwatchColors) Swatches.Children.Add(MakeSwatch(c));
        RecentSwatches.Children.Clear();
        var recent = App.Settings.RecentColors.Where(c => !SwatchColors.Contains(c, StringComparer.OrdinalIgnoreCase)).Take(10).ToList();
        foreach (var c in recent) RecentSwatches.Children.Add(MakeSwatch(c));
        RecentLabel.Visibility = RecentSwatches.Visibility = recent.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MarkSelected();
    }

    Button MakeSwatch(string hex)
    {
        var b = new Button { Style = (Style)FindResource("Swatch"), Background = BrushFor(hex), ToolTip = hex };
        AutomationPropertiesHelper(b, hex);
        b.Click += (_, _) => SetColor(hex);
        return b;
    }

    static void AutomationPropertiesHelper(Button b, string hex) =>
        System.Windows.Automation.AutomationProperties.SetName(b, "Color " + hex);

    static SolidColorBrush BrushFor(string hex) => Colors2.FromHex(hex) ?? Colors2.Gray;

    void SetColor(string hex)
    {
        _color = hex.ToUpperInvariant();
        HeaderColor.Color = BrushFor(_color);
        if (!string.Equals(HexBox.Text, _color, StringComparison.OrdinalIgnoreCase)) HexBox.Text = _color;
        MarkSelected();
    }

    void MarkSelected()
    {
        foreach (var b in Swatches.Children.OfType<Button>().Concat(RecentSwatches.Children.OfType<Button>()))
            b.Tag = string.Equals(b.ToolTip as string, _color, StringComparison.OrdinalIgnoreCase) ? "selected" : null;
    }

    void Hex_Changed(object sender, TextChangedEventArgs e)
    {
        var t = HexBox.Text.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        if (t.Length == 7 && Colors2.FromHex(t) != null && !string.Equals(t, _color, StringComparison.OrdinalIgnoreCase))
            SetColor(t);
    }

    void MoreColors_Click(object sender, RoutedEventArgs e)
    {
        var c = Colors2.FromHex(_color)?.Color ?? System.Windows.Media.Colors.White;
        using var dlg = new System.Windows.Forms.ColorDialog { FullOpen = true, Color = System.Drawing.Color.FromArgb(c.R, c.G, c.B) };
        if (dlg.ShowDialog(new WindowHelper.Win32Owner(this)) == System.Windows.Forms.DialogResult.OK)
            SetColor($"#{dlg.Color.R:X2}{dlg.Color.G:X2}{dlg.Color.B:X2}");
    }

    // ---- save / RFID ---------------------------------------------------------------------

    void Status(TextBlock target, string text, bool error = false)
    {
        target.Text = text;
        target.Foreground = error ? Colors2.Red : (Brush)FindResource("TextFillColorSecondaryBrush");
    }

    async void Save_Click(object sender, RoutedEventArgs e)
    {
        var material = MaterialBox.Text.Trim().ToUpperInvariant();
        var brand = BrandBox.Text.Trim();
        var sub = SubtypeBox.Text.Trim();
        if (material.Length == 0) { Status(InfoStatus, "Pick a material.", true); return; }
        if (brand.Length == 0) brand = "Generic";

        _busy = true; Refresh();
        // The printer runs one command at a time: a save waits behind a load/unload that's running.
        Status(InfoStatus, _p.AceMoving || _p.Moves.Any(m => m.Status == "running")
            ? "Saving… it'll finish after the current filament move (the printer does one thing at a time)." : "Saving…");
        try
        {
            var sameSpool = await _p.SaveSlotAsync(_ace, _slot, material, brand, sub, _color);
            _hasOverride = true;
            RememberColor(_color);
            Status(InfoStatus, "Saved. The printer now knows this slot holds " + $"{brand} {material} {sub}".Trim() + "." +
                               (sameSpool ? "" : " The last spool's record was left as it was."));
        }
        catch (Exception ex) { Status(InfoStatus, "Couldn't save: " + PlainError.Text(ex), true); }
        finally { _busy = false; Refresh(); }
    }

    static string Q(string s) => s.Replace("\"", "");

    void RememberColor(string hex)
    {
        var list = App.Settings.RecentColors;
        list.RemoveAll(c => string.Equals(c, hex, StringComparison.OrdinalIgnoreCase));
        list.Insert(0, hex);
        if (list.Count > 12) list.RemoveRange(12, list.Count - 12);
        App.Settings.Save();
        BuildSwatches();
    }

    async void Rfid_Click(object sender, RoutedEventArgs e)
    {
        _readingTag = true; Refresh();
        Status(InfoStatus, "Reading the tag… the ACE turns the spool to find it (this can take a minute or two).");
        var heard = new TagRead();
        _p.Moonraker.GcodeResponse += heard.Line;
        try
        {
            var before = J.Num((_p.Ace?["tag_op"] as JsonObject)?["result"]?["seq"]) ?? 0;
            try { await _p.MultiAce.MacroAsync("ACE_TAG_READ", new Dictionary<string, object> { ["ACE"] = _ace, ["SLOT"] = _slot }); }
            catch (TaskCanceledException) { /* the macro can outlast the request; tag_op is the real answer */ }

            var result = await WaitTagOpAsync(before) ?? throw new MoonrakerException("the ACE gave no answer within 3 minutes");
            var ok = J.Bool(result["ok"]);
            if (!ok)
            {
                // MultiACE can say "no tag read" about a read that worked: look for ourselves.
                await _p.RefreshAceAsync();
                ok = heard.IsOn(_p.Ace, _ace, _slot);
                Log.Info($"Tag read: {_p.Name} ACE {_ace + 1} slot {_slot + 1}: MultiACE says \"{J.Str(result["msg"])}\"" + (ok ? ", but the tag was read and is on the slot" : ""));
            }
            if (!ok) throw new MoonrakerException(J.Str(result["msg"]) ?? "no tag found");

            // What's on the tag, from MultiACE's own state.
            var st = await _p.MultiAce.StateAsync();
            var unit = (st?["aces"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(u => (int)(J.Num(u["idx"]) ?? -1) == _ace);
            var sl = (unit?["slots"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault(s => (int)(J.Num(s["idx"]) ?? -1) == _slot);
            var tag = (int)(J.Num(sl?["rfid"]) ?? 0) == 2 ? sl?["rfid_data"] as JsonObject : null;
            if (tag == null)
            {
                Status(InfoStatus, J.Bool(result["ok"]) && J.Str(result["msg"]) is { } said ? said : "Tag read, but it carries no filament info.");
                return;
            }
            var mat = (J.Str(tag["material"]) ?? "PLA").ToUpperInvariant();
            var tagBrand = J.Str(tag["brand"]) ?? "Generic";
            var tagType = J.Str(tag["subtype"]) ?? "";
            // OpenSpool tags have no type: keep the one shown when it's the same filament.
            var sameFilament = mat.Equals(MaterialBox.Text.Trim(), StringComparison.OrdinalIgnoreCase) && tagBrand.Equals(BrandBox.Text.Trim(), StringComparison.OrdinalIgnoreCase);
            if (tagType.Length > 0 || !sameFilament) SubtypeBox.Text = tagType;
            MaterialBox.Text = mat;
            BrandBox.Text = tagBrand;
            if (J.Str(tag["color"]) is { Length: 7 } c && c.StartsWith('#')) SetColor(c);
            FillBrands();
            var overridden = J.Str(sl?["source"]) == "override";
            _hasOverride = overridden;
            Status(InfoStatus, overridden
                ? "Tag read (shown above). A hand-set entry is hiding it: \"Use tag instead\" removes that, or Save keeps what's above."
                : "Tag read. The slot is using it.");
        }
        catch (Exception ex) { Status(InfoStatus, "Couldn't read the tag: " + PlainError.Text(ex), true); }
        finally { _p.Moonraker.GcodeResponse -= heard.Line; _readingTag = false; Refresh(); _ = _p.RefreshAceAsync(); }
    }

    /// <summary>
    /// Writes what's in the boxes above onto the spool's tag with MultiACE's ACE_TAG_WRITE, the way its own page does:
    /// in the tag format set in MultiACE (OpenSpool unless changed there); the Anycubic format also carries the type.
    /// </summary>
    async void WriteTag_Click(object sender, RoutedEventArgs e)
    {
        var material = MaterialBox.Text.Trim().ToUpperInvariant();
        var brand = BrandBox.Text.Trim();
        if (material.Length == 0) { Status(InfoStatus, "Pick a material.", true); return; }
        if (brand.Length == 0) brand = "Generic";

        _readingTag = true; Refresh();
        Status(InfoStatus, "Writing the tag… the ACE turns the spool to find it (this can take a minute or two).");
        try
        {
            var before = J.Num((_p.Ace?["tag_op"] as JsonObject)?["result"]?["seq"]) ?? 0;
            var format = J.Str(_p.Ace?["tag_write_format"]) is { Length: > 0 } f ? f : "openspool";
            var sub = SubtypeBox.Text.Trim();
            var args = new Dictionary<string, object>
            {
                ["ACE"] = _ace, ["SLOT"] = _slot, ["MATERIAL"] = Q(material), ["COLOR"] = _color.TrimStart('#'), ["BRAND"] = Q(brand),
                ["FORMAT"] = format,
            };
            var subOnTag = format == "anycubic";
            if (subOnTag)
            {
                if (sub.Length > 0 && !sub.Equals("Basic", StringComparison.OrdinalIgnoreCase)) args["SUBTYPE"] = Q(sub);
                args["UID_SKU"] = J.Bool(_p.Ace?["tag_write_uid_sku"]) ? 1 : 0;
            }
            try { await _p.MultiAce.MacroAsync("ACE_TAG_WRITE", args); }
            catch (TaskCanceledException) { /* the macro can outlast the request; tag_op is the real answer */ }

            var result = await WaitTagOpAsync(before) ?? throw new MoonrakerException("the ACE gave no answer within 3 minutes");
            if (!J.Bool(result["ok"]))
            {
                var msg = J.Str(result["msg"]) ?? "the tag couldn't be written";
                // Factory tags (Anycubic, Bambu…) are locked: say so plainly.
                throw new MoonrakerException(msg.Contains("WRITE failed", StringComparison.OrdinalIgnoreCase)
                    ? "this tag is locked (factory tags usually are), so it can't be rewritten. Tracking the spool doesn't need it: use Filament left below."
                    : msg);
            }
            RememberColor(_color);
            var written = $"Written: the tag now says {brand} {material}{(subOnTag && sub.Length > 0 ? " " + sub : "")} {_color}.";
            if (!subOnTag && sub.Length > 0 && !sub.Equals("Basic", StringComparison.OrdinalIgnoreCase))
            {
                // The type has no place on this tag, so the slot keeps it: writing again wouldn't change that.
                await _p.RefreshAceAsync();
                await _p.SaveSlotAsync(_ace, _slot, material, brand, sub, _color);
                _hasOverride = true;
                written += $" This kind of tag can't hold the type, so {sub} is saved in the slot instead. No need to write it again." +
                           (_p.SpoolIdForSlot(_ace, _slot) == null ? " Pick how full it is under Filament left, and the printer remembers the type with this spool." : "");
            }
            Status(InfoStatus, written);
        }
        catch (Exception ex) { Status(InfoStatus, "Couldn't write the tag: " + PlainError.Text(ex), true); }
        finally { _readingTag = false; Refresh(); _ = _p.RefreshAceAsync(); }
    }

    /// <summary>
    /// MultiACE's answer to a tag read or write (tag_op.result), once it has a newer one than <paramref name="before"/>.
    /// A search can take well over a minute (it turns the spool, and tells its tag from the neighbour slot's), so it
    /// waits while the ACE is busy, up to 3 minutes. Null if no answer came.
    /// </summary>
    async Task<JsonObject?> WaitTagOpAsync(double before)
    {
        var until = DateTime.Now.AddMinutes(3);
        while (DateTime.Now < until)
        {
            var op = _p.Ace?["tag_op"] as JsonObject;
            var r = op?["result"] as JsonObject;
            if (!J.Bool(op?["busy"]) && (J.Num(r?["seq"]) ?? 0) > before) return r;
            await Task.Delay(700);
        }
        return null;
    }

    async void UseTag_Click(object sender, RoutedEventArgs e)
    {
        _busy = true; Refresh();
        try
        {
            await _p.MultiAce.ClearSlotAsync(_ace, _slot);
            await _p.GcodeAsync("MULTIACE_REFRESH_OVERRIDES");
            await _p.RefreshAceAsync();
            _hasOverride = false;
            FillCurrent();
            Status(InfoStatus, "Done: the slot follows its RFID tag again.");
        }
        catch (Exception ex) { Status(InfoStatus, "Couldn't clear it: " + PlainError.Text(ex), true); }
        finally { _busy = false; Refresh(); }
    }

    // ---- load / unload -------------------------------------------------------------------

    // Loads and unloads go into the printer's queue: one at a time, in order, visible here and on the card.

    void EnqueueLoad(int ace, int slot, int head) => _p.EnqueueLoad(ace, slot, head);
    void EnqueueUnload(int head) => _p.EnqueueUnload(head);

    void Load_Click(object sender, RoutedEventArgs e) { if (_head is { } h) EnqueueLoad(_ace, _slot, h); }
    void Unload_Click(object sender, RoutedEventArgs e) { if (_head is { } h) EnqueueUnload(h); }
    void Eject_Click(object sender, RoutedEventArgs e) => _p.EnqueueEject(_ace, _slot);

    async void Lock_Click(object sender, RoutedEventArgs e)
    {
        var on = LockBox.IsChecked == true;
        _busy = true; Refresh();
        try { await _p.SetEjectLockAsync(_ace, _slot, on); (_lockWanted, _lockAt) = (on, DateTime.Now); InfoStatus.Text = on ? "Locked: Eject all leaves this spool in." : "Unlocked."; }
        catch (Exception ex) { InfoStatus.Text = "Couldn't change the lock: " + PlainError.Text(ex); }
        finally { _busy = false; Refresh(); }
    }

    void LoadChecked_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in CheckedTiles()) if (t.Head is { } h && t.Loaded) EnqueueLoad(t.Ace, t.Slot, h);
        _checked.Clear();
        BuildTiles(force: true);
    }

    void UnloadChecked_Click(object sender, RoutedEventArgs e)
    {
        foreach (var t in CheckedTiles()) if (t.Head is { } h) EnqueueUnload(h);
        _checked.Clear();
        BuildTiles(force: true);
    }

    void UnloadAll_Click(object sender, RoutedEventArgs e) => _p.UnloadAll();

    void CancelMove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: PrinterViewModel.MoveJob m }) _p.CancelMove(m);
    }

    // ---- the slot tiles across the top ------------------------------------------------------

    sealed record TileInfo(int Ace, int Slot, int? Head, bool Loaded);
    readonly HashSet<(int, int)> _checked = new();
    readonly List<TileInfo> _tiles = new();
    string _tilesKey = "";

    IEnumerable<TileInfo> CheckedTiles() => _tiles.Where(t => _checked.Contains((t.Ace, t.Slot)));

    void BuildTiles(bool force = false)
    {
        // One tile per toolhead (with the slot feeding it), then any slot feeding no toolhead.
        var entries = new List<(TileInfo Info, Brush? Color, string Title, string Text)>();
        foreach (var t in _p.Tools)
            if (t.Slot is { } s)
                entries.Add((new TileInfo(s.AceIndex, s.SlotIndex, int.Parse(t.Label[1..]), !s.IsEmpty), s.ColorBrush, $"{t.Label} · {t.SlotLabel}", s.Material));
        foreach (var s in _p.ExtraSlots)
            entries.Add((new TileInfo(s.AceIndex, s.SlotIndex, null, !s.IsEmpty), s.ColorBrush, s.Label, s.Material));

        var key = string.Join("|", entries.Select(e => $"{e.Info}{e.Text}{e.Color}{_checked.Contains((e.Info.Ace, e.Info.Slot))}")) + $"{_ace},{_slot}";
        if (!force && key == _tilesKey) return;
        _tilesKey = key;
        _tiles.Clear();
        SlotTiles.Children.Clear();
        foreach (var (info, color, title, text) in entries)
        {
            _tiles.Add(info);
            var selected = info.Ace == _ace && info.Slot == _slot;
            // [checkbox] [spool] [T0 · Slot 1 / material]: the checkbox sits outside the clickable tile area.
            var content = new Grid { Margin = new Thickness(40, 8, 10, 8) };
            content.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            content.ColumnDefinitions.Add(new ColumnDefinition());
            content.Children.Add(new Spool { Width = 34, Height = 34, Color = color, Margin = new Thickness(0, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center });
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
            words.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            words.Children.Add(new TextBlock { Text = text, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis });
            Grid.SetColumn(words, 1);
            content.Children.Add(words);

            var tile = new Button { Style = (Style)FindResource("TileButton"), Content = content, ToolTip = "Edit this slot" };
            if (selected)
            {
                tile.SetResourceReference(BorderBrushProperty, "AccentFillColorDefaultBrush");
                tile.BorderThickness = new Thickness(2);
                tile.SetResourceReference(BackgroundProperty, "SubtleFillColorTertiaryBrush");
            }
            System.Windows.Automation.AutomationProperties.SetName(tile, title);
            tile.Click += (_, _) => Select(info.Ace, info.Slot);

            // A Kobra's slots are read-only: no check boxes to load or unload several.
            if (!_p.Features.MultiAce) { SlotTiles.Children.Add(tile); continue; }
            var check = new CheckBox
            {
                IsChecked = _checked.Contains((info.Ace, info.Slot)), HorizontalAlignment = HorizontalAlignment.Left,
                VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(14, 0, 0, 0), MinWidth = 0, Padding = new Thickness(0),
                ToolTip = "Include in Load / Unload checked",
            };
            System.Windows.Automation.AutomationProperties.SetName(check, "Select " + title);
            // Checked/Unchecked (not Click) so the keyboard and screen readers work too.
            check.Checked += (_, _) => { _checked.Add((info.Ace, info.Slot)); Refresh(); };
            check.Unchecked += (_, _) => { _checked.Remove((info.Ace, info.Slot)); Refresh(); };
            var cell = new Grid();
            cell.Children.Add(tile);
            cell.Children.Add(check);
            SlotTiles.Children.Add(cell);
        }
    }

    /// <summary>Edit another slot in this same window.</summary>
    public void Select(int ace, int slot)
    {
        if (ace == _ace && slot == _slot) return;
        _ace = ace;
        _slot = slot;
        _hasOverride = false;
        InfoStatus.Text = "";
        if (_p.IsKobra) { BuildTiles(force: true); Refresh(); return; }
        FillCurrent();
        BuildTiles(force: true);
        Refresh();
        _ = CheckOverrideAsync();
    }

    async Task CheckOverrideAsync()
    {
        if (_p.IsKobra) return;
        var (ace, slot) = (_ace, _slot);
        var overrides = await _p.SlotOverridesAsync();
        if ((ace, slot) != (_ace, _slot)) return;
        _hasOverride = overrides?[$"{ace}_{slot}"] != null;
        Refresh();
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
