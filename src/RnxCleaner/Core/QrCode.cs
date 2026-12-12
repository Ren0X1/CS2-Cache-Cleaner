using System.Text;

namespace RnxCleaner.Core;

/// <summary>
/// Generador de codigos QR propio (sin librerias): modo byte, correccion de errores nivel M, versiones 1 a 10
/// (hasta 213 bytes, de sobra para el enlace de inicio de sesion de Steam). Sigue la norma ISO/IEC 18004.
/// </summary>
public static class QrCode
{
    private static readonly int[] EccPerBlock = [0, 10, 16, 26, 18, 24, 16, 18, 22, 22, 26];
    private static readonly int[] Blocks = [0, 1, 1, 1, 2, 2, 4, 4, 4, 5, 5];
    private static readonly int[][] Align = [[], [], [6, 18], [6, 22], [6, 26], [6, 30], [6, 34], [6, 22, 38], [6, 24, 42], [6, 26, 46], [6, 28, 50]];

    /// <summary>Matriz [y, x] (true = modulo oscuro). mask = -1 elige la mejor mascara.</summary>
    public static bool[,] Encode(string text, int mask = -1)
    {
        var data = Encoding.UTF8.GetBytes(text);
        int ver = 1;
        for (; ver <= 10; ver++) if (DataCodewords(ver) * 8 >= 4 + (ver < 10 ? 8 : 16) + data.Length * 8) break;
        if (ver > 10) throw new ArgumentException("Texto demasiado largo para el QR");

        // ---- Bits: modo byte, longitud, datos, terminador y relleno
        var bits = new List<bool>();
        void Put(int v, int n) { for (int i = n - 1; i >= 0; i--) bits.Add(((v >> i) & 1) != 0); }
        Put(4, 4);
        Put(data.Length, ver < 10 ? 8 : 16);
        foreach (var b in data) Put(b, 8);
        int cap = DataCodewords(ver) * 8;
        Put(0, Math.Min(4, cap - bits.Count));
        Put(0, (8 - bits.Count % 8) % 8);
        for (int pad = 0xEC; bits.Count < cap; pad ^= 0xEC ^ 0x11) Put(pad, 8);
        var cw = new byte[bits.Count / 8];
        for (int i = 0; i < bits.Count; i++) if (bits[i]) cw[i >> 3] |= (byte)(0x80 >> (i & 7));

        // ---- Bloques con Reed-Solomon y entrelazado
        int nb = Blocks[ver], ecl = EccPerBlock[ver], total = cw.Length;
        int shortLen = total / nb, longCount = total % nb;
        var div = RsDivisor(ecl);
        var blocks = new List<(byte[] d, byte[] e)>();
        for (int i = 0, k = 0; i < nb; i++)
        {
            int len = shortLen + (i >= nb - longCount ? 1 : 0);
            var d = cw.AsSpan(k, len).ToArray();
            k += len;
            blocks.Add((d, RsRemainder(d, div)));
        }
        var all = new List<byte>();
        for (int i = 0; i <= shortLen; i++) foreach (var (d, _) in blocks) if (i < d.Length) all.Add(d[i]);
        for (int i = 0; i < ecl; i++) foreach (var (_, e) in blocks) all.Add(e[i]);

        // ---- Matriz
        int size = ver * 4 + 17;
        var m = new bool[size, size];
        var fn = new bool[size, size];
        void Set(int x, int y, bool dark) { m[y, x] = dark; fn[y, x] = true; }
        for (int i = 0; i < size; i++) { Set(6, i, i % 2 == 0); Set(i, 6, i % 2 == 0); }
        foreach (var (cx, cy) in new[] { (3, 3), (size - 4, 3), (3, size - 4) })
            for (int dy = -4; dy <= 4; dy++)
                for (int dx = -4; dx <= 4; dx++)
                {
                    int x = cx + dx, y = cy + dy, dist = Math.Max(Math.Abs(dx), Math.Abs(dy));
                    if (x >= 0 && x < size && y >= 0 && y < size) Set(x, y, dist != 2 && dist != 4);
                }
        var al = Align[ver];
        for (int i = 0; i < al.Length; i++)
            for (int j = 0; j < al.Length; j++)
            {
                if ((i == 0 && j == 0) || (i == 0 && j == al.Length - 1) || (i == al.Length - 1 && j == 0)) continue;
                for (int dy = -2; dy <= 2; dy++)
                    for (int dx = -2; dx <= 2; dx++) Set(al[i] + dx, al[j] + dy, Math.Max(Math.Abs(dx), Math.Abs(dy)) != 1);
            }
        DrawFormat(m, fn, size, 0);
        if (ver >= 7)
        {
            int rem = ver;
            for (int i = 0; i < 12; i++) rem = (rem << 1) ^ ((rem >> 11) * 0x1F25);
            int vb = ver << 12 | rem;
            for (int i = 0; i < 18; i++)
            {
                bool bit = ((vb >> i) & 1) != 0;
                int a = size - 11 + i % 3, b = i / 3;
                Set(a, b, bit); Set(b, a, bit);
            }
        }

        // ---- Datos en zigzag
        int bi = 0, nbits = all.Count * 8;
        for (int right = size - 1; right >= 1; right -= 2)
        {
            if (right == 6) right = 5;
            for (int vert = 0; vert < size; vert++)
                for (int j = 0; j < 2; j++)
                {
                    int x = right - j;
                    bool up = ((right + 1) & 2) == 0;
                    int y = up ? size - 1 - vert : vert;
                    if (!fn[y, x] && bi < nbits) { m[y, x] = ((all[bi >> 3] >> (7 - (bi & 7))) & 1) != 0; bi++; }
                }
        }

        // ---- Mascara
        if (mask < 0)
        {
            int best = int.MaxValue;
            for (int k = 0; k < 8; k++)
            {
                var t = (bool[,])m.Clone();
                ApplyMask(t, fn, size, k);
                DrawFormat(t, fn, size, k);
                int p = Penalty(t, size);
                if (p < best) { best = p; mask = k; }
            }
        }
        ApplyMask(m, fn, size, mask);
        DrawFormat(m, fn, size, mask);
        return m;
    }

    private static readonly int[] RawCodewords = [0, 26, 44, 70, 100, 134, 172, 196, 242, 292, 346];

    private static int DataCodewords(int ver) => RawCodewords[ver] - EccPerBlock[ver] * Blocks[ver];

    private static void DrawFormat(bool[,] m, bool[,] fn, int size, int mask)
    {
        int data = 0 << 3 | mask;   // nivel M = 00
        int rem = data;
        for (int i = 0; i < 10; i++) rem = (rem << 1) ^ ((rem >> 9) * 0x537);
        int bits = (data << 10 | rem) ^ 0x5412;
        bool B(int i) => ((bits >> i) & 1) != 0;
        void Set(int x, int y, bool d) { m[y, x] = d; fn[y, x] = true; }
        for (int i = 0; i <= 5; i++) Set(8, i, B(i));
        Set(8, 7, B(6)); Set(8, 8, B(7)); Set(7, 8, B(8));
        for (int i = 9; i < 15; i++) Set(14 - i, 8, B(i));
        for (int i = 0; i < 8; i++) Set(size - 1 - i, 8, B(i));
        for (int i = 8; i < 15; i++) Set(8, size - 15 + i, B(i));
        Set(8, size - 8, true);
    }

    private static void ApplyMask(bool[,] m, bool[,] fn, int size, int k)
    {
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (fn[y, x]) continue;
                bool inv = k switch
                {
                    0 => (x + y) % 2 == 0,
                    1 => y % 2 == 0,
                    2 => x % 3 == 0,
                    3 => (x + y) % 3 == 0,
                    4 => (x / 3 + y / 2) % 2 == 0,
                    5 => x * y % 2 + x * y % 3 == 0,
                    6 => (x * y % 2 + x * y % 3) % 2 == 0,
                    _ => ((x + y) % 2 + x * y % 3) % 2 == 0,
                };
                if (inv) m[y, x] = !m[y, x];
            }
    }

    /// <summary>Penalizacion de la norma (rachas, bloques 2x2, patrones parecidos a buscadores y equilibrio).</summary>
    private static int Penalty(bool[,] m, int size)
    {
        int p = 0, dark = 0;
        for (int pass = 0; pass < 2; pass++)
            for (int a = 0; a < size; a++)
            {
                int run = 0; bool last = false;
                for (int b = 0; b < size; b++)
                {
                    bool c = pass == 0 ? m[a, b] : m[b, a];
                    if (b > 0 && c == last) { run++; if (run == 5) p += 3; else if (run > 5) p++; }
                    else run = 1;
                    last = c;
                    if (b >= 10)
                    {
                        bool At(int i) => pass == 0 ? m[a, b - 10 + i] : m[b - 10 + i, a];
                        bool f1 = !At(0) && !At(1) && !At(2) && !At(3) && At(4) && !At(5) && At(6) && At(7) && At(8) && !At(9) && At(10);
                        bool f2 = At(0) && !At(1) && At(2) && At(3) && At(4) && !At(5) && At(6) && !At(7) && !At(8) && !At(9) && !At(10);
                        if (f1 || f2) p += 40;
                    }
                }
            }
        for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                if (m[y, x]) dark++;
                if (x < size - 1 && y < size - 1 && m[y, x] == m[y, x + 1] && m[y, x] == m[y + 1, x] && m[y, x] == m[y + 1, x + 1]) p += 3;
            }
        int total = size * size;
        p += Math.Abs(dark * 100 / total - 50) / 5 * 10;
        return p;
    }

    private static byte Mul(int x, int y)
    {
        int z = 0;
        for (int i = 7; i >= 0; i--) { z = (z << 1) ^ ((z >> 7) * 0x11D); z ^= ((y >> i) & 1) * x; }
        return (byte)z;
    }

    private static byte[] RsDivisor(int degree)
    {
        var r = new byte[degree];
        r[degree - 1] = 1;
        int root = 1;
        for (int i = 0; i < degree; i++)
        {
            for (int j = 0; j < r.Length; j++)
            {
                r[j] = Mul(r[j], root);
                if (j + 1 < r.Length) r[j] ^= r[j + 1];
            }
            root = Mul(root, 2);
        }
        return r;
    }

    private static byte[] RsRemainder(byte[] data, byte[] div)
    {
        var r = new byte[div.Length];
        foreach (var b in data)
        {
            int f = b ^ r[0];
            Array.Copy(r, 1, r, 0, r.Length - 1);
            r[^1] = 0;
            for (int i = 0; i < r.Length; i++) r[i] ^= Mul(div[i], f);
        }
        return r;
    }
}
