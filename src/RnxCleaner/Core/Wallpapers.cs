using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// Fondos de pantalla: coleccion de GitHub dharmx/walls (por estilos) y Wallhaven (busqueda, solo contenido apto).
/// Las miniaturas se piden reducidas y se guardan en cache; el fondo completo se descarga a Imagenes\RNX Wallpapers
/// y se aplica con la API oficial de Windows (IDesktopWallpaper), en todos los monitores o en uno.
/// </summary>
public static class Wallpapers
{
    /// <summary>Un fondo. Source: "gh" (dharmx/walls) o "wh" (Wallhaven).</summary>
    public sealed record Item(string Source, string Id, string Name, string Style, string Thumb, string Full, int Width = 0, int Height = 0);

    private static readonly HttpClient Http = CreateHttp();

    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public static string CacheDir => Path.Combine(AppPaths.Root, "walls");
    public static string ThumbDir => Path.Combine(CacheDir, "thumbs");
    public static string DownloadDir => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "RNX Wallpapers");

    // ------------------------------------------------------------------
    //  Colecciones de GitHub (se actualizan solas: se vuelven a leer cada dia)
    // ------------------------------------------------------------------
    public sealed record Repo(string Name, string Branch, string Root);
    public sealed record Collection(string Id, string Name, Repo[] Repos);

    /// <summary>Bing: archivo de fondos diarios en 4K (niumoo/bing-wallpaper, se actualiza cada dia).</summary>
    public const string BingId = "bing";

    public static readonly Collection[] Collections =
    [
        new(BingId, "Bing 4K", [new("niumoo/bing-wallpaper", "main", "")]),
        new("cozy", "CozyPixels", [new("SleepyCatHey/CozyPixels", "main", "")]),
        new("makccr", "makccr", [new("makccr/wallpapers", "master", "wallpapers")]),
        new("ml4w", "ML4W", [new("mylinuxforwork/wallpaper", "main", "")]),
        new("bank", "Wallpaper Bank", [new("JaKooLit/Wallpaper-Bank", "main", "wallpapers")]),
        new("gruvbox", "Gruvbox", [new("AngelJumbo/gruvbox-wallpapers", "main", "wallpapers")]),
        new("os", "Pop!_OS · elementary", [new("pop-os/wallpapers", "master", "original"), new("elementary/wallpapers", "main", "backgrounds")]),
    ];

    private static readonly Dictionary<string, List<Item>> _col = [];

    public static async Task<List<Item>> CollectionAsync(Collection c, CancellationToken ct)
    {
        if (_col.TryGetValue(c.Id, out var done)) return done;
        var list = c.Id == BingId ? await BingAsync(ct) : [];
        if (c.Id != BingId)
            foreach (var r in c.Repos) list.AddRange(await RepoAsync(r, ct));
        return _col[c.Id] = list;
    }

    private static async Task<string> CachedAsync(string name, string url, TimeSpan maxAge, CancellationToken ct)
    {
        var cache = Path.Combine(CacheDir, name);
        if (File.Exists(cache) && DateTime.Now - File.GetLastWriteTime(cache) < maxAge) return await File.ReadAllTextAsync(cache, ct);
        try
        {
            var text = await Http.GetStringAsync(url, ct);
            Directory.CreateDirectory(CacheDir);
            await File.WriteAllTextAsync(cache, text, ct);
            return text;
        }
        catch when (File.Exists(cache)) { return await File.ReadAllTextAsync(cache, ct); }
    }

    private static async Task<List<Item>> RepoAsync(Repo r, CancellationToken ct)
    {
        var json = await CachedAsync(r.Name.Replace('/', '_') + ".json", $"https://api.github.com/repos/{r.Name}/git/trees/{r.Branch}?recursive=1", TimeSpan.FromDays(1), ct);
        var list = new List<Item>();
        using var doc = JsonDocument.Parse(json);
        foreach (var e in doc.RootElement.GetProperty("tree").EnumerateArray())
        {
            if (e.GetProperty("type").GetString() != "blob") continue;
            var path = e.GetProperty("path").GetString() ?? "";
            var ext = Path.GetExtension(path).ToLowerInvariant();
            if (ext is not (".jpg" or ".jpeg" or ".png") || path.StartsWith('.')) continue;
            if (r.Root.Length > 0 && !path.StartsWith(r.Root + "/", StringComparison.OrdinalIgnoreCase)) continue;
            if (e.TryGetProperty("size", out var sz) && sz.GetInt64() < 120_000) continue;   // iconos y miniaturas, no fondos
            var rel = r.Root.Length > 0 ? path[(r.Root.Length + 1)..] : path;
            var folder = Path.GetDirectoryName(rel)?.Replace('\\', '/') ?? "";
            var style = folder.Length == 0 ? "" : folder;
            var raw = $"https://raw.githubusercontent.com/{r.Name}/{r.Branch}/" + string.Join('/', path.Split('/').Select(Uri.EscapeDataString));
            var thumb = "https://wsrv.nl/?url=" + Uri.EscapeDataString(raw.Replace("https://", "")) + "&w=480&h=270&fit=cover&output=jpg&q=80";
            var name = Path.GetFileNameWithoutExtension(path).Replace('_', ' ').Replace('-', ' ');
            list.Add(new Item("gh", r.Name + ":" + path, name, style, thumb, raw));
        }
        return list;
    }

    /// <summary>Archivo de Bing: una foto 4K por dia desde 2021 (las mas nuevas primero). Categoria = ano.</summary>
    private static async Task<List<Item>> BingAsync(CancellationToken ct)
    {
        var md = await CachedAsync("bing.md", "https://raw.githubusercontent.com/niumoo/bing-wallpaper/main/bing-wallpaper.md", TimeSpan.FromHours(6), ct);
        var list = new List<Item>();
        var seen = new HashSet<string>();
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(md,
                     @"^(\d{4})-(\d{2})-(\d{2}) \| \[(.*?)\]\((https://[^)]*?th\?id=([^&)]+))", System.Text.RegularExpressions.RegexOptions.Multiline))
        {
            var id = m.Groups[6].Value;
            if (!seen.Add(id)) continue;
            var title = m.Groups[4].Value;
            int cut = title.LastIndexOf(" (©", StringComparison.Ordinal);
            if (cut < 0) cut = title.LastIndexOf("（©", StringComparison.Ordinal);
            if (cut < 0) cut = title.LastIndexOf(" (", StringComparison.Ordinal);
            var name = cut > 0 ? title[..cut] : title;
            var full = "https://www.bing.com/th?id=" + id;
            list.Add(new Item("bing", id, name, m.Groups[1].Value, full + "&w=480&h=270&rs=1&c=4", full, 3840, 2160));
        }
        return list;
    }

    /// <summary>Categorias (carpetas o anos) con su numero de fondos.</summary>
    public static List<(string Style, int Count)> Styles(List<Item> all, bool byName)
    {
        var g = all.Where(i => i.Style.Length > 0).GroupBy(i => i.Style).Select(g => (g.Key, g.Count())).Where(x => x.Item2 >= 3);
        return (byName ? g.OrderByDescending(x => x.Item1) : g.OrderByDescending(x => x.Item2)).ToList();
    }

    // ------------------------------------------------------------------
    //  Wallhaven (API publica, sin cuenta: solo fondos aptos para todos)
    // ------------------------------------------------------------------
    public static readonly string[] WhColors =
        ["660000", "990000", "cc0000", "cc3333", "ea4c88", "993399", "663399", "333399", "0066cc", "0099cc", "66cccc", "77cc33",
         "669900", "336600", "666600", "999900", "cccc33", "ffff00", "ffcc33", "ff9900", "ff6600", "cc6633", "996633", "663300",
         "000000", "999999", "cccccc", "ffffff", "424153"];

    public sealed record WhQuery(string Text = "", string Sort = "toplist", string Cats = "110", string Color = "", string MinRes = "", string Range = "1M");

    public static async Task<(List<Item> Items, int LastPage)> WallhavenAsync(WhQuery q, int page, CancellationToken ct)
    {
        var url = new StringBuilder("https://wallhaven.cc/api/v1/search?purity=100");
        url.Append("&categories=").Append(q.Cats is { Length: 3 } c && c != "000" ? c : "110");
        url.Append("&sorting=").Append(q.Sort);
        if (q.Sort == "toplist") url.Append("&topRange=").Append(q.Range);
        if (q.Text.Trim().Length > 0) url.Append("&q=").Append(Uri.EscapeDataString(q.Text.Trim()));
        if (q.Color.Length == 6) url.Append("&colors=").Append(q.Color);
        if (q.MinRes.Length > 0) url.Append("&atleast=").Append(q.MinRes);
        url.Append("&page=").Append(page);
        using var doc = JsonDocument.Parse(await Http.GetStringAsync(url.ToString(), ct));
        var list = new List<Item>();
        foreach (var e in doc.RootElement.GetProperty("data").EnumerateArray())
        {
            if (e.GetProperty("purity").GetString() != "sfw") continue;
            var id = e.GetProperty("id").GetString() ?? "";
            list.Add(new Item("wh", id, id, e.GetProperty("category").GetString() ?? "",
                e.GetProperty("thumbs").GetProperty("large").GetString() ?? "", e.GetProperty("path").GetString() ?? "",
                e.GetProperty("dimension_x").GetInt32(), e.GetProperty("dimension_y").GetInt32()));
        }
        int last = doc.RootElement.TryGetProperty("meta", out var m) && m.TryGetProperty("last_page", out var lp) && lp.ValueKind == JsonValueKind.Number ? lp.GetInt32() : page;
        return (list, last);
    }

    // ------------------------------------------------------------------
    //  Miniaturas y descargas
    // ------------------------------------------------------------------
    private static string Hash(string s) => Convert.ToHexString(SHA1.HashData(Encoding.UTF8.GetBytes(s)))[..16].ToLowerInvariant();

    private static readonly SemaphoreSlim ThumbGate = new(6);

    /// <summary>Ruta local de la miniatura (la descarga la primera vez).</summary>
    public static async Task<string?> ThumbAsync(Item it, CancellationToken ct)
    {
        var file = Path.Combine(ThumbDir, Hash(it.Thumb) + ".jpg");
        if (File.Exists(file)) return file;
        await ThumbGate.WaitAsync(ct);
        try
        {
            if (File.Exists(file)) return file;
            var bytes = await Http.GetByteArrayAsync(it.Thumb, ct);
            Directory.CreateDirectory(ThumbDir);
            await File.WriteAllBytesAsync(file, bytes, ct);
            return file;
        }
        catch (OperationCanceledException) { throw; }
        catch { return null; }
        finally { ThumbGate.Release(); }
    }

    /// <summary>Nombre del archivo descargado de un fondo (estable: el mismo fondo no se baja dos veces).</summary>
    public static string LocalFile(Item it)
    {
        var ext = Path.GetExtension(new Uri(it.Full).AbsolutePath);
        if (ext.Length is < 2 or > 5) ext = ".jpg";
        var baseName = it.Source switch
        {
            "wh" => "wallhaven-" + it.Id,
            "bing" => "bing-" + it.Id.Replace("OHR.", "").Split('_')[0],
            _ => it.Style + "-" + Path.GetFileNameWithoutExtension(it.Id),
        };
        foreach (var ch in Path.GetInvalidFileNameChars()) baseName = baseName.Replace(ch, '_');
        return Path.Combine(DownloadDir, baseName + ext);
    }

    public static bool IsDownloaded(Item it) => File.Exists(LocalFile(it));

    public static async Task<string> DownloadAsync(Item it, IProgress<double>? progress, CancellationToken ct)
    {
        var file = LocalFile(it);
        if (File.Exists(file)) return file;
        Directory.CreateDirectory(DownloadDir);
        using var resp = await Http.GetAsync(it.Full, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();
        var total = resp.Content.Headers.ContentLength ?? 0;
        var tmp = file + ".part";
        await using (var src = await resp.Content.ReadAsStreamAsync(ct))
        await using (var dst = File.Create(tmp))
        {
            var buf = new byte[81920];
            long done = 0; int n;
            while ((n = await src.ReadAsync(buf, ct)) > 0)
            {
                await dst.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (total > 0) progress?.Report((double)done / total);
            }
        }
        File.Move(tmp, file, true);
        Logger.Ok(T("lg.wall.downloaded", Path.GetFileName(file)));
        return file;
    }

    /// <summary>Fondos ya descargados (mas recientes primero).</summary>
    public static List<string> Downloaded()
    {
        if (!Directory.Exists(DownloadDir)) return [];
        return new DirectoryInfo(DownloadDir).EnumerateFiles().Where(f => f.Extension.ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp")
            .OrderByDescending(f => f.LastWriteTime).Select(f => f.FullName).ToList();
    }

    // ------------------------------------------------------------------
    //  Aplicar (IDesktopWallpaper: la misma API que usa Configuracion de Windows)
    // ------------------------------------------------------------------
    public static readonly string[] Fits = ["fill", "fit", "stretch", "center", "span", "tile"];

    private static int FitValue(string fit) => fit switch { "center" => 0, "tile" => 1, "stretch" => 2, "fit" => 3, "span" => 5, _ => 4 };

    public sealed record Monitor(string Id, int Left, int Top, int Width, int Height);

    /// <summary>Monitores conectados, en el orden de Windows, con su rectangulo en pixeles.</summary>
    public static List<Monitor> Monitors()
    {
        var list = new List<Monitor>();
        var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        try
        {
            dw.GetMonitorDevicePathCount(out var n);
            for (uint i = 0; i < n; i++)
            {
                dw.GetMonitorDevicePathAt(i, out var id);
                if (string.IsNullOrEmpty(id)) continue;
                try { dw.GetMonitorRECT(id, out var r); if (r.Right > r.Left) list.Add(new Monitor(id, r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top)); } catch { }
            }
        }
        finally { Marshal.ReleaseComObject(dw); }
        return list;
    }

    /// <summary>Pone el fondo en todos los monitores (monitorId vacio) o en uno.</summary>
    public static void Apply(string file, string monitorId, string fit)
    {
        var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        try
        {
            dw.SetPosition(FitValue(fit));
            dw.SetWallpaper(string.IsNullOrEmpty(monitorId) || fit == "span" ? null : monitorId, file);
        }
        finally { Marshal.ReleaseComObject(dw); }
        Logger.Ok(T("lg.wall.applied", Path.GetFileName(file)));
    }

    /// <summary>Ajuste actual (valor de Windows), para las pruebas.</summary>
    public static int Position()
    {
        var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        try { dw.GetPosition(out var p); return p; } finally { Marshal.ReleaseComObject(dw); }
    }

    public static void SetPosition(int p)
    {
        var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        try { dw.SetPosition(p); } finally { Marshal.ReleaseComObject(dw); }
    }

    /// <summary>Fondo actual de un monitor (o del primero), para las pruebas.</summary>
    public static string? Current(string? monitorId)
    {
        var dw = (IDesktopWallpaper)new DesktopWallpaperClass();
        try
        {
            if (string.IsNullOrEmpty(monitorId)) { dw.GetMonitorDevicePathAt(0, out var first); monitorId = first; }
            dw.GetWallpaper(monitorId, out var path);
            return path;
        }
        catch { return null; }
        finally { Marshal.ReleaseComObject(dw); }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left, Top, Right, Bottom; }

    [ComImport, Guid("B92B56A9-8B55-4E14-9A89-0199BBB6F93B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDesktopWallpaper
    {
        void SetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] string wallpaper);
        void GetWallpaper([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, [MarshalAs(UnmanagedType.LPWStr)] out string wallpaper);
        void GetMonitorDevicePathAt(uint monitorIndex, [MarshalAs(UnmanagedType.LPWStr)] out string monitorID);
        void GetMonitorDevicePathCount(out uint count);
        void GetMonitorRECT([MarshalAs(UnmanagedType.LPWStr)] string monitorID, out RECT displayRect);
        void SetBackgroundColor(uint color);
        void GetBackgroundColor(out uint color);
        void SetPosition(int position);
        void GetPosition(out int position);
        void SetSlideshow(IntPtr items);
        void GetSlideshow(out IntPtr items);
        void SetSlideshowOptions(int options, uint slideshowTick);
        void GetSlideshowOptions(out int options, out uint slideshowTick);
        void AdvanceSlideshow([MarshalAs(UnmanagedType.LPWStr)] string? monitorID, int direction);
        void GetStatus(out int state);
        void Enable([MarshalAs(UnmanagedType.Bool)] bool enable);
    }

    [ComImport, Guid("C2CF3110-460E-4fc1-B9D0-8A1C0C9CC4BD")]
    private class DesktopWallpaperClass { }
}
