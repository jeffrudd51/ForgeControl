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
            Refresh();
        };
        Unloaded += (_, _) => Generator3D.SetupProgress -= OnProgress;
    }

    void OnProgress(string text) => Dispatcher.BeginInvoke(Refresh);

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
                 "Tencent's Hunyuan3D-2 mini, whose licence allows personal use outside the EU, UK and South Korea.");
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
            Detail.Text = "Couldn't remove it all: " + ex.Message + "\n" + Detail.Text;
        }
    }
}
