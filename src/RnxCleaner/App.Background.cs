using System.Threading;
using System.Windows;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Segundo plano: icono en la bandeja + observador de color (vibrance).
/// Con el color activado, cerrar la ventana la oculta en la bandeja.
/// </summary>
public partial class App
{
    /// <summary>Ajustes compartidos por la ventana y el observador.</summary>
    public static Settings Shared { get; } = Settings.Load();

    public static VibranceEngine? Vibrance { get; private set; }
    public static bool Exiting { get; private set; }
    /// <summary>Como vibranceGUI: cerrar la ventana siempre la deja en la bandeja.</summary>
    public static bool KeepInTray => true;

    public const string TrayFlag = "/bandeja";
    private const string MutexName = @"Local\RNX_Cache_Cleaner_UI";
    private const string ShowEvent = @"Local\RNX_Cache_Cleaner_Show";

    private static System.Windows.Forms.NotifyIcon? _tray;
    private static Mutex? _single;

    /// <summary>false si ya hay otra RNX abierta (a la que se le pide que se muestre).</summary>
    internal static bool ClaimSingleInstance()
    {
        // Permisos explicitos para el usuario actual: la RNX que arranca con Windows (tarea programada) y la que se
        // abre con el acceso directo tienen tokens distintos; con los permisos por defecto no se veian entre si.
        var me = System.Security.Principal.WindowsIdentity.GetCurrent().User!;
        bool created;
        try
        {
            var ms = new System.Security.AccessControl.MutexSecurity();
            ms.AddAccessRule(new System.Security.AccessControl.MutexAccessRule(me, System.Security.AccessControl.MutexRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
            _single = System.Threading.MutexAcl.Create(true, MutexName, out created, ms);
        }
        catch (UnauthorizedAccessException) { created = false; }   // existe pero creada con otros permisos: hay otra RNX
        if (!created)
        {
            AllowSetForegroundWindow(-1);   // la RNX ya abierta puede ponerse delante
            try { EventWaitHandle.OpenExisting(ShowEvent).Set(); } catch { }
            return false;
        }
        var es = new System.Security.AccessControl.EventWaitHandleSecurity();
        es.AddAccessRule(new System.Security.AccessControl.EventWaitHandleAccessRule(me, System.Security.AccessControl.EventWaitHandleRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
        var ev = System.Threading.EventWaitHandleAcl.Create(false, EventResetMode.AutoReset, ShowEvent, out _, es);
        new Thread(() =>
        {
            while (ev.WaitOne()) Current?.Dispatcher.BeginInvoke(ShowMain);
        }) { IsBackground = true }.Start();
        return true;
    }

    public static void StartBackground()
    {
        // Digital Vibrance siempre activo mientras RNX este abierta
        StartVibrance();
        ApplyHud();
        if (!SnapMode) { RepairNativeClock(); ApplyClock(); CheckDisksDaily(); ApplyWallAuto(); ApplySpiceAuto(); ApplyWuDrivers(); KeepCustomRes(); ApplyCs2Fso(); }
        if (SystemInfo.IsArm64) Logger.Info(T("lg.arm64"));
        StartOnline();
        if (!SnapMode)
        {
            _ = Task.Run(NvidiaDriver.CleanWork);
            WatchNvidiaDriver();
            KeepCloudAlive();
        }
    }

    /// <summary>Resoluciones personalizadas: la primera vez se apuntan las que hay; luego se recrean si el driver las borro.</summary>
    private static void KeepCustomRes()
    {
        _ = Task.Run(() =>
        {
            try
            {
                if (!Unelevated.IsElevated) return;
                if (Shared.CustomResKept.Count == 0) { var now = CustomRes.AddedAll(); if (now.Count > 0) { Shared.CustomResKept = now; Shared.Save(); } return; }
                CustomRes.Reapply(Shared.CustomResKept);
            }
            catch (Exception ex) { Logger.Warn("CUSTOM RES: " + ex.Message); }
        });
    }

    private static DispatcherTimer? _fsoTimer;

    /// <summary>
    /// CS2 sin optimizaciones de pantalla completa: activado por defecto. Se revisa al arrancar y cada 2 minutos,
    /// porque una actualizacion, reinstalacion o cambio de disco del juego quita la marca. Apagado, no se toca nada.
    /// </summary>
    public static void ApplyCs2Fso()
    {
        if (!Shared.Cs2NoFso || SnapMode) { _fsoTimer?.Stop(); _fsoTimer = null; return; }
        if (_fsoTimer is null)
        {
            _fsoTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(2) };
            _fsoTimer.Tick += (_, _) => KeepFso();
            _fsoTimer.Start();
        }
        KeepFso();
    }

    private static void KeepFso() => _ = Task.Run(() =>
    {
        try { if (GameCheck.KeepFsoDisabled() is > 0 and var n) Logger.Ok(T("lg.fso.fixed", n)); }
        catch (Exception ex) { Logger.Warn("CS2 PANTALLA COMPLETA: " + ex.Message); }
    });

    /// <summary>Bloquear drivers de Windows Update: activado por defecto, se aplica al arrancar (solo lo activa; si el usuario lo apaga en RNX, no se toca).</summary>
    private static void ApplyWuDrivers()
    {
        try { if (Shared.WuDriversBlock && Unelevated.IsElevated && !WuDrivers.Blocked()) WuDrivers.Set(true); }
        catch (Exception ex) { Logger.Warn("WU DRIVERS: " + ex.Message); }
    }

    // ---- Salud de los discos: una vez al dia, en segundo plano; el aviso es solo dentro de la app
    public static List<DiskHealth.Disk>? DiskAlerts { get; private set; }
    public static event Action? DiskAlertsChanged;

    private static async void CheckDisksDaily()
    {
        var today = DateTime.Now.ToString("yyyy-MM-dd");
        if (Shared.DiskCheckDay == today) return;
        await Task.Delay(TimeSpan.FromSeconds(40));
        try
        {
            var disks = await DiskHealth.ReadAsync(CancellationToken.None);
            Shared.DiskCheckDay = today;
            Shared.Save();
            SetDiskAlerts(disks);
            DiskHealth.Log(disks.Where(d => d.Issues.Count > 0).ToList());
        }
        catch (Exception ex) { Logger.Detail("DISKS: " + ex.Message); }
    }

    public static void SetDiskAlerts(List<DiskHealth.Disk> disks)
    {
        var bad = disks.Where(d => d.Issues.Count > 0).ToList();
        DiskAlerts = bad.Count > 0 ? bad : null;
        DiskAlertsChanged?.Invoke();
    }

    // ---- Servidor de RNX: una consulta minima cada 3 h mientras RNX este abierta (el plan gratuito se pausa sin uso)
    private static async void KeepCloudAlive()
    {
        await Task.Delay(TimeSpan.FromSeconds(20));
        while (!Exiting)
        {
            try
            {
                await Cloud.PingAsync();
                await UserAccount.CompletePendingAsync();
            }
            catch (Exception ex) { Logger.Detail("CLOUD: " + ex.Message); }
            await Task.Delay(TimeSpan.FromHours(3));
        }
    }

    // ---- Aviso de driver nuevo de NVIDIA (solo dentro de la app): al abrir y cada 12 h mientras RNX siga abierta
    public static NvidiaDriver.UpdateInfo? NvUpdate { get; private set; }
    public static event Action? NvUpdateChanged;

    private static async void WatchNvidiaDriver()
    {
        await Task.Delay(TimeSpan.FromSeconds(15));
        while (!Exiting)
        {
            try
            {
                using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(40));
                var info = await Task.Run(() => NvidiaDriver.CheckAsync(cts.Token));
                SetNvUpdate(info);
                if (info is not null) Logger.Detail(T("lg.nvd.available", info.Latest.Version, info.Gpu.InstalledVersion));
            }
            catch (Exception ex) { Logger.Detail("NVIDIA check: " + ex.Message); }
            await Task.Delay(TimeSpan.FromHours(12));
        }
    }

    /// <summary>Tambien lo llama la pestana del driver al consultar o instalar.</summary>
    public static void SetNvUpdate(NvidiaDriver.UpdateInfo? info)
    {
        NvUpdate = info;
        NvUpdateChanged?.Invoke();
    }

    public static void StartVibrance()
    {
        if (_gpuPaused) return;
        Vibrance ??= VibranceEngine.Create(Shared);
        if (Vibrance is not null)
        {
            Vibrance.Changed -= UpdateTray;
            Vibrance.Changed += UpdateTray;
            Vibrance.Start();
        }
        UpdateTray();
    }

    public static void StopVibrance()
    {
        Vibrance?.Stop();
        UpdateTray();
    }

    /// <summary>El icono de la bandeja con el color actual de la app.</summary>
    public static void RefreshTrayIcon() { if (_tray is not null && AppIcon.Tray is { } i) _tray.Icon = i; }

    private static void UpdateTray()
    {
        if (!KeepInTray)
        {
            if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); _tray = null; }
            return;
        }
        if (_tray is null)
        {
            if (AppIcon.Tray is null) try { AppIcon.Update(); } catch { }
            _tray = new System.Windows.Forms.NotifyIcon
            {
                Icon = AppIcon.Tray ?? System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath!),
                Visible = true,
            };
            _tray.DoubleClick += (_, _) => ShowMain();
            var menu = new System.Windows.Forms.ContextMenuStrip();
            menu.Items.Add(T("tray.open"), null, (_, _) => ShowMain());
            menu.Items.Add(T("tray.exit"), null, (_, _) => ExitApp());
            _tray.ContextMenuStrip = menu;
        }
        var game = Vibrance?.ActiveGame;
        var text = "RNX Cache Cleaner" + (game is not null ? " · " + game : Vibrance?.Running == true ? " · " + T("tray.watching") : "");
        _tray.Text = text.Length > 63 ? text[..63] : text;
        if (_tray.ContextMenuStrip is { } m && m.Items.Count == 2) { m.Items[0].Text = T("tray.open"); m.Items[1].Text = T("tray.exit"); }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int processId);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool SetForegroundWindow(IntPtr hwnd);
    [System.Runtime.InteropServices.DllImport("user32.dll")] private static extern bool ShowWindow(IntPtr hwnd, int cmd);

    private static DispatcherTimer? _onlineTimer;
    private static bool _gateOpen;

    /// <summary>Estado en el servidor al arrancar y cada 30 minutos (temporizador de la app, nada programado en Windows).</summary>
    private static void StartOnline()
    {
        if (SnapMode || _onlineTimer is not null) return;
        _onlineTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(30) };
        _onlineTimer.Tick += async (_, _) => await CheckOnlineAsync();
        _onlineTimer.Start();
        _ = CheckOnlineAsync();
    }

    /// <summary>
    /// Si un admin ha dado de baja este PC (o se dio de baja solo por los dias sin conectar), se quita la activacion y
    /// vuelve la pantalla del codigo; cerrarla cierra RNX. Si el servidor no conoce el PC, no se hace nada: cuenta el margen.
    /// </summary>
    public static async Task CheckOnlineAsync()
    {
        var s = await Online.RefreshAsync();
        if (s is null || s.Active || s.Reason is not ("admin" or "idle") || _gateOpen) return;
        Online.Deactivate();
        _gateOpen = true;
        try
        {
            Current.MainWindow?.Hide();
            if (new ActivationWindow(s.Reason) { Topmost = true }.ShowDialog() != true) { ExitApp(); return; }
            ShowMain();
        }
        finally { _gateOpen = false; }
    }

    private static bool _askingUser;

    /// <summary>El nombre de usuario es obligatorio para abrir la ventana. false si se cierra sin ponerlo.</summary>
    internal static bool EnsureUser()
    {
        if (SnapMode || UserAccount.Exists) return true;
        if (_askingUser) return false;
        _askingUser = true;
        try { return new UserWindow { Topmost = true }.ShowDialog() == true; }
        finally { _askingUser = false; }
    }

    public static void ShowMain()
    {
        if (Current?.MainWindow is not { } w) return;
        if (!w.IsVisible && !EnsureUser()) return;
        w.Show();
        bool wasMin = w.WindowState == WindowState.Minimized;
        if (wasMin) w.WindowState = WindowState.Normal;
        var h = new System.Windows.Interop.WindowInteropHelper(w).Handle;
        if (h != IntPtr.Zero) { ShowWindow(h, wasMin ? 9 /* SW_RESTORE */ : 5 /* SW_SHOW: respeta maximizada */); SetForegroundWindow(h); }
        w.Activate();
        w.Topmost = true; w.Topmost = false;
    }

    public static void HideToTray(Window w)
    {
        w.Hide();
        UpdateTray();
        if (!Shared.TrayHintShown && _tray is not null)
        {
            _tray.ShowBalloonTip(5000, "RNX Cache Cleaner", T("tray.hint"), System.Windows.Forms.ToolTipIcon.Info);
            Shared.TrayHintShown = true;
            Shared.Save();
        }
    }

    public static void ExitApp()
    {
        Exiting = true;
        Current?.Shutdown();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        // El color y la resolucion vuelven a los de Windows al salir (o al actualizar)
        try { Vibrance?.Dispose(); } catch { }
        try { NvidiaDriver.CleanWork(); } catch { }
        try { Shared.HudEnabled = Shared.HudEnabled; StopHudForExit(); } catch { }
        try { StopClockForExit(); } catch { }
        try { PhoneDrop.StopForExit(); } catch { }
        try { P2P.StopForExit(); } catch { }
        try { if (_tray is not null) { _tray.Visible = false; _tray.Dispose(); } } catch { }
        base.OnExit(e);
    }
}
