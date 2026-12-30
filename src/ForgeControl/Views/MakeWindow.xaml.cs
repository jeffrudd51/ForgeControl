using System.Windows;
using ForgeControl.Services;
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
            new(GeneratorKind.NamePlate, "Name plate", "Stands on a desk or goes on a door, in flames, diamond plate, carbon or honeycomb.", "make-nameplate.jpg"),
            new(GeneratorKind.NameSign, "Name sign", "A name in thick letters with colored outlines, for a wall or a desk.", "make-namesign.jpg"),
            new(GeneratorKind.Logo, "Logo sign", "Your logo or drawing in up to four colors: a sign, a coaster or a magnet.", "make-logo.jpg"),
            new(GeneratorKind.Keyring, "Keyring", "Nine shapes, words on both sides, and the ring on the left, right or top.", "make-keyring.jpg"),
            new(GeneratorKind.Ornament, "Ornament", "Cut-out names, a family tree, Christmas scenes and round baubles.", "make-ornament.jpg"),
            new(GeneratorKind.QrSign, "QR code sign", "A framed card guests scan to join your Wi-Fi or open a link.", "make-qr.jpg"),
            new(GeneratorKind.CookieCutter, "Cookie cutter", "A tree, a truck, a football and more, or your own drawing, each with a stamp and handle.", "make-cutter.jpg"),
            new(GeneratorKind.Words, "Words on a model", "Raised words on the top or the front of your own model, 3MF or STL.", "make-words.jpg"),
        ]),
        new("Games and music", [
            new(GeneratorKind.Bricks, "Building bricks", "Bricks, plates and slopes that click onto LEGO bricks, or a set's parts list.", "make-bricks.jpg"),
            new(GeneratorKind.Puzzle, "Jigsaw puzzle", "Your photo as a jigsaw, in color or black and white.", "make-puzzle.jpg"),
            new(GeneratorKind.Clicker, "Clicker", "A pocket clicker with your letters, round real keyboard switches.", "make-clicker.jpg"),
            new(GeneratorKind.Mouthpiece, "Mouthpieces", "For sax, trumpet, horn, trombone and tuba. Start from a common size.", "make-mouthpiece.jpg"),
        ]),
        new("Organizing", [
            new(GeneratorKind.Gridfinity, "Gridfinity", "Bins that stack and stand in a baseplate, in any size.", "make-gridfinity.jpg"),
            new(GeneratorKind.ToolTray, "Tool holder", "A bin with a pocket in your tool's shape, from a photo of it on paper.", "make-tool.jpg"),
            new(GeneratorKind.Drawer, "Drawer tray", "Trays cut to fill your drawer, with compartments of any size.", "make-drawer.jpg"),
            new(GeneratorKind.Box, "Box with lid", "Framed panels, your label and compartments. The lid drops in, slides or snaps shut.", "make-box.jpg"),
            new(GeneratorKind.Jar, "Screw-top jar", "A finish all the way round, a label, and a lid that screws on.", "make-jar.jpg"),
            new(GeneratorKind.Spool, "Spool helps", "A clip for the filament's end, or an adapter for a spool's hole.", "make-spool.jpg"),
        ]),
        new("Around the house", [
            new(GeneratorKind.PhoneStand, "Phone stand", "Pick your phone and a style: a folded sheet, honeycomb, gears or an anvil, with room for a pop socket.", "make-phone.jpg"),
            new(GeneratorKind.ShelfLegs, "Monitor riser", "Legs that any board slides through: a riser for a monitor, or a small shelf.", "make-riser.jpg"),
            new(GeneratorKind.Vase, "Vase or planter", "Knitted, woven, studded, leaves, flames and more. Planters get their own tray.", "make-vase.jpg"),
            new(GeneratorKind.Hook, "Hook or bracket", "Wall hooks, and shelf brackets in wrought iron scrolls or honeycomb.", "make-hook.jpg"),
            new(GeneratorKind.Handle, "Drawer handle", "28 pulls and knobs that screw on, at your holes' spacing.", "make-handle.jpg"),
        ]),
        new("Parts", [
            new(GeneratorKind.Fasteners, "Bolts and nuts", "Metric bolts, nuts and washers, M3 to M20, with five kinds of head.", "make-bolts.jpg"),
            new(GeneratorKind.Gear, "Gears", "Straight, helical or herringbone teeth, and a gear that meshes.", "make-gear.jpg"),
            new(GeneratorKind.Bearing, "Bearing", "A roller bearing that prints in one piece, ready to turn.", "make-bearing.jpg"),
        ]),
        new("Maps", [
            new(GeneratorKind.Map, "Map", "Any place on Earth: hills, buildings, streets, water and trails in color.", "make-map.jpg"),
        ]),
        new("Photos", [
            new(GeneratorKind.Painting, "Filament painting", "A photo in thin layers of color, printed flat from 2 to 4 filaments.", "make-painting.jpg"),
            new(GeneratorKind.Lithophane, "Lithophane", "A photo that glows with light behind it: a panel, a lamp, a ball, a column, a box or a heart.", "make-light.jpg"),
            new(GeneratorKind.ColorPhoto, "Color photo", "A photo in full color on a flat panel, from white, cyan, magenta and yellow.", "make-colorphoto.jpg"),
            new(GeneratorKind.ColorLithophane, "Color lithophane", "A lithophane in full color that glows with a light behind it.", "make-colorlitho.jpg"),
            new(GeneratorKind.PhotoWall, "Photo wall", "A photo in big dots, on tiles that lock together on your wall.", "make-photowall.jpg"),
            new(GeneratorKind.ColorCard, "Color calibration", "Print a card, take a photo of it, and your color photos and lithophanes come out true.", "make-colorcard.jpg"),
            .. FeatureSwitch.PhotoToModel ? new Make[] { new(GeneratorKind.Photo, "Photo to model", "A model of a photo, changed the way you ask.", "make-photo.jpg") } : [],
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
