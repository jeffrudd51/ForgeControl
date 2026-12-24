using System.IO;
using System.Text.RegularExpressions;
using ForgeControl.Views;
using Xunit;

namespace ForgeControl.Tests;

public class LicensesTests
{
    [Fact]
    public void The_license_files_are_in_the_program()
    {
        Assert.Contains("GNU AFFERO GENERAL PUBLIC LICENSE", LicensesWindow.Read("LICENSE"));
        Assert.Contains("section 7", LicensesWindow.Read("LICENSE-EXCEPTION.txt"));
        Assert.Contains("ForgeControl-Slicer-source.zip", LicensesWindow.Read("THIRD-PARTY-NOTICES.txt"));
    }

    /// <summary>A package added or updated without its license being listed fails here.</summary>
    [Fact]
    public void Every_package_in_the_program_is_in_the_notices_with_its_version()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null && !File.Exists(Path.Combine(dir.FullName, "THIRD-PARTY-NOTICES.txt"))) dir = dir.Parent;
        var notices = LicensesWindow.Read("THIRD-PARTY-NOTICES.txt");
        var assets = File.ReadAllText(Path.Combine(dir!.FullName, "src", "ForgeControl", "obj", "project.assets.json"));
        // Only build tools or empty: nothing of these ends up in the program.
        string[] none = ["Microsoft.NET.ILLink.Tasks", "Microsoft.NETCore.Platforms", "NETStandard.Library"];
        var packages = Regex.Matches(assets, "\"([\\w.]+)/(\\d[\\w.\\-]*)\": \\{").Select(m => (Name: m.Groups[1].Value, Version: m.Groups[2].Value))
            .Distinct().Where(p => !none.Contains(p.Name)).ToList();
        Assert.True(packages.Count >= 10);
        foreach (var (name, version) in packages)
        {
            var line = notices.Split('\n').FirstOrDefault(l => l.Contains(name) && l.Contains(version));
            Assert.True(line != null, $"{name} {version} is not in THIRD-PARTY-NOTICES.txt");
        }
    }
}
