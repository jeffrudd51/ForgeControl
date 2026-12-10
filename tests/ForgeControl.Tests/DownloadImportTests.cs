using System.IO;
using System.IO.Compression;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>Downloads: zips are opened safely, projects win over bare models, and the designer's credit is kept.</summary>
public class DownloadImportTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "fc-dl-test-" + Guid.NewGuid().ToString("N")[..6]);

    public DownloadImportTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    string Zip(string name, params (string Entry, string Text)[] entries)
    {
        var file = Path.Combine(_dir, name);
        using var z = ZipFile.Open(file, ZipArchiveMode.Create);
        foreach (var (entry, text) in entries)
        {
            using var w = new StreamWriter(z.CreateEntry(entry).Open());
            w.Write(text);
        }
        return file;
    }

    [Fact]
    public void Only_zips_with_a_model_are_offered()
    {
        Assert.True(DownloadImport.IsCandidate(Zip("a.zip", ("files/part.stl", "solid x"), ("images/p.jpg", "x"))));
        Assert.False(DownloadImport.IsCandidate(Zip("b.zip", ("photo.jpg", "x"), ("__MACOSX/part.stl", "x"))));
        Assert.False(DownloadImport.IsCandidate(Path.Combine(_dir, "notes.pdf")));
    }

    [Fact]
    public async Task A_project_in_the_zip_is_used_with_its_readme_and_source()
    {
        var zip = Zip("Articulated_Dragon.zip", ("dragon.3mf", "x"), ("files/spare.stl", "solid x"),
                      ("README.txt", "Print at 0.2 mm. By Jane Maker."), ("../escape.3mf", "x"));
        File.WriteAllText(zip + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\nReferrerUrl=https://www.printables.com/model/123-dragon?token=secret\r\n");

        var ready = await DownloadImport.PrepareAsync(zip);

        var file = Assert.Single(ready.Files);
        Assert.Equal("dragon.3mf", Path.GetFileName(file));
        Assert.Equal("Articulated Dragon", ready.Name);
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(file))!, "escape.3mf")));   // nothing outside
        var notes = DownloadImport.NotesFor(ready.Files);
        Assert.Contains("https://www.printables.com/model/123-dragon", notes);
        Assert.DoesNotContain("secret", notes);
        Assert.Contains("By Jane Maker.", notes);
    }

    [Fact]
    public async Task A_zip_with_nothing_printable_says_so()
    {
        var zip = Zip("photos.zip", ("readme.md", "hi"));
        var ex = await Assert.ThrowsAsync<InvalidOperationException>(() => DownloadImport.PrepareAsync(zip));
        Assert.Contains("no 3D model", ex.Message);
    }
}
