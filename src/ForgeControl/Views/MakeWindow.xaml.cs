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
            new(GeneratorKind.Puzzle, "Jigsaw puzzle", "Your photo as a jigsaw, in color or black and white, printed put together.", "make-puzzle.jpg"),
            new(GeneratorKind.Words, "Words on a model", "Raised words on the top or the front of your own STL.", "make-words.jpg"),
        ]),
        new("Organizing", [
            new(GeneratorKind.Gridfinity, "Gridfinity", "Bins that stack and stand in a baseplate, in any size.", "make-gridfinity.jpg"),
            new(GeneratorKind.Drawer, "Drawer tray", "Trays cut to fill your drawer, with compartments.", "make-drawer.jpg"),
            new(GeneratorKind.Box, "Box with lid", "A box and its lid, with a hinge if you want one.", "make-box.jpg"),
            new(GeneratorKind.Jar, "Screw-top jar", "A round jar with a lid that screws on.", "make-jar.jpg"),
            new(GeneratorKind.Spool, "Spool helps", "A clip for the filament's end, or an adapter for a spool's hole.", "make-spool.jpg"),
            new(GeneratorKind.Handle, "Drawer handle", "28 pulls and knobs that screw on, at your holes' spacing.", "make-handle.jpg"),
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
            new(GeneratorKind.ColorPhoto, "Color photo", "A photo in full color on a flat panel, from white, cyan, magenta and yellow.", "make-colorphoto.jpg"),
            new(GeneratorKind.ColorLithophane, "Color lithophane", "A lithophane in full color that glows with a light behind it.", "make-colorlitho.jpg"),
            new(GeneratorKind.Photo, "Photo to model", "A model of a photo, changed the way you ask.", "make-photo.jpg"),
        ]),
    ];

    public MakeWindow()
    {
        InitializeComponent();
        // Owned by the main window, not by this one: closing the picker must not close the make window.
        MakeGallery.Fill(List, () => Owner ?? this);
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
