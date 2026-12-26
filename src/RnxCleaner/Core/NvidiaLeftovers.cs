using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// Lo que dejan las actualizaciones del driver de NVIDIA: los instaladores descomprimidos (C:\NVIDIA), las descargas
/// de la NVIDIA app / GeForce Experience y las versiones antiguas del driver que Windows guarda en su almacen de
/// drivers (cada una ocupa 1-3 GB). La version mas reciente no se toca, y Windows no deja quitar la que esta en uso.
/// </summary>
public static partial class NvidiaLeftovers
{
    private static string[] Dirs =>
    [
        @"C:\NVIDIA",
        Path.Combine(Sys.ProgramData, @"NVIDIA Corporation\Downloader"),
        Path.Combine(Sys.ProgramData, @"NVIDIA Corporation\NVIDIA app\Downloader"),
        Path.Combine(Sys.LocalAppData, @"NVIDIA Corporation\NVIDIA app\Downloader"),
    ];

    private static string Store => Path.Combine(Environment.SystemDirectory, @"DriverStore\FileRepository");

    /// <summary>Paquetes del driver de NVIDIA en el almacen de Windows (oemNN.inf y version).</summary>
    public sealed record Package(string Inf, Version Version);

    [GeneratedRegex(@"\b(oem\d+\.inf)\b", RegexOptions.IgnoreCase)] private static partial Regex OemRx();
    [GeneratedRegex(@"\b(\d+\.\d+\.\d+\.\d+)\b")] private static partial Regex VerRx();

    /// <summary>
    /// Lee "pnputil /enum-drivers /class Display". La salida va en el idioma de Windows, asi que no se buscan las
    /// etiquetas: cada bloque se reconoce por su oemNN.inf, el nombre original nv_dispi.inf y el numero de version.
    /// </summary>
    internal static List<Package> Parse(string output)
    {
        var list = new List<Package>();
        foreach (var block in Regex.Split(output.Replace("\r", ""), @"\n\s*\n"))
        {
            if (!block.Contains("nv_dispi.inf", StringComparison.OrdinalIgnoreCase)) continue;
            var oem = OemRx().Match(block);
            var ver = VerRx().Match(block);
            if (oem.Success && ver.Success && Version.TryParse(ver.Groups[1].Value, out var v)) list.Add(new(oem.Groups[1].Value.ToLowerInvariant(), v));
        }
        return list;
    }

    /// <summary>Las antiguas: todas menos la de version mas alta.</summary>
    internal static List<Package> Old(List<Package> all)
    {
        var newest = all.MaxBy(p => p.Version);
        return [.. all.Where(p => newest is not null && p.Version < newest.Version)];
    }

    private static string Pnputil(string args, CancellationToken ct = default)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.UTF8 };
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd();
            p.WaitForExit(60000);
            return o;
        }
        catch { return ""; }
    }

    /// <summary>Lo que ocupa: carpetas de instaladores + las versiones antiguas del almacen (todas menos la mas nueva).</summary>
    public static long Measure(CancellationToken ct = default)
    {
        long total = Dirs.Sum(d => Size(d, ct));
        try
        {
            if (Directory.Exists(Store))
                total += new DirectoryInfo(Store).GetDirectories("nv_dispi.inf_*").OrderByDescending(d => d.LastWriteTimeUtc).Skip(1).Sum(d => Size(d.FullName, ct));
        }
        catch { }
        return total;
    }

    public static async Task CleanAsync(CancellationToken ct)
    {
        foreach (var d in Dirs)
            if (Directory.Exists(d)) { Sys.EmptyDirectory(d); try { Directory.Delete(d, false); } catch { } }
        var old = Old(Parse(await Task.Run(() => Pnputil("/enum-drivers /class Display"), ct)));
        int removed = 0;
        foreach (var p in old)
        {
            ct.ThrowIfCancellationRequested();
            // Sin /force: si Windows lo esta usando, se niega y se deja
            if (await Sys.RunAsync(Path.Combine(Environment.SystemDirectory, "pnputil.exe"), $"/delete-driver {p.Inf}", 120, ct) == 0) removed++;
        }
        Logger.Detail(T("lg.z.nvold", removed));
    }

    private static long Size(string dir, CancellationToken ct)
    {
        try
        {
            if (!Directory.Exists(dir)) return 0;
            long s = 0;
            foreach (var f in new DirectoryInfo(dir).EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true }))
            {
                if (ct.IsCancellationRequested) break;
                s += f.Length;
            }
            return s;
        }
        catch { return 0; }
    }
}
