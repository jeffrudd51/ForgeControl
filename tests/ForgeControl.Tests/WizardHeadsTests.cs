using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The calibration pane is built before the printers have answered: its toolheads must not stay "Empty".</summary>
public class WizardHeadsTests
{
    static void Load(PrinterViewModel p, params string[] types)
    {
        var slots = new JsonArray(types.Select((t, i) => (JsonNode)new JsonObject { ["index"] = i, ["material"] = t, ["brand"] = "Sunlu", ["color"] = new JsonArray(1, 2, 3) }).ToArray());
        p.Moonraker.InjectForTests(LinkState.Online, new Dictionary<string, JsonObject>
        {
            ["print_stats"] = new() { ["state"] = "standby" },
            ["ace"] = JsonNode.Parse(new JsonObject { ["aces"] = new JsonArray(new JsonObject { ["idx"] = 0, ["gate_status"] = new JsonArray(types.Select(t => (JsonNode)(t.Length > 0 ? 1 : 0)).ToArray()), ["slots"] = slots }) }.ToJsonString())!.AsObject(),   // parsed, as from a printer
        }, new[] { "print_stats", "ace" });
        p.RefreshForTests();
    }

    [Fact]
    public void The_toolheads_follow_the_printer_after_it_connects_and_after_a_spool_change() => PrinterCardUiTests.UiHost.Run(() =>
    {
        var p = new PrinterViewModel(new PrinterConfig { Name = "Forge One", Host = "10.0.0.51" });
        var printers = ((App)Application.Current).Printers;
        printers.Insert(0, p);
        try
        {
            var pane = new CalibrationWizardPane();
            var heads = Assert.IsType<ComboBox>(pane.FindName("HeadBox"));
            List<string> Texts() => heads.Items.Cast<ComboBoxItem>().Select(i => (string)i.Content).ToList();
            Assert.Equal(["T0", "T1", "T2", "T3"], Texts());   // not connected yet: unknown, not empty

            Load(p, "PLA", "PLA", "PETG", "");
            pane.Prepare();                                     // opened with no printer named, as from Tools
            Assert.Equal(["T0 · Sunlu PLA", "T1 · Sunlu PLA", "T2 · Sunlu PETG", "T3 · Empty"], Texts());
            Assert.Equal("T0 · Sunlu PLA", heads.SelectionBoxItem);

            heads.SelectedIndex = 2;
            Load(p, "PLA", "PLA", "TPU", "PLA");
            pane.UpdateHeads();
            Assert.Equal(["T0 · Sunlu PLA", "T1 · Sunlu PLA", "T2 · Sunlu TPU", "T3 · Sunlu PLA"], Texts());
            Assert.Equal((2, "T2 · Sunlu TPU"), (heads.SelectedIndex, heads.SelectionBoxItem));
        }
        finally { printers.Remove(p); }
    });
}
