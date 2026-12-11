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
    static readonly (GeneratorKind Kind, string Title, string About, string Picture)[] Makes =
    [
        (GeneratorKind.NamePlate, "Name plate", "Raised words and a border on a plate that stands up.", "make-nameplate.jpg"),
        (GeneratorKind.Box, "Box with lid", "A box and its lid, with a hinge if you want one.", "make-box.jpg"),
        (GeneratorKind.Keyring, "Keyring", "A rounded tag with a loop, and raised words.", "make-keyring.jpg"),
        (GeneratorKind.CookieCutter, "Cookie cutter", "Round, heart or star, with a wide lip to press.", "make-cutter.jpg"),
        (GeneratorKind.Words, "Words on a model", "Raised words on the top or the front of your own STL.", "make-words.jpg"),
        (GeneratorKind.Lithophane, "Lithophane", "A photo as a thin panel that glows when you hold it to a lamp.", "make-light.jpg"),
        (GeneratorKind.Photo, "Photo to model", "A model of a photo, changed the way you ask.", "make-photo.jpg"),
    ];

    public MakeWindow()
    {
        InitializeComponent();
        foreach (var make in Makes) Cards.Children.Add(Card(make));
    }

    Border Card((GeneratorKind Kind, string Title, string About, string Picture) make)
    {
        var panel = new StackPanel();
        // The picture is the card's background, so the border's rounded corners clip it.
        panel.Children.Add(new Border
        {
            Height = 126, CornerRadius = new CornerRadius(8), Margin = new Thickness(0, 0, 0, 10),
            Background = new ImageBrush(new BitmapImage(new Uri($"pack://application:,,,/Assets/{make.Picture}"))) { Stretch = Stretch.UniformToFill },
        });
        panel.Children.Add(new TextBlock { Text = make.Title, FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock
        {
            Text = make.About, Style = (Style)FindResource("Caption"), TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 5, 0, 12), MinHeight = 32,
        });
        var go = new Button
        {
            Content = "Make…", Padding = new Thickness(14, 5, 14, 5),
            HorizontalAlignment = HorizontalAlignment.Left, ToolTip = $"Open {make.Title}",
        };
        // Owned by the main window, not by this one: closing the picker must not close the make window.
        go.Click += (_, _) => new GeneratorWindow(make.Kind) { Owner = Owner ?? this }.Show();
        panel.Children.Add(go);
        return new Border { Style = (Style)FindResource("Card"), Width = 238, Child = panel };
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
