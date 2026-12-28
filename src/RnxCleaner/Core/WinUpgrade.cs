using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Pasar a Windows 11 26H2 por Windows Update (sin ISO). Lo que suele impedirlo:
///  - una politica que fija Windows Update en una version anterior (TargetReleaseVersionInfo = 23H2...),
///  - un procesador o TPM que Microsoft no da por compatible (RedReason del evaluador de compatibilidad).
/// "Preparar" fija la politica en 26H2 (asi Windows Update la ofrece) y guarda lo que habia; ya en 26H2,
/// RNX quita esa fijacion para que el PC no se quede atado a esa version.
/// </summary>
public static class WinUpgrade
{
    public const int TargetBuild = 26300;   // 26H2
    public const string Target = "26H2";

    public const string PolicyPath = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    public const string MoSetupPath = @"SYSTEM\Setup\MoSetup";
    public const string BypassValue = "AllowUpgradesWithUnsupportedTPMOrCPU";

    public sealed record Info(int Build, string Display, bool Win11, string? PinnedTo, List<string> Red, bool? Tpm2, bool? SecureBoot, long FreeBytes, bool Bypass)
    {
        public bool UpToDate => !Needs(Build, Display);
        public bool PinnedOld => PinnedTo is not null && !PinnedTo.Equals(Target, StringComparison.OrdinalIgnoreCase);
        public bool CpuOrTpmRed => Red.Any(r => r.Contains("Cpu", StringComparison.OrdinalIgnoreCase) || r.Contains("Tpm", StringComparison.OrdinalIgnoreCase));
    }

    public static int CurrentBuild()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return int.TryParse(k?.GetValue("CurrentBuildNumber") as string, out var b) ? b : Environment.OSVersion.Version.Build;
    }

    /// <summary>"23H2" -> 232, "26H2" -> 262 (para comparar). 0 si no se entiende.</summary>
    internal static int VersionRank(string? display) =>
        display is { Length: 4 } d && int.TryParse(d[..2], out var y) && (d[2] is 'H' or 'h') && int.TryParse(d[3..], out var h) ? y * 10 + h : 0;

    /// <summary>
    /// Le falta la 26H2: por la version que dice Windows (23H2, 24H2, 25H2...) o, si no la dice, por la compilacion.
    /// Windows 10 (cualquier version) tambien.
    /// </summary>
    internal static bool Needs(int build, string? display)
    {
        if (build is > 0 and < 22000) return true;
        int r = VersionRank(display);
        return r > 0 ? r < VersionRank(Target) : build is > 0 and < TargetBuild;
    }

    public static string CurrentDisplay()
    {
        using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
        return k?.GetValue("DisplayVersion") as string ?? "";
    }

    public static bool NeedsUpgrade() { try { return Needs(CurrentBuild(), CurrentDisplay()); } catch { return false; } }

    /// <summary>Version a la que esta fijado Windows Update (null si no lo esta).</summary>
    public static string? PinnedVersion(RegistryKey? policy)
    {
        if (policy is null) return null;
        bool on = policy.GetValue("TargetReleaseVersion") is int i && i == 1;
        return on && policy.GetValue("TargetReleaseVersionInfo") is string v && v.Length > 0 ? v : null;
    }

    public static Info Read()
    {
        int build = CurrentBuild();
        string display;
        using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            display = k?.GetValue("DisplayVersion") as string ?? "";
        string? pinned;
        using (var p = Registry.LocalMachine.OpenSubKey(PolicyPath)) pinned = PinnedVersion(p);
        // Motivos del evaluador de compatibilidad (pueden ser antiguos: se dicen como "segun Windows")
        var red = new List<string>();
        try
        {
            using var ind = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\TargetVersionUpgradeExperienceIndicators");
            foreach (var n in ind?.GetSubKeyNames() ?? [])
            {
                using var s = ind!.OpenSubKey(n);
                if (s?.GetValue("RedReason") is string r)
                    foreach (var x in r.Split([' ', ',', ';', '|'], StringSplitOptions.RemoveEmptyEntries))
                        if (!x.Equals("None", StringComparison.OrdinalIgnoreCase) && !red.Contains(x, StringComparer.OrdinalIgnoreCase)) red.Add(x);
            }
        }
        catch { }
        bool? sb = null;
        try { using var s = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\SecureBoot\State"); if (s?.GetValue("UEFISecureBootEnabled") is int v) sb = v == 1; } catch { }
        long free = 0;
        try { free = new DriveInfo(Path.GetPathRoot(Environment.SystemDirectory)!).AvailableFreeSpace; } catch { }
        bool bypass;
        using (var m = Registry.LocalMachine.OpenSubKey(MoSetupPath)) bypass = m?.GetValue(BypassValue) is int bv && bv == 1;
        return new Info(build, display, build >= 22000, pinned, red, Tpm2(), sb, free, bypass);
    }

    /// <summary>TPM 2.0 presente (null si no se puede saber).</summary>
    private static bool? Tpm2()
    {
        try
        {
            using var s = new System.Management.ManagementObjectSearcher(@"root\CIMV2\Security\MicrosoftTpm", "SELECT SpecVersion FROM Win32_Tpm");
            foreach (var o in s.Get())
                return (o["SpecVersion"] as string ?? "").TrimStart().StartsWith("2.", StringComparison.Ordinal);
            return false;
        }
        catch { return null; }
    }

    // ------------------------------------------------------------------
    //  Preparar / deshacer (con lo que habia guardado en undo\win_upgrade.json)
    // ------------------------------------------------------------------
    public sealed class Saved
    {
        public Dictionary<string, JsonElement?> Policy { get; set; } = [];
        public bool BypassSet { get; set; }
    }

    private static readonly string[] PolicyValues = ["TargetReleaseVersion", "TargetReleaseVersionInfo", "ProductVersion"];
    public static string SavedFile => Path.Combine(AppPaths.Root, "undo", "win_upgrade.json");
    public static bool Prepared => File.Exists(SavedFile);

    /// <summary>Fija Windows Update en 26H2 (guardando lo de antes la primera vez). root = HKLM (o una clave de prueba).</summary>
    public static void Prepare(RegistryKey root, string savedFile, bool allowUnsupported)
    {
        var saved = File.Exists(savedFile) ? JsonSerializer.Deserialize<Saved>(File.ReadAllText(savedFile)) ?? new() : null;
        using var p = root.CreateSubKey(PolicyPath, true);
        if (saved is null)
        {
            saved = new Saved();
            foreach (var n in PolicyValues)
                saved.Policy[n] = p.GetValue(n) is { } v ? JsonSerializer.SerializeToElement(v) : null;
        }
        p.SetValue("TargetReleaseVersion", 1, RegistryValueKind.DWord);
        p.SetValue("TargetReleaseVersionInfo", Target, RegistryValueKind.String);
        p.SetValue("ProductVersion", "Windows 11", RegistryValueKind.String);
        if (allowUnsupported)
        {
            using var m = root.CreateSubKey(MoSetupPath, true);
            if (m.GetValue(BypassValue) is not (int and 1)) { m.SetValue(BypassValue, 1, RegistryValueKind.DWord); saved.BypassSet = true; }
        }
        Directory.CreateDirectory(Path.GetDirectoryName(savedFile)!);
        File.WriteAllText(savedFile, JsonSerializer.Serialize(saved));
    }

    /// <summary>
    /// Quita lo que puso RNX. upgraded = ya esta en 26H2: la politica se borra (no se vuelve a fijar la version vieja);
    /// si no, se deja como estaba antes de preparar.
    /// </summary>
    public static void Undo(RegistryKey root, string savedFile, bool upgraded)
    {
        if (!File.Exists(savedFile)) return;
        var saved = JsonSerializer.Deserialize<Saved>(File.ReadAllText(savedFile)) ?? new();
        using (var p = root.OpenSubKey(PolicyPath, true))
            if (p is not null)
                foreach (var n in PolicyValues)
                {
                    if (!upgraded && saved.Policy.TryGetValue(n, out var old) && old is { } e)
                    {
                        if (e.ValueKind == JsonValueKind.Number) p.SetValue(n, e.GetInt32(), RegistryValueKind.DWord);
                        else p.SetValue(n, e.GetString() ?? "", RegistryValueKind.String);
                    }
                    else p.DeleteValue(n, false);
                }
        if (saved.BypassSet)
            using (var m = root.OpenSubKey(MoSetupPath, true)) m?.DeleteValue(BypassValue, false);
        File.Delete(savedFile);
    }

    /// <summary>Ya en 26H2 con la politica que puso RNX: se quita sola (al abrir RNX).</summary>
    public static void CleanupIfDone()
    {
        try
        {
            if (!Prepared || NeedsUpgrade()) return;
            Undo(Registry.LocalMachine, SavedFile, upgraded: true);
            Logger.Ok(Loc.T("lg.wup.cleaned"));
        }
        catch (Exception ex) { Logger.Warn("WIN26H2: " + ex.Message); }
    }

    /// <summary>Abre Windows Update y le pide que busque ya.</summary>
    public static void OpenWindowsUpdate()
    {
        try { Process.Start(new ProcessStartInfo("UsoClient.exe", "StartInteractiveScan") { UseShellExecute = false, CreateNoWindow = true })?.Dispose(); } catch { }
        try { Process.Start(new ProcessStartInfo("ms-settings:windowsupdate") { UseShellExecute = true })?.Dispose(); } catch { }
    }
}
