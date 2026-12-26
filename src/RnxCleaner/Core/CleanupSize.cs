using System.IO;
using System.Runtime.InteropServices;

namespace RnxCleaner.Core;

/// <summary>
/// Cuanto ocupa ahora mismo lo que borraria cada zona de CleanupCatalog. Solo lee: no borra ni modifica nada.
/// Las rutas son las mismas que usa CleanupCatalog; si cambia una alli, hay que cambiarla aqui.
/// </summary>
public static class CleanupSize
{
    /// <summary>La cache de shaders de CS2 no es una zona del catalogo, es un modulo aparte.</summary>
    public const string Shader = "mod:shader";

    /// <summary>Zonas que no liberan espacio: son acciones (vaciar el DNS, TRIM, la cola de impresion...).</summary>
    public static bool HasSize(string id) => id is not ("dns" or "ssd" or "print");

    public static long Measure(string id, Settings s, CancellationToken ct = default)
    {
        string win = Sys.WinDir, local = Sys.LocalAppData, sys = Environment.SystemDirectory;
        string expl = Path.Combine(local, @"Microsoft\Windows\Explorer");
        long D(string dir, params string[] keep) => Dir(dir, "*", true, ct, keep);
        long F(string dir, string pattern, bool deep = false) => Dir(dir, pattern, deep, ct);
        return id switch
        {
            "wtemp" => D(Path.Combine(win, "Temp")),
            "utemp" => D(Path.GetTempPath(), ".net", "RNX_Update"),
            "pref" => F(Path.Combine(win, "Prefetch"), "*"),
            "recent" => F(Path.Combine(Sys.RoamingAppData, @"Microsoft\Windows\Recent"), "*.lnk"),
            "print" => F(Path.Combine(sys, @"spool\PRINTERS"), "*"),
            "wup" => D(Path.Combine(win, @"SoftwareDistribution\Download")),
            "thumb" => F(expl, "thumbcache_*.db", true),
            "icon" => One(Path.Combine(local, "IconCache.db")) + F(expl, "iconcache_*.db", true),
            "store" => D(Path.Combine(local, @"Packages\Microsoft.WindowsStore_8wekyb3d8bbwe\LocalCache")),
            "deliv" => D(Path.Combine(win, @"SoftwareDistribution\DeliveryOptimization")),
            "dumps" => F(Path.Combine(win, "Minidump"), "*") + One(Path.Combine(win, "MEMORY.DMP")) + F(Path.Combine(win, @"Logs\CBS"), "*.log")
                       + D(Path.Combine(Sys.ProgramData, @"Microsoft\Windows\WER\ReportArchive")) + D(Path.Combine(Sys.ProgramData, @"Microsoft\Windows\WER\ReportQueue")),
            "font" => F(local, "FontCache*.dat") + One(Path.Combine(sys, "FNTCACHE.DAT")),
            "recycle" => RecycleBin(),
            // Un registro vaciado se queda en 68 KB: eso no se recupera. Los .log de CBS ya cuentan en "dumps"
            "eventos" => Files(Path.Combine(sys, @"winevt\Logs"), "*.evtx", true, ct).Sum(f => Math.Max(0, f.Length - 69632))
                         + Files(Path.Combine(win, "Logs"), "*", true, ct).Where(f => f.Extension.ToLowerInvariant() is ".log" or ".etl" && !f.FullName.Contains(@"\Logs\CBS\", StringComparison.OrdinalIgnoreCase)).Sum(f => f.Length)
                         + F(Path.Combine(win, "Panther"), "*.log", true) + One(Path.Combine(win, "WindowsUpdate.log")),
            "gpu" => D(Path.Combine(local, @"NVIDIA\DXCache")) + D(Path.Combine(local, @"NVIDIA\GLCache")) + D(Path.Combine(Sys.RoamingAppData, @"NVIDIA\ComputeCache"))
                     + D(Path.Combine(local, @"NVIDIA Corporation\NV_Cache")) + D(Path.Combine(local, @"AMD\DxCache")) + D(Path.Combine(local, @"AMD\GLCache")) + D(Path.Combine(local, @"Intel\ShaderCache")),
            "nvold" => NvidiaLeftovers.Measure(ct),
            "discord" => new[] { "Cache", "Code Cache", "GPUCache" }.Sum(d => D(Path.Combine(Sys.RoamingAppData, "discord", d))),
            Shader => Cs2Modules.ResolveShaderPath(s) is { } p ? D(p) : 0,
            _ => 0,
        };
    }

    private static long One(string file)
    {
        try { var f = new FileInfo(file); return f.Exists ? f.Length : 0; } catch { return 0; }
    }

    private static long Dir(string dir, string pattern, bool deep, CancellationToken ct, params string[] keep)
    {
        if (keep.Length == 0) return Files(dir, pattern, deep, ct).Sum(f => f.Length);
        // Con excepciones en el primer nivel: se suman las demas carpetas por separado
        long n = Files(dir, pattern, false, ct).Sum(f => f.Length);
        try
        {
            foreach (var d in new DirectoryInfo(dir).EnumerateDirectories("*", Opt(false)))
                if (!keep.Contains(d.Name, StringComparer.OrdinalIgnoreCase)) n += Files(d.FullName, pattern, true, ct).Sum(f => f.Length);
        }
        catch (OperationCanceledException) { throw; }
        catch { }
        return n;
    }

    // ReparsePoint: no se entra en enlaces, igual que al borrar
    private static EnumerationOptions Opt(bool deep) => new() { RecurseSubdirectories = deep, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };

    private static IEnumerable<FileInfo> Files(string dir, string pattern, bool deep, CancellationToken ct)
    {
        if (!Directory.Exists(dir)) yield break;
        using var e = new DirectoryInfo(dir).EnumerateFiles(pattern, Opt(deep)).GetEnumerator();
        while (true)
        {
            ct.ThrowIfCancellationRequested();
            try { if (!e.MoveNext()) yield break; } catch { yield break; }
            yield return e.Current;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BinInfo { public int Size; public long Bytes, Items; }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? root, ref BinInfo info);

    private static long RecycleBin()
    {
        var i = new BinInfo { Size = Marshal.SizeOf<BinInfo>() };
        try { return SHQueryRecycleBin(null, ref i) == 0 ? i.Bytes : 0; } catch { return 0; }
    }
}
