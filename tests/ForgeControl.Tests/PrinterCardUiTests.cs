using System.ComponentModel;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Threading;
using ForgeControl.Views;
using Xunit;
using Xunit.Sdk;

namespace ForgeControl.Tests;

/// <summary>
/// The printer card, built for real on a window thread with the app's own styles and converters. The logic tests cannot
/// see a binding that names the wrong property, a converter key that does not exist, or a banner that never hides.
/// </summary>
public class PrinterCardUiTests
{
    [Fact]
    public void The_save_banner_follows_HasPending_and_the_card_has_its_grips()
    {
        Exception? failed = null;
        UiHost.Run(() =>
        {
            try
            {
                var printer = new StubPrinter { Name = "Mr. Orange", Host = "10.0.0.9" };
                var card = new PrinterCard { DataContext = printer, Width = 480 };
                card.Measure(new Size(480, 3000));
                card.Arrange(new Rect(0, 0, 480, 3000));
                card.UpdateLayout();

                var banner = Assert.IsAssignableFrom<FrameworkElement>(card.FindName("PendingBanner"));
                Assert.Equal(Visibility.Collapsed, banner.Visibility);

                printer.HasPending = true;
                card.UpdateLayout();
                Assert.Equal(Visibility.Visible, banner.Visibility);

                // The don't-put-spools-in note shows only during an eject.
                var eject = Assert.IsAssignableFrom<FrameworkElement>(card.FindName("EjectBanner"));
                Assert.Equal(Visibility.Collapsed, eject.Visibility);
                printer.EjectNote = "Ejecting";
                card.UpdateLayout();
                Assert.Equal(Visibility.Visible, eject.Visibility);
                printer.EjectNote = "";
                card.UpdateLayout();
                Assert.Equal(Visibility.Collapsed, eject.Visibility);

                // The two grips that make the cards narrower or wider.
                Assert.IsType<Thumb>(card.FindName("ResizeCorner"));
                Assert.IsType<Thumb>(card.FindName("ResizeSide"));
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException("The printer card failed: " + failed);
    }

    [Theory]
    [InlineData(480)]
    [InlineData(900)]
    public void Bed_and_Chamber_keep_a_line_above_the_ace_whatever_the_bed_reads(double width)
    {
        Exception? failed = null;
        UiHost.Run(() =>
        {
            try
            {
                foreach (var bed in new[] { "Bed 9°", "Bed 71°", "Bed 71° → 75°", "Bed 100° → 105°" })
                {
                    var printer = new StubPrinter { Name = "Mr. Orange", BedText = bed, ChamberText = "Chamber 36°", AceUnits = [new()] };
                    var card = new PrinterCard { DataContext = printer, Width = width };
                    card.Measure(new Size(width, 3000));
                    card.Arrange(new Rect(0, 0, width, 3000));
                    card.UpdateLayout();
                    double Top(string text) => Texts(card).Single(t => t.Text == text && t.ActualWidth > 0 && t.IsArrangeValid
                        && Shown(t)).TranslatePoint(new Point(0, 0), card).Y;
                    Assert.Equal(Top(bed), Top("Chamber 36°"), 1);
                    Assert.Equal(Top("ACE 22°"), Top("24% Humidity"), 1);
                    Assert.True(Top("ACE 22°") > Top(bed) + 10, $"{bed} at {width}: the ACE is on the bed's line");
                }
            }
            catch (Exception e) { failed = e; }
        });
        if (failed != null) throw new XunitException("The printer card failed: " + failed);
    }

    static bool Shown(DependencyObject? o)
    {
        for (; o != null; o = System.Windows.Media.VisualTreeHelper.GetParent(o)) if (o is UIElement { Visibility: not Visibility.Visible }) return false;
        return true;
    }

    static IEnumerable<TextBlock> Texts(DependencyObject o)
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
        {
            var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
            if (c is TextBlock t) yield return t;
            foreach (var x in Texts(c)) yield return x;
        }
    }

    sealed class StubAce
    {
        public bool IsFirst => true;
        public bool ShowControls => true;
        public bool ShowUnloadAll => true;
        public bool ShowEjectAll => true;
        public string Title => "ACE";
        public string TempText => "ACE 22°";
        public string HumidityText => "24% Humidity";
        public string TtgText => "";
        public string DryerText => "";
        public string ErrorText => "";
    }

    /// <summary>A card's data, with only what this test looks at; other bindings find nothing and leave it blank.</summary>
    sealed class StubPrinter : INotifyPropertyChanged
    {
        string _eject = "";
        public string EjectNote { get => _eject; set { _eject = value; PropertyChanged?.Invoke(this, new(nameof(EjectNote))); } }
        public string Name { get; set; } = "";
        public string Host { get; set; } = "";
        public string BedText { get; set; } = "";
        public string ChamberText { get; set; } = "";
        public List<StubAce> AceUnits { get; set; } = [];
        public string StatusText { get; set; } = "Idle";

        bool _hasPending;
        public bool HasPending
        {
            get => _hasPending;
            set { _hasPending = value; PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(HasPending))); }
        }

        public event PropertyChangedEventHandler? PropertyChanged;
    }

    /// <summary>One window thread with the app's resources, shared by the tests that need a real control.</summary>
    internal static class UiHost
    {
        static readonly object Gate = new();
        static Dispatcher? _dispatcher;

        public static void Run(Action work)
        {
            lock (Gate)
            {
                if (_dispatcher == null)
                {
                    var ready = new ManualResetEventSlim();
                    Exception? failed = null;
                    var thread = new Thread(() =>
                    {
                        try
                        {
                            // App.xaml's own resources (styles, converters, brushes). The ";component" form names the
                            // ForgeControl assembly, so it is found from the test exe too, and the relative
                            // "/Assets/Brand.xaml" inside App.xaml resolves in that same assembly.
                            // Making the app also queues its startup: only the look, so no printers, slicer or windows
                            // start in a test. Ready comes after it, so the theme's brushes are there.
                            App.LookOnly = true;
                            _ = Application.LoadComponent(new Uri("/ForgeControl;component/App.xaml", UriKind.Relative));
                            _dispatcher = Dispatcher.CurrentDispatcher;
                            _dispatcher.BeginInvoke(DispatcherPriority.Background, ready.Set);
                            Dispatcher.Run();
                        }
                        catch (Exception e) { failed = e; ready.Set(); }
                    }) { IsBackground = true, Name = "printer card test" };
                    thread.SetApartmentState(ApartmentState.STA);
                    thread.Start();
                    if (!ready.Wait(TimeSpan.FromSeconds(30))) throw new XunitException("The window thread didn't start.");
                    if (failed != null) throw new XunitException("The app's resources did not load: " + failed);
                }
            }
            _dispatcher!.Invoke(work);
        }

        /// <summary>
        /// For a test that makes a maker's controls: they take the app's styles, so they belong on this one thread, as in
        /// the app. Awaits inside don't come back to it: the test waits for them here.
        /// </summary>
        public static void RunWaiting(Action work) => Run(() =>
        {
            var before = SynchronizationContext.Current;
            SynchronizationContext.SetSynchronizationContext(null);
            try { work(); } finally { SynchronizationContext.SetSynchronizationContext(before); }
        });
    }
}
