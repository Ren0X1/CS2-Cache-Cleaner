using System.Windows;
using System.Windows.Threading;
using RnxCleaner.Core;

namespace RnxCleaner;

public partial class App : Application
{
    internal static bool SnapMode;

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetWindowRect")] private static extern bool GetWindowRectT(IntPtr h, out RECTT r);
    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)] private struct RECTT { public int L, T, R, B; }

    /// <summary>Para las pruebas: hay algun elemento del HUD pintado con ese color exacto.</summary>
    private static bool FindColor(System.Windows.DependencyObject root, System.Windows.Media.Color want)
    {
        bool Is(System.Windows.Media.Brush? b) => b is System.Windows.Media.SolidColorBrush sb && sb.Color.R == want.R && sb.Color.G == want.G && sb.Color.B == want.B;
        if (root is System.Windows.Controls.TextBlock tb && Is(tb.Foreground)) return true;
        if (root is System.Windows.Controls.Border bd && (Is(bd.Background) || Is(bd.BorderBrush))) return true;
        if (root is System.Windows.Shapes.Shape sh && (Is(sh.Fill) || Is(sh.Stroke))) return true;
        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindColor(System.Windows.Media.VisualTreeHelper.GetChild(root, i), want)) return true;
        return false;
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        AppPaths.Ensure();

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Logger.Error("Error inesperado: " + a.ExceptionObject);

        // Igual que el .bat: RNX_Cache_Cleaner.exe /todo  (/rapida, /completa, /nobackup, /shader, /raton, /nvidia, /backup)
        RunMode? auto = null;
        foreach (var a in e.Args)
            if (RunPlan.Parse(a) is { } m) { auto = m; break; }

        // Autoprueba del plan de energia: --selftest-power <informe.txt>
        int sp = Array.FindIndex(e.Args, a => a.Equals("--selftest-power", StringComparison.OrdinalIgnoreCase));
        if (sp >= 0 && sp + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.PowerAsync(e.Args[sp + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sh = Array.FindIndex(e.Args, a => a.Equals("--selftest-hud", StringComparison.OrdinalIgnoreCase));
        if (sh >= 0 && sh + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.HudAsync(e.Args[sh + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Captura de la pantalla de activacion: --snap-activation <png>
        int sna = Array.FindIndex(e.Args, a => a.Equals("--snap-activation", StringComparison.OrdinalIgnoreCase));
        if (sna >= 0 && sna + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Loc.Set(Shared.Language);
            ThemeManager.Apply(Shared.Palette, Shared.ThemeMode);
            Window aw = sna + 2 < e.Args.Length && e.Args[sna + 2] == "picker"
                ? new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xB1, 0x74, 0xF7), _ => { })
                : new ActivationWindow();
            aw.ShowActivated = false; aw.WindowStartupLocation = WindowStartupLocation.Manual; aw.Left = -20000; aw.Top = -20000;
            aw.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                await Task.Delay(800);
                var root = (FrameworkElement)aw.Content;
                var bmp = new System.Windows.Media.Imaging.RenderTargetBitmap((int)root.ActualWidth, (int)root.ActualHeight, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                var dv = new System.Windows.Media.DrawingVisual();
                using (var dc = dv.RenderOpen()) { dc.DrawRectangle(aw.Background, null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); dc.DrawRectangle(new System.Windows.Media.VisualBrush(root), null, new Rect(0, 0, root.ActualWidth, root.ActualHeight)); }
                bmp.Render(dv);
                var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bmp));
                using (var f = System.IO.File.Create(e.Args[sna + 1])) enc.Save(f);
                Shutdown();
            });
            return;
        }

        int sds = Array.FindIndex(e.Args, a => a.Equals("--selftest-drivesettings", StringComparison.OrdinalIgnoreCase));
        if (sds >= 0 && sds + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var rep = e.Args[sds + 1];
            _ = Task.Run(async () =>
            {
                string r;
                try { r = await DriveSync.TestSettingsAsync(Shared, CancellationToken.None); } catch (Exception ex) { r = "FALLO " + ex.Message; }
                await System.IO.File.WriteAllTextAsync(rep, r);
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int ssp = Array.FindIndex(e.Args, a => a.Equals("--selftest-support", StringComparison.OrdinalIgnoreCase));
        if (ssp >= 0 && ssp + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[ssp + 1];
            _ = Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var rules = await FirewallCleaner.ScanAsync(CancellationToken.None);
                    log.AppendLine($"firewall: {rules.Count(r => r.Kind == FirewallCleaner.Kind.Orphan)} huerfanas, {rules.Count(r => r.Kind == FirewallCleaner.Kind.Duplicate)} duplicadas en {sw.ElapsedMilliseconds} ms");
                    foreach (var g in rules.GroupBy(r => (r.Kind, r.Name)).Take(20)) log.AppendLine($"   {g.Key.Kind} {g.Key.Name} x{g.Count()}");
                    log.AppendLine("RNX tocadas: " + rules.Count(r => r.Name.StartsWith("RNX", StringComparison.OrdinalIgnoreCase)));
                    var bak = await FirewallCleaner.BackupAsync(CancellationToken.None);
                    log.AppendLine($"copia: {System.IO.Path.GetFileName(bak)} {new System.IO.FileInfo(bak).Length / 1024} KB");
                    sw.Restart();
                    var rep = await PcReport.BuildAsync(Shared, CancellationToken.None);
                    log.AppendLine($"informe: {rep.Length} caracteres en {sw.ElapsedMilliseconds} ms");
                    var user = Environment.UserName; var pc = Environment.MachineName;
                    log.AppendLine($"contiene usuario: {rep.Contains(user, StringComparison.OrdinalIgnoreCase)} · contiene PC: {rep.Contains(pc, StringComparison.OrdinalIgnoreCase)} · IPs privadas: {System.Text.RegularExpressions.Regex.IsMatch(rep, @"(192\.168|10\.)\d")}");
                    await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(dir, "report.txt"), rep);
                }
                catch (Exception ex) { log.AppendLine("FALLO " + ex); }
                await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(dir, "support.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int shh = Array.FindIndex(e.Args, a => a.Equals("--selftest-health", StringComparison.OrdinalIgnoreCase));
        if (shh >= 0 && shh + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[shh + 1];
            _ = Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                var file = System.IO.Path.Combine(AppPaths.Root, "hud_history.json");
                var backup = System.IO.File.Exists(file) ? System.IO.File.ReadAllText(file) : null;
                try
                {
                    var disks = await DiskHealth.ReadAsync(CancellationToken.None);
                    foreach (var d in disks)
                        log.AppendLine($"disco: {d.Name} {d.Media} {d.SizeGb} GB salud={d.Health} desgaste={d.Wear} temp={d.Temp} horas={d.Hours} errores={d.Errors} vols={string.Join(",", d.Volumes.Select(v => $"{v.Letter}:{v.FreeGb}/{v.SizeGb}"))} avisos={d.Issues.Count}");
                    int before = HudHistory.Load().Count;
                    var t = DateTime.Now;
                    for (int i = 0; i < 75; i++)
                        HudHistory.Feed(new HudData("cpu", 40, 4500, 65 + i % 5, "ram", 8000, 16000, "gpu", 90, 1900, 60 + i % 4, 4000, 12000, "cs2", 400, 380, 200, 120, 2.6, []), t.AddSeconds(i));
                    HudHistory.Feed(new HudData("cpu", 5, 800, 40, "ram", 8000, 16000, "gpu", 2, 300, 40, 1000, 12000, "explorer", 0, 0, 0, 0, 0, []), t.AddSeconds(100));
                    var all = HudHistory.Load();
                    var s = all.LastOrDefault();
                    log.AppendLine($"historial: {before} -> {all.Count} · ultima: {s?.Game} {s?.Seconds}s avg={s?.AvgFps} low1={s?.Low1} low01={s?.Low01} cpuMax={s?.CpuTempMax} gpuMax={s?.GpuTempMax}");
                    log.AppendLine(all.Count == before + 1 && s?.Game == "cs2" && s.AvgFps == 380 ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
                }
                catch (Exception ex) { log.AppendLine("FALLO " + ex); }
                finally { if (backup is null) System.IO.File.Delete(file); else System.IO.File.WriteAllText(file, backup); }
                await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(dir, "health.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int shp = Array.FindIndex(e.Args, a => a.Equals("--selftest-hudpos", StringComparison.OrdinalIgnoreCase));
        if (shp >= 0 && shp + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[shp + 1];
            Dispatcher.BeginInvoke(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                var w = new HudWindow();
                try
                {
                    var screens = System.Windows.Forms.Screen.AllScreens;
                    var second = screens.FirstOrDefault(x => !x.Primary) ?? screens[0];
                    string mon = second.Primary ? "" : second.DeviceName;
                    log.AppendLine("monitores: " + string.Join(" | ", screens.Select(x => x.DeviceName + " " + x.Bounds + (x.Primary ? " principal" : ""))));
                    // Copia de los ajustes en memoria (no se guardan)
                    var st = new Settings { Palette = "#3FB950", HudScale = 1 };
                    w.View.Render(HudView.Demo(), st);
                    w.Show();
                    await Task.Delay(400);
                    System.Drawing.Rectangle R() { var h = new System.Windows.Interop.WindowInteropHelper(w).Handle; GetWindowRectT(h, out var r); return System.Drawing.Rectangle.FromLTRB(r.L, r.T, r.R, r.B); }
                    w.SetCorner("free", 300, 200, mon);
                    await Task.Delay(300);
                    var r1 = R();
                    C(r1.Left == second.Bounds.Left + 300 && r1.Top == second.Bounds.Top + 200, $"libre en {second.DeviceName} (+300,+200): {r1.Location}");
                    st.HudScale = 1.2; w.View.Render(HudView.Demo(), st);
                    await Task.Delay(400);
                    var r2 = R();
                    C(r2.Location == r1.Location && r2.Width > r1.Width, $"tamano grande: misma posicion {r2.Location}, ancho {r1.Width}->{r2.Width}");
                    w.SetLocked(false); await Task.Delay(150); w.SetLocked(true); await Task.Delay(150);
                    C(R().Location == r1.Location, "bloquear/desbloquear: no se mueve");
                    w.SetCorner("br", 0, 0, mon);
                    await Task.Delay(300);
                    var r3 = R();
                    C(r3.Right == second.Bounds.Right && r3.Bottom == second.Bounds.Bottom, $"esquina abajo-der en {second.DeviceName}: {r3}");
                    st.HudScale = 0.85; w.View.Render(HudView.Demo(), st);
                    await Task.Delay(400);
                    var r4 = R();
                    C(r4.Right == second.Bounds.Right && r4.Bottom == second.Bounds.Bottom, $"tamano pequeno: sigue pegado a la esquina {r4}");
                    var want = ThemeManager.Swatch("#3FB950", dark: true);
                    bool found = FindColor(w.View, want);
                    C(found, $"color personalizado (#3FB950 -> {want}) aplicado al HUD");
                }
                catch (Exception ex) { log.AppendLine("FALLO " + ex); ok = false; }
                finally { w.Close(); }
                log.AppendLine(ok ? "RESULTADO: TODO OK" : "RESULTADO: HAY FALLOS");
                await System.IO.File.WriteAllTextAsync(System.IO.Path.Combine(dir, "hudpos.txt"), log.ToString());
                Shutdown();
            });
            return;
        }

        int sck = Array.FindIndex(e.Args, a => a.Equals("--selftest-clock", StringComparison.OrdinalIgnoreCase));
        if (sck >= 0 && sck + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[sck + 1];
            Dispatcher.BeginInvoke(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool before = TaskbarClock.NativeVisible();
                log.AppendLine("nativo visible antes: " + before);
                var loc0 = TaskbarClock.Locate();
                log.AppendLine($"barra: {loc0?.Taskbar}  bandeja izq: {loc0?.TrayLeft}");
                // Ajustes solo en memoria (no se guardan): plantilla de rendimiento
                var (en, top, bot, hid) = (Shared.ClockEnabled, Shared.ClockTop, Shared.ClockBottom, Shared.ClockHidNative);
                Shared.ClockEnabled = true; Shared.ClockTop = "%time%  ·  CPU %cpu%"; Shared.ClockBottom = "GPU %gpu%  ·  %gpu_temp%";
                try
                {
                    StartClock();
                    await Task.Delay(5000);
                    log.AppendLine("nativo visible con RNX: " + TaskbarClock.NativeVisible());
                    var loc = TaskbarClock.Locate();
                    log.AppendLine($"bandeja izq con RNX: {loc?.TrayLeft}  texto: {ClockPreviewTop} | {ClockPreviewBottom}");
                    if (loc is { } l)
                    {
                        int x = (int)Math.Max(0, l.TrayLeft - 520), y = (int)l.Taskbar.Y, w = (int)(l.Taskbar.X + l.Taskbar.W - x), h = (int)l.Taskbar.H;
                        using var bmp = new System.Drawing.Bitmap(w, h);
                        using (var g = System.Drawing.Graphics.FromImage(bmp)) g.CopyFromScreen(x, y, 0, 0, new System.Drawing.Size(w, h));
                        bmp.Save(System.IO.Path.Combine(dir, "clock_on.png"));
                    }
                }
                catch (Exception ex) { log.AppendLine("FALLO " + ex); }
                finally
                {
                    StopClock(restoreNative: true);
                    if (before && !TaskbarClock.NativeVisible()) TaskbarClock.SetNativeVisible(true);
                    (Shared.ClockEnabled, Shared.ClockTop, Shared.ClockBottom, Shared.ClockHidNative) = (en, top, bot, hid);
                    Shared.Save();
                    await Task.Delay(2500);
                    log.AppendLine("nativo visible despues: " + TaskbarClock.NativeVisible());
                    var loc2 = TaskbarClock.Locate();
                    log.AppendLine($"bandeja izq despues: {loc2?.TrayLeft}");
                    System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "clock.txt"), log.ToString());
                    Shutdown();
                }
            });
            return;
        }

        int spd = Array.FindIndex(e.Args, a => a.Equals("--selftest-pcdrivers", StringComparison.OrdinalIgnoreCase));
        if (spd >= 0 && spd + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.PcDriversAsync(e.Args[spd + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sac = Array.FindIndex(e.Args, a => a.Equals("--selftest-activation", StringComparison.OrdinalIgnoreCase));
        if (sac >= 0 && sac + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.ActivationAsync(e.Args[sac + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int swt = Array.FindIndex(e.Args, a => a.Equals("--selftest-wintweaks", StringComparison.OrdinalIgnoreCase));
        if (swt >= 0 && swt + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.WinTweaksAsync(e.Args[swt + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sgp = Array.FindIndex(e.Args, a => a.Equals("--selftest-gpupause", StringComparison.OrdinalIgnoreCase));
        if (sgp >= 0 && sgp + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = GpuPauseTestAsync(e.Args[sgp + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int snd = Array.FindIndex(e.Args, a => a.Equals("--selftest-nvdriver", StringComparison.OrdinalIgnoreCase));
        if (snd >= 0 && snd + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.NvDriverAsync(e.Args[snd + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int svb = Array.FindIndex(e.Args, a => a.Equals("--selftest-vibrance", StringComparison.OrdinalIgnoreCase));
        if (svb >= 0 && svb + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.VibranceAsync(e.Args[svb + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sr = Array.FindIndex(e.Args, a => a.Equals("--selftest-res", StringComparison.OrdinalIgnoreCase));
        if (sr >= 0 && sr + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.ResAsync(e.Args[sr + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sfo = Array.FindIndex(e.Args, a => a.Equals("--selftest-fonts", StringComparison.OrdinalIgnoreCase));
        if (sfo >= 0 && sfo + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.FontsAsync(e.Args[sfo + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sv = Array.FindIndex(e.Args, a => a.Equals("--selftest-video", StringComparison.OrdinalIgnoreCase));
        if (sv >= 0 && sv + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.VideoAsync(e.Args[sv + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sn = Array.FindIndex(e.Args, a => a.Equals("--selftest-network", StringComparison.OrdinalIgnoreCase));
        if (sn >= 0 && sn + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.NetworkAsync(e.Args[sn + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sf = Array.FindIndex(e.Args, a => a.Equals("--selftest-safety", StringComparison.OrdinalIgnoreCase));
        if (sf >= 0 && sf + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.SafetyAsync(e.Args[sf + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Autoprueba del bloqueo de servidores: --selftest-servers <informe.txt>
        int st = Array.FindIndex(e.Args, a => a.Equals("--selftest-servers", StringComparison.OrdinalIgnoreCase));
        if (st >= 0 && st + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.ServersAsync(e.Args[st + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Herramienta interna de desarrollo: --snap <png> [pagina]
        // Renderiza la ventana fuera de pantalla a un PNG y sale (no ejecuta nada).
        int snap = Array.FindIndex(e.Args, a => a.Equals("--snap", StringComparison.OrdinalIgnoreCase));
        if (snap >= 0 && snap + 1 < e.Args.Length)
        {
            SnapMode = true;
            var sw = new MainWindow(null) { SnapMode = true, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual, Left = -20000, Top = -20000 };
            MainWindow = sw;
            sw.Show();
            string? Arg(int k) => snap + k < e.Args.Length ? e.Args[snap + k] : null;
            var snapFile = e.Args[snap + 1];
            // Un error durante la captura se guarda junto a la imagen (antes se perdia en silencio)
            _ = sw.SnapshotAsync(snapFile, Arg(2) ?? "home", Arg(3), Arg(4), Arg(5)).ContinueWith(t =>
            {
                System.IO.File.WriteAllText(snapFile + ".err", t.Exception!.ToString());
                Dispatcher.Invoke(() => Shutdown(2));
            }, TaskContinuationOptions.OnlyOnFaulted);
            return;
        }

        // Limpieza programada (Programador de tareas): minimizada, sin preguntas y con aviso al final
        bool scheduled = auto is not null && e.Args.Any(a => a.Equals(Scheduler.Flag, StringComparison.OrdinalIgnoreCase));

        // Solo una RNX con ventana: si ya hay una (p. ej. en la bandeja), se muestra esa
        bool trayStart = auto is null && e.Args.Any(a => a.Equals(TrayFlag, StringComparison.OrdinalIgnoreCase));
        if (auto is null && !ClaimSingleInstance()) { Shutdown(); return; }

        // Activacion de primer uso: sin activar no se ejecuta nada (ni ventana, ni modos /todo..., ni la bandeja)
        if (!Activation.IsActivated())
        {
            if (auto is not null || trayStart) { Logger.Info("ACTIVATION: this PC is not activated, start blocked"); Shutdown(); return; }
            Loc.Set(Shared.Language);
            ThemeManager.Apply(Shared.Palette, Shared.ThemeMode);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (new ActivationWindow().ShowDialog() != true) { Shutdown(); return; }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        Oem.RepairLogo();

        var w = new MainWindow(auto, scheduled);
        if (scheduled) { w.ShowActivated = false; w.WindowState = WindowState.Minimized; }
        MainWindow = w;
        if (auto is null) StartBackground();
        // Inicio con Windows (/bandeja): solo el icono y el observador de color
        if (trayStart) { if (!KeepInTray) Shutdown(); return; }
        w.Show();
    }

    private static void OnUnhandled(object s, DispatcherUnhandledExceptionEventArgs e)
    {
        Logger.Error("Error inesperado: " + e.Exception);
        if (SnapMode) { e.Handled = true; Current.Shutdown(1); return; }
        MessageBox.Show(e.Exception.Message, "RNX Cache Cleaner", MessageBoxButton.OK, MessageBoxImage.Error);
        e.Handled = true;
    }
}
