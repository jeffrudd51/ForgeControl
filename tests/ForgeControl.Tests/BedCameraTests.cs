using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using ForgeControl.Services;
using Xunit;

namespace ForgeControl.Tests;

/// <summary>The color card read off the plate by a pretend camera: dark plate, light strips, a picture as bright as it is set.</summary>
public class BedCameraTests
{
    sealed class PretendCamera : IDisposable
    {
        readonly HttpListener _listener = new();
        readonly double _size;
        readonly bool _covered;
        readonly double[][] _scene;
        const int W = 1920, H = 1080;
        public readonly Dictionary<string, int> Now = new()
        {
            ["auto_exposure"] = 3, ["exposure_time_absolute"] = 333, ["gain"] = 255, ["brightness"] = 150, ["contrast"] = 100, ["saturation"] = 128,
            ["focus_automatic_continuous"] = 0, ["focus_absolute"] = 40,
        };
        public readonly List<string> Set = [];
        public int Shots;
        public string Address { get; }

        public PretendCamera(double size = 3.4, bool covered = false, bool controls = true)
        {
            (_size, _covered) = (size, covered);
            _scene = Scene();
            var probe = new TcpListener(IPAddress.Loopback, 0);
            probe.Start();
            var port = ((IPEndPoint)probe.LocalEndpoint).Port;
            probe.Stop();
            Address = $"http://127.0.0.1:{port}/webcam2";
            _listener.Prefixes.Add($"http://127.0.0.1:{port}/");
            _listener.Start();
            _ = Task.Run(async () =>
            {
                while (_listener.IsListening)
                {
                    HttpListenerContext c;
                    try { c = await _listener.GetContextAsync(); } catch { return; }
                    byte[] body;
                    if (c.Request.Url!.AbsolutePath.EndsWith("snapshot.jpg")) { Shots++; body = Picture(); }
                    else if (controls && c.Request.HttpMethod == "POST")
                    {
                        var ask = JsonNode.Parse(new StreamReader(c.Request.InputStream).ReadToEnd())!;
                        if ((string?)ask["method"] == "set")
                            foreach (var (k, v) in ask["params"]!["controls"]!.AsObject()) { Now[k] = (int)v!; Set.Add(k); }
                        var list = new JsonArray([.. Now.Select(n => (JsonNode)new JsonObject { ["name"] = n.Key, ["value"] = n.Value, ["default"] = n.Key == "gain" ? 0 : n.Key == "auto_exposure" ? 3 : 128 })]);
                        body = Encoding.UTF8.GetBytes(new JsonObject { ["result"] = new JsonObject { ["controls"] = list } }.ToJsonString());
                    }
                    else { c.Response.StatusCode = 404; body = []; }
                    c.Response.OutputStream.Write(body);
                    c.Response.Close();
                }
            });
        }

        double[][] Scene()
        {
            var card = ColorCardTests.CardFrom(false);
            var px = new double[W * H][];
            Parallel.For(0, H, r =>
            {
                var speck = new Random(r);
                for (var c = 0; c < W; c++)
                {
                    double x = (c - 1000) / _size + ColorCard.Wide / 2, y = (r - 520) / _size + ColorCard.High / 2;
                    var see = c is < 120 or > 1800 ? [1.6, 1.6, 1.6]
                        : _covered && Math.Abs(c - 1050) < 130 ? [0.1, 0.1, 0.1]
                        : x >= 0 && y >= 0 && x < ColorCard.Wide && y < ColorCard.High ? card(x, y)
                        : c is > 460 and < 1470 ? [.. Enumerable.Repeat(0.18 + 0.15 * speck.NextDouble(), 3)] : new[] { 0.06, 0.06, 0.07 };
                    // More light by the strips than in the middle.
                    var light = 0.8 + 0.3 * Math.Abs(c - 960) / 960.0;
                    px[r * W + c] = [.. see.Select(v => Math.Pow(v, 2.2) * light)];
                }
            });
            return px;
        }

        byte[] Picture()
        {
            var hand = Now["auto_exposure"] == 1;
            var bright = (hand ? Now["exposure_time_absolute"] : 333) / 156.0 * (1 + Now["gain"] / 85.0) * 0.55;
            double lift = Now["brightness"] - 128, spread = Now["contrast"] / 128.0;
            var px = new byte[W * H * 4];
            Parallel.For(0, H, r =>
            {
                var grain = new Random(r);
                for (var c = 0; c < W; c++)
                    for (var k = 0; k < 3; k++)
                    {
                        var v = Math.Pow(Math.Clamp(_scene[r * W + c][k] * bright, 0, 1), 1 / 2.2) * 255;
                        px[(r * W + c) * 4 + 2 - k] = (byte)Math.Clamp((v - 128) * spread + 128 + lift + (grain.NextDouble() - 0.5) * 6, 0, 255);
                    }
            });
            return TextMesh.OnSta(() =>
            {
                var jpeg = new JpegBitmapEncoder { QualityLevel = 85 };
                jpeg.Frames.Add(BitmapFrame.Create(BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgr32, null, px, W * 4)));
                using var ms = new MemoryStream();
                jpeg.Save(ms);
                return ms.ToArray();
            });
        }

        public void Dispose() => _listener.Close();
    }

    [Theory]
    [InlineData(3.4)]
    [InlineData(2.2)]   // the plate lowered after the print
    public async Task The_card_on_the_plate_is_read_and_the_camera_goes_back_as_it_was(double size)
    {
        using var camera = new PretendCamera(size);
        var before = camera.Now.ToDictionary();
        var r = await BedCamera.ReadCardAsync(camera.Address, default, 0);
        Assert.True(r.Off < 0.04, $"off by {r.Off:0.000}");
        // Deep cyan keeps blue and loses red, deep yellow the other way round.
        Assert.True(r.Seen[4].Worked[2] > r.Seen[4].Worked[0] + 0.4 && r.Seen[16].Worked[0] > r.Seen[16].Worked[2] + 0.4);
        Assert.Equal(before, camera.Now);
        Assert.Equal("auto_exposure", camera.Set[0]);
        Assert.Equal("auto_exposure", camera.Set[^1]);
        Assert.DoesNotContain(camera.Set, s => s.StartsWith("focus"));
        Assert.Equal(7, camera.Shots);
    }

    [Fact]
    public async Task A_card_that_cant_be_seen_says_so_and_the_camera_still_goes_back()
    {
        using var camera = new PretendCamera(covered: true);
        var before = camera.Now.ToDictionary();
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => BedCamera.ReadCardAsync(camera.Address, default, 0));
        Assert.Contains("toolhead", e.Message);
        Assert.Equal(before, camera.Now);
    }

    [Fact]
    public async Task A_camera_that_cant_be_set_is_left_alone()
    {
        using var camera = new PretendCamera(controls: false);
        var e = await Assert.ThrowsAsync<InvalidOperationException>(() => BedCamera.ReadCardAsync(camera.Address, default, 0));
        Assert.Contains("Take a photo", e.Message);
        Assert.Equal(0, camera.Shots);
        Assert.Empty(camera.Set);
    }
}
