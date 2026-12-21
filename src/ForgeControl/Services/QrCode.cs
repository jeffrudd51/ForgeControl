using System.Text;

namespace ForgeControl.Services;

/// <summary>
/// Makes a QR code (ISO/IEC 18004) from text: bytes in UTF-8, error correction M (about 15% of it can be damaged or
/// dirty and it still reads), the smallest size that holds it, up to version 20 (97 × 97).
/// </summary>
public static class QrCode
{
    // Error correction M, versions 1 to 20: correction bytes per block, and how many blocks.
    static readonly int[] EccPerBlock = { 10, 16, 26, 18, 24, 16, 18, 22, 22, 26, 30, 22, 22, 24, 24, 28, 28, 26, 26, 26 };
    static readonly int[] Blocks = { 1, 1, 1, 2, 2, 4, 4, 4, 5, 5, 5, 8, 9, 9, 10, 10, 11, 13, 14, 16 };
    const int Most = 20;

    /// <summary>The dark squares, [row, column] from the top left, without the white border it needs round it.</summary>
    public static bool[,] Make(string text)
    {
        var data = Encoding.UTF8.GetBytes(text);
        if (data.Length == 0) throw new InvalidOperationException("Type what the code should hold.");
        var version = Enumerable.Range(1, Most).FirstOrDefault(v => data.Length <= DataBytes(v) - (v < 10 ? 2 : 3));
        if (version == 0) throw new InvalidOperationException("That is too much for a QR code to print well; use a shorter text or link.");
        var bytes = Interleave(Encode(data, version), version);

        var size = 17 + 4 * version;
        var dark = new bool[size, size];
        var taken = new bool[size, size];
        Patterns(dark, taken, version);
        Place(dark, taken, bytes);

        // Eight masks: the one that looks least like the patterns a scanner steers by.
        bool[,]? best = null;
        var least = int.MaxValue;
        for (var mask = 0; mask < 8; mask++)
        {
            var tried = (bool[,])dark.Clone();
            for (var r = 0; r < size; r++)
                for (var c = 0; c < size; c++)
                    if (!taken[r, c] && Mask(mask, r, c)) tried[r, c] = !tried[r, c];
            Format(tried, mask);
            var score = Penalty(tried);
            if (score < least) (least, best) = (score, tried);
        }
        return best!;
    }

    /// <summary>What a phone reads to join a Wi-Fi network.</summary>
    public static string WiFi(string name, string password)
    {
        static string Safe(string s) => string.Concat(s.Select(c => c is '\\' or ';' or ',' or ':' or '"' ? "\\" + c : c.ToString()));
        if (name.Trim().Length == 0) throw new InvalidOperationException("Type the network's name.");
        return password.Length == 0 ? $"WIFI:T:nopass;S:{Safe(name.Trim())};;" : $"WIFI:T:WPA;S:{Safe(name.Trim())};P:{Safe(password)};;";
    }

    internal static int EccBytes(int version) => EccPerBlock[version - 1];
    internal static int BlockCount(int version) => Blocks[version - 1];

    /// <summary>All the bytes a version holds, data and correction.</summary>
    internal static int AllBytes(int v)
    {
        var bits = (16 * v + 128) * v + 64;
        if (v >= 2)
        {
            var align = v / 7 + 2;
            bits -= (25 * align - 10) * align - 55;
            if (v >= 7) bits -= 36;
        }
        return bits / 8;
    }

    static int DataBytes(int v) => AllBytes(v) - EccPerBlock[v - 1] * Blocks[v - 1];

    static byte[] Encode(byte[] data, int version)
    {
        var bits = new List<bool>();
        void Put(int value, int count) { for (var i = count - 1; i >= 0; i--) bits.Add((value >> i & 1) != 0); }
        Put(4, 4);   // bytes
        Put(data.Length, version < 10 ? 8 : 16);
        foreach (var b in data) Put(b, 8);
        var room = DataBytes(version) * 8;
        Put(0, Math.Min(4, room - bits.Count));
        while (bits.Count % 8 != 0) bits.Add(false);
        for (var pad = 0xEC; bits.Count < room; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var result = new byte[room / 8];
        for (var i = 0; i < bits.Count; i++) if (bits[i]) result[i / 8] |= (byte)(0x80 >> i % 8);
        return result;
    }

    /// <summary>Cuts the data into blocks, adds each one's correction bytes, and deals them out a byte at a time.</summary>
    static byte[] Interleave(byte[] data, int version)
    {
        int blocks = Blocks[version - 1], ecc = EccPerBlock[version - 1], small = data.Length / blocks, longer = data.Length % blocks;
        var d = new List<byte[]>();
        for (int b = 0, at = 0; b < blocks; b++)
        {
            var len = small + (b >= blocks - longer ? 1 : 0);
            d.Add(data[at..(at + len)]);
            at += len;
        }
        var e = d.Select(x => Correction(x, ecc)).ToList();
        var result = new List<byte>(AllBytes(version));
        for (var i = 0; i <= small; i++) result.AddRange(d.Where(x => i < x.Length).Select(x => x[i]));
        for (var i = 0; i < ecc; i++) result.AddRange(e.Select(x => x[i]));
        return result.ToArray();
    }

    /// <summary>Reed–Solomon correction bytes for one block.</summary>
    internal static byte[] Correction(byte[] data, int count)
    {
        var divisor = new byte[count];
        divisor[^1] = 1;
        byte root = 1;
        for (var i = 0; i < count; i++)
        {
            for (var j = 0; j < count; j++)
            {
                divisor[j] = Times(divisor[j], root);
                if (j + 1 < count) divisor[j] ^= divisor[j + 1];
            }
            root = Times(root, 2);
        }
        var rest = new byte[count];
        foreach (var b in data)
        {
            var factor = (byte)(b ^ rest[0]);
            Array.Copy(rest, 1, rest, 0, count - 1);
            rest[^1] = 0;
            for (var i = 0; i < count; i++) rest[i] ^= Times(divisor[i], factor);
        }
        return rest;
    }

    internal static byte Times(byte a, byte b)
    {
        var r = 0;
        for (var i = 7; i >= 0; i--)
        {
            r = r << 1 ^ (r >> 7) * 0x11D;
            r ^= (b >> i & 1) * a;
        }
        return (byte)r;
    }

    /// <summary>The middles of the small squares, along either side.</summary>
    static int[] AlignmentAt(int version)
    {
        if (version == 1) return Array.Empty<int>();
        var count = version / 7 + 2;
        var step = (version * 4 + count * 2 + 1) / (count * 2 - 2) * 2;
        var at = new int[count];
        at[0] = 6;
        for (int i = count - 1, p = version * 4 + 10; i > 0; i--, p -= step) at[i] = p;
        return at;
    }

    static void Patterns(bool[,] dark, bool[,] taken, int version)
    {
        var n = dark.GetLength(0);
        void Set(int r, int c, bool on) { if (r >= 0 && c >= 0 && r < n && c < n) { dark[r, c] = on; taken[r, c] = true; } }
        for (var i = 0; i < n; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (r, c) in new[] { (3, 3), (3, n - 4), (n - 4, 3) })
            for (var y = -4; y <= 4; y++)
                for (var x = -4; x <= 4; x++)
                    Set(r + y, c + x, Math.Max(Math.Abs(x), Math.Abs(y)) is not (2 or 4));
        var align = AlignmentAt(version);
        for (var i = 0; i < align.Length; i++)
            for (var j = 0; j < align.Length; j++)
            {
                if (i == 0 && j == 0 || i == 0 && j == align.Length - 1 || i == align.Length - 1 && j == 0) continue;
                for (var y = -2; y <= 2; y++)
                    for (var x = -2; x <= 2; x++)
                        Set(align[i] + y, align[j] + x, Math.Max(Math.Abs(x), Math.Abs(y)) != 1);
            }
        // Room for the format (written with the mask) and, from version 7, the version itself.
        for (var i = 0; i < 9; i++) { Keep(8, i); Keep(i, 8); }
        for (var i = 0; i < 8; i++) { Keep(8, n - 1 - i); Keep(n - 1 - i, 8); }
        dark[n - 8, 8] = true;
        if (version >= 7)
        {
            var bits = VersionBits(version);
            for (var i = 0; i < 18; i++)
            {
                var on = (bits >> i & 1) != 0;
                Set(i / 3, n - 11 + i % 3, on);
                Set(n - 11 + i % 3, i / 3, on);
            }
        }
        void Keep(int r, int c) => taken[r, c] = true;
    }

    internal static int VersionBits(int version)
    {
        var rest = version;
        for (var i = 0; i < 12; i++) rest = rest << 1 ^ (rest >> 11) * 0x1F25;
        return version << 12 | rest;
    }

    /// <summary>Correction M and the mask, with their own correction bits.</summary>
    internal static int FormatBits(int mask)
    {
        var rest = mask;   // M is 00
        for (var i = 0; i < 10; i++) rest = rest << 1 ^ (rest >> 9) * 0x537;
        return (mask << 10 | rest) ^ 0x5412;
    }

    static void Format(bool[,] dark, int mask)
    {
        var n = dark.GetLength(0);
        var bits = FormatBits(mask);
        bool Bit(int i) => (bits >> i & 1) != 0;
        for (var i = 0; i <= 5; i++) dark[i, 8] = Bit(i);
        dark[7, 8] = Bit(6);
        dark[8, 8] = Bit(7);
        dark[8, 7] = Bit(8);
        for (var i = 9; i < 15; i++) dark[8, 14 - i] = Bit(i);
        for (var i = 0; i < 8; i++) dark[8, n - 1 - i] = Bit(i);
        for (var i = 8; i < 15; i++) dark[n - 15 + i, 8] = Bit(i);
    }

    /// <summary>Two columns at a time from the right, up and then down.</summary>
    static void Place(bool[,] dark, bool[,] taken, byte[] bytes)
    {
        var n = dark.GetLength(0);
        var i = 0;
        for (var right = n - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (var v = 0; v < n; v++)
                for (var j = 0; j < 2; j++)
                {
                    var c = right - j;
                    var r = (right + 1 & 2) == 0 ? n - 1 - v : v;
                    if (taken[r, c] || i >= bytes.Length * 8) continue;
                    dark[r, c] = (bytes[i >> 3] >> 7 - (i & 7) & 1) != 0;
                    i++;
                }
        }
    }

    internal static bool Mask(int mask, int r, int c) => mask switch
    {
        0 => (r + c) % 2 == 0,
        1 => r % 2 == 0,
        2 => c % 3 == 0,
        3 => (r + c) % 3 == 0,
        4 => (r / 2 + c / 3) % 2 == 0,
        5 => r * c % 2 + r * c % 3 == 0,
        6 => (r * c % 2 + r * c % 3) % 2 == 0,
        _ => ((r + c) % 2 + r * c % 3) % 2 == 0,
    };

    static int Penalty(bool[,] m)
    {
        var n = m.GetLength(0);
        var score = 0;
        for (var turn = 0; turn < 2; turn++)
            for (var a = 0; a < n; a++)
            {
                bool At(int b) => turn == 0 ? m[a, b] : m[b, a];
                for (int b = 1, run = 1; b <= n; b++)
                {
                    if (b < n && At(b) == At(b - 1)) { run++; continue; }
                    if (run >= 5) score += run - 2;
                    run = 1;
                }
                // A corner square's 1:1:3:1:1 with four light squares on a side.
                for (var b = 0; b + 11 <= n; b++)
                {
                    bool Like(string p) { for (var k = 0; k < 11; k++) if (At(b + k) != (p[k] == '1')) return false; return true; }
                    if (Like("10111010000") || Like("00001011101")) score += 40;
                }
            }
        var dark = 0;
        for (var r = 0; r < n; r++)
            for (var c = 0; c < n; c++)
            {
                if (m[r, c]) dark++;
                if (r + 1 < n && c + 1 < n && m[r, c] == m[r, c + 1] && m[r, c] == m[r + 1, c] && m[r, c] == m[r + 1, c + 1]) score += 3;
            }
        return score + (int)(Math.Abs(dark * 20.0 / (n * n) - 10)) * 10;
    }
}
