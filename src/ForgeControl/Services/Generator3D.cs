using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Text.Json.Nodes;

namespace ForgeControl.Services;

/// <summary>
/// The 3D generator: open AI models that turn a description into a picture (Stable Diffusion XL) and a picture into a
/// detailed mesh (Hunyuan3D-2 mini, shape only), for realistic figures that sculpting can't make. Pictures are always
/// drawn on this PC with its own NVIDIA graphics card. Models are made here too, or on a generator server (the NAS or
/// another PC with a bigger card, see <see cref="GeneratorServer"/>), which Settings chooses. Everything this PC needs
/// lives in %LOCALAPPDATA%\ForgeControl\generator.
/// </summary>
public static class Generator3D
{
    /// <summary>One per PC, shared by every profile (it's 15 GB): always under %LOCALAPPDATA%\ForgeControl.</summary>
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ForgeControl", "generator");
    static string UvFolder => Path.Combine(Folder, "uv");
    static string Venv => Path.Combine(Folder, "venv");
    static string Python => Path.Combine(Venv, "Scripts", "python.exe");
    static string Script => Path.Combine(Folder, "forge_generate.py");
    static string ReadyFile => Path.Combine(Folder, "ready.json");

    /// <summary>The graphics memory the models need (shape about 6 GB, the picture model with offloading about 7).</summary>
    public const double MinVramGb = 7.5;
    /// <summary>Free space needed to set it up (Python and PyTorch about 6 GB, the models about 12, room to unpack).</summary>
    public const double DiskGb = 30;
    const string UvZip = "https://github.com/astral-sh/uv/releases/latest/download/uv-x86_64-pc-windows-msvc.zip";
    const string TorchIndex = "https://download.pytorch.org/whl/cu128";   // CUDA 12.8: RTX 20 series up to the RTX 50 series
    const string Hunyuan = "https://github.com/Tencent-Hunyuan/Hunyuan3D-2/archive/refs/heads/main.zip";
    static readonly string[] Packages =
    [
        "diffusers", "transformers>=4.48,<5", "accelerate", "safetensors", "huggingface_hub", "einops", "omegaconf", "tqdm",
        "opencv-python-headless", "numpy", "pillow", "scipy", "networkx", "scikit-image",
        "trimesh", "pymeshlab", "pygltflib", "xatlas", "mapbox_earcut", "fast_simplification",
        "rembg", "onnxruntime",
    ];

    /// <summary>One job on the graphics card at a time.</summary>
    static readonly SemaphoreSlim Gpu = new(1, 1);

    // ---- can this PC run it ---------------------------------------------------------------------------------------

    public sealed record Card(string Name, double VramGb);

    /// <summary>This PC's NVIDIA graphics card (the one with the most memory), or null.</summary>
    public static Card? FindCard()
    {
        try
        {
            var smi = Path.Combine(Environment.SystemDirectory, "nvidia-smi.exe");
            if (!File.Exists(smi)) return null;
            var psi = new ProcessStartInfo(smi, "--query-gpu=name,memory.total --format=csv,noheader,nounits")
            {
                RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true,
            };
            using var p = Process.Start(psi)!;
            var text = p.StandardOutput.ReadToEnd();
            p.WaitForExit(10000);
            return ParseCards(text);
        }
        catch (Exception e) { Log.Warn("3D generator: couldn't ask the graphics card", e); return null; }
    }

    /// <summary>The card with the most memory from nvidia-smi's "name, MiB" lines.</summary>
    public static Card? ParseCards(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(l => l.Split(','))
            .Where(f => f.Length >= 2 && double.TryParse(f[^1].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            .Select(f => new Card(string.Join(",", f[..^1]).Trim(), double.Parse(f[^1].Trim(), CultureInfo.InvariantCulture) / 1024))
            .OrderByDescending(c => c.VramGb).FirstOrDefault();

    /// <summary>Why this PC can't run the generator, or null when it can.</summary>
    public static string? CannotRun(Card? card)
    {
        if (card == null) return "It needs an NVIDIA graphics card, and this PC doesn't have one (or its driver isn't installed).";
        if (card.VramGb < MinVramGb)
            return $"It needs a graphics card with at least 8 GB of memory; this PC's {card.Name} has {card.VramGb:0.#} GB.";
        return null;
    }

    public static bool Ready => File.Exists(ReadyFile) && File.Exists(Python);

    // ---- setting up --------------------------------------------------------------------------------------------------

    /// <summary>The setup running now (it carries on if Settings is closed).</summary>
    public static Task? Setup { get; private set; }
    static CancellationTokenSource? _setupCancel;
    /// <summary>What the setup is doing now.</summary>
    public static event Action<string>? SetupProgress;
    public static string SetupStatus { get; private set; } = "";

    public static Task StartSetup()
    {
        if (Setup is { IsCompleted: false }) return Setup;
        _setupCancel = new CancellationTokenSource();
        return Setup = SetupAsync(_setupCancel.Token);
    }

    public static void CancelSetup() => _setupCancel?.Cancel();

    static void Status(string s)
    {
        SetupStatus = s;
        SetupProgress?.Invoke(s);
    }

    static async Task SetupAsync(CancellationToken ct)
    {
        try
        {
            if (CannotRun(FindCard()) is { } why) throw new InvalidOperationException(why);
            Directory.CreateDirectory(Folder);
            var free = new DriveInfo(Path.GetPathRoot(Folder)!).AvailableFreeSpace / 1e9;
            if (free < DiskGb && !Ready) throw new InvalidOperationException($"It needs about {DiskGb:0} GB free on this drive; there's {free:0} GB.");
            File.Delete(ReadyFile);
            Log.Info("3D generator: setting up in " + Folder);

            // 1. uv: Python and its packages, kept inside the generator's folder.
            Status("Downloading the Python installer (uv)…");
            var zip = Path.Combine(Folder, "uv.zip");
            using (var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) })
            {
                http.DefaultRequestHeaders.UserAgent.ParseAdd("ForgeControl");
                await using var s = await http.GetStreamAsync(UvZip, ct);
                await using var f = File.Create(zip);
                await s.CopyToAsync(f, ct);
            }
            if (Directory.Exists(UvFolder)) Directory.Delete(UvFolder, true);
            ZipFile.ExtractToDirectory(zip, UvFolder);
            File.Delete(zip);
            var uv = Directory.GetFiles(UvFolder, "uv.exe", SearchOption.AllDirectories).FirstOrDefault()
                     ?? throw new InvalidOperationException("The Python installer download had no uv.exe in it.");

            // 2. Python 3.11 and a private environment.
            Status("Installing Python…");
            await RunToolAsync(uv, ["python", "install", "3.11", "--no-bin", "--no-registry"], TimeSpan.FromMinutes(15), ct);
            await RunToolAsync(uv, ["venv", Venv, "--python", "3.11", "--clear"], TimeSpan.FromMinutes(5), ct);

            // 3. PyTorch for the graphics card, then the rest.
            Status("Installing PyTorch for the graphics card (about 3 GB)…");
            await RunToolAsync(uv, ["pip", "install", "--python", Python, "torch", "torchvision", "--index-url", TorchIndex], TimeSpan.FromMinutes(60), ct);
            Status("Installing the 3D tools…");
            await RunToolAsync(uv, ["pip", "install", "--python", Python, .. Packages], TimeSpan.FromMinutes(30), ct);
            await RunToolAsync(uv, ["pip", "install", "--python", Python, "--no-deps", Hunyuan], TimeSpan.FromMinutes(15), ct);

            // 4. The models (about 12 GB), and a check that PyTorch sees the card.
            Status("Downloading the AI models (about 12 GB; this takes a while)…");
            var done = await RunAsync(["download"], TimeSpan.FromHours(3), ct, offline: false);
            if (done["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException(done["error"]?.ToString() ?? "the models didn't download");

            Status("Tidying up…");
            try { await RunToolAsync(uv, ["cache", "clean"], TimeSpan.FromMinutes(5), ct); } catch (Exception e) { Log.Warn("3D generator: cache not cleaned", e); }
            File.WriteAllText(ReadyFile, new JsonObject { ["gpu"] = done["gpu"]?.ToString(), ["set_up"] = DateTime.Now.ToString("s") }.ToJsonString());
            Log.Info($"3D generator: ready ({done["gpu"]})");
            Status("Ready");
        }
        catch (OperationCanceledException) { Status("Setup stopped. Set it up again to carry on (what's downloaded is kept)."); throw; }
        catch (Exception e)
        {
            Log.Warn("3D generator: setup failed", e);
            Status("Setup failed: " + e.Message);
            throw;
        }
    }

    /// <summary>Removes the generator from this PC (Python, PyTorch and the models).</summary>
    public static void Remove()
    {
        if (Setup is { IsCompleted: false }) throw new InvalidOperationException("Stop the setup first.");
        if (Directory.Exists(Folder)) Directory.Delete(Folder, true);
        Log.Info("3D generator: removed from this PC");
    }

    // ---- running -----------------------------------------------------------------------------------------------------

    static ProcessStartInfo Start(string exe, IEnumerable<string> args, bool offline)
    {
        var psi = new ProcessStartInfo(exe)
        {
            WorkingDirectory = Folder, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        foreach (var a in args) psi.ArgumentList.Add(a);
        var models = Path.Combine(Folder, "models");
        psi.Environment["FORGE_MODELS"] = models;
        psi.Environment["HF_HOME"] = Path.Combine(models, "hf");
        psi.Environment["HY3DGEN_MODELS"] = Path.Combine(models, "hy3dgen");
        psi.Environment["U2NET_HOME"] = Path.Combine(models, "u2net");
        psi.Environment["UV_PYTHON_INSTALL_DIR"] = Path.Combine(Folder, "python");
        psi.Environment["UV_CACHE_DIR"] = Path.Combine(Folder, "uv-cache");
        psi.Environment["UV_NO_CONFIG"] = "1";
        // Keep Python inside the generator's folder: no python3.11.exe in ~\.local\bin, no Windows registry entry.
        psi.Environment["UV_PYTHON_INSTALL_BIN"] = "0";
        psi.Environment["UV_PYTHON_INSTALL_REGISTRY"] = "0";
        psi.Environment["UV_PYTHON_PREFERENCE"] = "only-managed";
        psi.Environment["PYTHONUTF8"] = "1";
        psi.Environment["PYTHONIOENCODING"] = "utf-8";
        psi.Environment["HF_HUB_DISABLE_TELEMETRY"] = "1";
        psi.Environment["HF_HUB_DISABLE_PROGRESS_BARS"] = "1";
        if (offline) psi.Environment["HF_HUB_OFFLINE"] = "1";   // made: the models are all here
        return psi;
    }

    /// <summary>Runs a setup tool; its last lines are the error when it fails.</summary>
    static async Task RunToolAsync(string exe, string[] args, TimeSpan timeout, CancellationToken ct)
    {
        var (code, _, err) = await RunProcessAsync(Start(exe, args, offline: false), timeout, ct);
        if (code != 0)
            throw new InvalidOperationException($"{Path.GetFileNameWithoutExtension(exe)} {args.FirstOrDefault()} failed: {Tail(err)}");
    }

    /// <summary>Runs forge_generate.py; its JSON answer.</summary>
    static async Task<JsonObject> RunAsync(string[] args, TimeSpan timeout, CancellationToken ct, bool offline = true)
    {
        using (var s = typeof(Generator3D).Assembly.GetManifestResourceStream("forge_generate.py")!)
        await using (var f = File.Create(Script)) await s.CopyToAsync(f, ct);
        var (_, output, err) = await RunProcessAsync(Start(Python, [Script, .. args], offline), timeout, ct);
        var last = output.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault(l => l.TrimStart().StartsWith('{'));
        if (last != null && JsonNode.Parse(last) is JsonObject answer) return answer;
        throw new InvalidOperationException("The generator stopped without an answer: " + Tail(err));
    }

    static string Tail(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                        .Where(l => !l.StartsWith("warning", StringComparison.OrdinalIgnoreCase)).TakeLast(3);
        var t = string.Join(" / ", lines);
        return t.Length > 600 ? t[^600..] : t.Length == 0 ? "no details" : t;
    }

    static async Task<(int Code, string Out, string Err)> RunProcessAsync(ProcessStartInfo psi, TimeSpan timeout, CancellationToken ct)
    {
        using var p = new Process { StartInfo = psi };
        var output = new System.Text.StringBuilder();
        var err = new System.Text.StringBuilder();
        p.OutputDataReceived += (_, e) => { if (e.Data != null) lock (output) output.AppendLine(e.Data); };
        p.ErrorDataReceived += (_, e) =>
        {
            if (e.Data == null) return;
            lock (err) err.AppendLine(e.Data);
            if (e.Data.Length is > 0 and < 200 && Setup is { IsCompleted: false }) SetupProgress?.Invoke(SetupStatus + "\n" + e.Data.Trim());
        };
        p.Start();
        Priority.Lower(p);
        p.BeginOutputReadLine();
        p.BeginErrorReadLine();
        using var timer = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timer.CancelAfter(timeout);
        try { await p.WaitForExitAsync(timer.Token); }
        catch (OperationCanceledException)
        {
            try { p.Kill(true); } catch { }
            if (ct.IsCancellationRequested) throw;
            throw new InvalidOperationException($"The generator took more than {timeout.TotalMinutes:0} minutes and was stopped.");
        }
        p.WaitForExit();
        lock (output) lock (err) return (p.ExitCode, output.ToString(), err.ToString());
    }

    static void MustBeReady()
    {
        if (Ready) return;
        throw new InvalidOperationException(CannotRun(FindCard()) is { } why
            ? "The 3D generator can't run on this PC. " + why + " Sculpt it instead."
            : "The 3D generator isn't set up on this PC. Ask the person to set it up in ⚙ Settings → Claude → 3D generator " +
              "(a one-time download of about 15 GB), or sculpt it instead.");
    }

    /// <summary>
    /// A picture of <paramref name="description"/> to make a model from. With <paramref name="from"/>, the same picture
    /// with a change: that picture starts it, and <paramref name="strength"/> (0.1 to 0.9) says how much may change.
    /// <paramref name="view"/> "back", "left" or "right" draws the same thing seen from that side, to shape and paint
    /// that side of the model from.
    /// </summary>
    public static async Task<(string Png, double Seconds)> PictureAsync(string description, string outPng, int seed, CancellationToken ct = default,
                                                                       string? from = null, double strength = 0.45, string view = "front")
    {
        MustBeReady();
        await Gpu.WaitAsync(ct);
        try
        {
            var args = new List<string> { "image", "--prompt", description, "--out", outPng, "--seed", seed.ToString(CultureInfo.InvariantCulture) };
            if (view != "front") args.AddRange(["--view", view]);
            if (from is { Length: > 0 })
                args.AddRange(["--init", from, "--strength", strength.ToString("0.00", CultureInfo.InvariantCulture)]);
            var r = await RunAsync(args.ToArray(), TimeSpan.FromMinutes(15), ct);
            if (r["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException("The picture wasn't made: " + r["error"]);
            return (outPng, r["seconds"]?.GetValue<double>() ?? 0);
        }
        finally { Gpu.Release(); }
    }

    /// <summary>A made model. <paramref name="By"/> says which generator made it; the note tells of a fallback.</summary>
    public sealed record Made(string Stl, string Cutout, int Triangles, bool Watertight, double Seconds, string By = "this PC (mini model)", string Note = "");

    /// <summary>
    /// The picture as a printable mesh, <paramref name="heightMm"/> tall, standing on a flat base. When Settings chooses
    /// the generator server, it makes the model, with <paramref name="back"/>, <paramref name="left"/> and
    /// <paramref name="right"/> too when they're given (its model with several views); if it can't, this PC does it and
    /// the answer says so. On this PC only the front picture is used.
    /// </summary>
    public static async Task<Made> ModelAsync(string picture, string outStl, double heightMm, int seed, bool high,
                                              string? back = null, string? left = null, string? right = null, CancellationToken ct = default)
    {
        if (!GeneratorServer.Chosen(App.Settings))
            return await HereAsync(picture, outStl, heightMm, seed, high, ct);
        return await GeneratorServer.MakeAsync(GeneratorServer.For(App.Settings), Ready,
            () => HereAsync(picture, outStl, heightMm, seed, high, ct),
            picture, outStl, heightMm, seed, high, back, left, right, ct);
    }

    /// <summary>The model on this PC's own graphics card.</summary>
    static async Task<Made> HereAsync(string picture, string outStl, double heightMm, int seed, bool high, CancellationToken ct)
    {
        MustBeReady();
        await Gpu.WaitAsync(ct);
        try
        {
            var r = await RunAsync(["shape", "--image", picture, "--out", outStl, "--height", heightMm.ToString(CultureInfo.InvariantCulture),
                                    "--seed", seed.ToString(CultureInfo.InvariantCulture), "--octree", high ? "380" : "256"], TimeSpan.FromMinutes(20), ct);
            if (r["ok"]?.GetValue<bool>() != true) throw new InvalidOperationException("The model wasn't made: " + r["error"]);
            return new Made(outStl, r["cutout"]?.ToString() ?? "", r["triangles"]?.GetValue<int>() ?? 0,
                            r["watertight"]?.GetValue<bool>() ?? false, r["seconds"]?.GetValue<double>() ?? 0);
        }
        finally { Gpu.Release(); }
    }
}
