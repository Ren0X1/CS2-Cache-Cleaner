using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Cmder dentro de Windows Terminal, como en la guia oficial "Seamless Windows Terminal Integration":
/// Cmder (version mini) en %LOCALAPPDATA%\Programs\cmder, variable CMDER_ROOT, perfil en Windows Terminal
/// con el tema de RNX (One Half Dark, Fira Code Retina, acrilico), empieza en la carpeta del usuario y
/// muestra fastfetch al abrirse. Si ya hay un Cmder (CMDER_ROOT valido) se usa ese y no se reinstala.
/// </summary>
public static class Cmder
{
    public const string ProfileGuid = "{00000000-0000-0000-ba54-000000000132}";     // Cmder (cmd + clink), el predeterminado
    public const string BashGuid = "{00000000-0000-0000-ba54-000000000131}";        // Cmder Bash
    public const string PowerShellGuid = "{00000000-0000-0000-ba54-000000000127}";  // Cmder PowerShell (GUID de la guia oficial)
    private static readonly string[] AllGuids = [ProfileGuid, BashGuid, PowerShellGuid];
    // Version completa: trae Git for Windows, que es lo que usa el perfil de Bash
    private const string CmderUrl = "https://github.com/cmderdev/cmder/releases/latest/download/cmder.7z";
    private const string FastfetchUrl = "https://github.com/fastfetch-cli/fastfetch/releases/latest/download/fastfetch-windows-amd64.zip";
    private const string FiraUrl = "https://github.com/tonsky/FiraCode/releases/download/6.2/Fira_Code_v6.2.zip";
    private const string Font = "Fira Code Retina";
    private const string Marker = ":: RNX: fastfetch al abrir la terminal";

    public static string DefaultRoot => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "cmder");

    private static readonly HttpClient Http = CreateHttp();
    private static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        h.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        return h;
    }

    public sealed record Status(string? Root, string? Version, bool Fastfetch, bool FontInstalled, string? TerminalSettings, bool Profile, bool IsDefault)
    {
        public bool Installed => Root is not null;
        public bool Complete => Installed && Fastfetch && FontInstalled && Profile && IsDefault;
    }

    // ------------------------------------------------------------------
    //  Estado
    // ------------------------------------------------------------------
    public static string? ExistingRoot()
    {
        foreach (var r in new[] { Environment.GetEnvironmentVariable("CMDER_ROOT", EnvironmentVariableTarget.User), Environment.GetEnvironmentVariable("CMDER_ROOT"), DefaultRoot })
            if (!string.IsNullOrWhiteSpace(r) && File.Exists(Path.Combine(r, "vendor", "init.bat"))) return Path.GetFullPath(r);
        return null;
    }

    /// <summary>settings.json de Windows Terminal (Store, Preview o sin empaquetar). Null si no esta instalado.</summary>
    public static string? TerminalSettingsPath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        foreach (var pkg in new[] { "Microsoft.WindowsTerminal_8wekyb3d8bbwe", "Microsoft.WindowsTerminalPreview_8wekyb3d8bbwe" })
        {
            var dir = Path.Combine(local, "Packages", pkg, "LocalState");
            if (Directory.Exists(dir)) return Path.Combine(dir, "settings.json");
        }
        var unpackaged = Path.Combine(local, "Microsoft", "Windows Terminal");
        return Directory.Exists(unpackaged) ? Path.Combine(unpackaged, "settings.json") : null;
    }

    public static Status Read()
    {
        var root = ExistingRoot();
        string? ver = null;
        if (root is not null)
            try { ver = FileVersionInfo.GetVersionInfo(Path.Combine(root, "Cmder.exe")).ProductVersion; } catch { }
        bool ff = root is not null && File.Exists(Path.Combine(root, "bin", "fastfetch.exe"));
        var wt = TerminalSettingsPath();
        bool profile = false, isDefault = false;
        if (wt is not null && File.Exists(wt))
            try
            {
                var doc = ParseSettings(File.ReadAllText(wt));
                var p = FindProfile(doc);
                profile = p is not null;
                isDefault = p is not null && string.Equals((string?)doc["defaultProfile"], (string?)p["guid"], StringComparison.OrdinalIgnoreCase);
            }
            catch { }
        return new Status(root, ver, ff, FontInstalled(), wt, profile, isDefault);
    }

    public static bool FontInstalled()
    {
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
            try
            {
                using var k = hive.OpenSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts");
                if (k?.GetValueNames().Any(n => n.StartsWith(Font, StringComparison.OrdinalIgnoreCase)) == true) return true;
            }
            catch { }
        return false;
    }

    // ------------------------------------------------------------------
    //  Instalar / aplicar
    // ------------------------------------------------------------------
    /// <param name="root">Carpeta de Cmder; null = la existente o la de por defecto.</param>
    /// <param name="settings">settings.json de Windows Terminal; null = el del equipo.</param>
    /// <param name="system">False en las pruebas: no toca variables de entorno ni fuentes del equipo.</param>
    public static async Task<string> InstallAsync(string? root, string? settings, bool system, IProgress<string> step, CancellationToken ct, bool makeDefault = true)
    {
        root ??= ExistingRoot() ?? DefaultRoot;
        settings ??= TerminalSettingsPath() ?? throw new InvalidOperationException("Windows Terminal");

        if (!File.Exists(Path.Combine(root, "vendor", "init.bat")))
        {
            step.Report("cmder");
            await Extract7zAsync(CmderUrl, root, ct);
            if (!File.Exists(Path.Combine(root, "vendor", "init.bat"))) throw new InvalidDataException("cmder.7z");
        }

        step.Report("fastfetch");
        await ExtractAsync(FastfetchUrl, Path.Combine(root, "bin"), keepExisting: false, ct, rename: n => n.Equals("LICENSE", StringComparison.OrdinalIgnoreCase) ? "fastfetch-LICENSE" : n);
        WriteUserProfile(root);

        if (system)
        {
            if (!FontInstalled()) { step.Report("font"); await InstallFontAsync(ct); }
            step.Report("env");
            Environment.SetEnvironmentVariable("CMDER_ROOT", root, EnvironmentVariableTarget.User);
        }

        step.Report("terminal");
        ApplyProfile(settings, root, makeDefault);
        return root;
    }

    /// <summary>Quita el perfil de Windows Terminal. Si Cmder lo instalo RNX, tambien lo borra junto con CMDER_ROOT.</summary>
    public static void Uninstall()
    {
        var wt = TerminalSettingsPath();
        if (wt is not null && File.Exists(wt))
        {
            var doc = ParseSettings(File.ReadAllText(wt));
            var mine = AllGuids.Select(g => FindProfile(doc, g)).OfType<JsonObject>().ToList();
            if (mine.Count > 0 && doc["profiles"]?["list"] is JsonArray list)
            {
                bool wasDefault = AllGuids.Contains((string?)doc["defaultProfile"], StringComparer.OrdinalIgnoreCase);
                foreach (var p in mine) list.Remove(p);
                if (wasDefault && list.FirstOrDefault(x => x?["hidden"]?.GetValue<bool>() != true)?["guid"] is JsonNode g) doc["defaultProfile"] = (string?)g;
                Save(wt, doc);
            }
        }
        var root = ExistingRoot();
        if (root is not null && string.Equals(root.TrimEnd('\\'), DefaultRoot.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
        {
            try { Directory.Delete(root, true); } catch (Exception ex) { Logger.Warn("Cmder: " + ex.Message); }
            Environment.SetEnvironmentVariable("CMDER_ROOT", null, EnvironmentVariableTarget.User);
        }
    }

    private static async Task ExtractAsync(string url, string dest, bool keepExisting, CancellationToken ct, Func<string, string>? rename = null)
    {
        var bytes = await Http.GetByteArrayAsync(url, ct);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        // Algunos zip traen una carpeta raiz unica: se quita
        var names = zip.Entries.Where(e => e.FullName.Length > 0).Select(e => e.FullName.Replace('\\', '/')).ToList();
        string prefix = "";
        var first = names[0].Split('/')[0] + "/";
        if (names.All(n => n.StartsWith(first, StringComparison.Ordinal)) && names.Any(n => n.Length > first.Length)) prefix = first;
        var full = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        foreach (var e in zip.Entries)
        {
            var rel = e.FullName.Replace('\\', '/');
            if (rel.Length <= prefix.Length || rel.EndsWith('/')) continue;
            rel = rel[prefix.Length..];
            if (rename is not null && !rel.Contains('/')) rel = rename(rel);
            var target = Path.GetFullPath(Path.Combine(dest, rel));
            if (!target.StartsWith(full, StringComparison.OrdinalIgnoreCase)) continue; // nada fuera de la carpeta
            // La configuracion del usuario nunca se pisa
            if (keepExisting && File.Exists(target) && rel.StartsWith("config/", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            e.ExtractToFile(target, true);
        }
    }

    /// <summary>fastfetch antes del primer prompt en los tres perfiles (cmd con terminaltexteffects si esta instalado).</summary>
    private static void WriteUserProfile(string root)
    {
        AddStartup(Path.Combine(root, "config", "user_profile.cmd"), "@echo off", "\r\n",
            Marker + "\r\n" +
            "set \"_FF=%CMDER_ROOT%\\bin\\fastfetch.exe\"\r\n" +
            "if exist \"%_FF%\" (\r\n" +
            "  where tte >nul 2>&1 && (\"%_FF%\" --pipe false | tte --existing-color-handling always --xterm-colors --frame-rate 120 slide --merge --gap 0 --movement-speed 3) || \"%_FF%\"\r\n" +
            ")\r\n" +
            "set \"_FF=\"\r\n");
        // Bash (cmder.sh lo carga desde config\user_profile.sh); saltos de linea Unix
        AddStartup(Path.Combine(root, "config", "user_profile.sh"), "", "\n",
            "# RNX: fastfetch al abrir la terminal\n" +
            "[ -x \"$CMDER_ROOT/bin/fastfetch.exe\" ] && \"$CMDER_ROOT/bin/fastfetch.exe\"\n");
        AddStartup(Path.Combine(root, "config", "user_profile.ps1"), "", "\r\n",
            "# RNX: fastfetch al abrir la terminal\r\n" +
            "if (Test-Path \"$env:CMDER_ROOT\\bin\\fastfetch.exe\") { & \"$env:CMDER_ROOT\\bin\\fastfetch.exe\" }\r\n");
    }

    /// <summary>Añade el bloque al final del archivo, salvo que ya lance fastfetch (se guarda copia del original).</summary>
    private static void AddStartup(string file, string header, string nl, string block)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        string old = File.Exists(file) ? File.ReadAllText(file) : "";
        if (old.Contains("fastfetch", StringComparison.OrdinalIgnoreCase)) return; // ya lo lanza a su manera
        if (old.Length > 0) File.Copy(file, file + ".rnx.bak", true);
        string text = old.Length > 0 ? old.TrimEnd() + nl + nl + block : (header.Length > 0 ? header + nl : "") + block;
        File.WriteAllText(file, text, new UTF8Encoding(false));
    }

    /// <summary>Descarga un .7z y lo descomprime con el 7-Zip incluido, sin pisar archivos que ya existan.</summary>
    private static async Task Extract7zAsync(string url, string dest, CancellationToken ct)
    {
        var seven = AppPaths.ExtractTool("7zr.exe") ?? throw new FileNotFoundException("7zr.exe");
        var tmp = Path.Combine(Path.GetTempPath(), "rnx_cmder_" + Guid.NewGuid().ToString("N") + ".7z");
        try
        {
            using (var res = await Http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                await using var fs = File.Create(tmp);
                await res.Content.CopyToAsync(fs, ct);
            }
            Directory.CreateDirectory(dest);
            await Sys.RunAsync(seven, $"x \"{tmp}\" -o\"{dest}\" -y -aos", 900, ct);
        }
        finally { try { File.Delete(tmp); } catch { } }
    }

    // ------------------------------------------------------------------
    //  Windows Terminal
    // ------------------------------------------------------------------
    private static JsonObject ParseSettings(string text) =>
        JsonNode.Parse(text, null, new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }) as JsonObject
        ?? throw new InvalidDataException("settings.json");

    /// <summary>El perfil que crea RNX (GUID de la guia oficial). Los perfiles que el usuario tenga ya no se tocan.</summary>
    private static JsonObject? FindProfile(JsonObject doc, string guid = ProfileGuid) =>
        (doc["profiles"] as JsonObject)?["list"] is JsonArray list
            ? list.OfType<JsonObject>().FirstOrDefault(p => string.Equals((string?)p["guid"], guid, StringComparison.OrdinalIgnoreCase))
            : null;

    public static void ApplyProfile(string settings, string root, bool makeDefault = true)
    {
        JsonObject doc;
        if (File.Exists(settings))
        {
            File.Copy(settings, settings + ".rnx.bak", true);
            doc = ParseSettings(File.ReadAllText(settings));
        }
        else doc = new JsonObject { ["$schema"] = "https://aka.ms/terminal-profiles-schema" };

        if (doc["profiles"] is not JsonObject profiles)
        {
            // Formato antiguo: "profiles": [ ... ]
            var oldList = doc["profiles"] as JsonArray;
            doc.Remove("profiles");
            profiles = new JsonObject { ["list"] = oldList ?? new JsonArray() };
            doc["profiles"] = profiles;
        }
        if (profiles["list"] is not JsonArray list) profiles["list"] = list = new JsonArray();

        // Si CMDER_ROOT no apunta a esta carpeta (otro Cmder del usuario, o las pruebas) cada perfil fija la suya:
        // init.bat, cmder.sh y profile.ps1 usan CMDER_ROOT tal cual si ya existe y cargarian la configuracion del otro
        bool env = string.Equals(Environment.GetEnvironmentVariable("CMDER_ROOT", EnvironmentVariableTarget.User)?.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        string r = root.TrimEnd('\\'), rr = env ? "%CMDER_ROOT%" : r;
        string setRoot = $"set \"CMDER_ROOT={r}\" & ";

        // Cmder (cmd + clink): el predeterminado
        string cmd = env ? "cmd.exe /k \"%CMDER_ROOT%\\vendor\\init.bat\""
                         : $"cmd.exe /k \"{setRoot}\"{r}\\vendor\\init.bat\"\"";
        Profile(list, ProfileGuid, "Cmder", cmd, $"{rr}\\icons\\cmder.ico", "Cmder \U0001F47D\U0001FA90", makeDefault);

        // Cmder Bash, con el Git for Windows que trae Cmder (icono naranja)
        if (File.Exists(Path.Combine(r, "vendor", "git-for-windows", "bin", "bash.exe")))
        {
            string bash = env ? "\"%CMDER_ROOT%\\vendor\\git-for-windows\\bin\\bash.exe\" --login -i"
                              : $"cmd.exe /c \"{setRoot}\"{r}\\vendor\\git-for-windows\\bin\\bash.exe\" --login -i\"";
            Profile(list, BashGuid, "Cmder Bash", bash, $"{rr}\\icons\\cmder_orange.ico", "Cmder Bash", false);
        }

        // Cmder PowerShell, como en la guia oficial (icono azul)
        string ps = "%SystemRoot%\\System32\\WindowsPowerShell\\v1.0\\powershell.exe -ExecutionPolicy Bypass -NoLogo -NoProfile -NoExit -Command \""
                  + (env ? "" : $"$env:CMDER_ROOT='{r}'; ")
                  + $"Invoke-Expression '. ''{rr}\\vendor\\profile.ps1'''\"";
        Profile(list, PowerShellGuid, "Cmder PowerShell", ps, $"{rr}\\icons\\cmder_blue.ico", "Cmder PowerShell", false);

        if (makeDefault) doc["defaultProfile"] = ProfileGuid;
        Save(settings, doc);
    }

    /// <summary>Crea o actualiza un perfil de RNX con el tema comun. Los nuevos van al final, o al principio si es el predeterminado.</summary>
    private static void Profile(JsonArray list, string guid, string name, string commandline, string icon, string tabTitle, bool first)
    {
        var p = list.OfType<JsonObject>().FirstOrDefault(x => string.Equals((string?)x["guid"], guid, StringComparison.OrdinalIgnoreCase));
        if (p is null)
        {
            p = new JsonObject { ["guid"] = guid, ["name"] = name };
            if (first) list.Insert(0, p); else list.Add(p);
        }
        p["commandline"] = commandline;
        p["startingDirectory"] = "%USERPROFILE%";
        p["colorScheme"] = "One Half Dark";
        p["font"] = new JsonObject { ["face"] = Font, ["size"] = 10 };
        p["background"] = "#2E3436";
        p["opacity"] = 65;
        p["useAcrylic"] = true;
        p["padding"] = "15";
        p["icon"] = icon;
        p["tabTitle"] = tabTitle;
        p["closeOnExit"] = "graceful";
        p["hidden"] = false;
    }

    private static void Save(string settings, JsonObject doc)
    {
        var json = doc.ToJsonString(new JsonSerializerOptions { WriteIndented = true, Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });
        Directory.CreateDirectory(Path.GetDirectoryName(settings)!);
        var tmp = settings + ".rnx.tmp";
        File.WriteAllText(tmp, json, new UTF8Encoding(false));
        File.Move(tmp, settings, true);
    }

    // ------------------------------------------------------------------
    //  Fuente Fira Code (para el usuario, sin administrador)
    // ------------------------------------------------------------------
    private static async Task InstallFontAsync(CancellationToken ct)
    {
        var bytes = await Http.GetByteArrayAsync(FiraUrl, ct);
        var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
        Directory.CreateDirectory(dir);
        using var zip = new ZipArchive(new MemoryStream(bytes));
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows NT\CurrentVersion\Fonts");
        foreach (var e in zip.Entries.Where(e => e.FullName.StartsWith("ttf/", StringComparison.OrdinalIgnoreCase) && e.Name.EndsWith(".ttf", StringComparison.OrdinalIgnoreCase)))
        {
            var target = Path.Combine(dir, e.Name);
            try { e.ExtractToFile(target, true); } catch (IOException) { continue; } // en uso: ya estaba
            var style = Path.GetFileNameWithoutExtension(e.Name).Replace("FiraCode-", "");
            key.SetValue($"Fira Code {style} (TrueType)", target);
            AddFontResource(target);
        }
        SendMessageTimeout((IntPtr)0xFFFF, 0x001D /* WM_FONTCHANGE */, IntPtr.Zero, IntPtr.Zero, 0x0002, 1000, out _);
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] private static extern int AddFontResource(string file);
    [DllImport("user32.dll")] private static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);
}
