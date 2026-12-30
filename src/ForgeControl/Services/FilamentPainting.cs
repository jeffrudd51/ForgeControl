using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace ForgeControl.Services;

/// <summary>
/// Filament painting: a flat print whose picture comes from stacks of thin layers in 2 to 4 filaments. Dark parts of
/// the photo are low (only the darkest filament shows); light parts are tall (all the way to the lightest filament).
/// Each filament is its own closed part on its own toolhead, all in one group so the slicer prints them as one object.
/// </summary>
public static class FilamentPainting
{
    public const double TopMm = 3.0;

    /// <summary>One filament of the painting: its printed colour, how far light goes through it (mm), and what the color card measured, if it did.</summary>
    public sealed record Filament(Color Color, double SeeThrough, FilamentColors.Measured? Measured = null);

    /// <summary>Width in mm, the base (mm at the lowest, darkest point), the layer height, and 2 to 4 filaments.</summary>
    public sealed record Spec(double Width, double Base, double LayerHeight, IReadOnlyList<Filament> Filaments);

    /// <summary>
    /// The painting worked out: the parts (one per filament that has material), the filament order from dark to light
    /// (0-based indices into the spec's filaments), the start and end layer of each band (in that order), the height in
    /// whole layers of every cell, and the cell grid.
    /// </summary>
    public sealed record Painted(List<GeneratedPart> Parts, int[] Order, int[] Starts, int[] Ends, double LayerHeight,
                                 int BaseLayers, int TopLayers, int Cols, int Rows, int[,] HeightLayers);

    /// <summary>How the painting looks from the top: one RGB pixel per cell, row 0 the top of the picture.</summary>
    public sealed record Look(int Width, int Height, byte[] Rgba);

    /// <summary>The default see-through for a filament colour: 1 mm for a dark colour, 3 mm for white (a light one).</summary>
    public static double DefaultSeeThrough(Color c) => Luma(c) >= 180 ? 3.0 : 1.0;

    static double Luma(Color c) => 0.299 * c.R + 0.587 * c.G + 0.114 * c.B;

    /// <summary>Layers of a brightness (0 dark to 1 light), rounded to whole layers between the base and the top.</summary>
    public static int LayerOf(double brightness, int baseLayers, int topLayers) =>
        baseLayers + (int)Math.Round(Math.Clamp(brightness, 0, 1) * (topLayers - baseLayers), MidpointRounding.AwayFromZero);

    /// <summary>The picture from a photo, as parts for the slicer.</summary>
    public static List<GeneratedPart> Make(string photo, Spec spec) => Paint(photo, spec).Parts;

    /// <summary>The parts and the layout that made them.</summary>
    public static Painted Paint(string photo, Spec spec)
    {
        Validate(spec);
        var cells = CellsOf(photo, spec.Width);
        var layout = Layout(cells, spec);
        while (true)
        {
            var painted = Build(cells, spec, layout);
            var tris = painted.Parts.Sum(p => p.Mesh.Triangles);
            // A busy photo at a fine grid can make more triangles than asked for: use a slightly coarser grid and try again.
            if (tris <= 390_000 || cells.Cols <= 36) return painted;
            var cols = Math.Max(36, (int)(cells.Cols * Math.Sqrt(360_000.0 / tris) * 0.97));
            if (cols >= cells.Cols) cols = cells.Cols - 1;
            cells = CellsOf(photo, spec.Width, cols);
            layout = Layout(cells, spec);
        }
    }

    /// <summary>How the painting looks from the top, worked out from the layers and the see-through numbers.</summary>
    public static Look Looks(string photo, Spec spec)
    {
        Validate(spec);
        var cells = CellsOf(photo, spec.Width);
        var layout = Layout(cells, spec);
        var rgba = new byte[cells.Cols * cells.Rows * 4];
        var fills = cells.Cols * cells.Rows;
        for (var r = 0; r < cells.Rows; r++)
        for (var c = 0; c < cells.Cols; c++)
        {
            var i = r * cells.Cols + c;
            var h = layout.Heights[r, c];
            double br = 0, bg = 0, bb = 0;
            var any = false;
            for (var k = 0; k < layout.Order.Length; k++)
            {
                var t = Math.Min(h, layout.Ends[k]) - layout.Starts[k];
                if (t <= 0) continue;
                var fil = spec.Filaments[layout.Order[k]];
                var thick = t * spec.LayerHeight;
                var trans = fil.SeeThrough <= 1e-9 ? 0 : Math.Exp(-thick / fil.SeeThrough);
                if (!any) { br = fil.Color.R; bg = fil.Color.G; bb = fil.Color.B; any = true; continue; }
                br = fil.Color.R * (1 - trans) + br * trans;
                bg = fil.Color.G * (1 - trans) + bg * trans;
                bb = fil.Color.B * (1 - trans) + bb * trans;
            }
            rgba[i * 4] = (byte)Math.Clamp(Math.Round(br), 0, 255);
            rgba[i * 4 + 1] = (byte)Math.Clamp(Math.Round(bg), 0, 255);
            rgba[i * 4 + 2] = (byte)Math.Clamp(Math.Round(bb), 0, 255);
            rgba[i * 4 + 3] = 255;
        }
        return new Look(cells.Cols, cells.Rows, rgba);
    }

    static void Validate(Spec spec)
    {
        if (spec.Width is < 40 or > 250) throw new InvalidOperationException("The width is 40 to 250 mm.");
        if (spec.Base is < 0.2 or > 2) throw new InvalidOperationException("The base is 0.2 to 2 mm.");
        if (spec.LayerHeight is < 0.08 or > 0.2) throw new InvalidOperationException("The layer height is 0.08 to 0.2 mm.");
        if (spec.Filaments == null || spec.Filaments.Count is < 2 or > 4) throw new InvalidOperationException("Choose 2 to 4 filaments.");
        foreach (var f in spec.Filaments)
            if (f.SeeThrough is < 0 or > 20) throw new InvalidOperationException("The see-through is 0 to 20 mm.");
    }

    sealed record Cells(int Cols, int Rows, double[] Luma, byte[] Rgb);

    /// <summary>The photo averaged down to a small grid of cells: the picture read once, at a workable size.</summary>
    static Cells CellsOf(string photo, double widthMm, int? wantCols = null)
    {
        if (!File.Exists(photo)) throw new InvalidOperationException($"There's no picture at {photo}.");
        // About 0.6 mm a cell, near the nozzle's line: a coarser grid makes the picture blocky. Paint makes it coarser
        // only if a busy photo needs too many triangles.
        var cols = wantCols ?? Math.Clamp((int)Math.Round(widthMm / 0.6), 24, 260);
        return TextMesh.OnSta(() =>
        {
            BitmapSource bmp;
            try
            {
                var frame = BitmapDecoder.Create(new Uri(photo), BitmapCreateOptions.PreservePixelFormat, BitmapCacheOption.OnLoad).Frames[0];
                bmp = new FormatConvertedBitmap(frame, PixelFormats.Bgra32, null, 0);
            }
            catch (Exception e) { throw new InvalidOperationException($"The picture couldn't be read ({Path.GetFileName(photo)}).", e); }
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            if (w <= 0 || h <= 0) throw new InvalidOperationException("The picture has no pixels.");
            // Read the photo at no more than a few hundred pixels across: averaging does the rest.
            var scale = Math.Min(1, 360.0 / w);
            BitmapSource work = scale < 1 ? new TransformedBitmap(bmp, new ScaleTransform(scale, scale)) : bmp;
            if (work.Format != PixelFormats.Bgra32) work = new FormatConvertedBitmap(work, PixelFormats.Bgra32, null, 0);
            int ww = work.PixelWidth, wh = work.PixelHeight;
            var px = new byte[ww * wh * 4];
            work.CopyPixels(px, ww * 4, 0);

            var rows = Math.Clamp((int)Math.Round(cols * (double)h / w), 8, 300);
            var lum = new double[cols * rows];
            var rgb = new byte[cols * rows * 3];
            for (var r = 0; r < rows; r++)
            {
                var y0 = (int)((long)r * wh / rows);
                var y1 = Math.Max(y0 + 1, (int)((long)(r + 1) * wh / rows));
                for (var c = 0; c < cols; c++)
                {
                    var x0 = (int)((long)c * ww / cols);
                    var x1 = Math.Max(x0 + 1, (int)((long)(c + 1) * ww / cols));
                    long b = 0, g = 0, red = 0, n = 0;
                    for (var yy = y0; yy < y1; yy++)
                    for (var xx = x0; xx < x1; xx++)
                    {
                        var i = (yy * ww + xx) * 4;
                        b += px[i]; g += px[i + 1]; red += px[i + 2]; n++;
                    }
                    var at = r * cols + c;
                    rgb[at * 3] = (byte)(red / n); rgb[at * 3 + 1] = (byte)(g / n); rgb[at * 3 + 2] = (byte)(b / n);
                    lum[at] = (0.299 * rgb[at * 3] + 0.587 * rgb[at * 3 + 1] + 0.114 * rgb[at * 3 + 2]) / 255.0;
                }
            }
            return new Cells(cols, rows, lum, rgb);
        });
    }

    sealed record Plan(int[] Order, int[] Starts, int[] Ends, int BaseLayers, int TopLayers, int[,] Heights);

    static Plan Layout(Cells cells, Spec spec)
    {
        // Filaments from dark to light, bottom to top.
        var order = Enumerable.Range(0, spec.Filaments.Count)
            .OrderBy(i => Luma(spec.Filaments[i].Color)).ThenBy(i => i).ToArray();
        var lh = spec.LayerHeight;
        var baseLayers = Math.Max(1, (int)Math.Round(spec.Base / lh, MidpointRounding.AwayFromZero));
        var topLayers = Math.Max((int)Math.Round(TopMm / lh, MidpointRounding.AwayFromZero), baseLayers + order.Length);
        var k = order.Length;

        var heights = new int[cells.Rows, cells.Cols];
        var maxHeight = baseLayers;
        for (var r = 0; r < cells.Rows; r++)
        for (var c = 0; c < cells.Cols; c++)
        {
            var h = LayerOf(cells.Luma[r * cells.Cols + c], baseLayers, topLayers);
            heights[r, c] = h;
            maxHeight = Math.Max(maxHeight, h);
        }

        // Start heights: the photo's own range of brightness, from its darkest to its lightest cell, split evenly, in
        // whole layers. (Splitting by how much of the picture each takes gave a big light background most of the
        // colours, and the subject all the darkest one.) The bands also make room for the brightest cells of the photo,
        // even when it has no pure white (a light background stays in the top colour).
        var minHeight = topLayers;
        foreach (var h in heights) minHeight = Math.Min(minHeight, h);
        var starts = new int[k];
        starts[0] = 0;
        for (var band = 1; band < k; band++)
        {
            var want = (int)Math.Round(minHeight + (maxHeight - minHeight) * (double)band / k, MidpointRounding.AwayFromZero);
            var most = Math.Min(topLayers - (k - band), maxHeight - (k - band));
            starts[band] = Math.Clamp(want, starts[band - 1] + 1, Math.Max(starts[band - 1] + 1, most));
        }
        var ends = new int[k];
        for (var band = 0; band < k; band++) ends[band] = band + 1 < k ? starts[band + 1] : topLayers;
        return new Plan(order, starts, ends, baseLayers, topLayers, heights);
    }

    static Painted Build(Cells cells, Spec spec, Plan layout)
    {
        var lh = spec.LayerHeight;
        var cell = spec.Width / cells.Cols;
        var x0 = -spec.Width / 2;
        var y0 = -cells.Rows * cell / 2;
        var parts = new List<GeneratedPart>();
        for (var band = 0; band < layout.Order.Length; band++)
        {
            var m = new Mesh();
            BandSolid(m, layout.Heights, cells.Rows, cells.Cols, layout.Starts[band], layout.Ends[band], cell, x0, y0, lh);
            if (m.Triangles > 0) parts.Add(new GeneratedPart($"layer{layout.Order[band] + 1}", m, layout.Order[band] + 1, "painting"));
        }
        return new Painted(parts, layout.Order, layout.Starts, layout.Ends, lh, layout.BaseLayers, layout.TopLayers, cells.Cols, cells.Rows, layout.Heights);
    }

    /// <summary>
    /// One band as one closed solid: the cells taller than the band's start as a stepped height field between the band's
    /// start layer and its end. Each cell's top is its height limited to the band's end; bottom faces are flat at the
    /// start. Flat stretches of top and bottom are merged into rectangles, walls and steps into longer faces where they
    /// repeat, and every shared edge is split at the other face's corners and heights so the solid closes without
    /// T-junctions.
    /// </summary>
    static void BandSolid(Mesh m, int[,] heights, int rows, int cols, int start, int end, double cell, double x0, double y0, double lh)
    {
        bool On(int r, int c) => heights[r, c] > start;
        int Top(int r, int c) => Math.Min(heights[r, c], end);
        double H(int n) => Stack.Z(n, lh, Stack.FirstLayer);
        double zBot = H(start);
        double X(int c) => x0 + c * cell;
        double Yv(int r) => y0 + (rows - r) * cell;   // grid line r: row 0 is the top, row `rows` the bottom

        // Top rectangles: horizontal runs of one top height, grown down while the same run repeats.
        var rects = new List<(int R0, int R1, int C0, int C1, int Z)>();
        var open = new Dictionary<(int S, int E, int Z), int>();
        for (var r = 0; r <= rows; r++)
        {
            var now = new HashSet<(int S, int E, int Z)>();
            if (r < rows)
                for (var c = 0; c < cols;)
                {
                    if (!On(r, c)) { c++; continue; }
                    var z = Top(r, c);
                    var s = c;
                    while (c < cols && On(r, c) && Top(r, c) == z) c++;
                    now.Add((s, c, z));
                }
            foreach (var (run, from) in open.Where(o => !now.Contains(o.Key)).ToList())
            {
                rects.Add((from, r, run.S, run.E, run.Z));
                open.Remove(run);
            }
            foreach (var run in now) open.TryAdd(run, r);
        }

        // Every rectangle corner on each grid line; faces are fanned through these so they meet without T-junctions.
        var rowPts = new SortedSet<int>[rows + 1];
        var colPts = new SortedSet<int>[cols + 1];
        for (var i = 0; i <= rows; i++) rowPts[i] = new SortedSet<int>();
        for (var i = 0; i <= cols; i++) colPts[i] = new SortedSet<int>();
        foreach (var q in rects)
        {
            rowPts[q.R0].Add(q.C0); rowPts[q.R0].Add(q.C1);
            rowPts[q.R1].Add(q.C0); rowPts[q.R1].Add(q.C1);
            colPts[q.C0].Add(q.R0); colPts[q.C0].Add(q.R1);
            colPts[q.C1].Add(q.R0); colPts[q.C1].Add(q.R1);
        }

        foreach (var q in rects)
        {
            // Boundary in counter-clockwise order seen from above: south edge east, east edge north, and so on.
            var pts = new List<(int R, int C)>();
            foreach (var c in rowPts[q.R1]) if (c >= q.C0 && c <= q.C1) pts.Add((q.R1, c));
            foreach (var r in colPts[q.C1].Reverse()) if (r > q.R0 && r < q.R1) pts.Add((r, q.C1));
            pts.Add((q.R0, q.C1));
            foreach (var c in rowPts[q.R0].Reverse()) if (c >= q.C0 && c < q.C1) pts.Add((q.R0, c));
            foreach (var r in colPts[q.C0]) if (r > q.R0 && r < q.R1) pts.Add((r, q.C0));
            var zTop = H(q.Z);
            void Face(double z, bool top)
            {
                void Tri((double X, double Y) a, (double X, double Y) b, (double X, double Y) c)
                {
                    if (top) m.Triangle((a.X, a.Y, z), (b.X, b.Y, z), (c.X, c.Y, z));
                    else m.Triangle((a.X, a.Y, z), (c.X, c.Y, z), (b.X, b.Y, z));
                }
                if (pts.Count == 4)
                {
                    var p = pts.Select(t => (X(t.C), Yv(t.R))).ToList();
                    Tri(p[0], p[1], p[2]);
                    Tri(p[0], p[2], p[3]);
                    return;
                }
                var centre = ((X(q.C0) + X(q.C1)) / 2, (Yv(q.R0) + Yv(q.R1)) / 2);
                var ring = pts.Select(t => (X(t.C), Yv(t.R))).ToList();
                for (var i = 0; i < ring.Count; i++) Tri(centre, ring[i], ring[(i + 1) % ring.Count]);
            }
            Face(zTop, true);
            Face(zBot, false);
        }

        // Heights where walls from different cells meet at a grid point: every wall edge splits at these so its
        // neighbours' edges share the same vertices.
        List<double> Cuts(int r, int c, double lo, double hi)
        {
            var levels = new SortedSet<double>();
            void AddCell(int rr, int cc)
            {
                if (rr < 0 || rr >= rows || cc < 0 || cc >= cols || !On(rr, cc)) return;
                var z = H(Top(rr, cc));
                if (z > lo + 1e-9 && z < hi - 1e-9) levels.Add(z);
            }
            AddCell(r - 1, c - 1); AddCell(r - 1, c); AddCell(r, c - 1); AddCell(r, c);
            return levels.ToList();
        }

        // A wall between grid points A (at uA) and B (at uB), facing south/north (horizontal) or east/west
        // (vertical). The polygon is built in its (u, z) plane, fanned from its top-left corner, and reversed for the
        // faces whose outward normal points the other way.
        void Wall(bool horizontal, double fixedCoord, double uA, double uB, double zLo, double zHi,
            List<double> cutsA, List<double> cutsB, bool reverse)
        {
            var poly = new List<(double U, double Z)> { (uA, zLo), (uB, zLo) };
            foreach (var z in cutsB) poly.Add((uB, z));
            poly.Add((uB, zHi));
            poly.Add((uA, zHi));
            var tl = poly.Count - 1;
            foreach (var z in cutsA.AsEnumerable().Reverse()) poly.Add((uA, z));
            for (var i = 1; i <= poly.Count - 2; i++)
            {
                var a = poly[tl]; var b = poly[(tl + i) % poly.Count]; var c = poly[(tl + i + 1) % poly.Count];
                (double X, double Y, double Z) Map((double U, double Z) p) =>
                    horizontal ? (p.U, fixedCoord, p.Z) : (fixedCoord, p.U, p.Z);
                if (reverse) m.Triangle(Map(a), Map(c), Map(b));
                else m.Triangle(Map(a), Map(b), Map(c));
            }
        }

        // Walls between rows (including the outer north and south edges), one run per repeated step.
        for (var r = 0; r <= rows; r++)
        {
            var y = Yv(r);
            int from = -1, dir = 0;
            double lo = 0, hi = 0;
            void Flush(int endCol)
            {
                var pts = new List<int> { from };
                foreach (var c in rowPts[r]) if (c > from && c < endCol) pts.Add(c);
                pts.Add(endCol);
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    int ca = pts[i], cb = pts[i + 1];
                    Wall(true, y, X(ca), X(cb), lo, hi, Cuts(r, ca, lo, hi), Cuts(r, cb, lo, hi), dir == 1);
                }
            }
            for (var c = 0; c <= cols; c++)
            {
                var d = 0; double a = 0, b = 0;
                if (c < cols)
                {
                    bool n = r > 0 && On(r - 1, c), s = r < rows && On(r, c);
                    if (n && s)
                    {
                        int zn = Top(r - 1, c), zs = Top(r, c);
                        if (zn != zs) { d = zn > zs ? -1 : 1; a = H(Math.Min(zn, zs)); b = H(Math.Max(zn, zs)); }
                    }
                    else if (n) { d = -1; a = zBot; b = H(Top(r - 1, c)); }
                    else if (s) { d = 1; a = zBot; b = H(Top(r, c)); }
                }
                if (from >= 0 && (d != dir || a != lo || b != hi)) { Flush(c); from = -1; }
                if (d != 0 && from < 0) { from = c; dir = d; lo = a; hi = b; }
            }
        }

        // Walls between columns (including the outer west and east edges).
        for (var c = 0; c <= cols; c++)
        {
            var x = X(c);
            int from = -1, dir = 0;
            double lo = 0, hi = 0;
            void Flush(int endRow)
            {
                var pts = new List<int> { from };
                foreach (var r in colPts[c]) if (r > from && r < endRow) pts.Add(r);
                pts.Add(endRow);
                for (var i = 0; i + 1 < pts.Count; i++)
                {
                    int ra = pts[i], rb = pts[i + 1];   // ra is north of rb
                    double ya = Yv(rb), yb = Yv(ra);
                    Wall(false, x, ya, yb, lo, hi, Cuts(rb, c, lo, hi), Cuts(ra, c, lo, hi), dir == -1);
                }
            }
            for (var r = 0; r <= rows; r++)
            {
                var d = 0; double a = 0, b = 0;
                if (r < rows)
                {
                    bool w = c > 0 && On(r, c - 1), e = c < cols && On(r, c);
                    if (w && e)
                    {
                        int zw = Top(r, c - 1), ze = Top(r, c);
                        if (zw != ze) { d = zw > ze ? 1 : -1; a = H(Math.Min(zw, ze)); b = H(Math.Max(zw, ze)); }
                    }
                    else if (w) { d = 1; a = zBot; b = H(Top(r, c - 1)); }
                    else if (e) { d = -1; a = zBot; b = H(Top(r, c)); }
                }
                if (from >= 0 && (d != dir || a != lo || b != hi)) { Flush(r); from = -1; }
                if (d != 0 && from < 0) { from = r; dir = d; lo = a; hi = b; }
            }
        }
    }
}
