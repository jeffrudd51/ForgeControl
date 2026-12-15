using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace ForgeControl.Services;

/// <summary>
/// MultiACE's firmware images (the paxx Extended Firmware with MultiACE built in). MultiACE's install guide lists them
/// on its official download page, newest first; each has a download link that changes per release, so the link is
/// read from the page rather than built.
/// </summary>
public static class FirmwareImages
{
    public const string PageUrl = "https://postapocalyptic-diy.com/mult1ace-multi-ace-pro-software-for-snapmaker-u1/";

    public sealed record Image(string Name, string File, string Url);

    static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    static (DateTime At, List<Image> List)? _last;

    /// <summary>
    /// Reads the download page, or gives the list read less than <paramref name="maxAge"/> ago (the printers check at
    /// the same time). An empty list when it can't be read or its layout changed.
    /// </summary>
    public static async Task<List<Image>> ListAsync(TimeSpan maxAge)
    {
        if (_last is { } l && DateTime.Now - l.At < maxAge && l.List.Count > 0) return l.List;
        try
        {
            var list = Parse(await Http.GetStringAsync(PageUrl));
            if (list.Count == 0) Log.Warn("MultiACE's firmware download page has no download links (its layout may have changed)");
            _last = (DateTime.Now, list);
            return list;
        }
        catch (Exception e) { Log.Warn("Couldn't read MultiACE's firmware download page", e); return new(); }
    }

    /// <summary>
    /// The page's download buttons, in page order: <c>&lt;a class="dlm-download-link …" href="…"&gt; Download "name"
    /// &lt;span class="dlm-button-meta"&gt;file.zip</c>.
    /// </summary>
    public static List<Image> Parse(string html)
    {
        var list = new List<Image>();
        foreach (Match m in Regex.Matches(html,
                     @"<a\b[^>]*class=""[^""]*dlm-download-link[^""]*""[^>]*\bhref=""(?<url>[^""]+)""[^>]*>\s*Download\s*(?<name>.*?)\s*<span[^>]*dlm-button-meta[^>]*>\s*(?<file>[^<&]+?)\s*(?:&|<)",
                     RegexOptions.Singleline | RegexOptions.IgnoreCase))
        {
            var url = WebUtility.HtmlDecode(m.Groups["url"].Value);
            if (!FirmwareConfigApi.IsLink(url) || list.Any(i => i.Url == url)) continue;
            var name = WebUtility.HtmlDecode(m.Groups["name"].Value).Trim().Trim('"', '“', '”').Trim();
            list.Add(new Image(name, WebUtility.HtmlDecode(m.Groups["file"].Value).Trim(), url));
        }
        return list;
    }

    /// <summary>The newest image: the page lists them newest first.</summary>
    public static Image? Newest(IReadOnlyList<Image> images) => images.FirstOrDefault();

    /// <summary>The MultiACE version an image carries, from its file name ("…_multiACE2.01.zip" → "2.01"); null if none.</summary>
    public static string? AceVersion(Image image)
    {
        var m = Regex.Match(image.File + " " + image.Name, @"multiACE\+?\s*v?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    /// <summary>Whether <paramref name="offered"/> is newer than <paramref name="installed"/> ("2.01" &gt; "1.97").</summary>
    public static bool IsNewer(string? offered, string? installed) =>
        Version.TryParse(offered?.TrimStart('v', 'V'), out var o) &&
        (!Version.TryParse(installed?.TrimStart('v', 'V'), out var i) || o > i);
}
