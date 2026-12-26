using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Revision del PC para jugar: lee como esta cada ajuste y explica por que importa. No cambia nada por su cuenta;
/// cada punto tiene un boton que el usuario pulsa si quiere (y los que tocan seguridad solo abren la pagina de Windows).
/// </summary>
public static class GameCheck
{
    public enum State { Good, Warn, Info }

    /// <summary>Id del punto, estado, valor actual (clave de texto + argumento) y accion disponible.</summary>
    public sealed record Item(string Id, State State, string Value, string? Action, bool Reversible);

    // ---------- lecturas ----------
    private static object? Reg(RegistryKey hive, string key, string name) { try { using var k = hive.OpenSubKey(key); return k?.GetValue(name); } catch { return null; } }

    public static bool GameMode() => Reg(Registry.CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") is not int v || v != 0;
    public static bool BackgroundRecording() =>
        (Reg(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled") is int a && a != 0)
        || (Reg(Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled") is int h && h != 0);
    public static bool? Hags() => Reg(Registry.LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode") is int v ? v == 2 : null;
    public static bool MouseAccel() => Reg(Registry.CurrentUser, @"Control Panel\Mouse", "MouseSpeed") is string s && s != "0";

    public static bool Hvci()
    {
        try
        {
            using var q = new ManagementObjectSearcher(@"root\Microsoft\Windows\DeviceGuard", "SELECT SecurityServicesRunning FROM Win32_DeviceGuard");
            foreach (ManagementObject o in q.Get()) using (o) if (o["SecurityServicesRunning"] is uint[] r && r.Contains(2u)) return true;
        }
        catch { }
        return false;
    }

    public static (string Guid, string Name) PowerPlanNow()
    {
        try
        {
            var psi = new ProcessStartInfo("powercfg", "/getactivescheme") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
            using var p = Process.Start(psi)!;
            var o = p.StandardOutput.ReadToEnd(); p.WaitForExit(5000);
            var m = System.Text.RegularExpressions.Regex.Match(o, @"([0-9a-f]{8}-[0-9a-f-]{27})\s+\((.*)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return m.Success ? (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value) : ("", "?");
        }
        catch { return ("", "?"); }
    }

    public const string HighPerf = "8c5e7fda-e8bf-4a96-9a85-a6e23a8c635c", Ultimate = "e9a42b02-d5df-448d-aa00-03f14749eb61";

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct DEVMODE
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmDeviceName;
        public short dmSpecVersion, dmDriverVersion, dmSize, dmDriverExtra; public int dmFields;
        public int dmPositionX, dmPositionY, dmDisplayOrientation, dmDisplayFixedOutput;
        public short dmColor, dmDuplex, dmYResolution, dmTTOption, dmCollate;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dmFormName;
        public short dmLogPixels; public int dmBitsPerPel, dmPelsWidth, dmPelsHeight, dmDisplayFlags, dmDisplayFrequency;
        public int dmICMMethod, dmICMIntent, dmMediaType, dmDitherType, dmReserved1, dmReserved2, dmPanningWidth, dmPanningHeight;
    }
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern bool EnumDisplaySettings(string? dev, int mode, ref DEVMODE dm);

    /// <summary>Hz de la pantalla principal ahora y el maximo que admite a esa resolucion.</summary>
    public static (int Now, int Max) RefreshRate()
    {
        var cur = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        if (!EnumDisplaySettings(null, -1, ref cur)) return (0, 0);
        int max = cur.dmDisplayFrequency;
        var m = new DEVMODE { dmSize = (short)Marshal.SizeOf<DEVMODE>() };
        for (int i = 0; EnumDisplaySettings(null, i, ref m); i++)
            if (m.dmPelsWidth == cur.dmPelsWidth && m.dmPelsHeight == cur.dmPelsHeight && m.dmDisplayFrequency > max) max = m.dmDisplayFrequency;
        return (cur.dmDisplayFrequency, max);
    }

    /// <param name="fsoKept">El usuario tiene activado que RNX mantenga CS2 sin optimizaciones de pantalla completa.</param>
    public static List<Item> Read(bool fsoKept = false)
    {
        var list = new List<Item>();
        var (now, max) = RefreshRate();
        if (now > 0) list.Add(new("hz", now >= max ? State.Good : State.Warn, $"{now}|{max}", now >= max ? null : "open", false));
        list.Add(new("gamemode", GameMode() ? State.Good : State.Warn, GameMode() ? "on" : "off", GameMode() ? null : "enable", true));
        bool rec = BackgroundRecording();
        list.Add(new("dvr", rec ? State.Warn : State.Good, rec ? "on" : "off", rec ? "disable" : null, true));
        bool acc = MouseAccel();
        list.Add(new("mouse", acc ? State.Warn : State.Good, acc ? "on" : "off", acc ? "disable" : null, true));
        var (g, name) = PowerPlanNow();
        bool fast = g is HighPerf or Ultimate || g == PowerPlan.Guid;
        list.Add(new("power", fast ? State.Good : State.Warn, name, fast ? null : "rnxplan", false));
        var hags = Hags();
        list.Add(new("hags", hags == true ? State.Good : State.Info, hags is null ? "na" : hags.Value ? "on" : "off", "open", false));
        bool hv = Hvci();
        list.Add(new("vbs", hv ? State.Info : State.Good, hv ? "on" : "off", "open", false));
        // CS2: "rnx" = RNX la mantiene desactivada; si no, como este ahora
        var cs2 = Cs2Exes();
        if (cs2.Count > 0)
        {
            bool off = cs2.All(FsoDisabled);
            string v = fsoKept && off ? "rnx" : off ? "off" : "on";
            list.Add(new("fso", off ? State.Good : State.Warn, v, null, true));
        }
        int start = 0; try { start = StartupApps.List().Count(e => e.Enabled); } catch { }
        list.Add(new("startup", start > 8 ? State.Warn : State.Good, start.ToString(), "goto", false));
        return list;
    }

    // ---------- cambios (solo si el usuario pulsa) ----------
    private static void SetCu(string key, string name, object value, RegistryValueKind kind = RegistryValueKind.DWord)
    { using var k = Registry.CurrentUser.CreateSubKey(key); k.SetValue(name, value, kind); }

    [DllImport("user32.dll")] private static extern bool SystemParametersInfo(int action, int param, int[] v, int winIni);

    public static void SetGameMode(bool on) => SetCu(@"Software\Microsoft\GameBar", "AutoGameModeEnabled", on ? 1 : 0);

    public static void SetBackgroundRecording(bool on)
    {
        SetCu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "AppCaptureEnabled", on ? 1 : 0);
        SetCu(@"Software\Microsoft\Windows\CurrentVersion\GameDVR", "HistoricalCaptureEnabled", on ? 1 : 0);
        SetCu(@"System\GameConfigStore", "GameDVR_Enabled", on ? 1 : 0);
    }

    /// <summary>"Mejorar precision del puntero": se aplica al momento, como desde el panel de Windows.</summary>
    public static void SetMouseAccel(bool on)
    {
        int[] v = on ? [6, 10, 1] : [0, 0, 0];
        SystemParametersInfo(0x0004 /*SPI_SETMOUSE*/, 0, v, 0x01 | 0x02);
    }

    // ---------- CS2: optimizaciones de pantalla completa ----------
    private const string Layers = @"Software\Microsoft\Windows NT\CurrentVersion\AppCompatFlags\Layers";
    private const string NoFso = "DISABLEDXMAXIMIZEDWINDOWEDMODE";

    /// <summary>cs2.exe de cada biblioteca de Steam donde esta instalado.</summary>
    public static List<string> Cs2Exes() =>
        [.. Cs2Modules.SteamLibraries().Select(l => Path.Combine(l, "steamapps", "common", "Counter-Strike Global Offensive", "game", "bin", "win64", "cs2.exe"))
                                       .Where(File.Exists).Distinct(StringComparer.OrdinalIgnoreCase)];

    private static List<string> Flags(string exe) =>
        Reg(Registry.CurrentUser, Layers, exe) is string s ? [.. s.Split(' ', StringSplitOptions.RemoveEmptyEntries).Where(t => t != "~")] : [];

    /// <summary>true si la casilla "Deshabilitar las optimizaciones de pantalla completa" esta marcada en ese exe.</summary>
    public static bool FsoDisabled(string exe) => Flags(exe).Contains(NoFso, StringComparer.OrdinalIgnoreCase);

    /// <summary>Marca o quita la casilla, como en Propiedades → Compatibilidad, sin tocar las demas marcas del exe.</summary>
    public static void SetFsoDisabled(string exe, bool disabled)
    {
        var flags = Flags(exe).Where(t => !t.Equals(NoFso, StringComparison.OrdinalIgnoreCase)).ToList();
        if (disabled) flags.Add(NoFso);
        using var k = Registry.CurrentUser.CreateSubKey(Layers);
        if (flags.Count == 0) k.DeleteValue(exe, false);
        else k.SetValue(exe, "~ " + string.Join(" ", flags), RegistryValueKind.String);
    }

    /// <summary>Vuelve a marcar la casilla donde falte (una actualizacion o reinstalacion la quita). Devuelve los arreglados.</summary>
    public static int KeepFsoDisabled()
    {
        int fixedCount = 0;
        foreach (var exe in Cs2Exes())
            if (!FsoDisabled(exe)) { SetFsoDisabled(exe, true); fixedCount++; }
        return fixedCount;
    }

    public static void OpenPage(string id)
    {
        var uri = id switch { "hz" => "ms-settings:display-advanced", "hags" => "ms-settings:display-advancedgraphics", "vbs" => "windowsdefender://coreisolation", _ => null };
        if (uri is not null) try { Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
    }
}
