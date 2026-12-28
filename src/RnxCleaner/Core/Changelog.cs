using System.IO;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Historial de versiones: el changelog del README (el mismo del que salen las notas de cada release).
/// Se lee de GitHub para ver tambien las versiones que aun no estan instaladas; si no hay conexion se usa la
/// ultima copia descargada o, si no, la que va dentro del programa.
/// </summary>
public static class Changelog
{
    private static string Url(string branch) => $"https://raw.githubusercontent.com/Ren0X1/CS2-Cache-Cleaner/{branch}/README.md";
    public const string Page = "https://github.com/Ren0X1/CS2-Cache-Cleaner#-changelog";

    public sealed record Entry(Version Version, string Title, List<string> Lines);

    private static string Cache => Path.Combine(AppPaths.Root, "changelog.md");

    /// <summary>Devuelve las entradas (la mas nueva primero) y si vienen de internet.</summary>
    public static async Task<(List<Entry> Entries, bool Online)> LoadAsync(bool beta, CancellationToken ct)
    {
        string? md = null; bool online = false;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(15) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
            md = await http.GetStringAsync(Url("main"), ct);
            if (beta)
            {
                // Las betas se preparan en la rama "beta": si va por delante de main, se ensena la suya
                try
                {
                    var b = await http.GetStringAsync(Url("beta"), ct);
                    if (Top(b) > Top(md)) md = b;
                }
                catch (HttpRequestException) { }   // sin rama beta: no hay ninguna en marcha
            }
            online = true;
            try { Directory.CreateDirectory(AppPaths.Root); await File.WriteAllTextAsync(Cache, md, ct); } catch { }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch
        {
            if (File.Exists(Cache)) md = await File.ReadAllTextAsync(Cache, ct);
        }
        md ??= Embedded();
        var list = Parse(md ?? "");
        if (list.Count == 0 && !online) list = Parse(Embedded() ?? "");
        return (list, online);
    }

    private static Version Top(string md) => Parse(md).Select(e => e.Version).DefaultIfEmpty(new Version(0, 0, 0)).Max()!;

    private static string? Embedded()
    {
        using var s = typeof(Changelog).Assembly.GetManifestResourceStream("docs.README.md");
        if (s is null) return null;
        using var r = new StreamReader(s);
        return r.ReadToEnd();
    }

    /// <summary>Versiones publicadas que conoce la app sin ir a internet: las del changelog guardado (o el que lleva dentro).</summary>
    public static List<Version> KnownVersions()
    {
        string? md = null;
        try { if (File.Exists(Cache)) md = File.ReadAllText(Cache); } catch { }
        var list = Parse(md ?? "");
        if (list.Count == 0) list = Parse(Embedded() ?? "");
        return [.. list.Select(e => new Version(e.Version.Major, e.Version.Minor, Math.Max(0, e.Version.Build)))];
    }

    public static List<Entry> Parse(string md)
    {
        var list = new List<Entry>();
        int start = md.IndexOf("Changelog", StringComparison.OrdinalIgnoreCase);
        if (start < 0) return list;
        Entry? cur = null;
        foreach (var raw in md[start..].Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var m = Regex.Match(line, @"^###\s+v(\d+(?:\.\d+){1,3})\s*(.*)$");
            if (m.Success)
            {
                var v = Version.Parse(m.Groups[1].Value);
                cur = new Entry(new Version(v.Major, v.Minor, Math.Max(0, v.Build)), "v" + m.Groups[1].Value, []);
                list.Add(cur);
                continue;
            }
            if (line.StartsWith("## ")) { if (list.Count > 0) break; continue; }   // fin de la seccion
            if (cur is null) continue;
            var t = line.Trim();
            if (t.StartsWith("- ") || t.StartsWith("* ")) cur.Lines.Add(t[2..].Trim());
            else if (t.Length > 0 && cur.Lines.Count > 0 && raw.StartsWith("  ")) cur.Lines[^1] += " " + t;   // continuacion
            else if (t.Length > 0) cur.Lines.Add(t);
        }
        return list.Where(e => e.Lines.Count > 0).ToList();
    }
}
