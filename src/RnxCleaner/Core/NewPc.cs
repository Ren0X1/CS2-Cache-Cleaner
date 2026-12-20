using System.Text.RegularExpressions;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>
/// PC nuevo: una lista de programas de winget que se instalan de una vez. La lista se guarda en los ajustes, que
/// viajan a Google Drive con el backup: en un PC recien formateado se restauran los ajustes y se instala todo.
/// </summary>
public static class NewPc
{
    public sealed record App(string Id, string Name, string Version = "");

    /// <summary>Lo instalado en este PC que winget sabe instalar.</summary>
    public static async Task<List<App>> InstalledAsync(CancellationToken ct)
    {
        var (_, output) = await PcDrivers.RunCaptureAsync(PcDrivers.Winget()!, "list --source winget --accept-source-agreements --disable-interactivity", ct);
        return [.. Parse(output).GroupBy(a => a.Id, StringComparer.OrdinalIgnoreCase).Select(g => g.First()).OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public static async Task<List<App>> SearchAsync(string query, CancellationToken ct)
    {
        query = query.Replace("\"", "").Trim();
        if (query.Length < 2) return [];
        var (_, output) = await PcDrivers.RunCaptureAsync(PcDrivers.Winget()!, $"search \"{query}\" --source winget --accept-source-agreements --disable-interactivity", ct);
        return [.. Parse(output).Take(25)];
    }

    /// <summary>Tabla de winget (en cualquier idioma): nombre, Id y version por la posicion de las columnas.</summary>
    public static List<App> Parse(string output)
    {
        var lines = output.Replace("\r", "").Split('\n').Select(l => l.TrimEnd()).ToList();
        int dash = lines.FindIndex(l => l.Length > 20 && l.All(c => c == '-'));
        if (dash < 1) return [];
        var cols = Regex.Matches(lines[dash - 1], @"\S+").Select(m => m.Index).ToList();
        if (cols.Count < 3) return [];
        var res = new List<App>();
        foreach (var l in lines.Skip(dash + 1))
        {
            if (l.Length <= cols[1]) continue;
            string Col(int i) => l.Length <= cols[i] ? "" : (i + 1 < cols.Count && l.Length > cols[i + 1] ? l[cols[i]..cols[i + 1]] : l[cols[i]..]).Trim();
            var id = Col(1);
            // Un Id recortado ("…") o con espacios no es un Id valido
            if (id.Length < 3 || id.Contains(' ') || id.EndsWith('…') || !id.Contains('.')) continue;
            res.Add(new App(id, Col(0).TrimEnd('…').Trim(), Col(2)));
        }
        return res;
    }

    public static async Task<bool> InstallAsync(App a, CancellationToken ct)
    {
        var args = $"install --id {a.Id} -e --silent --source winget --accept-package-agreements --accept-source-agreements --disable-interactivity";
        var (code, output) = await PcDrivers.RunCaptureAsync(PcDrivers.Winget()!, args, ct);
        bool ok = PcDrivers.Installed(code, output) || output.Contains("already installed", StringComparison.OrdinalIgnoreCase) || output.Contains("ya está instalado", StringComparison.OrdinalIgnoreCase);
        // Los que solo se instalan para el usuario (Spotify, Discord...) no se dejan instalar como administrador
        if (!ok && Unelevated.IsElevated)
        {
            var r = await Unelevated.RunAsync($"\"{PcDrivers.Winget()}\" {args}", TimeSpan.FromMinutes(20), ct);
            ok = PcDrivers.Installed(r.ExitCode, r.Output);
            if (!ok) code = r.ExitCode;
        }
        Logger.Info(T("lg.np.install", a.Name, ok ? "OK" : $"0x{code:X8}"));
        return ok;
    }

    /// <summary>Sugeridos por categoria (Ids comprobados en winget). Solo se anaden si el usuario los pulsa.</summary>
    public static readonly (string Cat, App[] Apps)[] Suggested =
    [
        ("np.cat.browsers", [new("Google.Chrome", "Google Chrome"), new("Brave.Brave", "Brave"), new("Mozilla.Firefox", "Mozilla Firefox"), new("Opera.OperaGX", "Opera GX"), new("Vivaldi.Vivaldi", "Vivaldi"), new("eloston.ungoogled-chromium", "Ungoogled Chromium")]),
        ("np.cat.games", [new("Valve.Steam", "Steam"), new("EpicGames.EpicGamesLauncher", "Epic Games"), new("ElectronicArts.EADesktop", "EA app"), new("Ubisoft.Connect", "Ubisoft Connect"), new("GOG.Galaxy", "GOG Galaxy"), new("Blizzard.BattleNet", "Battle.net"), new("Amazon.Games", "Amazon Games"), new("Playnite.Playnite", "Playnite"), new("Mojang.MinecraftLauncher", "Minecraft Launcher"), new("Overwolf.CurseForge", "CurseForge")]),
        ("np.cat.chat", [new("Discord.Discord", "Discord"), new("TeamSpeakSystems.TeamSpeakClient", "TeamSpeak 3"), new("Mumble.Mumble.Client", "Mumble"), new("Telegram.TelegramDesktop", "Telegram"), new("Zoom.Zoom", "Zoom"), new("Parsec.Parsec", "Parsec")]),
        ("np.cat.hw", [new("Guru3D.Afterburner", "MSI Afterburner"), new("BitSum.ProcessLasso", "Process Lasso"), new("REALiX.HWiNFO", "HWiNFO"), new("CPUID.CPU-Z", "CPU-Z"), new("TechPowerUp.GPU-Z", "GPU-Z"), new("CrystalDewWorld.CrystalDiskInfo", "CrystalDiskInfo")]),
        ("np.cat.media", [new("VideoLAN.VLC", "VLC"), new("Spotify.Spotify", "Spotify"), new("OBSProject.OBSStudio", "OBS Studio"), new("ShareX.ShareX", "ShareX"), new("Audacity.Audacity", "Audacity"), new("HandBrake.HandBrake", "HandBrake")]),
        ("np.cat.docs", [new("PDFgear.PDFgear", "PDFgear"), new("geeksoftwareGmbH.PDF24Creator", "PDF24 Creator"), new("SumatraPDF.SumatraPDF", "SumatraPDF"), new("TheDocumentFoundation.LibreOffice", "LibreOffice"), new("Notepad++.Notepad++", "Notepad++"), new("Obsidian.Obsidian", "Obsidian")]),
        ("np.cat.zip", [new("7zip.7zip", "7-Zip"), new("RARLab.WinRAR", "WinRAR"), new("M2Team.NanaZip", "NanaZip")]),
        ("np.cat.tools", [new("Microsoft.PowerToys", "PowerToys"), new("voidtools.Everything", "Everything"), new("qBittorrent.qBittorrent", "qBittorrent"), new("Bitwarden.Bitwarden", "Bitwarden"), new("KeePassXCTeam.KeePassXC", "KeePassXC"), new("Google.GoogleDrive", "Google Drive")]),
        ("np.cat.dev", [new("Microsoft.VisualStudioCode", "VS Code"), new("Git.Git", "Git"), new("EclipseAdoptium.Temurin.21.JRE", "Java (Temurin 21)"), new("Microsoft.VCRedist.2015+.x64", "Visual C++ 2015+"), new("Microsoft.DotNet.DesktopRuntime.8", ".NET 8 Desktop"), new("Microsoft.DirectX", "DirectX")]),
    ];

    public static string Key(App a) => a.Id + "|" + a.Name;
    public static App FromKey(string k) { var p = k.Split('|', 2); return new App(p[0], p.Length > 1 ? p[1] : p[0]); }
}
