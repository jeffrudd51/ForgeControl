using System.IO;
using System.Text.RegularExpressions;
using Xunit;

namespace ForgeControl.Tests;

public class XamlResourceTests
{
    static string Src()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
        {
            var s = Path.Combine(d.FullName, "src", "ForgeControl");
            if (Directory.Exists(s)) return s;
        }
        throw new DirectoryNotFoundException("src\\ForgeControl");
    }

    static IEnumerable<string> Keys(string xaml) => Regex.Matches(xaml, @"x:Key=""([^""]+)""").Select(m => m.Groups[1].Value);

    /// <summary>
    /// A box (UserControl) is built before it's put in a window, so a {StaticResource} it uses must be its own or the
    /// app's: one only a window has stops that window opening (⚙ Settings did, from the 3D generator box's "Group").
    /// </summary>
    [Fact]
    public void Boxes_use_only_their_own_or_the_apps_resources()
    {
        var src = Src();
        var app = Keys(File.ReadAllText(Path.Combine(src, "App.xaml"))).Concat(Keys(File.ReadAllText(Path.Combine(src, "Assets", "Brand.xaml")))).ToHashSet();
        var missing = new List<string>();
        foreach (var f in Directory.EnumerateFiles(Path.Combine(src, "Views"), "*.xaml"))
        {
            var x = File.ReadAllText(f);
            if (!Regex.IsMatch(x, @"^\s*(<\?xml[^>]*>\s*)?<UserControl\b")) continue;
            // A dictionary the box merges in itself (Tiles.xaml) is its own too.
            var own = Keys(x).ToHashSet();
            foreach (Match d in Regex.Matches(x, @"<ResourceDictionary Source=""/ForgeControl;component/([^""]+)"""))
                own.UnionWith(Keys(File.ReadAllText(Path.Combine(src, d.Groups[1].Value.Replace('/', Path.DirectorySeparatorChar)))));
            foreach (Match m in Regex.Matches(x, @"\{StaticResource\s+([\w.]+)\}"))
                if (!own.Contains(m.Groups[1].Value) && !app.Contains(m.Groups[1].Value))
                    missing.Add($"{Path.GetFileName(f)}: {m.Groups[1].Value}");
        }
        Assert.Empty(missing.Distinct());
    }
}
