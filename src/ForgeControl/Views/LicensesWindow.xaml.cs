using System.Diagnostics;
using System.IO;
using System.Windows;
using ForgeControl.Services;

namespace ForgeControl.Views;

/// <summary>⚙ Settings → Licenses: ForgeControl's license, and those of the software inside it.</summary>
public partial class LicensesWindow : Window
{
    /// <summary>Where the source code of both programs is (the slicer's is a file on each release).</summary>
    public const string SourceUrl = "https://github.com/" + UpdateFeed.Repo + "/releases";

    public LicensesWindow()
    {
        InitializeComponent();
        WindowHelper.KeepOwnerInFront(this);
        ShowChoice();
    }

    /// <summary>One of the license files built into the program: LICENSE, LICENSE-EXCEPTION.txt or THIRD-PARTY-NOTICES.txt.</summary>
    public static string Read(string name)
    {
        using var s = typeof(LicensesWindow).Assembly.GetManifestResourceStream(name)!;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    void Choice_Checked(object sender, RoutedEventArgs e) { if (LicenseText != null) ShowChoice(); }

    void ShowChoice()
    {
        LicenseText.Text = Read(AgplChoice.IsChecked == true ? "LICENSE" : OthersChoice.IsChecked == true ? "THIRD-PARTY-NOTICES.txt" : "LICENSE-EXCEPTION.txt");
        LicenseText.ScrollToHome();
    }

    void Source_Click(object sender, RoutedEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(SourceUrl) { UseShellExecute = true }); }
        catch (Exception ex) { Log.Warn($"Couldn't open {SourceUrl}: {ex.Message}"); }
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
