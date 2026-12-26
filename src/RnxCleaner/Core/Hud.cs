using System.Diagnostics;
using System.Management;
using LibreHardwareMonitor.Hardware;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace RnxCleaner.Core;

/// <summary>Lo que pinta el HUD en cada refresco.</summary>
public sealed record HudData(
    string CpuName, float? CpuLoad, float? CpuClock, float? CpuTemp,
    string RamName, float? RamUsedMb, float RamTotalMb,
    string GpuName, float? GpuLoad, float? GpuClock, float? GpuTemp, float? VramUsedMb, float? VramTotalMb,
    string Process, double Fps, double AvgFps, double Low1, double Low01, double FrameMs, float[] FrameTimes);

// ----------------------------------------------------------------------
//  Sensores (LibreHardwareMonitor)
// ----------------------------------------------------------------------
public sealed class HudSensors : IDisposable
{
    // En ARM no se lee la CPU con la libreria: necesita un driver x64 que alli no se puede cargar (el uso sale de Windows)
    private readonly Computer _pc = new() { IsCpuEnabled = !SystemInfo.IsArm64, IsGpuEnabled = true, IsMemoryEnabled = true };
    internal IList<IHardware>? Mock;   // componentes simulados (solo la prueba interna)
    public string CpuName { get; private set; } = "CPU";
    public string GpuName { get; private set; } = "GPU";
    public string RamName { get; private set; } = "RAM";

    public float? CpuLoad, CpuClock, CpuTemp, RamUsedMb, GpuLoad, GpuClock, GpuTemp, VramUsedMb, VramTotalMb;
    public float RamTotalMb;

    public HudSensors()
    {
        // Si la libreria no arranca (driver bloqueado, ARM...), el HUD sigue con lo que da Windows
        try { _pc.Open(); } catch (Exception ex) { Logger.Detail("HUD sensores: " + ex.Message); }
        RamName = DescribeRam();
        if (SystemInfo.IsArm64) CpuName = ShortCpu(SystemInfo.CpuName());
    }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GetSystemTimes(out long idle, out long kernel, out long user);

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct MemStatus { public uint Length, Load; public ulong TotalPhys, AvailPhys, TotalPage, AvailPage, TotalVirtual, AvailVirtual, AvailExtended; }

    [System.Runtime.InteropServices.DllImport("kernel32.dll")]
    private static extern bool GlobalMemoryStatusEx(ref MemStatus m);

    private long _idle0, _total0;

    /// <summary>Solo la prueba interna: lee CPU y RAM como si la libreria no diera nada (como en ARM).</summary>
    internal (float? Cpu, float? Ram, float Total) TestFallback()
    {
        CpuLoad = RamUsedMb = null; RamTotalMb = 0; _total0 = 0;
        FallbackCpuRam(); Thread.Sleep(500); CpuLoad = null; FallbackCpuRam();
        return (CpuLoad, RamUsedMb, RamTotalMb);
    }

    /// <summary>Uso de CPU y RAM de Windows, para cuando la libreria no los da.</summary>
    private void FallbackCpuRam()
    {
        if (CpuLoad is null && GetSystemTimes(out var idle, out var kernel, out var user))
        {
            long total = kernel + user;   // kernel ya incluye idle
            if (_total0 > 0 && total > _total0) CpuLoad = Math.Clamp(100f * (1 - (float)(idle - _idle0) / (total - _total0)), 0, 100);
            (_idle0, _total0) = (idle, total);
        }
        if (RamUsedMb is null || RamTotalMb <= 0)
        {
            var m = new MemStatus { Length = (uint)System.Runtime.InteropServices.Marshal.SizeOf<MemStatus>() };
            if (GlobalMemoryStatusEx(ref m)) { RamTotalMb = m.TotalPhys / 1048576f; RamUsedMb = (m.TotalPhys - m.AvailPhys) / 1048576f; }
        }
    }

    private long _lastOk = Environment.TickCount64;
    private readonly HashSet<string> _logged = [];

    /// <summary>Lo que se esta leyendo ahora mismo (para el log si el driver no contesta).</summary>
    public string Reading { get; private set; } = "";
    /// <summary>Milisegundos desde la ultima lectura completa.</summary>
    public long AgeMs => Environment.TickCount64 - Volatile.Read(ref _lastOk);

    private sealed record Gpu(string Name, float? Load, float? Clock, float? Temp, float? VramUsed, float? VramTotal);

    /// <summary>Lee todos los sensores (tarda unas decenas de ms: llamar desde un hilo aparte). Si un componente falla, los demas siguen.</summary>
    public void Update()
    {
        var gpus = new List<Gpu>();
        foreach (var hw in Mock ?? _pc.Hardware)
        {
            Reading = hw.Name;
            try { Read(hw, gpus); }
            catch (Exception ex)
            {
                if (hw.HardwareType == HardwareType.Cpu) CpuLoad = CpuClock = CpuTemp = null;
                if (hw.HardwareType == HardwareType.Memory) RamUsedMb = null;
                if (_logged.Add(hw.Name)) Logger.Detail($"HUD sensores ({hw.Name}): {ex.GetType().Name}: {ex.Message}");
            }
        }
        if (Mock is null) FallbackCpuRam();
        // Con dos graficas (la integrada del procesador y la dedicada) se usa la que tiene mas memoria propia: la dedicada
        var g = gpus.OrderByDescending(x => x.VramTotal ?? 0).ThenByDescending(x => x.Load ?? 0).FirstOrDefault();
        if (g is not null) GpuName = g.Name;
        (GpuLoad, GpuClock, GpuTemp, VramUsedMb, VramTotalMb) = (g?.Load, g?.Clock, g?.Temp, g?.VramUsed, g?.VramTotal);
        Reading = "";
        Volatile.Write(ref _lastOk, Environment.TickCount64);
    }

    private void Read(IHardware hw, List<Gpu> gpus)
    {
        hw.Update();
        foreach (var sub in hw.SubHardware) sub.Update();
        var s = hw.Sensors.Concat(hw.SubHardware.SelectMany(x => x.Sensors)).ToList();
        float? Find(SensorType t, params string[] names) =>
            names.Select(n => s.FirstOrDefault(x => x.SensorType == t && x.Name.Equals(n, StringComparison.OrdinalIgnoreCase))?.Value)
                 .FirstOrDefault(v => v is not null);

        switch (hw.HardwareType)
        {
            case HardwareType.Cpu:
                CpuName = ShortCpu(hw.Name);
                CpuLoad = Find(SensorType.Load, "CPU Total");
                CpuTemp = Find(SensorType.Temperature, "CPU Package", "Core (Tctl/Tdie)", "Core (Tctl)", "Core Max", "Core Average", "CPU Cores");
                var clocks = s.Where(x => x.SensorType == SensorType.Clock && x.Name.StartsWith("Core #") && x.Value > 0).Select(x => x.Value!.Value).ToList();
                CpuClock = clocks.Count > 0 ? clocks.Max() : null;
                break;
            case HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel:
                gpus.Add(new Gpu(ShortGpu(hw.Name), Find(SensorType.Load, "GPU Core", "D3D 3D"), Find(SensorType.Clock, "GPU Core"),
                                 Find(SensorType.Temperature, "GPU Core", "GPU Hot Spot"),
                                 Find(SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"),
                                 Find(SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total")));
                break;
            case HardwareType.Memory:
                var gb = Find(SensorType.Data, "Memory Used", "Used Memory");
                if (gb is not null) RamUsedMb = gb * 1024;
                var free = Find(SensorType.Data, "Memory Available", "Available Memory");
                if (gb is not null && free is not null) RamTotalMb = (gb.Value + free.Value) * 1024;
                break;
        }
    }

    /// <summary>Lo ultimo leido de cada GPU, sin elegir ninguna (para la prueba interna).</summary>
    internal List<(string Name, float? Load, float? Temp, float? Vram)> RawGpus() =>
        _pc.Hardware.Where(h => h.HardwareType is HardwareType.GpuNvidia or HardwareType.GpuAmd or HardwareType.GpuIntel).Select(h =>
        {
            float? V(SensorType t, params string[] names) => names.Select(n => h.Sensors.FirstOrDefault(x => x.SensorType == t && x.Name == n)?.Value).FirstOrDefault(v => v is not null);
            return (ShortGpu(h.Name), V(SensorType.Load, "GPU Core", "D3D 3D"), V(SensorType.Temperature, "GPU Core", "GPU Hot Spot"), V(SensorType.SmallData, "GPU Memory Total", "D3D Dedicated Memory Total"));
        }).ToList();

    private static string ShortCpu(string n) =>
        n.Replace("(R)", "").Replace("(TM)", "").Replace("Intel Core ", "").Replace("AMD ", "").Replace(" Processor", "")
         .Replace("12-Core", "").Replace("8-Core", "").Replace("6-Core", "").Replace("  ", " ").Trim();

    private static string ShortGpu(string n) => n.Replace("NVIDIA ", "").Replace("AMD ", "").Replace("GeForce ", "").Trim();

    /// <summary>"32GB DDR4" (tipo por SMBIOS).</summary>
    private static string DescribeRam()
    {
        try
        {
            long total = 0; int type = 0;
            using var q = new ManagementObjectSearcher("SELECT Capacity, SMBIOSMemoryType FROM Win32_PhysicalMemory");
            foreach (ManagementObject o in q.Get())
                using (o)
                {
                    total += Convert.ToInt64(o["Capacity"]);
                    type = Math.Max(type, Convert.ToInt32(o["SMBIOSMemoryType"] ?? 0));
                }
            var kind = type switch { 26 => "DDR4", 34 => "DDR5", 24 => "DDR3", 30 => "LPDDR4", 35 => "LPDDR5", _ => "RAM" };
            return $"{Math.Round(total / 1073741824.0)}GB {kind}";
        }
        catch { return "RAM"; }
    }

    public void Dispose() { try { _pc.Close(); } catch { } }
}

// ----------------------------------------------------------------------
//  FPS y frametime sin tocar el juego: eventos Present de Windows (ETW),
//  como PresentMon. Nada se inyecta en el proceso (seguro con anticheats).
// ----------------------------------------------------------------------
public sealed class FpsMonitor : IDisposable
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");   // Present_Start = 42
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");   // Present_Start = 1
    private const string SessionName = "RNX_HUD_Present";

    private readonly TraceEventSession _session;
    private readonly object _lock = new();
    private readonly Dictionary<int, Queue<double>> _presents = [];   // pid -> marcas de tiempo (ms)
    private readonly List<double> _frameTimes = [];                    // del proceso actual, para 1 % / 0,1 % y media
    private int _pid;
    private double _last;

    public FpsMonitor()
    {
        _session = new TraceEventSession(SessionName) { StopOnDispose = true };
        _session.EnableProvider(Dxgi, TraceEventLevel.Informational);
        _session.EnableProvider(D3D9, TraceEventLevel.Informational);
        _session.Source.AllEvents += OnEvent;
        new Thread(() => { try { _session.Source.Process(); } catch { } }) { IsBackground = true, Name = "RNX HUD ETW" }.Start();
    }

    private void OnEvent(TraceEvent e)
    {
        int id = (int)e.ID;
        if (!((e.ProviderGuid == Dxgi && id == 42) || (e.ProviderGuid == D3D9 && id == 1))) return;
        double t = e.TimeStampRelativeMSec;
        lock (_lock)
        {
            if (!_presents.TryGetValue(e.ProcessID, out var q)) _presents[e.ProcessID] = q = new Queue<double>();
            q.Enqueue(t);
            while (q.Count > 0 && t - q.Peek() > 1000) q.Dequeue();
            if (e.ProcessID == _pid)
            {
                if (_last > 0)
                {
                    _frameTimes.Add(t - _last);
                    if (_frameTimes.Count > 3000) _frameTimes.RemoveRange(0, _frameTimes.Count - 3000);
                }
                _last = t;
            }
        }
    }

    /// <summary>Procesos que estan presentando fotogramas ahora mismo (pid -> fps).</summary>
    public List<(int Pid, int Fps)> Presenters()
    {
        lock (_lock) return _presents.Where(kv => kv.Value.Count > 0).Select(kv => (kv.Key, kv.Value.Count)).OrderByDescending(x => x.Item2).ToList();
    }

    /// <summary>Proceso del que se miden los FPS (el de la ventana activa).</summary>
    public void Track(int pid)
    {
        lock (_lock)
        {
            if (pid == _pid) return;
            _pid = pid;
            _frameTimes.Clear();
            _last = 0;
        }
    }

    public (double Fps, double Avg, double Low1, double Low01, double FrameMs, float[] Graph) Read()
    {
        lock (_lock)
        {
            double fps = _presents.TryGetValue(_pid, out var q) ? q.Count : 0;
            if (_frameTimes.Count == 0) return (fps, 0, 0, 0, 0, []);
            var sorted = _frameTimes.OrderByDescending(x => x).ToList();
            double Low(double pct)
            {
                int n = Math.Max(1, (int)Math.Ceiling(sorted.Count * pct));
                return 1000.0 / sorted.Take(n).Average();
            }
            double avg = 1000.0 / _frameTimes.Average();
            var graph = _frameTimes.Skip(Math.Max(0, _frameTimes.Count - 240)).Select(x => (float)x).ToArray();
            return (fps, avg, Low(0.01), Low(0.001), _frameTimes[^1], graph);
        }
    }

    public void Dispose()
    {
        try { _session.Dispose(); } catch { }
    }

    public static string ProcessName(int pid)
    {
        try { using var p = Process.GetProcessById(pid); return p.ProcessName; } catch { return ""; }
    }
}

/// <summary>
/// PawnIO (driver firmado que usa LibreHardwareMonitor para temperatura y MHz de la CPU).
/// Se descarga el instalador oficial, se comprueba su firma digital y se abre para que el usuario lo complete.
/// </summary>
public static class PawnIo
{
    public const string Url = "https://github.com/namazso/PawnIO.Setup/releases/latest/download/PawnIO_setup.exe";

    public static async Task<string> DownloadAsync(CancellationToken ct)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RNX_PawnIO");
        System.IO.Directory.CreateDirectory(dir);
        var file = System.IO.Path.Combine(dir, "PawnIO_setup.exe");
        using var http = new System.Net.Http.HttpClient { Timeout = TimeSpan.FromMinutes(5) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner");
        await using (var s = await http.GetStreamAsync(Url, ct))
        await using (var f = System.IO.File.Create(file))
            await s.CopyToAsync(f, ct);
        return file;
    }

    /// <summary>Firma Authenticode valida (devuelve el firmante) o null.</summary>
    public static async Task<string?> VerifyAsync(string file, CancellationToken ct)
    {
        var o = (await NetTweaks.PowerShellAsync($"$s = Get-AuthenticodeSignature -LiteralPath '{file.Replace("'", "''")}'; $s.Status.ToString() + '|' + $s.SignerCertificate.Subject", ct)).Trim();
        var parts = o.Split('|', 2);
        return parts.Length == 2 && parts[0] == "Valid" ? parts[1] : null;
    }

    /// <summary>Abre el instalador (RNX ya es administrador) y espera a que termine. Devuelve el codigo de salida.</summary>
    public static async Task<int> RunInstallerAsync(string file, CancellationToken ct)
    {
        using var p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true })!;
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }
}
