using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

public sealed record UpdateInfo(AppVer Version, string Tag, string PageUrl, string Notes,
                                string? MsiUrl, long MsiSize, string? MsiSha256,
                                string? ExeUrl, long ExeSize, string? ExeSha256, bool Beta);

/// <summary>
/// Autoactualizacion desde las releases de GitHub.
///
///  - Instalado con el MSI: descarga el .msi nuevo y lo lanza con
///    "msiexec /passive". El MSI sustituye la version anterior y vuelve
///    a abrir el programa.
///  - Version portable (el .exe suelto): descarga el .exe nuevo y lo
///    cambia por el actual cuando el programa se cierra.
///
/// La configuracion (%LOCALAPPDATA%\RNX Cache Cleaner) no forma parte
/// de ninguno de los dos, asi que se conserva siempre.
/// </summary>
public static partial class Updater
{
    private const string Repo = "Ren0X1/CS2-Cache-Cleaner";

    public static AppVer Current { get; } = AppVer.Running();

    private static readonly HttpClient Http = CreateClient();

    private static HttpClient CreateClient()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(30) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd($"RNX-Cache-Cleaner/{Current}");
        h.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        return h;
    }

    /// <summary>
    /// Devuelve la release si es mas nueva que la que esta corriendo; null si no hay nada nuevo.
    /// Canal normal: la ultima release final (GitHub deja fuera las pre-releases). Canal beta: la version mas alta
    /// de todas, final o de prueba: quien esta en una preview recibe la final en cuanto sale (ver AppVer).
    /// </summary>
    public static async Task<UpdateInfo?> CheckAsync(bool beta, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{Repo}/releases{(beta ? "?per_page=20" : "/latest")}");
        using var resp = await Http.SendAsync(req, ct);
        if (resp.IsSuccessStatusCode) return Pick(await resp.Content.ReadAsStringAsync(ct), Current);
        // Lo normal aqui es el limite de 60 consultas por hora y conexion. "No se sabe" no es "al dia": se mira en la web
        Logger.Detail($"UPDATE: GitHub API {(int)resp.StatusCode}");
        return await CheckWebAsync(beta, Current, ct);
    }

    [GeneratedRegex(@"/releases/tag/(v\d+\.\d+\.\d+(?:-preview\.\d+)?)(?![\w.\-])")]
    private static partial Regex TagRx();

    /// <summary>La misma busqueda en la web de GitHub, sin limite por hora (no trae las novedades ni el sha256). Lanza si tampoco responde.</summary>
    internal static async Task<UpdateInfo?> CheckWebAsync(bool beta, AppVer current, CancellationToken ct)
    {
        const string web = $"https://github.com/{Repo}/releases";
        async Task<HttpResponseMessage> Get(HttpMethod m, string url)
        {
            using var rq = new HttpRequestMessage(m, url);
            rq.Headers.Accept.ParseAdd("*/*");
            return await Http.SendAsync(rq, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        // "latest" lleva a la ultima final; el canal de noticias las lista todas, tambien las de prueba
        using var r = await Get(HttpMethod.Get, beta ? web + ".atom" : web + "/latest");
        r.EnsureSuccessStatusCode();
        var text = beta ? await r.Content.ReadAsStringAsync(ct) : r.RequestMessage!.RequestUri!.AbsoluteUri;
        var tags = TagRx().Matches(text).Select(m => m.Groups[1].Value).Distinct().ToList();
        if (tags.Count == 0) throw new HttpRequestException("GitHub: no releases found");

        foreach (var (tag, ver) in tags.Select(t => (t, AppVer.Parse(t)!)).Where(t => t.Item2.CompareTo(current) > 0).OrderByDescending(t => t.Item2))
        {
            async Task<(string? Url, long Size)> File(string name)
            {
                var url = $"{web}/download/{tag}/{name}";
                using var f = await Get(HttpMethod.Head, url);
                return f.IsSuccessStatusCode ? (url, f.Content.Headers.ContentLength ?? 0) : (null, 0);
            }
            var msi = await File($"RNX_Cache_Cleaner_{ver}.msi");
            var exe = await File("RNX_Cache_Cleaner.exe");
            if (msi.Url is null && exe.Url is null) continue;   // release a medio publicar
            return new UpdateInfo(ver, tag, $"{web}/tag/{tag}", "", msi.Url, msi.Size, null, exe.Url, exe.Size, null, ver.Preview is not null);
        }
        return null;
    }

    /// <summary>La release mas nueva que "current" de la respuesta de GitHub (una release o una lista).</summary>
    internal static UpdateInfo? Pick(string json, AppVer current)
    {
        using var doc = JsonDocument.Parse(json);
        var all = doc.RootElement.ValueKind == JsonValueKind.Array ? doc.RootElement.EnumerateArray().ToList() : [doc.RootElement];
        return all.Select(r => Read(r, current)).Where(u => u is not null).MaxBy(u => u!.Version);
    }

    private static UpdateInfo? Read(JsonElement root, AppVer current)
    {
        if (root.TryGetProperty("draft", out var dr) && dr.GetBoolean()) return null;
        var tag = root.GetProperty("tag_name").GetString() ?? "";
        if (AppVer.Parse(tag) is not { } latest || latest.CompareTo(current) <= 0) return null;

        string? msiUrl = null, exeUrl = null, msiSha = null, exeSha = null;
        long msiSize = 0, exeSize = 0;
        foreach (var a in root.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            var url = a.GetProperty("browser_download_url").GetString();
            var size = a.GetProperty("size").GetInt64();
            // GitHub publica el sha256 de cada asset en "digest" ("sha256:...")
            string? sha = a.TryGetProperty("digest", out var d) && d.GetString() is { } ds && ds.StartsWith("sha256:")
                ? ds["sha256:".Length..] : null;
            if (name.EndsWith(".msi", StringComparison.OrdinalIgnoreCase)) { msiUrl = url; msiSize = size; msiSha = sha; }
            else if (name.Equals("RNX_Cache_Cleaner.exe", StringComparison.OrdinalIgnoreCase)) { exeUrl = url; exeSize = size; exeSha = sha; }
        }
        if (msiUrl is null && exeUrl is null) return null;   // release a medio publicar
        return new UpdateInfo(latest, tag, root.GetProperty("html_url").GetString() ?? "",
            root.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "",
            msiUrl, msiSize, msiSha, exeUrl, exeSize, exeSha,
            root.TryGetProperty("prerelease", out var pre) && pre.GetBoolean());
    }

    /// <summary>
    /// Novedades para el aviso: el workflow las mete en la release entre
    /// &lt;!--notes--&gt; y &lt;!--/notes--&gt; (sacadas del changelog del README).
    /// </summary>
    public static List<string> NoteLines(string? body)
    {
        var m = Regex.Match(body ?? "", @"<!--notes-->(.*?)<!--/notes-->", RegexOptions.Singleline);
        return [.. m.Groups[1].Value.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0).Select(l => l.StartsWith("- ") ? l[2..] : l)];
    }

    /// <summary>Instalado con el MSI si el .exe esta en la carpeta que registro el instalador.</summary>
    public static bool IsInstalled()
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(@"Software\RNX\CacheCleaner");
            if (k?.GetValue("InstallDir") is not string dir) return false;
            var exeDir = Path.GetDirectoryName(Environment.ProcessPath) ?? "";
            return string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), Path.GetFullPath(exeDir).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
        catch { return false; }
    }

    /// <summary>
    /// Descarga la actualizacion y deja lanzado el proceso que la aplica.
    /// Al volver, quien llama tiene que cerrar el programa.
    /// </summary>
    public static async Task ApplyAsync(UpdateInfo u, IProgress<double>? progress, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "RNX_Update");
        Directory.CreateDirectory(dir);

        if (IsInstalled() && u.MsiUrl is not null)
        {
            var msi = Path.Combine(dir, $"RNX_Cache_Cleaner_{u.Version}.msi");
            await DownloadAsync(u.MsiUrl, msi, u.MsiSize, u.MsiSha256, progress, ct);
            Logger.Info(T("lg.upd.msi", u.Tag));
            // Pequena espera para que este proceso se cierre antes de que msiexec sustituya el .exe
            StartHidden($"/c ping -n 3 127.0.0.1 >nul & msiexec /i \"{msi}\" /passive /norestart");
            return;
        }

        if (u.ExeUrl is null) throw new InvalidOperationException("La release no trae el .exe ni el .msi");
        var current = Environment.ProcessPath ?? throw new InvalidOperationException("No se pudo localizar el .exe actual");
        var fresh = Path.Combine(dir, "RNX_Cache_Cleaner.new.exe");
        await DownloadAsync(u.ExeUrl, fresh, u.ExeSize, u.ExeSha256, progress, ct);

        // Script que espera a que nos cerremos, cambia el .exe y lo vuelve a abrir
        var script = Path.Combine(dir, "update.cmd");
        // UTF-8 con chcp 65001: con ASCII una ruta con tildes (C:\Users\José) se volvia "?" y el cambio fallaba
        File.WriteAllText(script,
            "@echo off\r\nchcp 65001 >nul\r\n" +
            "for /l %%i in (1,1,30) do (\r\n" +
            $"  move /y \"{fresh}\" \"{current}\" >nul 2>&1 && goto ok\r\n" +
            "  ping -n 2 127.0.0.1 >nul\r\n" +
            ")\r\n" +
            "exit /b 1\r\n" +
            ":ok\r\n" +
            $"start \"\" \"{current}\"\r\n" +
            "del \"%~f0\"\r\n", new UTF8Encoding(false));
        Logger.Info(T("lg.upd.exe", u.Tag));
        StartHidden($"/c \"{script}\"");
    }

    private static void StartHidden(string cmdArgs) =>
        Process.Start(new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), cmdArgs)
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WindowStyle = ProcessWindowStyle.Hidden,
        });

    /// <summary>Hash del archivo segun el SHA256SUMS.txt publicado junto a el ("hash *nombre"); null si no esta.</summary>
    internal static async Task<string?> PublishedShaAsync(string assetUrl, CancellationToken ct)
    {
        try
        {
            var name = Uri.UnescapeDataString(assetUrl[(assetUrl.LastIndexOf('/') + 1)..]);
            var sums = await Http.GetStringAsync(assetUrl[..(assetUrl.LastIndexOf('/') + 1)] + "SHA256SUMS.txt", ct);
            return ParseSums(sums, name);
        }
        catch (HttpRequestException) { return null; }
    }

    internal static string? ParseSums(string sums, string name)
    {
        foreach (var line in sums.Split('\n'))
        {
            var m = System.Text.RegularExpressions.Regex.Match(line.Trim(), "^([0-9a-fA-F]{64})\\s+\\*?(.+)$");
            if (m.Success && m.Groups[2].Value.Trim().Equals(name, StringComparison.OrdinalIgnoreCase)) return m.Groups[1].Value;
        }
        return null;
    }

    private static async Task DownloadAsync(string url, string dest, long expectedSize, string? sha256,
                                            IProgress<double>? progress, CancellationToken ct)
    {
        var tmp = dest + ".part";
        using (var resp = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
        {
            resp.EnsureSuccessStatusCode();
            long total = resp.Content.Headers.ContentLength ?? expectedSize;
            await using var src = await resp.Content.ReadAsStreamAsync(ct);
            await using var fs = File.Create(tmp);
            var buf = new byte[1 << 16];
            long done = 0;
            int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }

        var len = new FileInfo(tmp).Length;
        if (expectedSize > 0 && len != expectedSize)
            throw new IOException($"Descarga incompleta ({len} de {expectedSize} bytes)");
        // Sin el hash de GitHub (busqueda por la web) se usa el SHA256SUMS.txt de la release; si tampoco esta, no se instala
        sha256 ??= await PublishedShaAsync(url, ct) ?? throw new IOException("No se pudo comprobar la descarga: falta SHA256SUMS.txt en la release");
        {
            await using var fs = File.OpenRead(tmp);
            var got = Convert.ToHexString(await SHA256.HashDataAsync(fs, ct));
            if (!got.Equals(sha256, StringComparison.OrdinalIgnoreCase))
                throw new IOException("La descarga no coincide con el hash publicado en GitHub");
        }
        File.Move(tmp, dest, overwrite: true);
    }
}
