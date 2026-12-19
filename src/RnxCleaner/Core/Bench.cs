using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Diagnostics.Tracing;
using Microsoft.Diagnostics.Tracing.Session;

namespace RnxCleaner.Core;

/// <summary>
/// Prueba de rendimiento de CS2: mide los fotogramas con los eventos Present de Windows (como el HUD, sin inyectar
/// nada). Solo cuenta mientras CS2 esta en primer plano y para sola al llegar al tiempo elegido.
/// </summary>
public sealed class BenchRecorder : IDisposable
{
    private static readonly Guid Dxgi = new("CA11C036-0102-4A2D-A6AD-F03CFED5D3C9");
    private static readonly Guid D3D9 = new("783ACA0A-790E-4D7F-8451-AA850511C6B9");
    private readonly TraceEventSession _session;
    private readonly object _lock = new();
    private readonly List<double> _frames = [];
    private int _pid;
    private bool _active;
    private double _last;

    public BenchRecorder()
    {
        _session = new TraceEventSession("RNX_Bench_Present") { StopOnDispose = true };
        _session.EnableProvider(Dxgi, TraceEventLevel.Informational);
        _session.EnableProvider(D3D9, TraceEventLevel.Informational);
        _session.Source.AllEvents += OnEvent;
        new Thread(() => { try { _session.Source.Process(); } catch { } }) { IsBackground = true, Name = "RNX Bench ETW" }.Start();
    }

    private void OnEvent(TraceEvent e)
    {
        int id = (int)e.ID;
        if (!((e.ProviderGuid == Dxgi && id == 42) || (e.ProviderGuid == D3D9 && id == 1))) return;
        lock (_lock)
        {
            if (e.ProcessID != _pid || !_active) return;
            double t = e.TimeStampRelativeMSec;
            if (_last > 0) _frames.Add(t - _last);
            _last = t;
        }
    }

    /// <summary>Cuenta solo con CS2 delante; al pausar se olvida el ultimo fotograma para no contar el hueco.</summary>
    public void SetActive(int pid, bool active)
    {
        lock (_lock)
        {
            if (pid != _pid) { _pid = pid; _last = 0; }
            if (active != _active) { _active = active; _last = 0; }
        }
    }

    public double RecordedMs { get { lock (_lock) return _frames.Sum(); } }
    public List<double> Frames() { lock (_lock) return [.. _frames]; }

    public void Dispose() { try { _session.Dispose(); } catch { } }

    // ---------- utilidades ----------
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);

    public static int ForegroundPid() { GetWindowThreadProcessId(GetForegroundWindow(), out int p); return p; }
    public static int Cs2Pid() { var p = Process.GetProcessesByName("cs2"); try { return p.FirstOrDefault()?.Id ?? 0; } finally { foreach (var x in p) x.Dispose(); } }

    /// <summary>Media, 1 % y 0,1 % bajos (media de los peores fotogramas, como el HUD) a partir de los tiempos en ms.</summary>
    public static (double Avg, double Low1, double Low01, int Frames, double Seconds) Stats(IReadOnlyList<double> ft)
    {
        if (ft.Count == 0) return (0, 0, 0, 0, 0);
        var sorted = ft.OrderByDescending(x => x).ToList();
        double Low(double pct) { int n = Math.Max(1, (int)Math.Ceiling(sorted.Count * pct)); return 1000.0 / sorted.Take(n).Average(); }
        double total = ft.Sum();
        return (1000.0 * ft.Count / total, Low(0.01), Low(0.001), ft.Count, total / 1000.0);
    }

    /// <summary>Mapas del taller pensados para medir (recorrido fijo, siempre igual).</summary>
    public static readonly (string Name, string Id)[] Maps =
    [
        ("Mirage", "3841143152"),
        ("Dust II", "3240880604"),
        ("Ancient", "3472126051"),
    ];
}
