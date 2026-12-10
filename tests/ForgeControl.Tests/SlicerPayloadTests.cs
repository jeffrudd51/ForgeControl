using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

public class SlicerPayloadTests
{
    /// <summary>A fake setup file: some program bytes, then a zip and the trailer, as tools\pack-slicer.ps1 writes them.</summary>
    static string FakeSetup(string dir, string content)
    {
        var zip = new MemoryStream();
        using (var a = new ZipArchive(zip, ZipArchiveMode.Create, leaveOpen: true))
        {
            using (var w = new StreamWriter(a.CreateEntry("orca-slicer.exe").Open())) w.Write(content);
            using (var w = new StreamWriter(a.CreateEntry("resources/profiles/x.json").Open())) w.Write("{}");
        }
        var bytes = zip.ToArray();
        var exe = Path.Combine(dir, "ForgeControl-Setup.exe");
        using var f = File.Create(exe);
        f.Write(new byte[1000]);
        f.Write(bytes);
        f.Write(Encoding.ASCII.GetBytes(Convert.ToHexString(SHA256.HashData(bytes))));
        f.Write(BitConverter.GetBytes((long)bytes.Length));
        f.Write(SlicerPayload.Magic);
        return exe;
    }

    [Fact]
    public void NoPayloadIsFine()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var exe = Path.Combine(dir, "plain.exe");
            File.WriteAllBytes(exe, new byte[5000]);
            Assert.Null(SlicerPayload.Find(exe));
            Assert.False(SlicerPayload.Install(exe, dir));
            Assert.False(Directory.Exists(SlicerPayload.FolderFor(dir)));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void UnpacksOnceThenOnlyWhenItChanges()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var install = Path.Combine(dir, "install");
            Directory.CreateDirectory(install);
            var exe = FakeSetup(dir, "one");
            Assert.True(SlicerPayload.Install(exe, install));
            var slicer = SlicerPayload.FolderFor(install);
            Assert.Equal("one", File.ReadAllText(Path.Combine(slicer, "orca-slicer.exe")));
            Assert.True(File.Exists(Path.Combine(slicer, "resources", "profiles", "x.json")));

            Assert.False(SlicerPayload.Install(exe, install));   // same slicer: left alone

            exe = FakeSetup(dir, "two");
            Assert.True(SlicerPayload.Install(exe, install));
            Assert.Equal("two", File.ReadAllText(Path.Combine(slicer, "orca-slicer.exe")));
            Assert.Equal(["slicer"], Directory.GetDirectories(install).Select(Path.GetFileName));   // no .new/.old left
        }
        finally { Directory.Delete(dir, true); }
    }
}
