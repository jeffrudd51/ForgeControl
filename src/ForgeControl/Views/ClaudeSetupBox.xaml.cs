using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Shows whether Claude Code is installed and signed in here, with the button for the next step.</summary>
public partial class ClaudeSetupBox : UserControl
{
    public ClaudeStatus Status { get; private set; } = new(ClaudeState.Checking);

    /// <summary>The status changed (e.g. you just signed in).</summary>
    public event Action<ClaudeStatus>? StatusChanged;

    public ClaudeSetupBox()
    {
        InitializeComponent();
        Loaded += async (_, _) => await RefreshAsync();
    }

    public async Task RefreshAsync()
    {
        Show(new ClaudeStatus(ClaudeState.Checking));
        Show(await ClaudeSetup.CheckAsync());
    }

    void Show(ClaudeStatus s)
    {
        Status = s;
        InstallButton.Visibility = s.State == ClaudeState.NotInstalled ? Visibility.Visible : Visibility.Collapsed;
        SignInButton.Visibility = s.State is ClaudeState.SignedOut or ClaudeState.Error ? Visibility.Visible : Visibility.Collapsed;
        (StateIcon.Text, StateIcon.Foreground, Headline.Text, Detail.Text) = s.State switch
        {
            ClaudeState.Checking => ("", Colors2.Gray, "Checking Claude on this PC…", ""),
            ClaudeState.NotInstalled => ("", Colors2.Amber, "Claude Code isn't installed on this PC",
                "Install it with Anthropic's official installer, then sign in with your Claude account (Pro or Max)."),
            ClaudeState.SignedOut => ("", Colors2.Amber, "Claude Code is installed but not signed in",
                "Sign in opens your browser to log in to your Claude account."),
            ClaudeState.SignedIn => ("", Colors2.Green, "Claude is ready",
                "Signed in" + (s.Account is { Length: > 0 } a ? $" as {a}" : "") + (s.Plan is { Length: > 0 } p ? $" · {Capitalize(p)} plan" : "")
                + ". Claude uses your Claude plan's usage."),
            _ => ("", Colors2.Red, "Couldn't check Claude Code", s.Error ?? ""),
        };
        StatusChanged?.Invoke(s);
    }

    static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    async Task Run(Func<Task> step, string busy)
    {
        InstallButton.IsEnabled = SignInButton.IsEnabled = RecheckButton.IsEnabled = false;
        Headline.Text = busy;
        Detail.Text = "Finish in the window that opened; this updates when it closes.";
        try { await step(); }
        catch (Exception e) { Ask.Show(Window.GetWindow(this), PlainError.Text(e), "Claude", MessageBoxButton.OK, MessageBoxImage.Warning); }
        finally
        {
            InstallButton.IsEnabled = SignInButton.IsEnabled = RecheckButton.IsEnabled = true;
            await RefreshAsync();
        }
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        await Run(ClaudeSetup.InstallAsync, "Installing Claude Code…");
        // Freshly installed: go straight on to signing in.
        if (Status.State == ClaudeState.SignedOut) await Run(ClaudeSetup.SignInAsync, "Signing in…");
    }

    async void SignIn_Click(object sender, RoutedEventArgs e) => await Run(ClaudeSetup.SignInAsync, "Signing in…");
    async void Recheck_Click(object sender, RoutedEventArgs e) => await RefreshAsync();
}
