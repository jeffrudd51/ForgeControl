using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Views;

/// <summary>
/// Tools → Make something: one card for each thing the app can make, with a picture of the result and a short line on
/// what it is. A card opens that make's own window, where the sizes and the preview are.
/// </summary>
public partial class MakeWindow : Window
{
    internal sealed record Make(GeneratorKind Kind, string Title, string About, string Picture);
    internal sealed record Group(string Heading, Make[] Makes);

    /// <summary>The cards under their headings, in the order shown. The filament swatch has its own card in Tools.</summary>
    internal static readonly Group[] Groups =
    [
        new("Signs and gifts", [
            new(GeneratorKind.NamePlate, "Name plate", "Raised words on a plate, with a border, in one or two colors.", "make-nameplate.jpg"),
            new(GeneratorKind.Keyring, "Keyring", "A rounded tag with a loop, and raised words.", "make-keyring.jpg"),
            new(GeneratorKind.QrSign, "QR code sign", "Guests scan it to join your Wi-Fi or open a link.", "make-qr.jpg"),
            new(GeneratorKind.CookieCutter, "Cookie cutter", "Round, heart or star, with a wide lip to press.", "make-cutter.jpg"),
            new(GeneratorKind.Puzzle, "Jigsaw puzzle", "Pieces that print put together, with words in a second color.", "make-puzzle.jpg"),
            new(GeneratorKind.Words, "Words on a model", "Raised words on the top or the front of your own STL.", "make-words.jpg"),
        ]),
        new("Organizing", [
            new(GeneratorKind.Gridfinity, "Gridfinity", "Bins that stack and stand in a baseplate, in any size.", "make-gridfinity.jpg"),
            new(GeneratorKind.Drawer, "Drawer tray", "Trays cut to fill your drawer, with compartments.", "make-drawer.jpg"),
            new(GeneratorKind.Box, "Box with lid", "A box and its lid, with a hinge if you want one.", "make-box.jpg"),
            new(GeneratorKind.Jar, "Screw-top jar", "A round jar with a lid that screws on.", "make-jar.jpg"),
            new(GeneratorKind.Spool, "Spool helps", "A clip for the filament's end, or an adapter for a spool's hole.", "make-spool.jpg"),
        ]),
        new("Parts", [
            new(GeneratorKind.Fasteners, "Bolts and nuts", "Metric bolts, nuts and washers, M3 to M20.", "make-bolts.jpg"),
            new(GeneratorKind.Gear, "Gears", "Straight, helical or herringbone teeth, and a gear that meshes.", "make-gear.jpg"),
        ]),
        new("Maps", [
            new(GeneratorKind.City, "City map", "The buildings and streets round any address.", "make-city.jpg"),
            new(GeneratorKind.Terrain, "Terrain map", "Hills and valleys from real elevation data, with contours or snow in a second color.", "make-terrain.jpg"),
        ]),
        new("Photos", [
            new(GeneratorKind.Painting, "Filament painting", "A photo in thin layers of color, printed flat from 2 to 4 filaments.", "make-painting.jpg"),
            new(GeneratorKind.Lithophane, "Lithophane", "A photo as a thin panel that glows when you hold it to a lamp.", "make-light.jpg"),
            new(GeneratorKind.Photo, "Photo to model", "A model of a photo, changed the way you ask.", "make-photo.jpg"),
        ]),
    ];

    public MakeWindow()
    {
        InitializeComponent();
        foreach (var group in Groups)
        {
            List.Children.Add(new TextBlock
            {
                Text = group.Heading, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(6, 14, 0, 2),
            });
            var row = new WrapPanel();
            foreach (var make in group.Makes) row.Children.Add(Card(make));
            List.Children.Add(row);
        }
    }

    /// <summary>One tile: the whole thing is the button that opens the make's own window.</summary>
    Button Card(Make make)
    {
        var panel = new StackPanel();
        // The picture is a rounded border's background, so its corners are clipped.
        panel.Children.Add(new Border
        {
            Height = 106, CornerRadius = new CornerRadius(7), Margin = new Thickness(0, 0, 0, 8),
            Background = new ImageBrush(new BitmapImage(new Uri($"pack://application:,,,/ForgeControl;component/Assets/{make.Picture}"))) { Stretch = Stretch.UniformToFill },
        });
        panel.Children.Add(new TextBlock { Text = make.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        panel.Children.Add(new TextBlock
        {
            Text = make.About, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxHeight = 34, Margin = new Thickness(0, 3, 0, 0),
        });
        var tile = new Button { Style = (Style)FindResource("Tile"), Content = panel, ToolTip = make.About };
        System.Windows.Automation.AutomationProperties.SetName(tile, make.Title);
        // Owned by the main window, not by this one: closing the picker must not close the make window.
        tile.Click += (_, _) => new GeneratorWindow(make.Kind) { Owner = Owner ?? this }.Show();
        return tile;
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
