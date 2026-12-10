using System.IO;
using ForgeControl.Services;
using Xunit;

public class PrinterRenameTests
{
    [Fact]
    public void History_under_an_old_name_shows_the_new_one()
    {
        var s = new AppSettings { Printers = [new PrinterConfig { Name = "Garage U1", Host = "10.0.0.5" }] };
        s.PrinterRenames["U1 Home"] = "Home U1";
        s.PrinterRenames["Home U1"] = "Garage U1";
        Assert.Equal("Garage U1", s.CurrentPrinterName("U1 Home"));   // renamed twice
        Assert.Equal("Garage U1", s.CurrentPrinterName("Home U1"));
        Assert.Equal("Garage U1", s.CurrentPrinterName("Garage U1"));
        Assert.Equal("Gone U1", s.CurrentPrinterName("Gone U1"));     // no such printer: as recorded
    }

    [Fact]
    public void A_staged_print_follows_its_printer()
    {
        var folder = Path.Combine(Staging.Root, "rename-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            new StagedJob { Folder = folder, Info = new JobInfo { Printer = "Old name", Host = "10.0.0.9", JobId = "7", Status = "finished" } }.Save();
            Staging.RenamePrinter("Old name", "New name");
            Assert.Equal("New name", StagedJob.Load(folder)!.Info.Printer);
            Assert.Contains(Staging.Pending("New name"), j => j.Folder == folder);
            Assert.DoesNotContain(Staging.Pending("Old name"), j => j.Folder == folder);
        }
        finally { Directory.Delete(folder, true); }
    }
}
