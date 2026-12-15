using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>Todo lo que el usuario puede cambiar del servidor. Vive en la carpeta de datos de RNX: borrar el servidor no lo pierde.</summary>
public sealed class Cs2ServerConfig
{
    public string Folder { get; set; } = "";
    public string Rcon { get; set; } = "";

    // Partida
    public string Name { get; set; } = "RNX Warmup";
    public string Mode { get; set; } = "dm";            // dm, tdm, casual, comp
    public string Map { get; set; } = "de_dust2";       // nombre de mapa o id del Workshop
    public int RoundMinutes { get; set; } = 60;
    public int RespawnProtection { get; set; } = 2;
    public bool BuyAnywhere { get; set; } = true;
    public string Ammo { get; set; } = "reserve";       // normal, reserve (recarga sin gastar reserva), infinite (sin recargar)

    // Bots
    public bool SmartBots { get; set; } = true;
    public int Bots { get; set; } = 20;
    public string Level { get; set; } = "Medium";       // mejorados: Low, Medium, High
    public int ValveLevel { get; set; } = 2;            // de Valve: 0-3
    public string Aim { get; set; } = "mixed";
    public string Nades { get; set; } = "normal";
    public string Weapon { get; set; } = "";            // vacio = compran ellos
    public bool PlayerLook { get; set; }                // bots con aspecto de jugador en el marcador

    // Al matar
    public bool RefillClip { get; set; } = true;
    public int HealthPerKill { get; set; } = 10;
    public int HealthPerHeadshot { get; set; } = 10;
    public int MaxHealth { get; set; } = 100;
    public bool Sounds { get; set; } = true;

    // Red y avanzado
    public bool Lan { get; set; }
    public string Password { get; set; } = "";
    public int Port { get; set; } = 27015;
    public int MaxPlayers { get; set; } = 32;
    public string Extra { get; set; } = "";

    private static string File => Path.Combine(AppPaths.Root, "cs2server.json");

    public static Cs2ServerConfig Load()
    {
        Cs2ServerConfig c;
        try { c = JsonSerializer.Deserialize<Cs2ServerConfig>(System.IO.File.ReadAllText(File)) ?? new(); } catch { c = new(); }
        var rcon = c.Rcon;
        c.Fix();
        if (c.Rcon != rcon) try { c.Save(); } catch { }   // la clave se genera una vez: si no se guarda, RNX no podria hablar con el servidor
        return c;
    }

    public void Fix()
    {
        if (string.IsNullOrWhiteSpace(Folder)) Folder = Cs2Server.DefaultFolder;
        if (Rcon.Length < 16 || !Rcon.All(char.IsAsciiLetterOrDigit)) Rcon = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        Name = Cs2Server.Clean(Name, 60); if (Name.Length == 0) Name = "RNX Warmup";
        Password = new string([.. (Password ?? "").Where(char.IsAsciiLetterOrDigit).Take(40)]);
        if (!Cs2Server.ValidMap(Map)) Map = "de_dust2";
        if (Weapon.Length > 0 && !Cs2Server.Weapons.Any(w => w.Id == Weapon)) Weapon = "";
        MaxPlayers = Math.Clamp(MaxPlayers, 2, 64);
        Bots = Math.Clamp(Bots, 0, MaxPlayers - 1);
        RoundMinutes = Math.Clamp(RoundMinutes, 1, 60);
        RespawnProtection = Math.Clamp(RespawnProtection, 0, 30);
        HealthPerKill = Math.Clamp(HealthPerKill, 0, 500);
        HealthPerHeadshot = Math.Clamp(HealthPerHeadshot, 0, 500);
        MaxHealth = Math.Clamp(MaxHealth, 100, 1000);
        ValveLevel = Math.Clamp(ValveLevel, 0, 3);
        Port = Math.Clamp(Port, 1024, 65535);
        Extra ??= "";
        if (Mode is not ("dm" or "tdm" or "casual" or "comp")) Mode = "dm";
        if (Level is not ("Low" or "Medium" or "High")) Level = "Medium";
        if (Aim is not ("mixed" or "head" or "body")) Aim = "mixed";
        if (Nades is not ("off" or "less" or "normal" or "more" or "max")) Nades = "normal";
        if (Ammo is not ("normal" or "reserve" or "infinite")) Ammo = "reserve";
    }

    public void Save()
    {
        Directory.CreateDirectory(AppPaths.Root);
        var tmp = File + ".tmp";
        System.IO.File.WriteAllText(tmp, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        System.IO.File.Move(tmp, File, true);
    }

    /// <summary>Lo que solo cambia al reiniciar el servidor.</summary>
    public string RestartKey => string.Join("|", Mode, SmartBots, Level, PlayerLook, Sounds, Lan, Port, MaxPlayers, Folder);
}

/// <summary>
/// Servidor local de CS2 para calentar: se descarga con SteamCMD (de Valve) en su propia carpeta, separado del juego instalado,
/// asi que los mods nunca entran en el CS2 con el que se juega online. Metamod, CounterStrikeSharp y los bots mejorados se bajan
/// de sus publicaciones oficiales en GitHub y se comprueba su SHA-256. Se controla por RCON. Todo corre como usuario normal.
/// </summary>
public static class Cs2Server
{
    public const string FirewallRule = "RNX CS2 Server";
    private const string QuakeAddon = "3461824328";

    public sealed record Weapon(string Id, string Name);
    public static readonly Weapon[] Weapons =
    [
        new("ak47", "AK-47"), new("m4a1", "M4A4"), new("m4a1_silencer", "M4A1-S"), new("awp", "AWP"), new("ssg08", "SSG 08"), new("galilar", "Galil AR"), new("famas", "FAMAS"),
        new("aug", "AUG"), new("sg556", "SG 553"), new("deagle", "Desert Eagle"), new("revolver", "R8"), new("p250", "P250"), new("fn57", "Five-SeveN"), new("cz75a", "CZ75"), new("elite", "Dual Berettas"),
        new("mac10", "MAC-10"), new("mp9", "MP9"), new("mp7", "MP7"), new("mp5sd", "MP5-SD"), new("ump45", "UMP-45"), new("p90", "P90"), new("bizon", "PP-Bizon"),
        new("nova", "Nova"), new("xm1014", "XM1014"), new("mag7", "MAG-7"), new("sawedoff", "Sawed-Off"), new("negev", "Negev"), new("m249", "M249"), new("scar20", "SCAR-20"), new("g3sg1", "G3SG1"),
    ];
    private static readonly HashSet<string> Pistols = ["deagle", "revolver", "p250", "fn57", "cz75a", "elite"];

    /// <summary>Mapas que se ensenan si el servidor aun no esta descargado.</summary>
    private static readonly string[] KnownMaps = ["de_dust2", "de_mirage", "de_inferno", "de_nuke", "de_ancient", "de_anubis", "de_overpass", "de_train", "de_vertigo", "de_cache"];

    public static string DefaultFolder
    {
        get
        {
            var docs = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
            // 67 GB no deben acabar en la nube, y SteamCMD y los mods fallan con letras fuera del ingles en la ruta
            return docs.Length == 0 || InOneDrive(docs) || !docs.All(char.IsAscii)
                ? Path.Combine(Path.GetPathRoot(Sys.WinDir)!, "RNX", "CS2Server")
                : Path.Combine(docs, "RNX", "CS2Server");
        }
    }

    public static bool InOneDrive(string path) =>
        new[] { "OneDrive", "OneDriveConsumer", "OneDriveCommercial" }.Select(Environment.GetEnvironmentVariable)
            .Any(o => !string.IsNullOrEmpty(o) && (path.TrimEnd('\\') + "\\").StartsWith(o.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase));

    // ---- Rutas
    private static string Server(Cs2ServerConfig c) => Path.Combine(c.Folder, "server");
    private static string Csgo(Cs2ServerConfig c) => Path.Combine(Server(c), "game", "csgo");
    public static string Exe(Cs2ServerConfig c) => Path.Combine(Server(c), "game", "bin", "win64", "cs2.exe");
    private static string SteamCmd(Cs2ServerConfig c) => Path.Combine(c.Folder, "steamcmd", "steamcmd.exe");
    private static string Mods(Cs2ServerConfig c) => Path.Combine(c.Folder, "mods");
    private static string Acf(Cs2ServerConfig c) => Path.Combine(Server(c), "steamapps", "appmanifest_730.acf");

    internal static string Clean(string? s, int max)
    {
        s = new string([.. (s ?? "").Where(ch => !char.IsControl(ch) && ch is not ('"' or ';' or '%' or '\\'))]).Trim();
        return s.Length > max ? s[..max] : s;
    }

    public static bool ValidMap(string? m) => Regex.IsMatch(m ?? "", @"^([a-z]{2,4}_[a-z0-9_]{1,40}|\d{6,12})\z");
    public static bool IsWorkshop(string m) => m.Length > 0 && m.All(char.IsAsciiDigit);

    /// <summary>Id del Workshop a partir de un enlace o del propio numero.</summary>
    public static string? WorkshopId(string text)
    {
        var m = Regex.Match(text.Trim(), @"(?:[?&]id=|^)(\d{6,12})(?:\D|$)");
        return m.Success ? m.Groups[1].Value : null;
    }

    // ------------------------------------------------------------------
    //  Estado
    // ------------------------------------------------------------------
    public sealed record Status(bool Installed, bool Partial, bool ModsInstalled, bool Running, string? BuildId, string? BotsVersion, long FreeBytes);

    /// <summary>Descargado del todo (StateFlags 4 = instalado).</summary>
    public static bool Installed(Cs2ServerConfig c) => File.Exists(Exe(c)) && int.TryParse(AcfValue(c, "StateFlags"), out var f) && (f & 4) != 0;

    public static Status Read(Cs2ServerConfig c)
    {
        bool inst = Installed(c);
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(c.Folder))!).AvailableFreeSpace; } catch { }
        var v = ModVersions(c);
        return new Status(inst, !inst && Directory.Exists(Path.Combine(Server(c), "steamapps")), v.ContainsKey("bots"), Running(c), AcfValue(c, "buildid"), v.GetValueOrDefault("bots"), free);
    }

    private static string? AcfValue(Cs2ServerConfig c, string key)
    {
        try
        {
            using var fs = new FileStream(Acf(c), FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            using var r = new StreamReader(fs);
            var m = Regex.Match(r.ReadToEnd(), "\"" + key + "\"\\s+\"([^\"]*)\"");
            return m.Success ? m.Groups[1].Value : null;
        }
        catch { return null; }
    }

    /// <summary>Progreso de la descarga leido del manifiesto de Steam: bytes hechos y totales.</summary>
    public static (long Done, long Total, bool Installing) Progress(Cs2ServerConfig c)
    {
        long N(string k) => long.TryParse(AcfValue(c, k), out var v) ? v : 0;
        long d = N("BytesDownloaded"), t = N("BytesToDownload");
        return t > 0 && d >= t ? (N("BytesStaged"), N("BytesToStage"), true) : (d, t, false);
    }

    public static List<string> Maps(Cs2ServerConfig c)
    {
        try
        {
            var l = Directory.EnumerateFiles(Path.Combine(Csgo(c), "maps"), "*.vpk").Select(f => Path.GetFileNameWithoutExtension(f)!)
                .Where(n => Regex.IsMatch(n, "^(de|cs|ar)_") && !n.EndsWith("_vanity")).ToList();
            if (l.Count > 0) return [.. KnownMaps.Where(l.Contains), .. l.Except(KnownMaps).Order()];
        }
        catch { }
        return [.. KnownMaps];
    }

    /// <summary>Procesos cuyo ejecutable esta dentro de la carpeta (el servidor o su SteamCMD), nunca el CS2 del usuario.</summary>
    private static List<Process> Own(Cs2ServerConfig c, string name)
    {
        var root = Path.GetFullPath(c.Folder).TrimEnd('\\') + "\\";
        var list = new List<Process>();
        foreach (var p in Process.GetProcessesByName(name))
        {
            string? path = null;
            try { path = p.MainModule?.FileName; } catch { }
            if (path?.StartsWith(root, StringComparison.OrdinalIgnoreCase) == true) list.Add(p); else p.Dispose();
        }
        return list;
    }

    public static bool Running(Cs2ServerConfig c) { var l = Own(c, "cs2"); l.ForEach(p => p.Dispose()); return l.Count > 0; }

    /// <summary>El servidor tambien se llama cs2.exe: el resto de RNX no debe confundirlo con el juego.</summary>
    public static bool IsServerProcess(Process p)
    {
        try { return p.MainModule?.FileName is { } f && f.StartsWith(Path.GetFullPath(Cs2ServerConfig.Load().Folder).TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase); }
        catch { return false; }
    }

    // ------------------------------------------------------------------
    //  Instalar y actualizar
    // ------------------------------------------------------------------
    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(20) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public const long NeededBytes = 75L << 30;

    /// <summary>Descarga o actualiza el servidor y los mods. Si se corta, la siguiente vez sigue por donde iba.</summary>
    public static async Task InstallAsync(Cs2ServerConfig c, IProgress<(string Step, double Percent)> progress, CancellationToken ct)
    {
        if (!Path.GetFullPath(c.Folder).All(char.IsAscii)) throw new InvalidOperationException(Loc.T("sv.e.ascii"));
        if (Running(c)) throw new InvalidOperationException(Loc.T("sv.e.running"));
        if (Read(c) is { Installed: false, Partial: false, FreeBytes: > 0 and < NeededBytes }) throw new InvalidOperationException(Loc.T("sv.e.space"));
        Directory.CreateDirectory(Path.Combine(c.Folder, "steamcmd"));
        foreach (var p in Own(c, "steamcmd")) using (p) try { p.Kill(true); p.WaitForExit(5000); } catch { }   // resto de una descarga anterior

        if (!File.Exists(SteamCmd(c)))
        {
            progress.Report(("steamcmd", -1));
            var zip = await Http.GetByteArrayAsync("https://steamcdn-a.akamaihd.net/client/installer/steamcmd.zip", ct);
            using var za = new ZipArchive(new MemoryStream(zip));
            za.ExtractToDirectory(Path.GetDirectoryName(SteamCmd(c))!, true);
        }

        for (int attempt = 1; ; attempt++)
        {
            progress.Report(("game", -1));
            using var watch = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var ticker = Task.Run(async () =>
            {
                while (!watch.IsCancellationRequested)
                {
                    var (d, t, staging) = Progress(c);
                    if (t > 0) progress.Report((staging ? "staging" : "game", Math.Min(100, d * 100.0 / t)));
                    try { await Task.Delay(2000, watch.Token); } catch (OperationCanceledException) { }
                }
            }, CancellationToken.None);
            Unelevated.Result r;
            try
            {
                r = await Unelevated.RunAsync($"\"{SteamCmd(c)}\" +force_install_dir \"{Server(c)}\" +login anonymous +app_update 730 validate +quit", TimeSpan.FromHours(24), ct);
            }
            catch (OperationCanceledException)
            {
                foreach (var p in Own(c, "steamcmd")) using (p) try { p.Kill(true); } catch { }
                throw;
            }
            finally { watch.Cancel(); await ticker; }
            // SteamCMD devuelve codigos raros aunque vaya bien (y la primera vez solo se actualiza a si mismo): manda el manifiesto
            if (Installed(c) && r.Output.Contains("Success! App '730'", StringComparison.OrdinalIgnoreCase)) break;
            if (attempt >= 4)
            {
                Logger.Detail("SteamCMD: " + (r.Output.Length > 800 ? r.Output[^800..] : r.Output));
                throw new InvalidOperationException(Loc.T("sv.e.download"));
            }
        }
        await InstallModsAsync(c, progress, ct);
    }

    private static Dictionary<string, string> ModVersions(Cs2ServerConfig c)
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(Path.Combine(Mods(c), "versions.json"))) ?? []; } catch { return []; }
    }

    /// <summary>Tag, archivo y SHA-256: la version probada con esta version de RNX, por si la API de GitHub no responde (limite por hora).</summary>
    private static readonly (string Id, string Repo, string Asset, string Tag, string File, string Sha)[] Packages =
    [
        // Este trae tambien Metamod y CounterStrikeSharp en las versiones con las que su autor lo ha probado
        ("bots", "ed0ard/CS2-Bot-Improver", @"^CS2BotImprover_rules_unchanged\.zip$",
            "v1.4.10", "CS2BotImprover_rules_unchanged.zip", "677bbe18039a3dff6069832214bbb2254b38e446f30787bcb1963f3a22c41636"),
        ("addons", "Source2ZE/MultiAddonManager", @"windows\.zip$",
            "v1.7.5", "MultiAddonManager-v1.7.5-windows.zip", "9bf94b8ce32fc13a9dcd062ac954518be9f59cf1abff78ebe0f1988c0c8a99e7"),
        ("sounds", "Kandru/cs2-quake-sounds", @"release.*\.zip$",
            "26.08.1", "cs2-quake-sounds-release-26.08.1.zip", "beedaba337f589848cc4747292b6f342a7aff3e405cb37a9fdb575c65fda98ba"),
    ];

    /// <summary>Descarga las versiones nuevas de los mods a la carpeta mods (al servidor se copian al arrancar).</summary>
    public static async Task InstallModsAsync(Cs2ServerConfig c, IProgress<(string Step, double Percent)>? progress, CancellationToken ct)
    {
        Directory.CreateDirectory(Mods(c));
        var ver = ModVersions(c);
        foreach (var (id, repo, asset, okTag, okFile, okSha) in Packages)
        {
            progress?.Report(("mods", -1));
            var dir = Path.Combine(Mods(c), id);
            try
            {
                string tag, url, sha;
                try
                {
                    var rel = JsonNode.Parse(await Http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct))!;
                    tag = (string)rel["tag_name"]!;
                    var a = rel["assets"]!.AsArray().First(x => Regex.IsMatch((string)x!["name"]!, asset))!;
                    url = (string)a["browser_download_url"]!;
                    sha = (string?)a["digest"] is { } d && d.StartsWith("sha256:") ? d[7..] : throw new InvalidOperationException("sin SHA-256");
                }
                catch (Exception ex) when (ex is not OperationCanceledException && !Directory.Exists(dir))
                {
                    Logger.Detail($"CS2 server: {repo}: {ex.Message} -> {okTag}");
                    (tag, url, sha) = (okTag, $"https://github.com/{repo}/releases/download/{okTag}/{okFile}", okSha);
                }
                if (ver.GetValueOrDefault(id) == tag && Directory.Exists(dir)) continue;
                var bytes = await Http.GetByteArrayAsync(url, ct);
                if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException(repo + ": SHA-256 distinto");
                var tmp = dir + ".new";
                if (Directory.Exists(tmp)) Directory.Delete(tmp, true);
                using (var za = new ZipArchive(new MemoryStream(bytes))) za.ExtractToDirectory(tmp, true);
                if (id == "bots")
                {
                    // Su panel, sus gameinfo y las skins para bots no se usan
                    foreach (var f in new[] { "Panel.exe", "gameinfo.gi" }) File.Delete(Path.Combine(tmp, f));
                    foreach (var d in new[] { "backup", @"addons\counterstrikesharp\plugins\BotRandomizer" }) if (Directory.Exists(Path.Combine(tmp, d))) Directory.Delete(Path.Combine(tmp, d), true);
                    if (!Directory.Exists(Path.Combine(tmp, "addons", "counterstrikesharp", "dotnet"))) throw new InvalidOperationException(repo + ": incompleto");
                }
                if (Directory.Exists(dir)) Directory.Delete(dir, true);
                Directory.Move(tmp, dir);
                ver[id] = tag;
                File.WriteAllText(Path.Combine(Mods(c), "versions.json"), JsonSerializer.Serialize(ver));
                Logger.Info($"CS2 server: {repo} {tag}");
            }
            catch (Exception ex) when (ex is not OperationCanceledException && Directory.Exists(dir))
            {
                Logger.Warn($"CS2 server: {repo}: {ex.Message}");   // sin red o API limitada: se sigue con la version que ya hay
            }
        }
    }

    // ------------------------------------------------------------------
    //  Preparar los archivos antes de arrancar
    // ------------------------------------------------------------------
    private static void CopyTree(string from, string to, Func<string, bool>? skip = null)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(from, f);
            if (skip?.Invoke(rel) == true) continue;
            var dst = new FileInfo(Path.Combine(to, rel));
            var src = new FileInfo(f);
            if (dst.Exists && dst.Length == src.Length && dst.LastWriteTimeUtc == src.LastWriteTimeUtc) continue;
            dst.Directory!.Create();
            src.CopyTo(dst.FullName, true);
        }
    }

    private static void Drop(string path)
    {
        if (Directory.Exists(path)) Directory.Delete(path, true);
        else if (File.Exists(path)) File.Delete(path);
    }

    private static void Extract(string resource, string to, bool overwrite)
    {
        if (!overwrite && File.Exists(to)) return;
        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
        using var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("cs2server." + resource)!;
        using var f = File.Create(to);
        s.CopyTo(f);
    }

    private static readonly string[] BotPlugins = ["BotAI", "BotAimImprover", "BotBuy", "BotControllerImpl", "BotHiderImpl", "BotState", "NadeSystem", "RoundDamageRecap"];

    /// <summary>Deja en el servidor justo los mods elegidos. Los plugins que haya puesto el usuario por su cuenta no se tocan.</summary>
    public static void Prepare(Cs2ServerConfig c, bool mods)
    {
        var csgo = Csgo(c);
        var plugins = Path.Combine(csgo, "addons", "counterstrikesharp", "plugins");
        var meta = Path.Combine(csgo, "addons", "metamod");
        var bots = Path.Combine(Mods(c), "bots");
        bool smart = mods && c.SmartBots;

        if (mods)
        {
            if (!Directory.Exists(bots)) throw new InvalidOperationException(Loc.T("sv.e.mods"));
            CopyTree(Path.Combine(bots, "addons"), Path.Combine(csgo, "addons"), rel =>
                rel.EndsWith("RayTrace.vdf") || rel.EndsWith("core.json") && File.Exists(Path.Combine(csgo, "addons", rel)));
            if (!c.SmartBots)
            {
                foreach (var p in BotPlugins) Drop(Path.Combine(plugins, p));
                foreach (var v in new[] { "BotController", "BotHider", "BotVision" }) Drop(Path.Combine(meta, v + ".vdf"));
            }
            else if (!c.PlayerLook) { Drop(Path.Combine(plugins, "BotHiderImpl")); Drop(Path.Combine(meta, "BotHider.vdf")); }

            if (c.Sounds && Directory.Exists(Path.Combine(Mods(c), "sounds")) && Directory.Exists(Path.Combine(Mods(c), "addons")))
            {
                // El zip puede traer la carpeta del plugin suelta o dentro de addons
                var dll = Directory.EnumerateFiles(Path.Combine(Mods(c), "sounds"), "QuakeSounds.dll", SearchOption.AllDirectories).First();
                CopyTree(Path.GetDirectoryName(dll)!, Path.Combine(plugins, "QuakeSounds"));
                Extract("QuakeSounds.json", Path.Combine(csgo, "addons", "counterstrikesharp", "configs", "plugins", "QuakeSounds", "QuakeSounds.json"), false);
                CopyTree(Path.Combine(Mods(c), "addons"), csgo, rel => rel.EndsWith("multiaddonmanager.cfg", StringComparison.OrdinalIgnoreCase));
                var cfg = Path.Combine(csgo, "cfg", "multiaddonmanager", "multiaddonmanager.cfg");
                Directory.CreateDirectory(Path.GetDirectoryName(cfg)!);
                File.WriteAllText(cfg, $"// RNX: sonidos de bajas (Workshop)\r\nmm_extra_addons \"{QuakeAddon}\"\r\n");
            }
            else { Drop(Path.Combine(plugins, "QuakeSounds")); Drop(Path.Combine(meta, "multiaddonmanager.vdf")); }

            Extract("RefillOnKill.dll", Path.Combine(plugins, "RefillOnKill", "RefillOnKill.dll"), true);
            WriteRefill(c);

            // Las normas de Valve para servidores: sin skins falsas ni cambios en los jugadores
            var core = Path.Combine(csgo, "addons", "counterstrikesharp", "configs", "core.json");
            var j = JsonNode.Parse(File.ReadAllText(core))!;
            j["FollowCS2ServerGuidelines"] = true;
            File.WriteAllText(core, j.ToJsonString(new JsonSerializerOptions { WriteIndented = true }));
        }

        // Los .cfg de reglas del mod de bots solo estan mientras se usan
        var modCfg = Path.Combine(bots, "cfg");
        if (Directory.Exists(modCfg))
        {
            if (smart) CopyTree(modCfg, Path.Combine(csgo, "cfg"));
            else foreach (var f in Directory.EnumerateFiles(modCfg)) Drop(Path.Combine(csgo, "cfg", Path.GetFileName(f)));
        }
        if (smart)
        {
            Directory.CreateDirectory(Path.Combine(csgo, "overrides"));
            File.Copy(Path.Combine(bots, "overrides", c.Level, "botprofile.vpk"), Path.Combine(csgo, "overrides", "botprofile.vpk"), true);
        }

        // gameinfo.gi: cada actualizacion de CS2 lo deja de fabrica
        var gi = Path.Combine(csgo, "gameinfo.gi");
        var text = File.ReadAllText(gi);
        var now = GameInfo(text, mods, smart);
        if (now != text) File.WriteAllText(gi, now, new UTF8Encoding(false));
        WriteCfg(c, smart);
    }

    internal static string GameInfo(string text, bool metamod, bool botProfile)
    {
        text = Regex.Replace(text, @"(?m)^[ \t]*Game[ \t]+csgo/(addons/metamod|overrides/botprofile\.vpk)[ \t]*\r?\n", "");
        var add = (botProfile ? "$1Game$2csgo/overrides/botprofile.vpk\r\n" : "") + (metamod ? "$1Game$2csgo/addons/metamod\r\n" : "");
        if (add.Length == 0) return text;
        var r = new Regex(@"(?m)^([ \t]*)Game([ \t]+)csgo[ \t]*\r?$").Replace(text, add + "$0", 1);
        return r != text ? r : throw new InvalidOperationException("gameinfo.gi");
    }

    private static void WriteRefill(Cs2ServerConfig c)
    {
        var f = Path.Combine(Csgo(c), "addons", "counterstrikesharp", "configs", "plugins", "RefillOnKill", "RefillOnKill.json");
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllText(f, JsonSerializer.Serialize(new Dictionary<string, object>
        {
            ["refill_clip"] = c.RefillClip, ["health_per_kill"] = c.HealthPerKill, ["health_per_headshot"] = c.HealthPerHeadshot, ["max_health"] = c.MaxHealth, ["ConfigVersion"] = 1,
        }));
    }

    private static (int Type, int Mode, string Cfg) ModeInfo(string mode) => mode switch
    {
        "comp" => (0, 1, "gamemode_competitive_server.cfg"),
        "casual" => (0, 0, "gamemode_casual_server.cfg"),
        _ => (1, 2, "gamemode_deathmatch_server.cfg"),
    };

    /// <summary>Las reglas, en el .cfg que CS2 ejecuta al cargar cada mapa de ese modo.</summary>
    internal static string Cfg(Cs2ServerConfig c, bool smart)
    {
        var s = new StringBuilder("// Lo escribe RNX Cache Cleaner. Para comandos propios usa \"Comandos extra\" en la pagina del servidor.\r\n");
        void A(string k, object v) => s.Append(k).Append(" \"").Append(v).Append("\"\r\n");
        A("hostname", c.Name);
        A("sv_password", c.Password);
        A("sv_lan", 1);
        A("sv_hibernate_when_empty", 0);   // hibernando y vacio, CS2 no mete ni saca bots: los cambios no se aplicarian
        if (c.Mode is "dm" or "tdm")
        {
            A("mp_teammates_are_enemies", c.Mode == "dm" ? 1 : 0);
            A("mp_timelimit", 0);
            foreach (var k in new[] { "mp_roundtime", "mp_roundtime_defuse", "mp_roundtime_hostage" }) A(k, c.RoundMinutes);
            foreach (var k in new[] { "mp_maxrounds", "mp_fraglimit", "mp_winlimit", "mp_match_can_clinch", "mp_match_end_restart", "mp_match_end_changelevel", "mp_limitteams" }) A(k, 0);
            foreach (var k in new[] { "mp_ignore_round_win_conditions", "mp_respawn_on_death_ct", "mp_respawn_on_death_t", "mp_autoteambalance" }) A(k, 1);
            A("mp_respawn_immunitytime", c.RespawnProtection);
            A("mp_buy_anywhere", c.BuyAnywhere ? 1 : 0);
            A("mp_buytime", c.BuyAnywhere ? 99999 : 20);
        }
        A("sv_infinite_ammo", c.Ammo switch { "infinite" => 1, "reserve" => 2, _ => 0 });
        A("bot_quota_mode", "fill");
        A("bot_quota", c.Bots);
        A("bot_join_after_player", 0);
        A("bot_chatter", "off");
        if (smart)
        {
            s.Append("bot_aim ").Append(c.Aim).Append("\r\nbot_nades ").Append(c.Nades).Append("\r\n");
            s.Append("bot_loadout \"").Append(c.Weapon.Length == 0 ? "" : c.Weapon + (Pistols.Contains(c.Weapon) ? "" : " tec9") + " vesthelm defuser").Append("\"\r\n");
        }
        else { A("sv_cheats", 0); A("bot_difficulty", c.ValveLevel); }
        if (c.Extra.Trim().Length > 0) s.Append("\r\n// Comandos extra\r\n").Append(c.Extra.Trim().Replace("\r\n", "\n").Replace("\n", "\r\n")).Append("\r\n");
        return s.ToString();
    }

    private static void WriteCfg(Cs2ServerConfig c, bool smart) =>
        File.WriteAllText(Path.Combine(Csgo(c), "cfg", ModeInfo(c.Mode).Cfg), Cfg(c, smart), new UTF8Encoding(false));

    // ------------------------------------------------------------------
    //  Arrancar, parar y aplicar en caliente
    // ------------------------------------------------------------------
    internal static string Arguments(Cs2ServerConfig c, bool mods)
    {
        var (t, m, _) = ModeInfo(c.Mode);
        return $"-dedicated -console -usercon{(c.Lan ? "" : " -ip 127.0.0.1")} -port {c.Port} -maxplayers {c.MaxPlayers}{(mods ? " -disable_workshop_command_filtering" : "")} " +
               $"+game_type {t} +game_mode {m} +sv_lan 1 +rcon_password {c.Rcon} {(IsWorkshop(c.Map) ? "+host_workshop_map" : "+map")} {c.Map}";
    }

    /// <summary>Arranca y espera a que responda.</summary>
    public static async Task StartAsync(Cs2ServerConfig c, bool mods, CancellationToken ct)
    {
        if (Running(c)) return;
        if (PortBusy(c.Port)) throw new InvalidOperationException(Loc.T("sv.e.port", c.Port));
        await Task.Run(() => Prepare(c, mods), ct);
        await FirewallAsync(c, ct);
        var exe = Exe(c);
        // Sin la variable NoDefaultCurrentDirectoryInExePath: con ella CS2 no encuentra sus propias DLL
        await Unelevated.RunAsync($"set NoDefaultCurrentDirectoryInExePath=& start \"\" /min /D \"{Path.GetDirectoryName(exe)}\" \"{exe}\" {Arguments(c, mods)}", TimeSpan.FromSeconds(30), ct);
        var end = DateTime.Now.AddSeconds(150);
        bool seen = false;
        while (DateTime.Now < end)
        {
            await Task.Delay(1000, ct);
            if (Running(c)) seen = true;
            else if (seen) throw new InvalidOperationException(Loc.T(mods ? "sv.e.crash" : "sv.e.crash0"));
            if (seen && await InfoAsync(c, ct) is { Map.Length: > 0 }) return;
        }
        throw new TimeoutException(Loc.T("sv.e.slow"));
    }

    private static bool PortBusy(int port)
    {
        try { var g = System.Net.NetworkInformation.IPGlobalProperties.GetIPGlobalProperties(); return g.GetActiveTcpListeners().Any(e => e.Port == port) || g.GetActiveUdpListeners().Any(e => e.Port == port); }
        catch { return false; }
    }

    public static async Task StopAsync(Cs2ServerConfig c)
    {
        try { await RconAsync(c, CancellationToken.None, "quit"); } catch { }
        for (int i = 0; i < 20 && Running(c); i++) await Task.Delay(500);
        foreach (var p in Own(c, "cs2")) using (p) try { p.Kill(true); p.WaitForExit(5000); } catch { }
    }

    /// <summary>Aplica la configuracion al servidor en marcha (lo que no necesita reiniciar).</summary>
    public static async Task ApplyAsync(Cs2ServerConfig c, bool mods, CancellationToken ct)
    {
        WriteCfg(c, mods && c.SmartBots);
        if (mods) WriteRefill(c);
        List<string> cmds = ["exec " + ModeInfo(c.Mode).Cfg];
        if (mods) cmds.Add("css_plugins reload RefillOnKill");
        await RconAsync(c, ct, [.. cmds]);
    }

    public static Task<string> ChangeMapAsync(Cs2ServerConfig c, CancellationToken ct) =>
        RconAsync(c, ct, (IsWorkshop(c.Map) ? "host_workshop_map " : "map ") + c.Map);

    public sealed record Info(string Map, int Players, int Bots);

    public static async Task<Info?> InfoAsync(Cs2ServerConfig c, CancellationToken ct)
    {
        try
        {
            var t = await RconAsync(c, ct, "status");
            var map = Regex.Match(t, @"\[1:\s*(\S+)\s*\|");
            var pl = Regex.Match(t, @"players\s*:\s*(\d+) humans, (\d+) bots");
            return new Info(map.Groups[1].Value.Split('/')[^1], pl.Success ? int.Parse(pl.Groups[1].Value) : 0, pl.Success ? int.Parse(pl.Groups[2].Value) : 0);
        }
        catch (Exception ex) when (ex is SocketException or IOException or InvalidOperationException || ex is OperationCanceledException && !ct.IsCancellationRequested) { return null; }
    }

    /// <summary>Protocolo RCON de Source: devuelve lo que responde el servidor.</summary>
    public static async Task<string> RconAsync(Cs2ServerConfig c, CancellationToken ct, params string[] commands)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(TimeSpan.FromSeconds(12));
        using var tcp = new TcpClient();
        await tcp.ConnectAsync("127.0.0.1", c.Port, cts.Token);
        var net = tcp.GetStream();
        async Task Send(int id, int type, string body)
        {
            var b = Encoding.UTF8.GetBytes(body);
            var buf = new byte[14 + b.Length];
            BitConverter.TryWriteBytes(buf.AsSpan(0), 10 + b.Length);
            BitConverter.TryWriteBytes(buf.AsSpan(4), id);
            BitConverter.TryWriteBytes(buf.AsSpan(8), type);
            b.CopyTo(buf, 12);
            await net.WriteAsync(buf, cts.Token);
        }
        async Task<(int Id, int Type, string Body)> Recv()
        {
            var h = new byte[4];
            await net.ReadExactlyAsync(h, cts.Token);
            int n = BitConverter.ToInt32(h);
            if (n is < 10 or > 1 << 20) throw new IOException("RCON");
            var d = new byte[n];
            await net.ReadExactlyAsync(d, cts.Token);
            return (BitConverter.ToInt32(d, 0), BitConverter.ToInt32(d, 4), Encoding.UTF8.GetString(d, 8, n - 10));
        }
        await Send(1, 3, c.Rcon);
        while (true)
        {
            var r = await Recv();
            if (r.Type != 2) continue;
            if (r.Id == -1) throw new InvalidOperationException("RCON: password");
            break;
        }
        var output = new StringBuilder();
        int next = 10;
        foreach (var cmd in commands)
        {
            await Send(++next, 2, cmd);
            // La respuesta puede venir en varios trozos: se da por terminada tras un momento sin datos
            for (bool first = true; ; first = false)
            {
                for (int i = 0; i < (first ? 30 : 4) && !net.DataAvailable; i++) await Task.Delay(50, cts.Token);
                if (!net.DataAvailable) break;
                try { output.Append((await Recv()).Body); } catch (EndOfStreamException) { return output.ToString(); }
            }
        }
        return output.ToString();
    }

    // ------------------------------------------------------------------
    //  Entrar, firewall, mover y borrar
    // ------------------------------------------------------------------
    public static string ConnectCommand(Cs2ServerConfig c) => (c.Password.Length > 0 ? $"password {c.Password}; " : "") + $"connect 127.0.0.1:{c.Port}";

    /// <summary>Abre CS2 (si hace falta) ya conectado al servidor, a traves de Steam.</summary>
    public static Task JoinAsync(Cs2ServerConfig c, CancellationToken ct) =>
        Unelevated.RunAsync($"start \"\" \"steam://connect/127.0.0.1:{c.Port}{(c.Password.Length > 0 ? "/" + c.Password : "")}\"", TimeSpan.FromSeconds(15), ct);

    /// <summary>Cerrado: regla que bloquea la entrada desde la red (desde este PC siempre se puede). Abierto: solo la red local.</summary>
    public static async Task FirewallAsync(Cs2ServerConfig c, CancellationToken ct)
    {
        if (!Unelevated.IsElevated) return;
        var exe = Exe(c);
        await Sys.RunAsync("netsh", $"advfirewall firewall delete rule name=all program=\"{exe}\"", 20, ct);
        await Sys.RunAsync("netsh", $"advfirewall firewall add rule name=\"{FirewallRule}\" dir=in program=\"{exe}\" enable=yes profile=any " +
                                    (c.Lan ? $"action=allow protocol=UDP localport={c.Port} remoteip=localsubnet" : "action=block"), 20, ct);
    }

    /// <summary>Borra el servidor descargado, SteamCMD y los mods. La configuracion se conserva.</summary>
    public static async Task DeleteAsync(Cs2ServerConfig c, CancellationToken ct)
    {
        if (Running(c)) throw new InvalidOperationException(Loc.T("sv.e.running"));
        if (Unelevated.IsElevated) await Sys.RunAsync("netsh", $"advfirewall firewall delete rule name=\"{FirewallRule}\"", 20, ct);
        await Task.Run(() =>
        {
            // Solo las tres carpetas que crea RNX; si el usuario guardo algo mas al lado, se queda
            foreach (var d in new[] { Server(c), Path.Combine(c.Folder, "steamcmd"), Mods(c) }) if (Directory.Exists(d)) DeleteTree(new DirectoryInfo(d));
            if (Directory.Exists(c.Folder) && !Directory.EnumerateFileSystemEntries(c.Folder).Any()) Directory.Delete(c.Folder);
        }, ct);
    }

    private static void DeleteTree(DirectoryInfo d)
    {
        // Un enlace se quita sin entrar en el
        if (!d.Attributes.HasFlag(FileAttributes.ReparsePoint))
        {
            foreach (var s in d.EnumerateDirectories()) DeleteTree(s);
            foreach (var f in d.EnumerateFiles()) { if (f.IsReadOnly) f.IsReadOnly = false; f.Delete(); }
        }
        d.Delete(false);
    }

    /// <summary>Carpeta final para lo que elige el usuario: una propia dentro, salvo que ya sea la de un servidor.</summary>
    public static string FolderFor(string picked) =>
        Path.GetFileName(picked.TrimEnd('\\')).Equals("CS2Server", StringComparison.OrdinalIgnoreCase) || Directory.Exists(Path.Combine(picked, "server", "steamapps"))
            ? picked.TrimEnd('\\') : Path.Combine(picked, "CS2Server");

    /// <summary>Mueve el servidor a otra carpeta. En el mismo disco es inmediato; en otro se copia y despues se borra el original.</summary>
    public static async Task MoveAsync(Cs2ServerConfig c, string target, CancellationToken ct)
    {
        if (Running(c)) throw new InvalidOperationException(Loc.T("sv.e.running"));
        if (!target.All(char.IsAscii)) throw new InvalidOperationException(Loc.T("sv.e.ascii"));
        await Task.Run(() =>
        {
            string[] dirs = ["mods", "steamcmd", "server"];
            if (dirs.Any(d => Directory.Exists(Path.Combine(target, d)))) throw new InvalidOperationException(Loc.T("sv.e.target"));
            Directory.CreateDirectory(target);
            bool same = string.Equals(Path.GetPathRoot(Path.GetFullPath(c.Folder)), Path.GetPathRoot(Path.GetFullPath(target)), StringComparison.OrdinalIgnoreCase);
            foreach (var d in dirs)
            {
                var from = Path.Combine(c.Folder, d);
                if (!Directory.Exists(from)) continue;
                if (same) { Directory.Move(from, Path.Combine(target, d)); continue; }
                foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
                {
                    ct.ThrowIfCancellationRequested();
                    var dst = Path.Combine(target, d, Path.GetRelativePath(from, f));
                    Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                    File.Copy(f, dst, true);
                }
            }
            if (!same) foreach (var d in dirs) if (Directory.Exists(Path.Combine(c.Folder, d))) DeleteTree(new DirectoryInfo(Path.Combine(c.Folder, d)));
        }, ct);
        c.Folder = target;
        c.Save();
    }
}
