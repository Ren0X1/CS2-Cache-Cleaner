using System.Runtime.InteropServices;

namespace RnxCleaner.Core;

/// <summary>
/// Frecuencias exactas del monitor principal, como las ve CS2 (DXGI). No son numeros redondos:
/// un monitor de "240 Hz" da 240,084 a 1920x1080 y 240,083 a 2560x1440, y cada monitor la suya.
/// CS2 guarda en cs2_video.txt la del modo real (numerador / 1000); si no coincide con ninguna, no la reconoce.
/// </summary>
public static unsafe class DisplayRates
{
    public readonly record struct Rate(int W, int H, int Milli)
    {
        public double Hz => Milli / 1000.0;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Mode { public uint W, H, Num, Den; public int Format, Scan, Scale; }
    [StructLayout(LayoutKind.Sequential)] private struct OutDesc { public fixed char Name[32]; public int L, T, R, B; public int Attached; public int Rot; public IntPtr Monitor; }

    [DllImport("dxgi.dll")] private static extern int CreateDXGIFactory1(in Guid g, out IntPtr f);
    [DllImport("user32.dll")] private static extern IntPtr MonitorFromPoint(long pt, uint flags);

    private static void* Fn(IntPtr o, int i) => (*(void***)o)[i];
    private static void Release(IntPtr o) { if (o != IntPtr.Zero) ((delegate* unmanaged[Stdcall]<IntPtr, uint>)Fn(o, 2))(o); }

    private static List<Rate>? _cache;

    /// <summary>Todos los modos del monitor principal (resolucion y frecuencia exacta en milesimas de Hz).</summary>
    public static List<Rate> All()
    {
        if (_cache is not null) return _cache;
        var list = new List<Rate>();
        try
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");   // IDXGIFactory1
            if (CreateDXGIFactory1(iid, out var f) < 0 || f == IntPtr.Zero) return list;
            var prim = MonitorFromPoint(0, 1);   // MONITOR_DEFAULTTOPRIMARY
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    IntPtr a;
                    if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Fn(f, 12))(f, i, &a) < 0) break;   // EnumAdapters1
                    try
                    {
                        for (uint j = 0; j < 16; j++)
                        {
                            IntPtr o;
                            if (((delegate* unmanaged[Stdcall]<IntPtr, uint, IntPtr*, int>)Fn(a, 7))(a, j, &o) < 0) break;   // EnumOutputs
                            try
                            {
                                OutDesc d;
                                if (((delegate* unmanaged[Stdcall]<IntPtr, OutDesc*, int>)Fn(o, 7))(o, &d) < 0 || d.Monitor != prim) continue;   // GetDesc
                                var get = (delegate* unmanaged[Stdcall]<IntPtr, int, uint, uint*, Mode*, int>)Fn(o, 8);   // GetDisplayModeList
                                uint n = 0;
                                if (get(o, 28, 0, &n, null) < 0 || n == 0 || n > 4096) continue;   // DXGI_FORMAT_R8G8B8A8_UNORM
                                var arr = new Mode[n];
                                fixed (Mode* p = arr) if (get(o, 28, 0, &n, p) < 0) continue;
                                foreach (var m in arr.Take((int)n))
                                    if (m.Den > 0 && m.Num > 0) list.Add(new Rate((int)m.W, (int)m.H, (int)Math.Round(m.Num * 1000.0 / m.Den)));
                            }
                            finally { Release(o); }
                        }
                    }
                    finally { Release(a); }
                }
            }
            finally { Release(f); }
        }
        catch (Exception ex) { Logger.Detail("HZ: DXGI: " + ex.Message); }
        return _cache = [.. list.Distinct()];
    }

    /// <summary>
    /// Frecuencias que CS2 puede usar a esa resolucion, de mayor a menor. Una resolucion que el monitor no anuncia
    /// (estirada, escalada por la grafica) usa las de la resolucion nativa (la mas grande).
    /// </summary>
    public static List<int> For(int w, int h, IReadOnlyList<Rate>? all = null)
    {
        all ??= All();
        var at = all.Where(r => r.W == w && r.H == h).Select(r => r.Milli).ToList();
        if (at.Count == 0 && all.Count > 0)
        {
            var native = all.OrderByDescending(r => (long)r.W * r.H).First();
            at = all.Where(r => r.W == native.W && r.H == native.H).Select(r => r.Milli).ToList();
        }
        return at.Distinct().OrderByDescending(x => x).ToList();
    }

    /// <summary>La frecuencia de la lista mas parecida a la que se pide (para cambiar de resolucion sin perder los Hz).</summary>
    public static int Closest(IReadOnlyList<int> rates, double hz) =>
        rates.Count == 0 ? 0 : rates.OrderBy(r => Math.Abs(r / 1000.0 - hz)).First();

    /// <summary>Texto para la lista: "240 Hz", o con decimales si no es casi redonda (119,88 / 59,94).</summary>
    public static string Label(int milli, IFormatProvider? culture = null)
    {
        // Siempre el valor exacto (240,084 / 143,991 / 480,168); 60 y 120 redondos de verdad, sin decimales
        return string.Format(culture, "{0:0.###} Hz", milli / 1000.0);
    }

    /// <summary>Lo que hay en el archivo coincide con un modo real (CS2 escribe la milesima, se admite 1 de diferencia).</summary>
    public static bool Matches(IReadOnlyList<int> rates, int milli) => rates.Any(r => Math.Abs(r - milli) <= 1);
}
