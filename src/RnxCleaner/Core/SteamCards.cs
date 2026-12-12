using System.IO;
using System.Net;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Cromos de Steam (como Idle Master): inicio de sesion en la web de Steam con un QR que se escanea con la app
/// de Steam del movil (la contraseña nunca pasa por RNX), lectura de la pagina de insignias para saber cuantos
/// cromos quedan por juego, y "jugar" a esos juegos con el mismo proceso hijo de los logros para que caigan.
/// La sesion se guarda cifrada con la cuenta de Windows (DPAPI).
/// </summary>
public static partial class SteamCards
{
    public sealed record Account(ulong SteamId, string Name, string RefreshToken);
    public sealed record Badge(uint AppId, string Name, int Drops, double Hours);
    public sealed record QrStart(string ClientId, string RequestId, string Url, double Interval);

    private static string SessionFile => Path.Combine(AppPaths.Root, "steam_session.bin");
    private const string Api = "https://api.steampowered.com/IAuthenticationService/";

    private static readonly HttpClient Http = new(new HttpClientHandler { UseCookies = false, AutomaticDecompression = DecompressionMethods.All }) { Timeout = TimeSpan.FromSeconds(25) };

    static SteamCards() => Http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0 (Windows NT 10.0; Win64; x64) RNX-Cache-Cleaner");

    // ---------------------------------------------------------------- Inicio de sesion con QR

    private static async Task<JsonElement> PostAsync(string method, Dictionary<string, string> form, CancellationToken ct)
    {
        using var r = await Http.PostAsync(Api + method + "/v1/", new FormUrlEncodedContent(form), ct);
        var eresult = r.Headers.TryGetValues("x-eresult", out var ev) ? ev.FirstOrDefault() : null;
        if (!r.IsSuccessStatusCode || (eresult is not null && eresult != "1")) throw new SteamStats.SteamError(eresult == "9" ? "qrexpired" : "auth", $"{method}: HTTP {(int)r.StatusCode} EResult {eresult}");
        var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct)).RootElement;
        return doc.TryGetProperty("response", out var resp) ? resp : doc;
    }

    public static async Task<QrStart> BeginQrAsync(CancellationToken ct)
    {
        var r = await PostAsync("BeginAuthSessionViaQR", new() { ["device_friendly_name"] = "RNX Cache Cleaner", ["platform_type"] = "2" }, ct);
        return new QrStart(r.GetProperty("client_id").GetString()!, r.GetProperty("request_id").GetString()!,
                           r.GetProperty("challenge_url").GetString()!, r.TryGetProperty("interval", out var i) ? i.GetDouble() : 5);
    }

    /// <summary>Una consulta del estado del QR: la cuenta si ya se ha aprobado en el movil, un QR nuevo si ha caducado, o nada.</summary>
    public static async Task<(Account? acc, QrStart? renewed, bool scanned)> PollQrAsync(QrStart q, CancellationToken ct)
    {
        var r = await PostAsync("PollAuthSessionStatus", new() { ["client_id"] = q.ClientId, ["request_id"] = q.RequestId }, ct);
        if (r.TryGetProperty("refresh_token", out var rt) && rt.GetString() is { Length: > 0 } refresh)
        {
            var acc = new Account(SteamIdOf(refresh), r.TryGetProperty("account_name", out var an) ? an.GetString() ?? "" : "", refresh);
            Save(acc);
            if (r.TryGetProperty("access_token", out var at) && at.GetString() is { Length: > 0 } access) _access = (acc.SteamId, access, DateTime.UtcNow.AddHours(12));
            return (acc, null, true);
        }
        QrStart? renewed = r.TryGetProperty("new_challenge_url", out var nu) && nu.GetString() is { Length: > 0 } url
            ? q with { Url = url, ClientId = r.TryGetProperty("new_client_id", out var nc) ? nc.GetString() ?? q.ClientId : q.ClientId } : null;
        return (null, renewed, r.TryGetProperty("had_remote_interaction", out var hr) && hr.ValueKind == JsonValueKind.True);
    }

    /// <summary>La SteamID va dentro del token (JWT, campo "sub").</summary>
    private static ulong SteamIdOf(string jwt)
    {
        var part = jwt.Split('.')[1].Replace('-', '+').Replace('_', '/');
        part = part.PadRight(part.Length + (4 - part.Length % 4) % 4, '=');
        using var doc = JsonDocument.Parse(Convert.FromBase64String(part));
        return ulong.Parse(doc.RootElement.GetProperty("sub").GetString()!);
    }

    private static (ulong id, string token, DateTime until)? _access;

    private static async Task<string> AccessTokenAsync(Account acc, CancellationToken ct)
    {
        if (_access is { } a && a.id == acc.SteamId && a.until > DateTime.UtcNow) return a.token;
        var r = await PostAsync("GenerateAccessTokenForApp", new() { ["refresh_token"] = acc.RefreshToken, ["steamid"] = acc.SteamId.ToString() }, ct);
        var token = r.TryGetProperty("access_token", out var t) ? t.GetString() : null;
        if (string.IsNullOrEmpty(token)) throw new SteamStats.SteamError("relogin");
        if (r.TryGetProperty("refresh_token", out var nr) && nr.GetString() is { Length: > 0 } newRefresh) Save(acc with { RefreshToken = newRefresh });
        _access = (acc.SteamId, token, DateTime.UtcNow.AddHours(12));
        return token;
    }

    // ---------------------------------------------------------------- Sesion guardada (cifrada con DPAPI)

    [StructLayout(LayoutKind.Sequential)] private struct Blob { public int Size; public IntPtr Data; }
    [DllImport("crypt32.dll", SetLastError = true)] private static extern bool CryptProtectData(ref Blob input, string? desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("crypt32.dll", SetLastError = true)] private static extern bool CryptUnprotectData(ref Blob input, IntPtr desc, IntPtr entropy, IntPtr reserved, IntPtr prompt, int flags, out Blob output);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr p);

    private static byte[]? Dpapi(byte[] data, bool protect)
    {
        var inBlob = new Blob { Size = data.Length, Data = Marshal.AllocHGlobal(data.Length) };
        try
        {
            Marshal.Copy(data, 0, inBlob.Data, data.Length);
            bool ok = protect ? CryptProtectData(ref inBlob, "RNX Steam", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out var o)
                              : CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out o);
            if (!ok) return null;
            var r = new byte[o.Size];
            Marshal.Copy(o.Data, r, 0, o.Size);
            LocalFree(o.Data);
            return r;
        }
        finally { Marshal.FreeHGlobal(inBlob.Data); }
    }

    private static void Save(Account acc)
    {
        var enc = Dpapi(JsonSerializer.SerializeToUtf8Bytes(acc), true);
        if (enc is not null) File.WriteAllBytes(SessionFile, enc);
    }

    public static Account? Load()
    {
        try
        {
            if (!File.Exists(SessionFile)) return null;
            var raw = Dpapi(File.ReadAllBytes(SessionFile), false);
            return raw is null ? null : JsonSerializer.Deserialize<Account>(raw);
        }
        catch { return null; }
    }

    public static void Logout()
    {
        _access = null;
        try { File.Delete(SessionFile); } catch { }
    }

    // ---------------------------------------------------------------- Insignias (cromos que quedan)

    private static async Task<string> GetPageAsync(Account acc, string url, CancellationToken ct)
    {
        var token = await AccessTokenAsync(acc, ct);
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Add("Cookie", $"steamLoginSecure={acc.SteamId}%7C%7C{token}; Steam_Language=english");
        using var r = await Http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        var html = await r.Content.ReadAsStringAsync(ct);
        if (html.Contains("g_steamID = false")) { _access = null; throw new SteamStats.SteamError("relogin"); }
        return html;
    }

    [GeneratedRegex(@"<div class=""badge_row is_link"">")] private static partial Regex RowRx();
    [GeneratedRegex(@"/gamecards/(\d+)/")] private static partial Regex AppRx();
    [GeneratedRegex(@"<div class=""badge_title"">\s*(.*?)(?:&nbsp;|<)", RegexOptions.Singleline)] private static partial Regex TitleRx();
    [GeneratedRegex(@"<span class=""progress_info_bold"">\s*(\d+|No) card drops? remaining")] private static partial Regex DropsRx();
    [GeneratedRegex(@"badge_title_stats_playtime"">\s*([\d.,]+) hrs on record")] private static partial Regex HoursRx();
    [GeneratedRegex(@"class=""pagelink"" href=""\?p=(\d+)""")] private static partial Regex PageRx();

    /// <summary>Juegos con cromos por conseguir (y los que ya no tienen, con Drops = 0).</summary>
    public static async Task<List<Badge>> BadgesAsync(Account acc, CancellationToken ct)
    {
        var list = new Dictionary<uint, Badge>();
        int pages = 1;
        for (int p = 1; p <= pages; p++)
        {
            var html = await GetPageAsync(acc, $"https://steamcommunity.com/profiles/{acc.SteamId}/badges/?p={p}", ct);
            foreach (Match m in PageRx().Matches(html)) pages = Math.Max(pages, int.Parse(m.Groups[1].Value));
            pages = Math.Min(pages, 50);
            var parts = RowRx().Split(html);
            foreach (var row in parts.Skip(1))
            {
                var am = AppRx().Match(row);
                if (!am.Success || row.Contains("border=1") || !uint.TryParse(am.Groups[1].Value, out var app) || app is 368020 or 335590) continue;
                var dm = DropsRx().Match(row);
                if (!dm.Success) continue;
                int drops = dm.Groups[1].Value == "No" ? 0 : int.Parse(dm.Groups[1].Value);
                var hm = HoursRx().Match(row);
                double hours = hm.Success && double.TryParse(hm.Groups[1].Value.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) ? h : 0;
                var name = WebUtility.HtmlDecode(TitleRx().Match(row).Groups[1].Value).Trim();
                list[app] = new Badge(app, name.Length > 0 ? name : app.ToString(), drops, hours);
            }
        }
        return [.. list.Values.OrderByDescending(b => b.Drops).ThenBy(b => b.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    /// <summary>Cromos que quedan de un juego (su pagina de cromos).</summary>
    public static async Task<int?> DropsAsync(Account acc, uint app, CancellationToken ct)
    {
        var html = await GetPageAsync(acc, $"https://steamcommunity.com/profiles/{acc.SteamId}/gamecards/{app}/", ct);
        var m = DropsRx().Match(html);
        return m.Success ? m.Groups[1].Value == "No" ? 0 : int.Parse(m.Groups[1].Value) : null;
    }
}
