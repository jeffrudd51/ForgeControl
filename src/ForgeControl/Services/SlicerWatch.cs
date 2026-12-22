using System.IO;
using System.Windows;
using System.Windows.Threading;
using ForgeControl.Views;

namespace ForgeControl.Services;

/// <summary>
/// After "Open in slicer": watches the folder of the file the slicer opened.
/// - Save in the slicer on a client (a downloaded copy) → the file goes back to that project on the server
///   (the previous version is kept in model\backup there). On the server / a standalone PC the slicer already saves
///   into the project itself.
/// - Save As under a new name → offers to make it a new Gallery project (it's moved out of the old project's folder).
/// </summary>
public static class SlicerWatch
{
    sealed class Watched
    {
        public required FileSystemWatcher Watcher;
        public required string Dir;
        public required ProjectInfo Project;
        public string? Remote;              // client: the project's folder on the server
        /// <summary>File name → the project it saves to (the opened one, or one made from a Save As).</summary>
        public readonly Dictionary<string, Target> Targets = new(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, DateTime> Known = new(StringComparer.OrdinalIgnoreCase);
        public DispatcherTimer? Debounce;
        public bool Busy;
    }

    /// <summary>Where a file's saves go: a project on the server (Remote) or in this PC's Gallery (Local folder).</summary>
    sealed record Target(string? Remote, string? Local, string Name);

    static readonly Dictionary<string, Watched> ByDir = new(StringComparer.OrdinalIgnoreCase);

    public static void Start(string file, ProjectInfo project, string? remote)
    {
        var dir = Path.GetDirectoryName(file)!;
        if (ByDir.TryGetValue(dir, out var w))
        {
            w.Project = project;
            w.Remote = remote;
        }
        else
        {
            var fsw = new FileSystemWatcher(dir, "*.3mf") { NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size };
            w = new Watched { Watcher = fsw, Dir = dir, Project = project, Remote = remote };
            var ww = w;
            FileSystemEventHandler h = (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => Schedule(ww));
            fsw.Changed += h;
            fsw.Created += h;
            fsw.Renamed += (_, _) => Application.Current?.Dispatcher.BeginInvoke(() => Schedule(ww));
            ByDir[dir] = w;
        }
        w.Targets[Path.GetFileName(file)] = new Target(remote, remote == null ? project.Folder : null, project.Name);
        // What's there now is known: only later saves count.
        w.Known.Clear();
        foreach (var f in Directory.EnumerateFiles(dir, "*.3mf")) w.Known[Path.GetFileName(f)] = File.GetLastWriteTimeUtc(f);
        w.Watcher.EnableRaisingEvents = true;
    }

    /// <summary>
    /// The project an opened file belongs to (its folder here, or its folder's name on the server), or null when it wasn't
    /// opened from the Library. Print in the slicer uses it, so the plate goes back into that project.
    /// </summary>
    public static (string? Remote, string? Local)? ProjectFor(string file)
    {
        try
        {
            if (file.Length == 0 || Path.GetDirectoryName(Path.GetFullPath(file)) is not { } dir) return null;
            return ByDir.TryGetValue(dir, out var w) && w.Targets.TryGetValue(Path.GetFileName(file), out var t) ? (t.Remote, t.Local) : null;
        }
        catch { return null; }
    }

    static void Schedule(Watched w)
    {
        w.Debounce ??= new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        w.Debounce.Stop();
        w.Debounce.Tick -= OnTick;
        w.Debounce.Tag = w;
        w.Debounce.Tick += OnTick;
        w.Debounce.Start();
    }

    static async void OnTick(object? sender, EventArgs e)
    {
        if (sender is not DispatcherTimer { Tag: Watched w } t) return;
        t.Stop();
        if (w.Busy) { t.Start(); return; }
        w.Busy = true;
        try { await CheckAsync(w); }
        finally { w.Busy = false; }
    }

    /// <summary>The slicer may still be writing: the file can be opened on its own once it's done.</summary>
    static bool Ready(string f)
    {
        try { using var s = new FileStream(f, FileMode.Open, FileAccess.Read, FileShare.Read); return s.Length > 0; }
        catch { return false; }
    }

    static async Task CheckAsync(Watched w)
    {
        if (!Directory.Exists(w.Dir)) return;
        foreach (var f in Directory.EnumerateFiles(w.Dir, "*.3mf").ToList())
        {
            var name = Path.GetFileName(f);
            var stamp = File.GetLastWriteTimeUtc(f);
            var known = w.Known.TryGetValue(name, out var was);
            if (known && was == stamp) continue;
            if (!Ready(f)) { Schedule(w); continue; }
            w.Known[name] = stamp;

            if (known)
            {
                // Saved again: it's a working copy, so it goes to its project (on the server, or in this PC's Gallery).
                if (!w.Targets.TryGetValue(name, out var to)) continue;
                try
                {
                    if (to.Remote != null) await HubClient.SaveSlicerProjectAsync(to.Remote, f);
                    else
                    {
                        var target = Path.Combine(to.Local!, "model", name);
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        ProjectStore.BackupModel(target);
                        File.Copy(f, target, true);
                    }
                    App.Notify("Slicer project saved", $"{name} is saved in {to.Name}" + (to.Remote != null ? $" on {App.Settings.HubName ?? "the server"}." : "."));
                }
                catch (Exception ex) { App.Notify("Slicer project not saved to the server", ex.Message); }
                continue;
            }

            // A new file next to it (Save As): a new Gallery project?
            await NewProjectAsync(w, f);
        }
    }

    static async Task NewProjectAsync(Watched w, string file)
    {
        var owner = Application.Current.MainWindow;
        var typed = Path.GetFileNameWithoutExtension(file);
        var suggestion = NameCleaner.Clean(typed);
        var name = Prompt.Ask(owner, "New Library project",
            $"You saved \"{Path.GetFileName(file)}\" in ForgeControl Slicer. Make it a new Library project? Name:", typed, suggestion);
        if (name == null || ProjectStore.SafeName(name).Length == 0) return;
        try
        {
            string made;
            if (w.Remote != null)
            {
                made = (await HubClient.ImportAsync(Array.Empty<string>(), [file], name, null, Array.Empty<string>())).Folder;
                w.Targets[Path.GetFileName(file)] = new Target(made, null, name);
            }
            else
            {
                var root = App.Settings.ProjectsFolder ?? throw new InvalidOperationException("Choose a Library folder first.");
                var p = await Task.Run(() => ProjectStore.CreateFromPlates(root, name, Array.Empty<ImportedPlate>(), [file],
                    $"Made from the slicer project {Path.GetFileName(file)}, saved from {w.Project.FolderName}."));
                made = p.FolderName;
                w.Targets[Path.GetFileName(file)] = new Target(null, p.Folder, name);
            }
            (Application.Current.MainWindow as MainWindow)?.RefreshGallery();
            App.Notify("New Library project", $"{made}: it has no plates yet. Print it from ForgeControl Slicer and save the finished print to it, or add sliced plates.");
        }
        catch (Exception ex) { Ask.Show(owner, "Couldn't make the project: " + ex.Message, "New Library project", MessageBoxButton.OK, MessageBoxImage.Warning); }
    }
}
