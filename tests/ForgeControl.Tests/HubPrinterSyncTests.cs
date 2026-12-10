using System.Text.Json;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class HubPrinterSyncTests
{
    static PrinterConfig P(string name, string host, bool usb = false, string? photos = null) =>
        new() { Name = name, Host = host, UsbCamera = usb, PhotoFolder = photos };

    [Fact]
    public void A_client_gets_the_servers_printers_in_the_servers_order()
    {
        var theirs = new[]
        {
            new HubPrinter("Home U1", "100.82.13.117", 7125, 80),
            new HubPrinter("Wadsworth", "100.74.38.77", 7125, 80, UsbCamera: true),
            new HubPrinter("Work U1", "100.68.0.26", 7125, 80),
        };
        // This PC: an old printer the server no longer has, the others in another order, its own camera/photo choices.
        var mine = new List<PrinterConfig> { P("Work U1", "100.68.0.26", usb: true), P("Old", "10.0.0.9"), P("Home U1", "100.82.13.117", photos: @"C:\p") };

        var m = HubClient.Mirror(theirs, mine);

        Assert.Equal(new[] { "Home U1", "Wadsworth", "Work U1" }, m.Select(p => p.Name));
        Assert.Equal(@"C:\p", m[0].PhotoFolder);   // kept
        Assert.True(m[1].UsbCamera);                // new here: the server's choice
        Assert.True(m[2].UsbCamera);                // kept
        Assert.False(HubClient.SamePrinters(m, mine));
        Assert.True(HubClient.SamePrinters(m, HubClient.Mirror(theirs, m)));
    }

    [Fact]
    public void Only_a_rename_made_on_the_client_goes_to_the_server()
    {
        Assert.False(HubClient.RenamedHere("Home U1", null));          // never agreed: the server's Codsworth wins
        Assert.False(HubClient.RenamedHere("Home U1", "Home U1"));     // renamed on the server: take its name
        Assert.True(HubClient.RenamedHere("Codsworth", "Home U1"));    // renamed here: tell the server
    }

    [Fact]
    public void An_older_server_without_the_camera_field_still_reads()
    {
        var list = JsonSerializer.Deserialize<List<HubPrinter>>("""[{"Name":"A","Host":"h","MoonrakerPort":7125,"WebPort":80}]""");
        Assert.False(list![0].UsbCamera);
    }
}
