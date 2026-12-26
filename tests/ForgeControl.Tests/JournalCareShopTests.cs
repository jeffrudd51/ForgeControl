using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The print journal, first layer check, Fix my print, printer care, the shopping list, the phone maker and the wall page.</summary>
public class JournalCareShopTests
{
    static readonly DateTime Now = new(2026, 12, 26, 12, 0, 0);

    // ---- the journal --------------------------------------------------------------------------------------

    const string Tail = """
        G1 X1 Y1
        ; filament used [g] = 8.73, 0.00, 21.50, 0.00
        ; filament_settings_id = "Biqu PLA Go";"Other";"Anycubic PETG(Logitech+mount+-+BBL (U1).3mf)";"Other"
        ; filament_type = PLA;PLA;PETG;PLA
        ; filament_colour = #FFFFFF;#000000;#75787B;#000000
        ; nozzle_temperature = 215,220,255,220
        ; textured_plate_temp = 60,60,80,60
        ; curr_bed_type = Textured PEI Plate
        ; print_settings_id = 0.20 Standard
        ; layer_height = 0.2
        ; wall_loops = 3
        ; outer_wall_speed = 120,200,60,200
        """;

    static PrinterJob Job(string file = "part.gcode") => new() { Id = "0001", File = file, Status = "completed", Started = Now, PrintSeconds = 3600 };

    [Fact]
    public void A_print_keeps_the_settings_of_the_toolheads_it_used()
    {
        var e = PrintJournal.Make("x", "A", Job("Closet_divider_PLA_1h2m.gcode"), "completed", PrintJournal.Read(Tail));
        Assert.Equal([0, 2], e.Filaments.Select(f => f.Head));
        Assert.Equal(["Biqu PLA Go", "Anycubic PETG"], e.Filaments.Select(f => f.Preset));
        Assert.Equal("255", e.Filaments[1].Settings["nozzle_temperature"]);
        Assert.Equal("80", e.Filaments[1].Settings["bed"]);
        Assert.Equal("60", e.Settings["outer_wall_speed"]);   // the toolhead that printed most
        Assert.Equal("3", e.Settings["wall_loops"]);
        Assert.Equal(30.23, e.Grams, 2);
        Assert.Equal("0.20 Standard", e.Process);
    }

    [Fact]
    public void A_print_whose_file_is_gone_is_kept_without_settings()
    {
        var e = PrintJournal.Make("x", "A", Job(), "cancelled", new());
        Assert.Empty(e.Settings);
        Assert.Empty(e.Filaments);
        Assert.Equal("cancelled", e.Outcome);
    }

    static JournalEntry Printed(bool? good, string walls, string temp, bool test = false) => new()
    {
        Id = Guid.NewGuid().ToString("N"), Title = "Part", Printer = "A", Started = Now, Seconds = 5400, Outcome = "completed", Good = good, Test = test, Process = "0.20 Standard",
        Settings = new() { ["layer_height"] = "0.2", ["wall_loops"] = walls, ["sparse_infill_density"] = "15%", ["outer_wall_speed"] = "120" },
        Filaments = [new JournalFilament { Preset = "Biqu PLA Go", Type = "PLA", Color = "#2F7FD0", Grams = 20, Settings = new() { ["nozzle_temperature"] = temp, ["bed"] = "60" } }],
    };

    [Fact]
    public void Best_settings_need_three_good_prints_and_leave_out_tests()
    {
        var two = new List<JournalEntry> { Printed(true, "3", "215"), Printed(true, "3", "215"), Printed(true, "9", "200", test: true) };
        Assert.Null(PrintJournal.Learn(two, "Biqu PLA Go"));
        List<JournalEntry> all = [.. two, Printed(true, "3", "215"), Printed(false, "2", "235"), Printed(false, "2", "235")];
        var l = PrintJournal.Learn(all, "Biqu PLA Go")!;
        Assert.Equal((3, 2), (l.Good, l.Bad));
        Assert.Contains(l.Lines, x => x.Contains("215"));
        Assert.DoesNotContain(l.Lines, x => x.Contains('9') && x.StartsWith("Walls"));
        Assert.Null(PrintJournal.Learn(all, "Another"));
    }

    // ---- the first layer check --------------------------------------------------------------------------------

    [Theory]
    [InlineData("""{"verdict":"problem","why":"loose strands at the front left"}""", LayerVerdict.Problem)]
    [InlineData("Here you go:\n```json\n{\"verdict\":\"good\",\"why\":\"flat\"}\n```", LayerVerdict.Good)]
    [InlineData("""{"verdict":"problem","why":""}""", LayerVerdict.Unclear)]   // a problem it can't name is no alarm
    [InlineData("""{"verdict":"terrible","why":"x"}""", LayerVerdict.Unclear)]
    [InlineData("{broken}", LayerVerdict.Unclear)]
    [InlineData("I can't tell.", LayerVerdict.Unclear)]
    public void Only_a_named_problem_raises_the_alarm(string answer, LayerVerdict expected) => Assert.Equal(expected, FirstLayerCheck.Read(answer).Verdict);

    [Fact]
    public void The_first_layer_check_is_off_until_turned_on()
    {
        var n = new NotificationSettings();
        Assert.False(n.CheckFirstLayer);
        Assert.False(Notifier.IsOn(n, AlertKind.FirstLayerProblem));
        n.CheckFirstLayer = true;
        Assert.True(Notifier.IsOn(n, AlertKind.FirstLayerProblem));
    }

    // ---- fix my print -----------------------------------------------------------------------------------------

    [Fact]
    public void Fix_my_print_carries_the_real_settings_and_asks_before_changing()
    {
        var p = FixPrint.Prompt(Printed(false, "2", "235"), "stringing on the left", new JournalLesson("Biqu PLA Go", 4, 1, ["Nozzle: 215 °C"]), ["Biqu PLA Go: done: flow. Not done: retraction."], @"C:\x\photo.jpg", false);
        foreach (var part in new[] { "stringing on the left", "235", "Nozzle: 215 °C", "Not done: retraction", @"C:\x\photo.jpg", "ONE change", "ask me first", "never in a copy" }) Assert.Contains(part, p);
        Assert.Contains("There's no photo", FixPrint.Prompt(Printed(null, "2", "215"), null, null, [], null, false));
    }

    // ---- printer care -----------------------------------------------------------------------------------------

    static PrinterCare Care(out PrinterCare.State s, double hours = 100)
    {
        s = new() { Counts = { ["A"] = new() { Hours = hours, Grams = 5000, HeadHours = [80, 20, 0, 0], HeadGrams = [4000, 1000, 0, 0] } } };
        var c = new PrinterCare(null, s);
        c.Begin("A", PrinterKind.U1, 4, Now);
        return c;
    }

    [Fact]
    public void Nothing_is_due_on_the_first_day()
    {
        var c = Care(out _);
        var v = c.View("A", PrinterKind.U1, 4, Now);
        Assert.Equal(10, v.Rows.Count);
        Assert.DoesNotContain(v.Rows, r => r.Due);
        Assert.All(v.Rows, r => Assert.StartsWith("Not noted yet", r.Last));
    }

    [Fact]
    public void Jobs_come_due_by_days_and_by_each_nozzles_own_hours_and_done_starts_again()
    {
        var c = Care(out var s);
        s.Counts["A"].HeadHours[0] = 581;   // 501 more on T0 alone
        var later = Now.AddDays(31);
        var due = c.View("A", PrinterKind.U1, 4, later).Rows.Where(r => r.Due).Select(r => r.Key).ToList();
        Assert.Equal(["shafts", "carbon", "belts", "nozzle-0"], due);
        Assert.Contains("done today", c.Edit(new("A", "nozzle-0", "done"), later));
        c.Edit(new("A", "belts", "every", 0), later);
        c.Edit(new("A", "carbon", "every", 60), later);
        var rows = c.View("A", PrinterKind.U1, 4, later).Rows;
        Assert.Equal(["shafts"], rows.Where(r => r.Due).Select(r => r.Key));
        Assert.True(rows.Single(r => r.Key == "belts").Off);
        Assert.StartsWith("Done", rows.Single(r => r.Key == "nozzle-0").Last);
        Assert.Throws<InvalidOperationException>(() => c.Edit(new("A", "nope", "done"), later));
        Assert.Throws<InvalidOperationException>(() => c.Edit(new("A", "belts", "every", -1), later));
    }

    [Fact]
    public void Rods_that_must_stay_dry_say_so_and_the_nozzle_interval_is_called_ours()
    {
        Assert.Contains("Never", PrinterCare.Tasks(PrinterKind.U1, 4).Single(t => t.Key == "carbon").How);
        Assert.Contains("off the X rods", PrinterCare.Tasks(PrinterKind.Kobra, 1).Single(t => t.Key == "y-rods").How);
        Assert.All(PrinterCare.Tasks(PrinterKind.U1, 4).Where(t => t.Head != null), t => Assert.Contains("suggestion", t.From));
    }

    [Fact]
    public void Hours_are_shared_by_the_filament_each_toolhead_used_and_a_stopped_print_counts_its_part()
    {
        var c = PrinterCare.Count(
        [
            new() { Status = "completed", PrintSeconds = 36000, HeadGrams = [30, 10, 0, 0], PlannedMm = 1000, FilamentMm = 1000 },
            new() { Status = "cancelled", PrintSeconds = 3600, HeadGrams = [0, 100, 0, 0], PlannedMm = 1000, FilamentMm = 250 },
        ], 4);
        Assert.Equal(11, c.Hours, 3);
        Assert.Equal(7.5, c.HeadHours[0], 3);
        Assert.Equal(3.5, c.HeadHours[1], 3);
        Assert.Equal(65, c.Grams, 3);
    }

    [Fact]
    public void A_renamed_printer_keeps_its_care()
    {
        var c = Care(out var s);
        c.Edit(new("A", "belts", "done"), Now);
        c.RenamePrinter("A", "B");
        Assert.StartsWith("Done", c.View("B", PrinterKind.U1, 4, Now).Rows.Single(r => r.Key == "belts").Last);
        Assert.DoesNotContain(s.Marks.Keys, k => k.StartsWith("A|"));
    }

    // ---- the shopping list -----------------------------------------------------------------------------------

    static SpoolRecord Spool(string code, string color, double grams, string material = "PLA") => new() { Code = code, Brand = "Biqu", Material = material, Subtype = "Go", Color = color, Grams = grams };

    [Fact]
    public void The_list_says_what_runs_short_and_adds_up_spools_of_the_same_filament()
    {
        var spools = new[] { Spool("a1", "FFFFFF", 200), Spool("a2", "FFFFFF", 150), Spool("b1", "2F7FD0", 900), Spool("c1", "FFFFFF", 900, "PETG") };
        var l = ShoppingList.Build(
        [
            new("PLA", "Biqu PLA Go", "#FFFFFF", 300, "One", "a1"), new("PLA", "Biqu PLA Go", "#FAFAFA", 120, "Two"),
            new("PLA", "x", "#2F7FD0", 100, "Two"), new("ABS", "Some ABS", "#FF0000", 40, "Three"),
        ], spools);
        Assert.Equal(["buy", "unknown"], l.Rows.Select(r => r.State));
        Assert.Equal((420, 350), (l.Rows[0].Need, l.Rows[0].Have));
        Assert.Contains("70 g short", l.Rows[0].Why);
        Assert.Equal(["One", "Two"], l.Rows[0].Plates);
        Assert.Equal((560, 3), (l.Needed, l.Plates));
        Assert.Contains("70 g short", ShoppingList.Text(l));
    }

    [Fact]
    public void An_empty_queue_lists_only_spools_running_low()
    {
        Assert.Empty(ShoppingList.Build([], [Spool("a1", "FFFFFF", 900)]).Rows);
        Assert.Equal("soon", Assert.Single(ShoppingList.Build([], [Spool("a1", "FFFFFF", 60)]).Rows).State);
    }

    // ---- the phone maker and the pages ----------------------------------------------------------------------------

    static void OnWindowThread(Action work)
    {
        Exception? failed = null;
        PrinterCardUiTests.UiHost.Run(() => { try { work(); } catch (Exception e) { failed = e; } });
        if (failed != null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(failed);
    }

    static PhoneMakeRow Row(PhoneMakeView v, string label) => v.Rows.First(r => r.Label.StartsWith(label, StringComparison.Ordinal) && r.Shown);

    [Fact]
    public void The_phone_offers_every_make_the_PC_has_with_all_its_rows()
    {
        Assert.Equal(MakeWindow.Groups.Sum(g => g.Makes.Length), PhoneMaker.Groups().Sum(g => g.Makes.Count));
        OnWindowThread(() =>
        {
            foreach (var m in PhoneMaker.Groups().SelectMany(g => g.Makes))
            {
                Assert.True(PhoneMaker.Card(m.Picture) is { Length: > 1000 }, m.Picture);
                var v = PhoneMaker.Start(m.Kind);
                Assert.True(v.Rows.Count(r => !r.Setup && r.Shown) > 1, m.Kind);
                // Nothing on the PC's form is left out: an empty line of text is the only thing with nothing to show.
                foreach (var r in v.Rows.Where(r => r.Shown))
                {
                    Assert.True(r.Type != "info" || r.Value.Length > 0 || r.Label.Length == 0, $"{m.Kind}: {r.Label} isn't on the phone");
                    Assert.True(r.Type is not ("check" or "button") || r.Label.Length > 0, $"{m.Kind}: row {r.Row} has no words");
                    Assert.True(r.Setup || r.Type != "pick" || r.Choices!.All(c => c.Text.Length > 0), $"{m.Kind}: {r.Label}");
                    Assert.True(r.Type != "range" || r.Max > r.Min && r.Step > 0, $"{m.Kind}: {r.Label}");
                }
            }
            Assert.Null(PhoneMaker.Card("../app.png"));
            Assert.Throws<InvalidOperationException>(() => PhoneMaker.Start("Photo"));
            Assert.Throws<KeyNotFoundException>(() => PhoneMaker.View("nothing"));
        });
    }

    [Fact]
    public void A_change_on_the_phone_works_like_one_on_the_PC()
    {
        OnWindowThread(() =>
        {
            var v = PhoneMaker.Start("Box");
            var wide = v.Rows.First(r => r is { Type: "range", Setup: false });
            v = PhoneMaker.Set(new(v.Id, [new(wide.Row, (wide.Min + wide.Step * 1.3).ToString(System.Globalization.CultureInfo.InvariantCulture)), new(999, "5"), new(0, "77")]));
            Assert.Equal(wide.Min + wide.Step, double.Parse(v.Rows.First(r => r.Row == wide.Row).Value, System.Globalization.CultureInfo.InvariantCulture), 6);
            Assert.True(v.Drawing);
            v = PhoneMaker.Set(new(v.Id, [new(wide.Row, "1e300"), new(wide.Row, "NaN")]));
            Assert.Equal(wide.Max, double.Parse(v.Rows.First(r => r.Row == wide.Row).Value, System.Globalization.CultureInfo.InvariantCulture), 6);

            // Rows that belong to a choice come and go with it, and a hidden one can't be set.
            var qr = PhoneMaker.Start("QrSign");
            var link = qr.Rows.First(r => r.Label.StartsWith("Link", StringComparison.Ordinal));
            var kind = Row(qr, "What it does");
            Assert.False(link.Shown);
            Assert.Equal(link.Value, PhoneMaker.Set(new(qr.Id, [new(link.Row, "https://example.com")])).Rows.First(r => r.Row == link.Row).Value);
            qr = PhoneMaker.Set(new(qr.Id, [new(kind.Row, "1"), new(link.Row, "https://example.com")]));
            Assert.Equal("https://example.com", Row(qr, "Link").Value);
        });
    }

    [Fact]
    public async Task Files_from_the_phone_go_to_the_make_that_asked()
    {
        string png = "";
        OnWindowThread(() =>
        {
            var bmp = BitmapSource.Create(40, 30, 96, 96, PixelFormats.Bgr32, null, new byte[40 * 30 * 4], 160);
            var enc = new PngBitmapEncoder();
            enc.Frames.Add(BitmapFrame.Create(bmp));
            using var s = new MemoryStream();
            enc.Save(s);
            png = Convert.ToBase64String(s.ToArray());
        });
        var path = await PhoneMaker.SaveAsync("Beach day.png", new MemoryStream(Convert.FromBase64String(png)), default);
        try
        {
            OnWindowThread(() =>
            {
                var v = PhoneMaker.Start("Lithophane");
                Assert.NotNull(v.Missing);
                v = PhoneMaker.Use(v.Id, v.Rows.First(r => r.Type == "file").Row, path);
                Assert.Equal("Beach day.png", v.Rows.First(r => r.Type == "file").Value);
                var words = PhoneMaker.Start("Words");
                Assert.Equal(".stl", words.Rows.First(r => r.Type == "file").Accept);
                Assert.Throws<InvalidOperationException>(() => PhoneMaker.Use(words.Id, words.Rows.First(r => r.Type == "file").Row, path));
            });
        }
        finally { Directory.Delete(Path.GetDirectoryName(path)!, true); }
        await Assert.ThrowsAsync<InvalidOperationException>(() => PhoneMaker.SaveAsync("run.exe", new MemoryStream([1]), default));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PhoneMaker.SaveAsync("broken.jpg", new MemoryStream([1, 2, 3]), default));
    }

    [Fact]
    public void Every_phone_screen_with_a_Back_button_knows_where_it_goes()
    {
        Assert.DoesNotContain("history.back", PhonePage.Html);
        foreach (var s in new[] { "journal", "care", "shop", "fix", "make", "project", "print" })
            Assert.Matches($@"PARENT = \{{[^}}]*\b{s}: ""(printers|library|journal)""", PhonePage.Html);
        Assert.Contains("href=\"/phone\"", WallPage.Html);
    }

    [Fact]
    public void Another_toolhead_for_the_last_filament_of_a_painting_is_taken()
    {
        OnWindowThread(() =>
        {
            var v = PhoneMaker.Start("Painting");
            var heads = v.Rows.Where(r => r.Type == "pick" && r.Label.StartsWith("Filament ", StringComparison.Ordinal)).ToList();
            foreach (var h in heads.Where(h => h.Choices!.Count > 1)) PhoneMaker.Set(new(v.Id, [new(h.Row, "1")]));
        });
    }

    [Fact]
    public void The_wall_page_holds_no_data_and_every_new_phone_screen_has_a_way_in()
    {
        Assert.Contains("isn't paired", WallPage.Html);
        Assert.DoesNotContain("192" + ".168", WallPage.Html);
        foreach (var s in new[] { "journal", "care", "shop", "make", "fix" }) { Assert.Contains($"tab === \"{s}\"", PhonePage.Html); Assert.Contains($"#{s}", PhonePage.Html); }
    }

    // ---- the screens, drawn off screen --------------------------------------------------------------------------

    static List<T> All<T>(DependencyObject root) where T : DependencyObject
    {
        var found = new List<T>();
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var c = VisualTreeHelper.GetChild(root, i);
            if (c is T t) found.Add(t);
            found.AddRange(All<T>(c));
        }
        return found;
    }

    static void Lay(FrameworkElement e, string name, double w, double h)
    {
        var host = new Border { Background = new SolidColorBrush(Color.FromRgb(0x20, 0x20, 0x20)), Child = e, Width = w, Height = h };
        System.Windows.Documents.TextElement.SetForeground(host, Brushes.White);   // the window's, in the app
        for (var i = 0; i < 2; i++) { host.Measure(new Size(w, h)); host.Arrange(new Rect(0, 0, w, h)); host.UpdateLayout(); }
        if (Environment.GetEnvironmentVariable("FORGECONTROL_UI_SHOTS") is not { Length: > 0 } dir) return;
        Directory.CreateDirectory(dir);
        var bmp = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
        bmp.Render(host);
        var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(bmp));
        using var s = File.Create(Path.Combine(dir, name + ".png"));
        enc.Save(s);
    }

    [Fact]
    public void The_journal_and_care_screens_show_every_print_and_job_with_its_buttons()
    {
        PrinterCardUiTests.UiHost.Run(() =>
        {
            var good = Printed(true, "3", "215");
            good.Note = "Smooth all round";
            good.FirstLayer = "Looked good: flat and whole.";
            var journal = new JournalView();
            journal.Fill(new([good, Printed(false, "2", "235"), Printed(null, "3", "215")], 3, ["Biqu PLA Go"], null, 0));
            Lay(journal, "journal", 1000, 700);
            Assert.Equal(3, All<Button>(journal).Count(b => b.Content as string == "Fix my print"));

            var c = Care(out var s);
            s.Counts["A"].HeadHours[0] = 581;
            var care = new CareView();
            care.Fill([c.View("A", PrinterKind.U1, 4, Now.AddDays(31))]);
            Lay(care, "care", 1000, 900);
            Assert.Equal(10, All<Button>(care).Count(b => b.Content as string == "Done"));

            var spools = new SpoolsView();
            spools.ShowShop(ShoppingList.Build([new("PLA", "Biqu PLA Go", "#2F7FD0", 420, "Closet divider, Plate 1"), new("ABS", "Some ABS", "#C02020", 40, "Bracket")],
                                               [Spool("a1", "2F7FD0", 350), Spool("b1", "FFFFFF", 60)]));
            Lay(spools, "shop", 1000, 600);
            Assert.Equal(3, All<Button>(spools).Count(b => b.Content as string == "Find it"));
        });
    }

    [Fact]
    public void The_new_answers_survive_the_trip_to_another_pc()
    {
        var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
        var page = JsonSerializer.Deserialize<JournalPage>(JsonSerializer.Serialize(new JournalPage([Printed(true, "3", "215")], 1, ["Biqu PLA Go"], new("Biqu PLA Go", 3, 0, ["Walls: 3"]), 0), web), web)!;
        Assert.True(page.Entries[0].Good);
        Assert.Equal("3", page.Entries[0].Settings["wall_loops"]);
        Assert.Equal("Walls: 3", page.Lesson!.Lines[0]);
        var list = JsonSerializer.Deserialize<ShopList>(JsonSerializer.Serialize(ShoppingList.Build([new("ABS", "x", "#FF0000", 40, "P")], []), web), web)!;
        Assert.Equal("unknown", list.Rows[0].State);
    }
}
