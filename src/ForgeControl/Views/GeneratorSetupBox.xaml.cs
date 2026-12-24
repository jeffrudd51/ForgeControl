using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Settings → Claude: whether this PC can run the 3D generator, and setting it up or removing it.</summary>
public partial class GeneratorSetupBox : UserControl
{
    Generator3D.Card? _card;
    bool _checked;
    /// <summary>True while the server fields are filled, so their change events save nothing.</summary>
    bool _filling = true;

    public GeneratorSetupBox()
    {
        InitializeComponent();
        Loaded += async (_, _) =>
        {
            Generator3D.SetupProgress += OnProgress;
            if (!_checked)
            {
                Show("", Colors2.Gray, "Checking this PC's graphics card…", "");
                _card = await Task.Run(Generator3D.FindCard);
                _checked = true;
            }
            FillServer();
            Refresh();
        };
        Unloaded += (_, _) => Generator3D.SetupProgress -= OnProgress;
    }

    void OnProgress(string text) => Dispatcher.BeginInvoke(Refresh);

    // ---- where models are made -------------------------------------------------------------------

    void FillServer()
    {
        _filling = true;
        try
        {
            var s = App.Settings;
            ServerChoice.IsChecked = GeneratorServer.Chosen(s);
            PcChoice.IsChecked = !ServerChoice.IsChecked;
            AddressBox.Text = GeneratorServer.Normalize(s.GeneratorServer) is { Length: > 0 } a ? a : GeneratorServer.DefaultAddress;
            ShowTokenState();
            ServerTestText.Text = "";
        }
        finally { _filling = false; }
    }

    void Where_Checked(object sender, RoutedEventArgs e)
    {
        if (_filling) return;
        App.Settings.GeneratorOn = ServerChoice.IsChecked == true ? GeneratorServer.OnServer : GeneratorServer.ThisPc;
        App.Settings.Save();
        Log.Info("3D generator: models are made on " + (ServerChoice.IsChecked == true ? "the server" : "this PC"));
    }

    void Address_LostFocus(object sender, RoutedEventArgs e) => SaveAddress();

    void SaveAddress()
    {
        var a = GeneratorServer.Normalize(AddressBox.Text);
        App.Settings.GeneratorServer = a.Length > 0 ? a : GeneratorServer.DefaultAddress;
        AddressBox.Text = App.Settings.GeneratorServer;
        App.Settings.Save();
    }

    /// <summary>Shows the token box only while there's no saved token, and never shows the token itself.</summary>
    void ShowTokenState()
    {
        var has = GeneratorServer.HasToken(App.Settings);
        TokenBox.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        SaveTokenButton.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        TokenState.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        ReplaceButton.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
    }

    void SaveToken_Click(object sender, RoutedEventArgs e)
    {
        if (!SaveTypedToken()) { ServerTestText.Text = "Type the token first."; return; }
        ServerTestText.Text = "Token saved. Use Test to check the server.";
    }

    /// <summary>Saves the token in the box, if there is one.</summary>
    bool SaveTypedToken()
    {
        var token = TokenBox.Password.Trim();
        if (token.Length == 0) return false;
        GeneratorServer.SaveToken(App.Settings, token);
        App.Settings.Save();
        TokenBox.Clear();
        ShowTokenState();
        Log.Info("3D generator: the server's token was saved");
        return true;
    }

    void Replace_Click(object sender, RoutedEventArgs e)
    {
        // The old token stays until a new one is saved, so a change of mind loses nothing.
        TokenBox.Visibility = Visibility.Visible;
        SaveTokenButton.Visibility = Visibility.Visible;
        TokenState.Visibility = Visibility.Collapsed;
        ReplaceButton.Visibility = Visibility.Collapsed;
        TokenBox.Focus();
    }

    async void Test_Click(object sender, RoutedEventArgs e)
    {
        SaveAddress();
        SaveTypedToken();   // a token typed but not saved would be lost, and the test would look fine without it
        TestServerButton.IsEnabled = false;
        ServerTestText.Text = "Asking the server…";
        try
        {
            var health = await GeneratorServer.HealthAsync(App.Settings.GeneratorServer);
            var server = GeneratorServer.For(App.Settings);
            ServerTestText.Text = GeneratorServer.HealthText(health) +
                (server.Token.Length == 0 ? "\nBut no token is saved, so it won't make models yet. Paste the token above."
                 : !await GeneratorServer.TokenAcceptedAsync(server) ? "\nBut it doesn't accept the saved token. Use Replace to put in the right one."
                 : "\nThe token is right: it's ready to make models.");
            Log.Info($"3D generator server test: {ServerTestText.Text}");
        }
        catch (Exception ex) { ServerTestText.Text = PlainError.Text(ex); }
        finally { TestServerButton.IsEnabled = true; }
    }

    void Refresh()
    {
        var running = Generator3D.Setup is { IsCompleted: false };
        SetUpButton.Visibility = StopButton.Visibility = RemoveButton.Visibility = Visibility.Collapsed;
        if (running)
        {
            StopButton.Visibility = Visibility.Visible;
            Show("", Colors2.Gray, "Setting up the 3D generator…", Generator3D.SetupStatus + "\nYou can close Settings; it carries on.");
        }
        else if (Generator3D.Ready)
        {
            RemoveButton.Visibility = Visibility.Visible;
            Show("", Colors2.Green, "The 3D generator is ready on this PC",
                 (_card != null ? $"Using the {_card.Name}. " : "") + "Ask Claude for a realistic model, e.g. \"a realistic 60 mm red fox sitting\".");
        }
        else if (Generator3D.CannotRun(_card) is { } why)
            Show("", Colors2.Gray, "This PC can't run the 3D generator", why + " Claude can still sculpt figures here.");
        else
        {
            SetUpButton.Visibility = Visibility.Visible;
            var last = Generator3D.SetupStatus is { Length: > 0 } s && s != "Ready" ? s + "\n" : "";
            Show("", Colors2.Amber, "The 3D generator isn't set up on this PC",
                 last + $"Set up downloads about 15 GB onto this PC (Python, PyTorch and the AI models, from PyTorch, Python's package " +
                 $"index, GitHub and Hugging Face) and needs about {Generator3D.DiskGb:0} GB free. It takes 20–60 minutes. The 3D model is " +
                 "Tencent's Hunyuan3D-2 mini, whose license allows personal use outside the EU, UK and South Korea.");
        }
    }

    void Show(string icon, System.Windows.Media.Brush brush, string headline, string detail)
    {
        StateIcon.Text = icon;
        StateIcon.Foreground = brush;
        Headline.Text = headline;
        Detail.Text = detail;
    }

    async void SetUp_Click(object sender, RoutedEventArgs e)
    {
        var task = Generator3D.StartSetup();
        Refresh();
        try { await task; } catch { /* shown in the box */ }
        Refresh();
    }

    void Stop_Click(object sender, RoutedEventArgs e) => Generator3D.CancelSetup();

    void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (Ask.Show(Window.GetWindow(this), "Remove the 3D generator from this PC? This deletes its Python, PyTorch and AI models (about 15 GB). " +
                     "Models Claude already made are kept. Setting it up again downloads everything again.",
                     "3D generator", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        try { Generator3D.Remove(); Refresh(); }
        catch (Exception ex)
        {
            Refresh();
            Detail.Text = "Couldn't remove it all: " + PlainError.Text(ex) + "\n" + Detail.Text;
        }
    }
}
