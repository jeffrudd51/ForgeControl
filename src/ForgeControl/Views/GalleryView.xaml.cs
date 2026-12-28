using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using ForgeControl.ViewModels;

namespace ForgeControl.Views;

/// <summary>Library cards: a folder (a collection) or a project.</summary>
public sealed class LibraryTemplateSelector : DataTemplateSelector
{
    public DataTemplate? Project { get; set; }
    public DataTemplate? Folder { get; set; }
    public override DataTemplate? SelectTemplate(object item, DependencyObject container) =>
        item is GalleryView.FolderCard ? Folder : Project;
}

/// <summary>The Gallery: every saved project as a card (slicer preview, name, how often printed). Click to print again.</summary>
public partial class GalleryView : UserControl
{
    public sealed class Card : ObservableObject
    {
        public required ProjectInfo Project { get; init; }
        public string Number => $"#{Project.Number}";
        public string Name => Project.Name.Length > 0 ? Project.Name : Project.FolderName;
        public string FolderName => Project.FolderName;
        public bool IsMulti => Project.Plates.Count > 1;
        public string Sub { get; init; } = "";
        public List<Brush> Dots { get; init; } = new();
        /// <summary>Client: this card comes from the server (changes go through it).</summary>
        public HubProject? Remote { get; init; }
        public bool CanEdit => Remote == null;
        /// <summary>Its folder is on this PC (a client's projects are on the server, out of reach).</summary>
        public Visibility FolderVisibility => Remote == null ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>A single-plate project that printed before. (Several plates: each has its own, in the project.)</summary>
        public Visibility AgainVisibility => Project.Plates.Count == 1 && Project.WasPrinted(0) ? Visibility.Visible : Visibility.Collapsed;
        public Visibility FixVisibility => Project.ToFix != null ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>Its rating (stars of its latest rated print), shown on the card when there is one.</summary>
        public string RatingText => new string('★', Project.Rating);
        public Visibility RatingVisibility => Project.Rating > 0 ? Visibility.Visible : Visibility.Collapsed;
        /// <summary>Settings were kept after a good print of one of its plates: a click opens the print window with them.</summary>
        public bool HasKept => Project.Plates.Any(pl => pl.LastPrint != null);
        public string Tip => !HasKept ? "Open it in the slicer (right-click for more)"
                           : IsMulti ? "Its plates, with the settings you kept: pick the printer (right-click → Open in ForgeControl Slicer to change them)"
                           : "Print it with the settings you kept: pick the printer (right-click → Open in ForgeControl Slicer to change them)";
        ImageSource? _cover;
        public ImageSource? Cover { get => _cover; set => Set(ref _cover, value); }
        bool _selected;
        /// <summary>Ticked in select mode (for putting several in a collection at once).</summary>
        public bool IsSelected { get => _selected; set => Set(ref _selected, value); }
    }

    /// <summary>A collection shown as a folder: its name, how many projects, and the first four projects' pictures.</summary>
    public sealed class FolderCard
    {
        public required string Name { get; init; }
        public required List<Card> Projects { get; init; }
        public List<Card> Preview => Projects.Take(4).ToList();
        public string Sub => Projects.Count == 1 ? "1 project" : $"{Projects.Count} projects";
    }

    /// <summary>"#15, 2 plates, none printed": its number, then the rest.</summary>
    static string Said(ProjectInfo p, string sub)
    {
        var s = sub.Replace(" · ", ", ").Replace($", {DateTime.Now.Year}", "").Replace(", 0 printed", ", none printed");
        return $"#{p.Number}" + (s.Length > 0 ? ", " + char.ToLowerInvariant(s[0]) + s[1..] : "");
    }

    static Brush Dot(FilamentInfo f) => (Brush?)Colors2.FromHex(f.Color) ?? Colors2.Gray;

    List<Card> _all = new();

    public GalleryView()
    {
        InitializeComponent();
        BarFit.Attach(ToolBar, ToolBarButtons, 580, Dock.Top);
        ToolBar.SizeChanged += (_, e) => (CollectionBox.Width, SortBox.Width) = e.NewSize.Width < 560 ? (130, 130) : (180, 160);
        ToolBar.SizeChanged += (_, e) => PageTitle.Visibility = e.NewSize.Width < 1240 ? Visibility.Collapsed : Visibility.Visible;
        DownloadWatcher.Pending.CollectionChanged += (_, _) => ShowDownload();
        ShowDownload();
    }

    // ---- new downloads -----------------------------------------------------------------------------

    bool _preparing;

    /// <summary>The bar at the top: the oldest new download not dealt with yet.</summary>
    void ShowDownload()
    {
        if (_preparing) return;
        var file = DownloadWatcher.Pending.FirstOrDefault();
        DownloadBar.Visibility = file == null ? Visibility.Collapsed : Visibility.Visible;
        if (file == null) return;
        var more = DownloadWatcher.Pending.Count - 1;
        DownloadTitle.Text = $"New download: {Path.GetFileName(file)}";
        DownloadDetail.Text = (file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase)
                                  ? "Add it to the Library: the projects or models in it are converted for the U1."
                                  : "Add it to the Library, converted for the U1.")
                              + (more > 0 ? $"  {more} more after this one." : "");
        DownloadAddButton.IsEnabled = DownloadSkipButton.IsEnabled = true;
    }

    async void DownloadAdd_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadWatcher.Pending.FirstOrDefault() is not { } file) return;
        _preparing = true;
        DownloadAddButton.IsEnabled = DownloadSkipButton.IsEnabled = false;
        try
        {
            if (!File.Exists(file)) throw new FileNotFoundException("It's no longer in your Downloads folder.");
            var ready = await DownloadImport.PrepareAsync(file, new Progress<string>(s => DownloadDetail.Text = s));
            _preparing = false;
            DownloadWatcher.Done(file);
            ImportWindow.Open(Window.GetWindow(this), ready.Files);
        }
        catch (Exception ex)
        {
            _preparing = false;
            DownloadDetail.Text = $"Couldn't add it: {PlainError.Text(ex)}";
            DownloadAddButton.IsEnabled = DownloadSkipButton.IsEnabled = true;
            Log.Warn($"Adding download {Path.GetFileName(file)}: {ex.Message}");
        }
    }

    void DownloadSkip_Click(object sender, RoutedEventArgs e)
    {
        if (DownloadWatcher.Pending.FirstOrDefault() is { } file) DownloadWatcher.Done(file);
    }

    void FindModels_Click(object sender, RoutedEventArgs e) => DropDown(FindButton);

    /// <summary>Files or a folder: Windows has a picker for each, and none for both.</summary>
    void Import_Click(object sender, RoutedEventArgs e) => DropDown(ImportButton);

    static void DropDown(Button button)
    {
        if (button.ContextMenu is not { } menu) return;
        menu.PlacementTarget = button;
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    /// <summary>The site in the person's own browser: what they download lands in Downloads, and the bar offers it.</summary>
    void Site_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { Tag: string url }) return;
        try { Process.Start(new ProcessStartInfo(url) { UseShellExecute = true }); }
        catch (Exception ex) { CountText.Text = "Couldn't open the browser: " + PlainError.Text(ex); }
    }

    /// <summary>By project number (1, 2, 3 …), or by rating (best first / lowest first; unrated cards last).</summary>
    static IEnumerable<Card> Sorted(IEnumerable<Card> cards) => App.Settings.GallerySort switch
    {
        "rating" => cards.OrderByDescending(c => c.Project.Rating > 0 ? c.Project.Rating : -1).ThenBy(c => c.Project.Number),
        "rating-asc" => cards.OrderBy(c => c.Project.Rating > 0 ? c.Project.Rating : 99).ThenBy(c => c.Project.Number),
        _ => cards.OrderBy(c => c.Project.Number),
    };

    bool _fillingSort;

    /// <summary>The sort picker: By number (the default), or by rating.</summary>
    void FillSort()
    {
        if (SortBox.Items.Count == 0)
        {
            _fillingSort = true;
            foreach (var (key, label) in new[] { ("number", "By number"), ("rating", "Rating: best first"), ("rating-asc", "Rating: lowest first") })
            {
                var item = new ComboBoxItem { Content = label, Tag = key };
                System.Windows.Automation.AutomationProperties.SetName(item, label);
                SortBox.Items.Add(item);
            }
            _fillingSort = false;
        }
        var current = App.Settings.GallerySort is "rating" or "rating-asc" ? App.Settings.GallerySort : "number";
        if ((SortBox.SelectedItem as ComboBoxItem)?.Tag as string == current) return;
        _fillingSort = true;
        SortBox.SelectedItem = SortBox.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == current) ?? SortBox.Items[0];
        _fillingSort = false;
    }

    void Sort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingSort || !IsInitialized || SortBox.SelectedItem is not ComboBoxItem { Tag: string key } || key == App.Settings.GallerySort) return;
        App.Settings.GallerySort = key;
        App.Settings.Save();
        Show();
    }

    public async void Reload()
    {
        if (App.Settings.IsClient) { await ReloadFromHub(); return; }
        var root = App.Settings.ProjectsFolder;
        if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
        {
            _all = new();
            Show();
            EmptyText.Text = "No Projects folder chosen yet. Pick one in ⚙ Settings → Library.";
            return;
        }

        var projects = await Task.Run(() => ProjectStore.List(root));
        _all = projects.Select(p => new Card
        {
            Project = p,
            Sub = Said(p, Subtitle(p)),
            Dots = FilamentCheck.Union(p.Plates).Select(Dot).ToList(),
        }).ToList();
        Show();

        // Pictures load in the background (the folder may be on a slow or network drive).
        foreach (var c in _all)
        {
            var path = c.Project.CoverPath;
            c.Cover = await Task.Run(() => LoadCover(path));
        }
    }

    /// <summary>Client: the Gallery as the hub has it. Pictures are cached on this PC.</summary>
    async Task ReloadFromHub()
    {
        var hub = App.Settings.HubName ?? "the server";
        List<HubProject> remote;
        try { remote = await HubClient.ProjectsAsync(); }
        catch (Exception e)
        {
            _all = new();
            Show();
            EmptyText.Text = $"Can't show the Library from {hub}.\n{PlainError.Text(e)}";
            EmptyText.Visibility = Visibility.Visible;
            return;
        }
        _all = remote.Select(h =>
        {
            var p = h.Project;
            p.Folder = HubClient.CacheFolder(h.Folder);
            return new Card
            {
                Project = p, Remote = h,
                Sub = Said(p, Subtitle(p, h.Printing)),
                Dots = FilamentCheck.Union(p.Plates).Select(Dot).ToList(),
            };
        }).ToList();
        Show();
        foreach (var c in _all)
        {
            var path = await HubClient.CoverAsync(c.Remote!);
            if (path != null) c.Cover = await Task.Run(() => LoadCover(path));
        }
    }

    static string Subtitle(ProjectInfo p, int? printingOnHub = null)
    {
        if (p.Plates.Count == 0) return "No plates yet";
        if (p.Plates.Count > 1)
        {
            var printing = printingOnHub ?? PlateRuns.Load(p.Folder)?.Plates.Count(x => x.Status == "printing") ?? 0;
            return $"{p.Plates.Count} plates · {p.PrintedPlates} printed" + (printing > 0 ? $" · {printing} printing" : "");
        }
        var last = p.History.OrderByDescending(h => h.Date).FirstOrDefault();
        if (last == null) return $"Saved {p.Created:MMM d, yyyy}";
        var times = p.History.Count == 1 ? "Printed once" : $"Printed {p.History.Count}×";
        return $"{times} · last {last.Date:MMM d} on {App.Settings.CurrentPrinterName(last.Printer)}";
    }

    static ImageSource? LoadCover(string path)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = new MemoryStream(File.ReadAllBytes(path));
            img.DecodePixelWidth = 400;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch { return null; }
    }

    // ---- collections --------------------------------------------------------------------------

    sealed record CollectionChoice(string? Name, string Label) { public override string ToString() => Label; }
    string _collectionsKey = "";
    bool _fillingCollections;

    /// <summary>Every collection a project is in, by name.</summary>
    List<string> AllCollections() => _all.SelectMany(c => c.Project.Collections)
        .Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList();

    /// <summary>The collection picker: All projects, then each collection with how many projects are in it.</summary>
    void FillCollections()
    {
        var items = new List<CollectionChoice> { new(null, "All projects") };
        items.AddRange(AllCollections().Select(n =>
            new CollectionChoice(n, $"{n} ({_all.Count(c => c.Project.Collections.Contains(n, StringComparer.OrdinalIgnoreCase))})")));
        var key = string.Join("|", items.Select(i => i.Label)) + "#" + App.Settings.LibraryCollection;
        if (key == _collectionsKey) return;
        _collectionsKey = key;
        _fillingCollections = true;
        CollectionBox.DisplayMemberPath = nameof(CollectionChoice.Label);
        CollectionBox.ItemsSource = items;
        var chosen = items.FirstOrDefault(i => i.Name != null && string.Equals(i.Name, App.Settings.LibraryCollection, StringComparison.OrdinalIgnoreCase));
        CollectionBox.SelectedItem = chosen ?? items[0];
        // The chosen collection has no projects left: back to all of them (only once the Library has loaded).
        if (chosen == null && App.Settings.LibraryCollection != null && _all.Count > 0) { App.Settings.LibraryCollection = null; App.Settings.Save(); }
        CollectionBox.Visibility = items.Count > 1 || App.Settings.LibraryCollection != null ? Visibility.Visible : Visibility.Collapsed;
        _fillingCollections = false;
    }

    void Collection_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (_fillingCollections || !IsInitialized || CollectionBox.SelectedItem is not CollectionChoice choice) return;
        App.Settings.LibraryCollection = choice.Name;
        App.Settings.Save();
        Show();
    }

    /// <summary>Right-click → Collections: tick the ones it's in, or start a new one.</summary>
    void Collections_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not MenuItem { DataContext: Card c } menu || e.OriginalSource != menu) return;
        menu.Items.Clear();
        foreach (var name in AllCollections())
        {
            var item = new MenuItem
            {
                Header = new TextBlock { Text = name }, IsCheckable = true,
                IsChecked = c.Project.Collections.Contains(name, StringComparer.OrdinalIgnoreCase),
            };
            item.Click += async (_, _) =>
            {
                var list = c.Project.Collections.Where(x => !string.Equals(x, name, StringComparison.OrdinalIgnoreCase)).ToList();
                if (item.IsChecked) list.Add(name);
                await SetCollectionsAsync(c, list);
            };
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var add = new MenuItem { Header = "New collection…" };
        add.Click += async (_, _) =>
        {
            var name = Prompt.Ask(Window.GetWindow(this), "New collection", $"Put #{c.Project.Number} {c.Name} in a new collection called:", "");
            if (string.IsNullOrWhiteSpace(name)) return;
            await SetCollectionsAsync(c, c.Project.Collections.Append(name.Trim()).ToList());
        };
        menu.Items.Add(add);
    }

    // ---- several at once -------------------------------------------------------------------------

    List<Card> Selected => _all.Where(c => c.IsSelected).ToList();

    void Select_Changed(object sender, RoutedEventArgs e)
    {
        if (SelectToggle.IsChecked != true) foreach (var c in _all) c.IsSelected = false;
        ShowSelection();
    }

    void ShowSelection()
    {
        var on = SelectToggle.IsChecked == true;
        SelectBar.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        var n = Selected.Count;
        SelectText.Text = n == 0 ? "Click projects to tick them (Ctrl+click works any time)." : n == 1 ? "1 project ticked" : $"{n} projects ticked";
        AddToCollectionButton.IsEnabled = RemoveFromCollectionButton.IsEnabled = n > 0;
    }

    void SelectAll_Click(object sender, RoutedEventArgs e)
    {
        // Every project on screen (inside a folder's view, or the loose ones in All projects).
        foreach (var c in (Cards.ItemsSource as IEnumerable<object> ?? Array.Empty<object>()).OfType<Card>()) c.IsSelected = true;
        ShowSelection();
    }

    void SelectDone_Click(object sender, RoutedEventArgs e) => SelectToggle.IsChecked = false;

    void SelectNone_Click(object sender, RoutedEventArgs e)
    {
        foreach (var c in _all) c.IsSelected = false;
        ShowSelection();
    }

    void AddToCollection_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = AddToCollectionButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var name in AllCollections())
        {
            var item = new MenuItem { Header = new TextBlock { Text = name } };
            item.Click += async (_, _) => await ChangeSelectedAsync(name, add: true);
            menu.Items.Add(item);
        }
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var make = new MenuItem { Header = "New collection…" };
        make.Click += async (_, _) =>
        {
            var n = Selected.Count;
            var name = Prompt.Ask(Window.GetWindow(this), "New collection", $"Put the {n} ticked project{(n == 1 ? "" : "s")} in a new collection called:", "");
            if (!string.IsNullOrWhiteSpace(name)) await ChangeSelectedAsync(name.Trim(), add: true);
        };
        menu.Items.Add(make);
        menu.IsOpen = true;
    }

    void RemoveFromCollection_Click(object sender, RoutedEventArgs e)
    {
        var menu = new ContextMenu { PlacementTarget = RemoveFromCollectionButton, Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom };
        foreach (var name in Selected.SelectMany(c => c.Project.Collections).Distinct(StringComparer.OrdinalIgnoreCase)
                                     .OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
        {
            var item = new MenuItem { Header = new TextBlock { Text = name } };
            item.Click += async (_, _) => await ChangeSelectedAsync(name, add: false);
            menu.Items.Add(item);
        }
        if (menu.Items.Count == 0) menu.Items.Add(new MenuItem { Header = "None of them is in a collection", IsEnabled = false });
        menu.IsOpen = true;
    }

    /// <summary>Puts every ticked project in a collection (or takes them out), one after another, then says how it went.</summary>
    async Task ChangeSelectedAsync(string name, bool add)
    {
        var cards = Selected;
        var done = 0;
        var failed = new List<string>();
        AddToCollectionButton.IsEnabled = RemoveFromCollectionButton.IsEnabled = false;
        foreach (var c in cards)
        {
            var list = c.Project.Collections.Where(x => !string.Equals(x, name, StringComparison.OrdinalIgnoreCase)).ToList();
            if (add) list.Add(name);
            list = ProjectStore.CleanCollections(list);
            if (list.SequenceEqual(c.Project.Collections)) { done++; continue; }
            SelectText.Text = $"{(add ? "Adding to" : "Taking out of")} {name}… {done + 1} of {cards.Count}";
            try
            {
                if (c.Remote != null) await HubClient.SetCollectionsAsync(c.Remote.Folder, list);
                else await Task.Run(() => ProjectStore.SetCollections(c.Project.Folder, list));
                c.Project.Collections = list;
                done++;
            }
            catch (Exception ex)
            {
                failed.Add($"#{c.Project.Number}");
                Log.Warn($"Library: couldn't change #{c.Project.Number}'s collections", ex);
            }
        }
        foreach (var c in _all) c.IsSelected = false;
        Show();
        ShowSelection();
        SelectText.Text = $"{done} project{(done == 1 ? "" : "s")} {(add ? "added to" : "taken out of")} {name}." +
                          (failed.Count > 0 ? $" Couldn't change {string.Join(", ", failed)}." : "");
    }

    async Task SetCollectionsAsync(Card c, List<string> list)
    {
        list = ProjectStore.CleanCollections(list);
        try
        {
            if (c.Remote != null) await HubClient.SetCollectionsAsync(c.Remote.Folder, list);
            else await Task.Run(() => ProjectStore.SetCollections(c.Project.Folder, list));
            c.Project.Collections = list;
            Show();
        }
        catch (Exception ex) { CountText.Text = "Couldn't change its collections: " + PlainError.Text(ex); }
    }

    void Show()
    {
        FillCollections();
        FillSort();
        var q = SearchBox.Text.Trim();
        var collection = App.Settings.LibraryCollection;
        var inFolder = collection != null && CollectionBox.SelectedItem is CollectionChoice { Name: not null };
        BackButton.Visibility = inFolder ? Visibility.Visible : Visibility.Collapsed;
        var inCollection = !inFolder ? _all
            : _all.Where(c => c.Project.Collections.Contains(collection!, StringComparer.OrdinalIgnoreCase)).ToList();
        var shown = q.Length == 0 ? inCollection
            : inCollection.Where(c => c.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || c.FolderName.Contains(q, StringComparison.OrdinalIgnoreCase)
                              || c.Project.Collections.Any(x => x.Contains(q, StringComparison.OrdinalIgnoreCase))
                              || c.Project.Plates.Any(pl => pl.Filaments.Any(f =>
                                     f.Name.Contains(q, StringComparison.OrdinalIgnoreCase) || f.Type.Contains(q, StringComparison.OrdinalIgnoreCase))))
                    .ToList();
        shown = Sorted(shown).ToList();
        if (q.Length == 0 && !inFolder)
        {
            // All projects: the collections first, as folders A–Z, then the projects that aren't in one.
            var folders = AllCollections().Select(n => new FolderCard
            {
                Name = n,
                Projects = shown.Where(c => c.Project.Collections.Contains(n, StringComparer.OrdinalIgnoreCase)).ToList(),
            }).Where(f => f.Projects.Count > 0);
            Cards.ItemsSource = folders.Cast<object>().Concat(shown.Where(c => c.Project.Collections.Count == 0)).ToList();
        }
        else Cards.ItemsSource = shown;
        SearchHint.Visibility = q.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        // Folder only where the Library is on this PC (or a share it reaches): a client's is on the server.
        var root = App.Settings.ProjectsFolder;
        FolderButton.Visibility = !App.Settings.IsClient && !string.IsNullOrEmpty(root) && Directory.Exists(root) ? Visibility.Visible : Visibility.Collapsed;
        var filtered = q.Length > 0 || inCollection.Count != _all.Count;
        // The total sits in the search box's hint; a search or a collection shows how many of them match.
        SearchHint.Text = _all.Count == 0 ? "Search prints" : $"Search {_all.Count} saved print{(_all.Count == 1 ? "" : "s")}";
        CountText.Text = filtered && _all.Count > 0 ? $"{shown.Count} of {_all.Count}" : "";
        EmptyText.Text = _all.Count == 0 ? "No saved prints yet.\nWhen a print finishes, choose Save to Library and it shows up here.\nNew project adds one now from your sliced files or models."
                       : shown.Count == 0 ? "Nothing matches that search." : "";
        EmptyText.Visibility = EmptyText.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void Search_Changed(object sender, TextChangedEventArgs e) => Show();

    /// <summary>A folder card: show that collection (the collection picker follows).</summary>
    void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: FolderCard f }) return;
        OpenCollection(f.Name);
    }

    void Back_Click(object sender, RoutedEventArgs e) => OpenCollection(null);

    void OpenCollection(string? name)
    {
        App.Settings.LibraryCollection = name;
        App.Settings.Save();
        Show();
        Scroller.ScrollToTop();
    }

    void NewProject_Click(object sender, RoutedEventArgs e)
    {
        var owner = Window.GetWindow(this);
        if (ImportWindow.PickFiles(owner, shared: true) is not { Count: > 0 } files) return;
        // Shared ForgeControl projects come in as they are; anything else goes through the import window.
        var shared = files.Where(f => f.EndsWith(ProjectShare.Extension, StringComparison.OrdinalIgnoreCase)).ToList();
        var rest = files.Except(shared).ToList();
        if (shared.Count > 0) _ = ImportSharedAsync(shared);
        if (rest.Count > 0) ImportWindow.Open(owner, rest);
    }

    /// <summary>Each shared file becomes a new project (on the server, from a client). Progress and the outcome in the status line.</summary>
    async Task ImportSharedAsync(List<string> files)
    {
        var done = new List<string>();
        foreach (var f in files)
        {
            CountText.Text = $"Importing {Path.GetFileName(f)}…";
            try
            {
                if (App.Settings.IsClient) done.Add((await HubClient.ImportSharedAsync(f)).Message);
                else
                {
                    var root = App.Settings.ProjectsFolder;
                    if (string.IsNullOrEmpty(root)) throw new InvalidOperationException("Choose a Library folder in Settings first.");
                    var p = await Task.Run(() => ProjectShare.Import(root, f));
                    done.Add($"Imported as #{p.Number} {p.Title}.");
                }
            }
            catch (Exception ex) { done.Add($"Couldn't import {Path.GetFileName(f)}: {PlainError.Text(ex)}"); }
        }
        Reload();
        CountText.Text = string.Join("  ", done);
    }

    /// <summary>Right-click → Share picture…: one PNG of a print (the plate of its latest print, or the first), to copy or save.</summary>
    async void SharePicture_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        var p = c.Project;
        byte[]? modelPicture = null;
        try
        {
            if (c.Remote != null)
            {
                var cover = await HubClient.CoverAsync(c.Remote);
                if (cover != null && File.Exists(cover)) modelPicture = await File.ReadAllBytesAsync(cover);
            }
        }
        catch { }
        var plate = p.History.Count > 0 && p.History.OrderByDescending(h => h.Date).First().Plate is var hp && hp >= 0 && hp < p.Plates.Count ? hp : 0;
        SharePictureWindow.Open(Window.GetWindow(this), p, plate, SharePictureWindow.PhotoOf(p, plate), modelPicture);
    }

    async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        await ExportAsync(Window.GetWindow(this), c.Project, null, c.Remote?.Folder, s => CountText.Text = s);
    }

    /// <summary>
    /// Export… (a project) and Export plate… (one plate): asks where to save, then writes the shared file (from a
    /// client, the server makes it). Says how it went through <paramref name="status"/>.
    /// </summary>
    public static async Task ExportAsync(Window owner, ProjectInfo project, int? plate, string? remoteFolder, Action<string> status)
    {
        var dlg = new Microsoft.Win32.SaveFileDialog
        {
            Title = plate == null ? "Export project" : "Export plate",
            FileName = ProjectShare.FileName(project, plate),
            Filter = $"ForgeControl project (*{ProjectShare.Extension})|*{ProjectShare.Extension}",
            DefaultExt = ProjectShare.Extension,
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
        };
        if (dlg.ShowDialog(owner) != true) return;
        status($"Exporting {Path.GetFileName(dlg.FileName)}…");
        try
        {
            if (remoteFolder != null) await HubClient.ExportAsync(remoteFolder, plate, dlg.FileName);
            else await Task.Run(() => ProjectShare.Export(project, plate, dlg.FileName));
            var mb = new FileInfo(dlg.FileName).Length / 1048576.0;
            status($"Exported to {dlg.FileName} ({(mb < 1 ? "under 1" : mb.ToString("0"))} MB). Import it with New project on any ForgeControl.");
        }
        catch (Exception ex) { status("Couldn't export it: " + PlainError.Text(ex)); }
    }
    void ImportFolder_Click(object sender, RoutedEventArgs e) => BulkConvertWindow.PickFolder(Window.GetWindow(this));
    void Refresh_Click(object sender, RoutedEventArgs e) => Reload();

    void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        var root = App.Settings.ProjectsFolder;
        if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{root}\"") { UseShellExecute = true });
    }

    async void Rename_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        var owner = Window.GetWindow(this);
        var name = Prompt.Ask(owner, "Rename", $"Library name for #{c.Project.Number}:", c.Name, NameCleaner.Clean(c.Name));
        if (name == null || name == c.Name) return;
        try
        {
            if (c.Remote != null) await HubClient.RenameAsync(c.Remote.Folder, name);
            else ProjectStore.Rename(c.Project, name);
        }
        catch (Exception ex) { Ask.Show(owner, "Couldn't rename it: " + PlainError.Text(ex), "Rename", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Reload();
    }

    /// <summary>"Move to #…": the project takes that number and the ones between shift by one.</summary>
    async void MoveTo_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        var owner = Window.GetWindow(this);
        var max = _all.Count == 0 ? c.Project.Number : _all.Max(x => x.Project.Number);
        var answer = Prompt.Ask(owner, "Move to #…",
            $"#{c.Project.Number} {c.Name} becomes number (1–{max}). The projects between move up or down by one:",
            c.Project.Number.ToString());
        if (answer == null || !int.TryParse(answer.Trim().TrimStart('#'), out var number)) return;
        number = Math.Clamp(number, 1, max);   // past the end means last
        if (number == c.Project.Number) return;
        try
        {
            if (c.Remote != null)
            {
                await HubClient.MoveProjectAsync(c.Remote.Folder, number);
                ProjectWindow.CloseAll();   // their folder names changed on the server
            }
            else
            {
                var moved = await Task.Run(() => ProjectStore.MoveTo(App.Settings.ProjectsFolder!, c.Project.Folder, number));
                ProjectWindow.CloseFor(moved.Select(m => m.From));
            }
        }
        catch (Exception ex) { Ask.Show(owner, "Couldn't move it: " + PlainError.Text(ex), "Move to #", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Reload();
    }

    /// <summary>Opens the project's slicer file (model\*.3mf) in the slicer on this PC; from a client, a copy downloaded from the server.</summary>
    async void OpenInSlicer_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Card c }) await OpenInSlicerAsync(c);
    }

    /// <summary>Opens the card's slicer project in the slicer. False when it has none (the status line says so).</summary>
    async Task<bool> OpenInSlicerAsync(Card c)
    {
        var owner = Window.GetWindow(this);
        string? file;
        try
        {
            if (c.Remote != null)
            {
                CountText.Text = $"Getting the {SlicerProfiles.SlicerName} project from {App.Settings.HubName ?? "the server"}…";
                file = await HubClient.DownloadSlicerProjectAsync(c.Remote.Folder);
            }
            else if (ProjectStore.SlicerProjectFile(c.Project) is { } original)
            {
                // The slicer works on a copy; its saves go back into the project (old one kept in model\backup).
                var dir = Path.Combine(AppSettings.LocalFolder, "slicer-edit", c.Project.FolderName);
                Directory.CreateDirectory(dir);
                file = Path.Combine(dir, Path.GetFileName(original));
                File.Copy(original, file, true);
                if (ProjectStore.HasDesignersBed(c.Project))
                {
                    var copy = file;
                    try { await Task.Run(() => ProjectConverter.UseYourBed(copy)); }
                    catch (Exception ex) { Log.Warn($"{c.Name}: couldn't set its bed type", ex); File.Copy(original, file, true); }
                }
            }
            else file = null;
        }
        catch (Exception ex)
        {
            Show();
            CountText.Text = $"Couldn't open it in {SlicerProfiles.SlicerName}: " + PlainError.Text(ex);
            return false;
        }
        Show();
        if (file == null)
        {
            // No pop-up: the status line says it (Help explains Add the slicer project…).
            CountText.Text = $"{c.Name} has no {SlicerProfiles.SlicerName} project saved with it: add one with Add {SlicerProfiles.SlicerName} project… in its Print window.";
            return false;
        }
        try
        {
            if (Environment.GetEnvironmentVariable("FORGECONTROL_TEST_NOLAUNCH") == "1") { }   // tests: everything but opening the slicer
            else if (MainWindow.TryOpenInSlicer(file)) { }                                     // the Slicer tab, when there is one
            else Process.Start(new ProcessStartInfo(file) { UseShellExecute = true });
        }
        catch (Exception ex) { Ask.Show(owner, $"Couldn't open {SlicerProfiles.SlicerName}: " + PlainError.Text(ex), $"Open in {SlicerProfiles.SlicerName}", MessageBoxButton.OK, MessageBoxImage.Warning); return false; }
        SlicerWatch.Start(file, c.Project, c.Remote?.Folder);
        // How saving works is in Settings → Help (no pop-up).
        CountText.Text = $"Opened {c.Name} in {SlicerProfiles.SlicerName}: Save puts it back into the project.";
        return true;
    }

    void Again_Click(object sender, RoutedEventArgs e)
    {
        e.Handled = true;   // the card around it is a button too
        if (sender is FrameworkElement { DataContext: Card c }) PrintAgain(c);
    }

    /// <summary>The print window with the settings it last printed with: you pick the printer, and the toolheads.</summary>
    void PrintAgain(Card c)
    {
        var p = c.Project;
        if (c.Remote != null) p.Folder = HubClient.CacheFolder(c.Remote.Folder);
        PrintProjectWindow.Open(Window.GetWindow(this)!, p, 0, ((App)Application.Current).Printers, c.Remote?.Folder, again: true);
    }

    void PrintOptions_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Card c }) OpenWindow(c);
    }

    /// <summary>The card's print window (one plate) or project window (several).</summary>
    static void OpenWindow(Card c)
    {
        if (c.Remote == null) { ((App)Application.Current).OpenGalleryPrint(c.Project); return; }
        // Client: the server prints it (re-slicing on the server when needed) and runs the plates.
        ((App)Application.Current).OpenRemoteProject(c.Remote);
    }

    /// <summary>Plates of it are printing or waiting in a queue.</summary>
    static bool Running(Card c) =>
        c.Remote != null ? c.Remote.Printing > 0 : App.Runs.RunFor(c.Project.Folder)?.Plates.Any(x => x.Status != "done") == true;

    async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        var owner = Window.GetWindow(this);
        var where = c.Remote != null ? $"on {App.Settings.HubName ?? "the server"}" : "on this PC";
        if (Ask.Show(owner, $"Delete #{c.Project.Number} {c.Name}?\n\nIts folder (gcode, pictures, {SlicerProfiles.SlicerName} project, notes and print history) goes to the Recycle Bin {where}, so it can be restored from there.",
                "Delete project", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No) != MessageBoxResult.Yes) return;
        try
        {
            if (c.Remote != null) await HubClient.DeleteProjectAsync(c.Remote.Folder);
            else
            {
                if (App.Runs.RunFor(c.Project.Folder) is { } r && r.Plates.Any(x => x.Status != "done"))
                    throw new InvalidOperationException("Plates of it are printing or waiting. Delete it when they're done.");
                ProjectStore.Delete(c.Project);
                App.Settings.Save();
            }
        }
        catch (Exception ex) { Ask.Show(owner, PlainError.Text(ex), "Delete project", MessageBoxButton.OK, MessageBoxImage.Warning); }
        Reload();
    }

    void CardFolder_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: Card { CanEdit: true } c } && Directory.Exists(c.Project.Folder))
            Process.Start(new ProcessStartInfo("explorer.exe", $"\"{c.Project.Folder}\"") { UseShellExecute = true });
    }

    async void Card_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: Card c }) return;
        // Select mode (or Ctrl+click): tick it instead of opening it.
        if (SelectToggle.IsChecked == true || Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
        {
            SelectToggle.IsChecked = true;
            c.IsSelected = !c.IsSelected;
            ShowSelection();
            return;
        }
        // Settings kept after a good print: the print window with them (pick the printer, plate, toolheads). Otherwise
        // only the slicer, never the print window: right-click → Open in slicer is the slicer way for a kept one too.
        if (c.HasKept)
        {
            if (c.AgainVisibility == Visibility.Visible) PrintAgain(c);
            else OpenWindow(c);   // several plates: its plates, each with Print again where kept
            return;
        }
        if (Running(c))
        {
            CountText.Text = $"{c.Name} is printing or waiting in the queue: see it on the Queue tab.";
            return;
        }
        if (SlicerView.SlicerExe == null)
        {
            CountText.Text = $"{SlicerProfiles.SlicerName} isn't set up on this PC, so {c.Name} can't open in it.";
            return;
        }
        await OpenInSlicerAsync(c);   // says why on the status line when it can't
    }
}
