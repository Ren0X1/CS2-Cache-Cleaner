using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// HUD de rendimiento: sensores (LibreHardwareMonitor) en un hilo aparte, FPS del juego
/// en primer plano (ETW, sin inyectar nada), ventana superpuesta y tecla global.
/// </summary>
public partial class App
{
    [DllImport("user32.dll", SetLastError = true)] private static extern bool RegisterRawInputDevices(RawDevice[] devices, uint count, uint size);
    [DllImport("user32.dll")] private static extern uint GetRawInputData(IntPtr raw, uint command, out RawKey data, ref uint size, uint header);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vk);
    [DllImport("user32.dll", EntryPoint = "keybd_event")] private static extern void KeybdEvent(byte vk, byte scan, uint flags, UIntPtr extra);   // solo la prueba interna
    [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

    private static HwndSource? _hotkeyWnd;
    private static HudWindow? _hudWin;
    private static HudSensors? _sensors;
    private static FpsMonitor? _fps;
    private static DispatcherTimer? _hudTimer;
    private static CancellationTokenSource? _sensorStop;   // uno por hilo: al reiniciar el HUD el hilo viejo siempre termina
    private static bool _sensorStale;
    private static Thread? _sensorThread;
    private static int _gamePid;

    public static HudData? HudLast { get; private set; }
    public static bool HudRunning => _hudTimer is not null;

    /// <summary>Opciones de la barra de refresco (ms). 250 = recomendado.</summary>
    public static readonly int[] HudRefreshSteps = [1000, 500, 250, 150, 100, 50];
    public static int HudRefreshMs => HudRefreshSteps.Contains(Shared.HudRefreshMs) ? Shared.HudRefreshMs : 250;
    public static bool HudCpuSensorsOk => _sensors?.CpuTemp is not null;
    public static event Action? HudTick;

    /// <summary>Arranca o para el HUD segun los ajustes y (re)registra la tecla.</summary>
    public static void ApplyHud()
    {
        if (_gpuPaused) return;
        if (Shared.HudEnabled) StartHud(); else StopHud();
        RegisterHudHotkey();
    }

    private static void StartHud()
    {
        if (_hudTimer is null)
        {
            HudHistory.Ignored = new(Shared.HudHistoryIgnore, StringComparer.OrdinalIgnoreCase);
            try { _fps = new FpsMonitor(); } catch (Exception ex) { Logger.Detail("HUD FPS: " + ex.Message); }
            var stop = (_sensorStop = new CancellationTokenSource()).Token;
            var previous = _sensorThread;
            _sensorStale = false;
            _sensorThread = new Thread(() =>
            {
                HudSensors? mine = null;
                try
                {
                    previous?.Join(TimeSpan.FromSeconds(10));
                    if (stop.IsCancellationRequested) return;
                    _sensors = mine = new HudSensors();
                    while (!stop.IsCancellationRequested) { mine.Update(); stop.WaitHandle.WaitOne(1000); }
                }
                catch (Exception ex) { Logger.Detail("HUD sensores: " + ex.Message); }
                finally { mine?.Dispose(); if (_sensors == mine) _sensors = null; }
            }) { IsBackground = true, Name = "RNX HUD sensores" };
            _sensorThread.Start();

            _hudWin = new HudWindow();
            _hudWin.Moved += (mon, x, y) => { Shared.HudCorner = "free"; Shared.HudMonitor = mon; Shared.HudX = x; Shared.HudY = y; Shared.Save(); HudTick?.Invoke(); };
            _hudTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(HudRefreshMs) };
            var lastTop = DateTime.MinValue;
            void Tick()
            {
                TrackForeground();
                HudLast = Snapshot();
                HudHistory.Feed(HudLast, DateTime.Now);
                if (_hudWin is { } w)
                {
                    // Oculto con la tecla no se pinta: se sigue midiendo (historial de rendimiento) pero sin dibujar
                    if (Shared.HudVisible) w.View.Render(HudLast, Shared);
                    w.SetCorner(Shared.HudCorner, Shared.HudX, Shared.HudY, Shared.HudMonitor);
                    w.SetLocked(Shared.HudLocked);
                    if (Shared.HudVisible && !w.IsVisible) w.Show();
                    if (!Shared.HudVisible && w.IsVisible) w.Hide();
                    if (w.IsVisible && (DateTime.Now - lastTop).TotalMilliseconds >= 1000) { lastTop = DateTime.Now; w.KeepOnTop(); }
                }
                HudTick?.Invoke();
                // Oculto y sin la pagina del HUD a la vista basta una vez por segundo (el historial toma una muestra por segundo)
                double want = Shared.HudVisible || HudPreviewOn ? HudRefreshMs : Math.Max(HudRefreshMs, 1000);
                if (_hudTimer is { } t && t.Interval.TotalMilliseconds != want) t.Interval = TimeSpan.FromMilliseconds(want);
            }
            _hudTimer.Tick += (_, _) => Tick();
            _hudTickNow = Tick;
            _hudTimer.Start();
            Logger.Info(T("lg.hud.on"));
        }
    }

    private static Action? _hudTickNow;

    /// <summary>La pagina del HUD esta a la vista (su vista previa usa los datos al ritmo normal).</summary>
    public static bool HudPreviewOn { get; set; }

    /// <summary>Al volver a enseñarse el HUD (tecla, pagina) se pinta al momento y vuelve a su ritmo, sin esperar al segundo.</summary>
    public static void HudWake()
    {
        if (_hudTimer is null || _hudTickNow is null) return;
        Current?.Dispatcher.BeginInvoke(() => { if (_hudTimer is { } t) { t.Stop(); _hudTickNow?.Invoke(); t.Start(); } });
    }

    private static void StopHud()
    {
        if (_hudTimer is null) return;
        HudHistory.Flush();
        _hudTimer.Stop();
        _hudTimer = null;
        _hudTickNow = null;
        _sensorStop?.Cancel();
        try { _fps?.Dispose(); } catch { }
        _fps = null;
        _hudWin?.Close();
        _hudWin = null;
        HudLast = null;
        HudTick?.Invoke();
        Logger.Info(T("lg.hud.off"));
    }

    /// <summary>Los FPS se miden del programa de la ventana activa (el juego), no de RNX ni del escritorio.</summary>
    private static void TrackForeground()
    {
        var fg = GetForegroundWindow();
        GetWindowThreadProcessId(fg, out var pid);
        if (pid == 0 || pid == Environment.ProcessId) return;
        var name = FpsMonitor.ProcessName((int)pid);
        if (name is "explorer" or "ShellExperienceHost" or "SearchHost" or "StartMenuExperienceHost" or "") return;
        if (_gamePid != (int)pid) { _gamePid = (int)pid; _fps?.Track(_gamePid); }
    }

    private static HudData Snapshot()
    {
        var s = _sensors;
        var (cpu, ram, gpu) = (s?.CpuName ?? "CPU", s?.RamName ?? "RAM", s?.GpuName ?? "GPU");
        // Si el driver no contesta se ensena "—", nunca un dato antiguo como si fuera el actual
        bool stale = s is { AgeMs: > 6000 };
        if (stale != _sensorStale)
        {
            _sensorStale = stale;
            Logger.Detail(stale ? $"HUD sensores: sin respuesta de {s!.Reading}" : "HUD sensores: vuelven a responder");
        }
        if (stale) s = null;
        var f = _fps?.Read() ?? (0, 0, 0, 0, 0, []);
        return new HudData(
            cpu, s?.CpuLoad, s?.CpuClock, s?.CpuTemp,
            ram, s?.RamUsedMb, s?.RamTotalMb ?? 0,
            gpu, s?.GpuLoad, s?.GpuClock, s?.GpuTemp, s?.VramUsedMb, s?.VramTotalMb,
            FpsMonitor.ProcessName(_gamePid), f.Fps, f.Avg, f.Low1, f.Low01, f.FrameMs, f.Graph);
    }

    /// <summary>
    /// Antes de instalar un driver grafico: para el HUD y Digital Vibrance y espera a que el hilo
    /// de sensores salga, para que nada lea la GPU (NVML/NVAPI) mientras se sustituye el driver.
    /// </summary>
    public static async Task PauseGpuAsync()
    {
        _gpuPaused = true;
        if (Vibrance is { } v) { try { v.Dispose(); } catch { } Vibrance = null; }
        var t = _sensorThread;
        StopHud();
        if (t is not null) await Task.Run(() => t.Join(TimeSpan.FromSeconds(10)));
        _sensorThread = null;
        // El reloj sigue, pero sin leer la GPU mientras se cambia el driver
        var ct = _clockSensorThread;
        StopClockSensors();
        if (ct is not null) await Task.Run(() => ct.Join(TimeSpan.FromSeconds(10)));
    }

    /// <summary>Tras la instalacion: espera a que el driver nuevo este listo y lo vuelve a arrancar todo.</summary>
    public static async Task ResumeGpuAsync()
    {
        await Task.Delay(TimeSpan.FromSeconds(8));
        _gpuPaused = false;
        StartVibrance();
        ApplyHud();
    }

    private static bool _gpuPaused;

    /// <summary>--selftest-gpupause: arranca HUD y Vibrance, los pausa (como al instalar un driver) y los reanuda.</summary>
    internal static async Task GpuPauseTestAsync(string report)
    {
        var sb = new System.Text.StringBuilder();
        bool ok = true;
        void C(bool c, string w) { sb.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
        await Current.Dispatcher.InvokeAsync(async () =>
        {
            bool hudWas = Shared.HudEnabled, visWas = Shared.HudVisible;
            Shared.HudEnabled = true; Shared.HudVisible = false;   // en memoria, no se guarda
            StartVibrance(); ApplyHud();
            await Task.Delay(3000);
            C(HudRunning && _sensorThread is { IsAlive: true } && _sensors is not null, "HUD y sensores en marcha");
            C(Vibrance is not null, "Vibrance en marcha");
            var t = _sensorThread;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            await PauseGpuAsync();
            C(t is { IsAlive: false }, $"hilo de sensores terminado ({sw.ElapsedMilliseconds} ms)");
            C(!HudRunning && Vibrance is null && _sensors is null, "nada lee la GPU durante la pausa");
            ApplyHud(); StartVibrance();
            C(!HudRunning && Vibrance is null, "no se reactiva por error durante la pausa");
            await ResumeGpuAsync();
            await Task.Delay(2500);
            C(HudRunning && _sensors is not null && Vibrance is not null, "reanudado: HUD, sensores y Vibrance otra vez en marcha");
            var t2 = _sensorThread;
            Shared.HudEnabled = hudWas; Shared.HudVisible = visWas;
            Vibrance?.Dispose(); Vibrance = null; StopHud();
            if (t2 is not null) await Task.Run(() => t2.Join(5000));
        }).Task.Unwrap();
        sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await System.IO.File.WriteAllTextAsync(report, sb.ToString());
    }

    /// <summary>--selftest-hudrestart: apaga y enciende el HUD seguido (ventana oculta) y comprueba que queda un solo hilo y que lee.</summary>
    internal static async Task HudRestartTestAsync(string report)
    {
        var sb = new System.Text.StringBuilder();
        bool ok = true;
        void C(bool c, string w) { sb.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
        await Current.Dispatcher.InvokeAsync(async () =>
        {
            Shared.HudEnabled = true; Shared.HudVisible = false;   // en memoria, no se guarda
            var threads = new List<Thread>();
            StartHud(); threads.Add(_sensorThread!);
            await Task.Delay(3000);
            C(_sensors is { AgeMs: < 3000 } && HudLast?.CpuLoad is not null, $"HUD en marcha: cpu={HudLast?.CpuLoad:0}% gpu={HudLast?.GpuLoad:0}% {HudLast?.GpuTemp:0}C");
            for (int i = 0; i < 3; i++) { RestartHud(); threads.Add(_sensorThread!); }
            await Task.Delay(8000);
            C(threads.Count(t => t.IsAlive) == 1 && threads[^1].IsAlive, $"tras 3 reinicios seguidos queda 1 hilo (vivos: {threads.Count(t => t.IsAlive)})");
            C(_sensors is { AgeMs: < 3000 } && HudLast?.CpuLoad is not null && HudLast?.GpuTemp is not null, $"y sigue leyendo: cpu={HudLast?.CpuLoad:0}% gpu={HudLast?.GpuLoad:0}% {HudLast?.GpuTemp:0}C");
            StopHud();
            await Task.Run(() => threads[^1].Join(5000));
            C(threads.All(t => !t.IsAlive) && _sensors is null, "apagado: ningun hilo leyendo");
        }).Task.Unwrap();
        sb.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
        await System.IO.File.WriteAllTextAsync(report, sb.ToString());
    }

    /// <summary>Vuelve a abrir los sensores (p. ej. tras instalar PawnIO).</summary>
    public static void RestartHud()
    {
        if (!Shared.HudEnabled) return;
        StopHud();
        StartHud();
    }

    private static void StopHudForExit() { StopHud(); if (_hotkeyWnd is not null) { ListenKeyboard(false); _hotkeyWnd.Dispose(); } }

    // ------------------------------------------------------------------
    //  Tecla global para mostrar / ocultar
    // ------------------------------------------------------------------
    /// <summary>
    /// Escucha la tecla del HUD con Raw Input: solo se entera de que se ha pulsado, asi que la tecla sigue llegando al
    /// programa o al juego (RegisterHotKey se la quedaba y no se podia escribir con ella). Sin ganchos de teclado.
    /// false si Windows no lo permite.
    /// </summary>
    public static bool RegisterHudHotkey()
    {
        if (_hotkeyWnd is null)
        {
            var p = new HwndSourceParameters("RNX HUD hotkey") { ParentWindow = new IntPtr(-3), WindowStyle = 0 };   // HWND_MESSAGE
            _hotkeyWnd = new HwndSource(p);
            _hotkeyWnd.AddHook(HotkeyHook);
        }
        bool on = Shared.HudEnabled && Shared.HudHotkeyVk != 0;
        // Recien asignada sigue pulsada: no cuenta hasta que se suelte
        _hudKeyDown = on && Held(Shared.HudHotkeyVk);
        bool ok = ListenKeyboard(on);
        if (!on) return true;
        if (!ok) Logger.Warn(T("lg.hud.keyFail", HotkeyText(Shared.HudHotkeyMods, Shared.HudHotkeyVk)));
        return ok;
    }

    private static bool ListenKeyboard(bool on)
    {
        // Teclado (pagina 1, uso 6). INPUTSINK: tambien con otro programa delante
        var d = new RawDevice { Page = 1, Usage = 6, Flags = on ? 0x100u : 0x1u, Target = on ? _hotkeyWnd!.Handle : IntPtr.Zero };
        return RegisterRawInputDevices([d], 1, (uint)Marshal.SizeOf<RawDevice>());
    }

    private static bool _hudKeyDown;
    private static bool Held(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private static IntPtr HotkeyHook(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        const int WM_INPUT = 0x00FF;
        if (msg != WM_INPUT) return IntPtr.Zero;
        uint size = (uint)Marshal.SizeOf<RawKey>();
        if (GetRawInputData(lParam, 0x10000003 /* RID_INPUT */, out var k, ref size, (uint)Marshal.OffsetOf<RawKey>(nameof(RawKey.MakeCode))) is 0 or uint.MaxValue) return IntPtr.Zero;
        // Solo interesa la tecla elegida; las demas ni se miran ni se guardan
        if (k.Type != 1 || k.VKey != Shared.HudHotkeyVk || !Shared.HudEnabled) return IntPtr.Zero;
        bool down = (k.Flags & 1) == 0, first = down && !_hudKeyDown;
        _hudKeyDown = down;
        if (!first) return IntPtr.Zero;   // al soltarla o al dejarla pulsada
        int mods = (Held(0x12) ? 1 : 0) | (Held(0x11) ? 2 : 0) | (Held(0x10) ? 4 : 0) | (Held(0x5B) || Held(0x5C) ? 8 : 0);
        if (mods != Shared.HudHotkeyMods) return IntPtr.Zero;
        Shared.HudVisible = !Shared.HudVisible;
        if (!SnapMode) Shared.Save();
        HudWake();
        return IntPtr.Zero;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RawDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }

    /// <summary>RAWINPUT de teclado: cabecera y datos.</summary>
    [StructLayout(LayoutKind.Sequential)]
    private struct RawKey
    {
        public uint Type, Size; public IntPtr Device, WParam;
        public ushort MakeCode, Flags, Reserved, VKey; public uint Message, Extra;
        private readonly ulong _spare;
    }

    public static string HotkeyText(int mods, int vk)
    {
        if (vk == 0) return "";
        var parts = new List<string>();
        if ((mods & 2) != 0) parts.Add("Ctrl");
        if ((mods & 4) != 0) parts.Add("Shift");
        if ((mods & 1) != 0) parts.Add("Alt");
        if ((mods & 8) != 0) parts.Add("Win");
        var key = System.Windows.Input.KeyInterop.KeyFromVirtualKey(vk).ToString();
        if (key.Length == 2 && key[0] == 'D' && char.IsDigit(key[1])) key = key[1..];
        parts.Add(key);
        return string.Join(" + ", parts);
    }
}
