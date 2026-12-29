using System.IO;
using System.Windows;
using System.Windows.Controls;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>
/// The Tools tab: a test that printed and waits for its result (if any), a tile per tool across the top, and the
/// Make something tiles below them.
/// </summary>
public partial class ToolsView : UserControl
{
    public ToolsView()
    {
        InitializeComponent();
        if (FeatureSwitch.MakeSomething) MakeGallery.Fill(MakeGroups, () => Window.GetWindow(this));
        else MakeSection.Visibility = Visibility.Collapsed;
        // As many tool columns as fit (280 px each and a 16 px gap), up to all five in one row.
        SizeChanged += (_, e) => ToolGrid.Columns = Math.Clamp((int)((e.NewSize.Width - 48 + 16) / 296), 1, 5);
        Calibration.Changed += () => Dispatcher.BeginInvoke(Reload);
        // A test that printed while the app was closed, or that another PC started, waits here for its result too.
        IsVisibleChanged += (_, e) => { if (e.NewValue is true) _ = WaitingTests.LookAsync(((App)Application.Current).Printers); };
        Loaded += (_, _) => Reload();
    }

    public void Reload()
    {
        BuildList();
    }

    void BuildList()
    {
        JobList.Children.Clear();
        // Saved tests are history and unprinted ones wait in the wizard: only a printed test needs what you saw.
        var jobs = Calibration.Jobs().Where(j => j.Printed != null && j.Saved == null).ToList();
        JobsHeader.Visibility = jobs.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var j in jobs)
        {
            var text = new StackPanel();
            text.Children.Add(new TextBlock
            {
                Text = $"{j.Title} · {SlicerProfiles.Pretty(j.Filament)} · {j.Printer} T{j.Head}",
                FontWeight = FontWeights.SemiBold,
            });
            text.Children.Add(new TextBlock
            {
                Style = (Style)FindResource("Caption"),
                Text = $"Printed {j.Printed:MMM d, h:mm tt}: enter what you see to save the value",
            });

            var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            {
                var open = new Button { Content = "Enter result…", Padding = new Thickness(12, 4, 12, 4) };
                open.Style = (Style)FindResource("AccentButtonStyle");
                var job = j;
                open.Click += (_, _) =>
                {
                    // The slicer's own tests, and the ones with calipers or several ticks, belong to the calibration wizard.
                    if (job.SlicerMode != null || job.Kind is CalibrationKind.Fit or CalibrationKind.WallSpeed) CalibrationWizardPane.Open(job);
                    else new CalibrationWindow(job) { Owner = Window.GetWindow(this) }.Show();
                };
                buttons.Children.Add(open);
            }
            var remove = new Button { Content = "Remove", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0),
                                      ToolTip = "Forget this test without saving a value" };
            var gone = j;
            remove.Click += (_, _) => Calibration.Forget(gone);
            buttons.Children.Add(remove);

            var row = new DockPanel();
            DockPanel.SetDock(buttons, Dock.Right);
            row.Children.Add(buttons);
            row.Children.Add(text);
            JobList.Children.Add(new Border
            {
                Child = row,
                Padding = new Thickness(12, 10, 12, 10),
                Margin = new Thickness(0, 0, 0, 8),
                CornerRadius = new CornerRadius(3),
                Background = (System.Windows.Media.Brush)FindResource("SubtleFillColorSecondaryBrush"),
            });
        }
    }

    void Paths_Click(object sender, RoutedEventArgs e) => PathCalibrationWindow.Open();

    void Calibrate_Click(object sender, RoutedEventArgs e) =>
        new CalibrationWindow { Owner = Window.GetWindow(this) }.Show();

    void Wizard_Click(object sender, RoutedEventArgs e) => CalibrationWizardPane.Open();

    void Process_Click(object sender, RoutedEventArgs e) =>
        new ProcessWizardWindow { Owner = Window.GetWindow(this) }.Show();

    void Generator_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string t } && Enum.TryParse<GeneratorKind>(t, out var kind))
            new GeneratorWindow(kind) { Owner = Window.GetWindow(this) }.Show();
    }
}
