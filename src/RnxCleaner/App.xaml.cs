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

    [System.Runtime.InteropServices.DllImport("shell32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    protected override void OnStartup(StartupEventArgs e)
    {
        // ID propio en la barra de tareas: sin el, al abrir desde un acceso directo Windows muestra el icono del
        // acceso (el del exe) y no el de la ventana, y el icono con el color de la app no se veria
        try { SetCurrentProcessExplicitAppUserModelID("Ren0X1.RNXCacheCleaner"); } catch { }
        base.OnStartup(e);
        AppPaths.Ensure();

        // Proceso hijo de la pagina de logros de Steam: --steam-worker list | <appid> (habla por stdin/stdout)
        int swk = Array.FindIndex(e.Args, a => a.Equals("--steam-worker", StringComparison.OrdinalIgnoreCase));
        if (swk >= 0 && swk + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var arg = e.Args[swk + 1];
            var th = new Thread(() => { try { SteamStats.RunWorker(arg); } finally { Dispatcher.Invoke(() => Shutdown()); } }) { IsBackground = true };
            th.Start();
            return;
        }

        // Lo mismo que el boton "Instalar Cmder" (sin interfaz): --cmder-install <informe.txt>
        int cii = Array.FindIndex(e.Args, a => a.Equals("--cmder-install", StringComparison.OrdinalIgnoreCase));
        if (cii >= 0 && cii + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var rep = System.IO.Path.GetFullPath(e.Args[cii + 1]);
            string result;
            try
            {
                var steps = new System.Collections.Concurrent.ConcurrentQueue<string>();
                var root = Task.Run(() => RnxCleaner.Core.Cmder.InstallAsync(null, null, true, new Progress<string>(steps.Enqueue), CancellationToken.None)).GetAwaiter().GetResult();
                result = $"OK {root}{Environment.NewLine}Pasos: {string.Join(", ", steps)}{Environment.NewLine}{RnxCleaner.Core.Cmder.Read()}";
            }
            catch (Exception ex) { result = "FALLO " + ex; }
            System.IO.File.WriteAllText(rep, result);
            Shutdown();
            return;
        }

        // Cmder + Windows Terminal en una carpeta y un settings.json dados, sin tocar variables ni fuentes del equipo:
        // --selftest-cmder <informe.txt> <carpeta> <settings.json>
        int sci = Array.FindIndex(e.Args, a => a.Equals("--selftest-cmder", StringComparison.OrdinalIgnoreCase));
        if (sci >= 0 && sci + 3 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            string rep = System.IO.Path.GetFullPath(e.Args[sci + 1]), root = System.IO.Path.GetFullPath(e.Args[sci + 2]), wt = System.IO.Path.GetFullPath(e.Args[sci + 3]);
            var log = new System.Text.StringBuilder();
            bool ok = true;
            void Check(string what, bool cond) { log.AppendLine((cond ? "OK    " : "FALLO ") + what); ok &= cond; }
            try
            {
                var opts = new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip, AllowTrailingCommas = true };
                System.Text.Json.Nodes.JsonNode? before = System.IO.File.Exists(wt) ? System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(wt), null, opts) : null;
                var steps = new System.Collections.Concurrent.ConcurrentQueue<string>();
                Task.Run(() => RnxCleaner.Core.Cmder.InstallAsync(root, wt, false, new Progress<string>(steps.Enqueue), CancellationToken.None, makeDefault: false)).GetAwaiter().GetResult();
                log.AppendLine("Pasos: " + string.Join(", ", steps));
                Check("init.bat", System.IO.File.Exists(System.IO.Path.Combine(root, "vendor", "init.bat")));
                Check("Cmder.exe", System.IO.File.Exists(System.IO.Path.Combine(root, "Cmder.exe")));
                Check("fastfetch.exe en bin", System.IO.File.Exists(System.IO.Path.Combine(root, "bin", "fastfetch.exe")));
                var up = System.IO.Path.Combine(root, "config", "user_profile.cmd");
                Check("user_profile.cmd con fastfetch", System.IO.File.Exists(up) && System.IO.File.ReadAllText(up).Contains("fastfetch"));
                var after = System.Text.Json.Nodes.JsonNode.Parse(System.IO.File.ReadAllText(wt), null, opts)!;
                var list = after["profiles"]!["list"]!.AsArray();
                var mine = list.FirstOrDefault(p => (string?)p!["guid"] == RnxCleaner.Core.Cmder.ProfileGuid);
                Check("perfil Cmder creado", mine is not null);
                foreach (var g in new[] { RnxCleaner.Core.Cmder.BashGuid, RnxCleaner.Core.Cmder.PowerShellGuid })
                    Check("perfil " + g, list.Any(p => (string?)p!["guid"] == g));
                Check("user_profile.sh y .ps1 con fastfetch", System.IO.File.ReadAllText(System.IO.Path.Combine(root, "config", "user_profile.sh")).Contains("fastfetch") && System.IO.File.ReadAllText(System.IO.Path.Combine(root, "config", "user_profile.ps1")).Contains("fastfetch"));
                foreach (var g in new[] { RnxCleaner.Core.Cmder.BashGuid, RnxCleaner.Core.Cmder.PowerShellGuid })
                    log.AppendLine("Perfil: " + list.FirstOrDefault(p => (string?)p!["guid"] == g)?["commandline"]);
                // Bash de Cmder con su arranque (cmder.sh + user_profile.sh)
                var bpsi = new System.Diagnostics.ProcessStartInfo(System.IO.Path.Combine(root, "vendor", "git-for-windows", "bin", "bash.exe"), "--login -c true") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                bpsi.Environment["CMDER_ROOT"] = root;
                using (var bp = System.Diagnostics.Process.Start(bpsi)!) { var bo = bp.StandardOutput.ReadToEnd(); bp.WaitForExit(60000); Check("Bash muestra fastfetch", bo.Contains("CPU", StringComparison.Ordinal)); }
                // PowerShell de Cmder con su arranque (profile.ps1 + user_profile.ps1)
                var ppsi = new System.Diagnostics.ProcessStartInfo("powershell.exe", $"-ExecutionPolicy Bypass -NoLogo -NoProfile -Command \"Invoke-Expression '. ''{root}\\vendor\\profile.ps1'''\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                ppsi.Environment["CMDER_ROOT"] = root;
                using (var pp = System.Diagnostics.Process.Start(ppsi)!) { var po = pp.StandardOutput.ReadToEnd(); pp.WaitForExit(60000); Check("PowerShell muestra fastfetch", po.Contains("CPU", StringComparison.Ordinal)); }
                log.AppendLine("Perfil: " + mine?.ToJsonString(new System.Text.Json.JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
                if (before is not null)
                {
                    var others = new System.Text.Json.Nodes.JsonArray(list.Where(p => !new[] { RnxCleaner.Core.Cmder.ProfileGuid, RnxCleaner.Core.Cmder.BashGuid, RnxCleaner.Core.Cmder.PowerShellGuid }.Contains((string?)p!["guid"])).Select(p => p!.DeepClone()).ToArray());
                    Check("los demas perfiles siguen igual", System.Text.Json.Nodes.JsonNode.DeepEquals(before["profiles"]!["list"], others));
                    Check("perfil predeterminado sin cambiar", (string?)before["defaultProfile"] == (string?)after["defaultProfile"]);
                    Check("resto de ajustes igual", System.Text.Json.Nodes.JsonNode.DeepEquals(before["profiles"]!["defaults"], after["profiles"]!["defaults"]) && System.Text.Json.Nodes.JsonNode.DeepEquals(before["schemes"], after["schemes"]));
                }
                // fastfetch tal y como lo lanza el perfil
                var psi = new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/d /c \"\"{up}\"\"") { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
                psi.Environment["CMDER_ROOT"] = root;
                psi.Environment["PATH"] = Environment.GetEnvironmentVariable("SystemRoot") + "\\System32"; // sin tte: salida directa
                using var pr = System.Diagnostics.Process.Start(psi)!;
                var outp = pr.StandardOutput.ReadToEnd(); pr.WaitForExit(30000);
                Check("fastfetch muestra el sistema", outp.Contains("OS", StringComparison.Ordinal) && outp.Contains("CPU", StringComparison.Ordinal));
            }
            catch (Exception ex) { log.AppendLine("EXCEPCION " + ex); ok = false; }
            log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
            System.IO.File.WriteAllText(rep, log.ToString());
            Shutdown();
            return;
        }

        // Texto de ayuda de los buscadores alineado con lo escrito: --selftest-hint <informe.txt>
        int shi = Array.FindIndex(e.Args, a => a.Equals("--selftest-hint", StringComparison.OrdinalIgnoreCase));
        if (shi >= 0 && shi + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var file = System.IO.Path.GetFullPath(e.Args[shi + 1]);
            var log = new System.Text.StringBuilder();
            (int l, int t, int r, int b) Ink(System.Windows.FrameworkElement el)
            {
                el.Measure(new Size(400, 60)); el.Arrange(new Rect(0, 0, 400, 60)); el.UpdateLayout();
                var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(400, 60, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
                rtb.Render(el);
                var px = new byte[400 * 60 * 4]; rtb.CopyPixels(px, 400 * 4, 0);
                int l = 999, t = 999, r = -1, b = -1;
                for (int y = 0; y < 60; y++) for (int x = 0; x < 400; x++)
                    { int i = (y * 400 + x) * 4; if (px[i] == 255 && px[i + 1] == 0 && px[i + 2] == 0) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x); b = Math.Max(b, y); } }
                return (l, t, r, b);
            }
            var red = new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0, 0, 255));
            Resources["Faint"] = red; Resources["Ink"] = red;
            System.Windows.FrameworkElement Make(bool typed, double pad)
            {
                var tb = new System.Windows.Controls.TextBox { Text = typed ? "Buscar juego" : "", Padding = new Thickness(pad, 7, pad, 7), Width = 320, HorizontalAlignment = HorizontalAlignment.Left, VerticalContentAlignment = VerticalAlignment.Center, Foreground = red, CaretBrush = System.Windows.Media.Brushes.Transparent };
                var g = new System.Windows.Controls.Grid { Width = 400, Height = 60, Background = System.Windows.Media.Brushes.White };
                g.Children.Add(tb);
                if (!typed) g.Children.Add(RnxCleaner.MainWindow.Placeholder(tb, "Buscar juego"));
                return g;
            }
            bool allOk = true;
            foreach (var pad in new[] { 10.0, 6.0, 14.0 })
            {
                var a1 = Ink(Make(false, pad)); var a2 = Ink(Make(true, pad));
                bool same = Math.Abs(a1.l - a2.l) <= 1 && Math.Abs(a1.t - a2.t) <= 1 && Math.Abs(a1.r - a2.r) <= 1 && Math.Abs(a1.b - a2.b) <= 1;
                allOk &= same;
                log.AppendLine($"Relleno {pad}: ayuda {a1}  escrito {a2}  {(same ? "OK" : "FALLO")}");
            }
            log.AppendLine(allOk ? "TODO OK" : "HAY FALLOS");
            System.IO.File.WriteAllText(file, log.ToString());
            Shutdown();
            return;
        }

        // Matrices QR para compararlas con una libreria de referencia: --selftest-qr <salida.txt>
        int sqr = Array.FindIndex(e.Args, a => a.Equals("--selftest-qr", StringComparison.OrdinalIgnoreCase));
        if (sqr >= 0 && sqr + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var file = System.IO.Path.GetFullPath(e.Args[sqr + 1]);
            System.Threading.Tasks.Task.Run(async () =>
            {
                var sb = new System.Text.StringBuilder();
                var texts = new List<string> { "A", "https://s.team/q/1/2817262612345678901", "hola RNX ñ €", new string('x', 120), new string('y', 200) };
                try { texts.Add((await SteamCards.BeginQrAsync(CancellationToken.None)).Url); } catch (Exception ex) { sb.AppendLine("#QRAPI " + ex.Message); }
                foreach (var t in texts)
                    for (int mk = -1; mk < 8; mk++)
                    {
                        var m = QrCode.Encode(t, mk);
                        int n = m.GetLength(0);
                        var rows = new System.Text.StringBuilder();
                        for (int y = 0; y < n; y++) { for (int x = 0; x < n; x++) rows.Append(m[y, x] ? '1' : '0'); rows.Append(','); }
                        sb.AppendLine(Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(t)) + "|" + mk + "|" + rows);
                    }
                System.IO.File.WriteAllText(file, sb.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Prueba de los logros de Steam, solo lectura: --selftest-steam <informe.txt>
        int sst = Array.FindIndex(e.Args, a => a.Equals("--selftest-steam", StringComparison.OrdinalIgnoreCase));
        if (sst >= 0 && sst + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var file = System.IO.Path.GetFullPath(e.Args[sst + 1]);
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                try
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var games = await SteamStats.ListGamesAsync(CancellationToken.None);
                    C(games.Count > 0, $"Juegos con logros en la cuenta: {games.Count} ({sw.Elapsed.TotalSeconds:0.0} s)");
                    log.AppendLine("     " + string.Join(", ", games.Take(8).Select(g => $"{g.Id} {g.Name}")));
                    C(games.Count(g => g.Image is not null) > games.Count / 2, $"Con imagen: {games.Count(g => g.Image is not null)}");
                    int tried = 0;
                    foreach (var g in games.OrderByDescending(g => g.Id is 730 or 252490).ThenBy(_ => Random.Shared.Next()))
                    {
                        if (++tried > 4) break;
                        try
                        {
                            using var s = SteamStats.Session.Open(g.Id);
                            var d = await s.LoadAsync(CancellationToken.None);
                            int got = d.Achievements.Count(a => a.Achieved);
                            C(d.Achievements.Count > 0 || d.Stats.Count > 0, $"{g.Name}: {d.Achievements.Count} logros ({got} conseguidos, {d.Achievements.Count(a => a.Protected)} protegidos), {d.Stats.Count} estadisticas");
                            foreach (var a in d.Achievements.Take(3)) log.AppendLine($"     {(a.Achieved ? "[x]" : "[ ]")} {a.Name} - {a.Desc} {(a.Unlock > 0 ? DateTimeOffset.FromUnixTimeSeconds(a.Unlock).LocalDateTime.ToString() : "")} {a.Icon}");
                            foreach (var st in d.Stats.Take(3)) log.AppendLine($"     {st.Name} = {st.Value}");
                            C(d.Achievements.All(a => !a.Achieved || a.Unlock > 0) || got == 0, "Fechas de los logros conseguidos");
                            var again = await s.LoadAsync(CancellationToken.None);
                            C(again.Achievements.Count == d.Achievements.Count, "Segunda lectura en la misma sesion");
                        }
                        catch (SteamStats.SteamError ex) { log.AppendLine($"AVISO {g.Name}: {ex.Code} {ex.Message}"); }
                    }
                }
                catch (SteamStats.SteamError ex) { C(false, "Error de Steam: " + ex.Code + " " + ex.Message); }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(file, log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        DispatcherUnhandledException += OnUnhandled;
        AppDomain.CurrentDomain.UnhandledException += (_, a) => Logger.Error("Error inesperado: " + a.ExceptionObject);
        // Tareas en segundo plano que fallan sin que nadie mire el resultado: al log, sin cerrar nada
        TaskScheduler.UnobservedTaskException += (_, a) => { Logger.Error("Error en segundo plano: " + a.Exception); a.SetObserved(); };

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

        int sse = Array.FindIndex(e.Args, a => a.Equals("--selftest-sensors", StringComparison.OrdinalIgnoreCase));
        if (sse >= 0 && sse + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.SensorsAsync(e.Args[sse + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int stg = Array.FindIndex(e.Args, a => a.Equals("--selftest-twogpu", StringComparison.OrdinalIgnoreCase));
        if (stg >= 0 && stg + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.TwoGpuAsync(e.Args[stg + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int shr = Array.FindIndex(e.Args, a => a.Equals("--selftest-hudrestart", StringComparison.OrdinalIgnoreCase));
        if (shr >= 0 && shr + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = HudRestartTestAsync(e.Args[shr + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int ssv = Array.FindIndex(e.Args, a => a.Equals("--selftest-cs2server", StringComparison.OrdinalIgnoreCase));
        if (ssv >= 0 && ssv + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = Task.Run(() => SelfTest.Cs2ServerAsync(e.Args[ssv + 1])).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sei = Array.FindIndex(e.Args, a => a.Equals("--selftest-empty", StringComparison.OrdinalIgnoreCase));
        if (sei >= 0 && sei + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = Task.Run(() => SelfTest.EmptyAsync(e.Args[sei + 1])).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Captura de la pantalla de activacion: --snap-activation <png>
        int sna = Array.FindIndex(e.Args, a => a.Equals("--snap-activation", StringComparison.OrdinalIgnoreCase));
        if (sna >= 0 && sna + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            Loc.Set(sna + 3 < e.Args.Length ? e.Args[sna + 3] : Shared.Language);
            ThemeManager.Apply(Shared.Palette, sna + 4 < e.Args.Length ? e.Args[sna + 4] : Shared.ThemeMode);
            GateWindow.Demo = true;
            Window aw = sna + 2 < e.Args.Length && e.Args[sna + 2] == "picker"
                ? new ColorPickerWindow(System.Windows.Media.Color.FromRgb(0xB1, 0x74, 0xF7), _ => { })
#if DEBUG
                : sna + 2 < e.Args.Length && e.Args[sna + 2] == "huds" ? new HudBoard()
#endif
                : sna + 2 < e.Args.Length && e.Args[sna + 2] == "user" ? new UserWindow()
                : sna + 2 < e.Args.Length && e.Args[sna + 2] is "admin" or "idle" ? new ActivationWindow(e.Args[sna + 2])
                : new ActivationWindow();
            aw.ShowActivated = false; aw.WindowStartupLocation = WindowStartupLocation.Manual; aw.Left = -20000; aw.Top = -20000;
            aw.Show();
            Dispatcher.BeginInvoke(async () =>
            {
                if (sna + 6 < e.Args.Length)
                {
                    await Task.Delay(600);
                    static System.Windows.Controls.TextBox? Find(DependencyObject o)
                    {
                        for (int i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(o); i++)
                        {
                            var c = System.Windows.Media.VisualTreeHelper.GetChild(o, i);
                            if ((c as System.Windows.Controls.TextBox ?? Find(c)) is { } t) return t;
                        }
                        return null;
                    }
                    foreach (var part in e.Args[sna + 6].Split(',')) { Find(aw)!.Text = part; await Task.Delay(400); }
                }
                await Task.Delay(sna + 5 < e.Args.Length ? int.Parse(e.Args[sna + 5]) : 3000);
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
                    log.AppendLine($"contiene usuario: {rep.Contains(user, StringComparison.OrdinalIgnoreCase)} · contiene PC: {rep.Contains(pc, StringComparison.OrdinalIgnoreCase)} · IPs privadas: {System.Text.RegularExpressions.Regex.IsMatch(rep, @"\b(192\.168|10\.)\d")}");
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

        int ssp2 = Array.FindIndex(e.Args, a => a.Equals("--selftest-spice", StringComparison.OrdinalIgnoreCase));
        if (ssp2 >= 0 && ssp2 + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[ssp2 + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                try
                {
                    C(true, "RNX elevada: " + Unelevated.IsElevated);
                    var who = await Unelevated.RunAsync("whoami /groups", TimeSpan.FromSeconds(30), CancellationToken.None);
                    bool medium = who.Output.Contains("S-1-16-8192"), high = who.Output.Contains("S-1-16-12288");
                    C(who.ExitCode == 0 && medium && !high, "Los comandos se ejecutan como usuario normal (nivel medio, sin administrador)");
                    var acc = await Unelevated.RunAsync("echo ñandú áéí", TimeSpan.FromSeconds(30), CancellationToken.None);
                    C(acc.Output.Contains("ñandú"), "Salida en UTF-8: " + acc.Output);
                    var st = await Spicetify.ReadAsync(CancellationToken.None);
                    log.AppendLine($"estado: spotify={st.SpotifyVersion} store={st.StoreSpotify} cli={st.CliVersion} ultima={st.Latest} parche={st.State} market={st.Marketplace} tema={st.Theme}");
                    C(st.Latest is { Length: > 3 }, "Ultima version de Spicetify en GitHub: " + st.Latest);
                    if (st.CliInstalled)
                    {
                        var path = await Spicetify.RunAsync(CancellationToken.None, "path userdata");
                        C(path.ExitCode == 0 && path.Output.Contains("spicetify", StringComparison.OrdinalIgnoreCase), "spicetify como usuario normal: " + path.Output.Trim());
                        var v = await Spicetify.RunAsync(CancellationToken.None, "-v");
                        C(v.Output.Trim().StartsWith(st.CliVersion!.Split('.')[0]), "Version del programa: " + v.Output.Trim());
                    }
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "spice.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        // Descarga de las aplicaciones de Spicetify en una carpeta de prueba (no toca Spotify)
        int ssa = Array.FindIndex(e.Args, a => a.Equals("--selftest-spiceapps", StringComparison.OrdinalIgnoreCase));
        if (ssa >= 0 && ssa + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = System.IO.Path.GetFullPath(e.Args[ssa + 1]);
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                System.IO.Directory.CreateDirectory(dir);
                try
                {
                    foreach (var a in Spicetify.CustomApps)
                    {
                        var f = System.IO.Path.Combine(dir, "apps", a.Id);
                        await Spicetify.DownloadAppAsync(a, f, CancellationToken.None);
                        await Spicetify.DownloadAppAsync(a, f, CancellationToken.None);
                        C(System.IO.File.Exists(System.IO.Path.Combine(f, "index.js")) && System.IO.File.Exists(System.IO.Path.Combine(f, "manifest.json")), "Aplicacion de Spicetify: " + a.Id);
                    }
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "spiceapps.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int slf = Array.FindIndex(e.Args, a => a.Equals("--selftest-lockfix", StringComparison.OrdinalIgnoreCase));
        if (slf >= 0 && slf + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[slf + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                try
                {
                    var before = LockScreenFix.Read();
                    log.AppendLine($"antes: sistema={before.SystemSpotlight} usuario={before.UserSpotlight} roto={before.Broken} deshacer={LockScreenFix.CanUndo}");
                    C(!LockScreenFix.CanUndo, "No habia arreglo previo");
                    await LockScreenFix.FixAsync();
                    var fixedSt = LockScreenFix.Read();
                    C(!fixedSt.Broken && !fixedSt.SystemSpotlight && LockScreenFix.CanUndo, $"Arreglado: sistema={fixedSt.SystemSpotlight} usuario={fixedSt.UserSpotlight}");
                    LockScreenFix.Undo();
                    var after = LockScreenFix.Read();
                    C(after == before && !LockScreenFix.CanUndo, $"Deshecho: sistema={after.SystemSpotlight} usuario={after.UserSpotlight} (igual que antes)");
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex.Message); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "lockfix.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int spp = Array.FindIndex(e.Args, a => a.Equals("--selftest-p2p", StringComparison.OrdinalIgnoreCase));
        if (spp >= 0 && spp + 1 < e.Args.Length)
        {
            // Motor P2P sin administrador: sin adaptador de red, sin tocar el firewall y sin abrir puertos en el router
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[spp + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                void C(bool c, string w) => log.AppendLine((c ? "OK   " : "FALLO ") + w);
                using var a = new P2PEngine(); using var b = new P2PEngine(); using var x = new P2PEngine();
                try
                {
                    var ct = CancellationToken.None;
                    P2PEngine.Folder = System.IO.Path.Combine(dir, "engine");
                    double last = 0;
                    await P2PEngine.PrepareAsync(new Progress<double>(v => last = v), ct);
                    C(System.IO.Directory.GetFiles(P2PEngine.Folder).Length == 4, $"Motor descargado y comprobado: {string.Join(", ", System.IO.Directory.GetFiles(P2PEngine.Folder).Select(System.IO.Path.GetFileName))}");
                    var k = P2P.Derive("Sala Uno", "secreto1");
                    C(k == P2P.Derive(" sala uno ", "secreto1") && k.Auth != k.Secret && k.Auth != P2P.Derive("Sala Uno", "secreto2").Auth && k.Auth.Length == 64, "Claves derivadas de la contrasena");
                    int pa = P2PEngine.FreePort(), pb = P2PEngine.FreePort();
                    var lan = Upnp.Lan()!.Value.Local;
                    a.Start("rnx-selftest", k.Secret, "10.77.250.1", "ana", pa, [], adapter: false);
                    b.Start("rnx-selftest", k.Secret, "10.77.250.2", "beto", pb, [], adapter: false);
                    x.Start("rnx-selftest", P2P.Derive("Sala Uno", "otra-clave").Secret, "10.77.250.3", "intruso", P2PEngine.FreePort(), [$"tcp://{lan}:{pa}", $"udp://{lan}:{pa}"], adapter: false);
                    await Task.Delay(3000);
                    C((await b.LinksAsync(ct))?.Count == 0, "Sin direcciones no hay conexion");
                    await b.SetPeersAsync([$"udp://{lan}:{pa}", $"tcp://{lan}:{pa}", "--mala", "tcp://x:1 --y"], ct);
                    await Task.Delay(9000);
                    var la = await a.LinksAsync(ct); var lb = await b.LinksAsync(ct);
                    C(lb is [{ Ip: "10.77.250.1", Direct: true }] && la is [{ Ip: "10.77.250.2" }], $"Direccion anadida en caliente: se conectan ({lb?.FirstOrDefault()?.Ms} ms)");
                    C((await x.LinksAsync(ct))?.Count == 0 && la?.Any(l => l.Ip.EndsWith(".3")) == false, "Con otra contrasena no se entra en la red");
                    a.Stop();
                    C(!a.Running && b.Running, "Al parar uno, el otro sigue");
                    System.IO.File.AppendAllText(System.IO.Path.Combine(P2PEngine.Folder, "easytier-cli.exe"), "x");
                    bool refused = false;
                    try { a.Start("n", "s", "10.77.250.1", "ana", pa, [], adapter: false); } catch (InvalidOperationException) { refused = true; }
                    C(refused, "Con un archivo modificado no arranca");
                    var r = await Upnp.FindAsync(ct);
                    C(true, r is null ? "Router: sin UPnP" : $"Router con UPnP; IP externa leida: {await r.ExternalIpAsync(ct) is not null} (no se abre ningun puerto)");
                }
                catch (Exception ex) { C(false, ex.ToString()); }
                a.Stop(); b.Stop(); x.Stop();
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "p2p.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int spf = Array.FindIndex(e.Args, a => a.Equals("--selftest-p2pfull", StringComparison.OrdinalIgnoreCase));
        if (spf >= 0 && spf + 1 < e.Args.Length)
        {
            // Recorrido completo en este PC (administrador): servidor, adaptador, firewall, puerto del router y salida
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outFile = e.Args[spf + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); System.IO.File.WriteAllText(outFile, log.ToString()); }
                static Task<string> PS(string s) => NetTweaks.PowerShellAsync(s, CancellationToken.None);
                using var other = new P2PEngine();
                var ct = CancellationToken.None;
                string tag = Guid.NewGuid().ToString("N")[..8], room = "zz sala " + tag, pass = "clave-" + tag;
                var token2 = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
                UserAccount.Fake = [];
                const string rules = "@(Get-NetFirewallRule -DisplayName 'RNX P2P Block*','EasyTier RNX P2P*','EasyTier C:\\Program Files\\RNX*' -ErrorAction SilentlyContinue).Count";
                try
                {
                    C(await UserAccount.SetAsync("zz_a" + tag) == UserAccount.Result.Ok, "Usuario de prueba 1");
                    C((await Cloud.CallAsync("rnx_register", new { p_token = token2, p_name = "zz_b" + tag })).GetProperty("ok").GetBoolean(), "Usuario de prueba 2");
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    await P2P.EnterAsync(room, pass, true);
                    C(P2P.State == P2P.Phase.On && P2P.Ip.StartsWith("10.77.") && P2P.Ip.EndsWith(".1") && P2P.IsOwner, $"Sala creada en {sw.Elapsed.TotalSeconds:0} s, IP {P2P.Ip}");
                    C(P2P.Reachable == true, $"Puerto abierto en el router y accesible: {P2P.Reachable}");
                    await Task.Delay(3000);
                    var ad = (await PS("(Get-NetIPAddress -InterfaceAlias 'RNX P2P' -AddressFamily IPv4 -ErrorAction SilentlyContinue | ForEach-Object { $_.IPAddress + '/' + $_.PrefixLength }) -join ','")).Trim();
                    C(ad.Contains(P2P.Ip + "/24"), "Adaptador de red: " + ad);
                    C((await PS("(Get-NetFirewallRule -DisplayName 'RNX P2P Block*' | ForEach-Object { $_.Action }) -join ','")).Trim() == "Block,Block", "Bloqueo de carpetas compartidas y escritorio remoto");
                    C((await PS("[bool](Get-NetRoute -DestinationPrefix '0.0.0.0/0' -InterfaceAlias 'RNX P2P' -ErrorAction SilentlyContinue)")).Trim() == "False", "Internet no pasa por la sala");
                    var k = P2P.Derive(room, pass);
                    C((await Cloud.CallAsync("p2p_join", new { p_token = token2, p_name = room, p_key = P2P.Derive(room, "mala-clave").Auth })).GetProperty("error").GetString() == "bad_password", "Contrasena incorrecta: rechazada");
                    var j = await Cloud.CallAsync("p2p_join", new { p_token = token2, p_name = room.ToUpperInvariant(), p_key = k.Auth });
                    var ip2 = j.GetProperty("ip").GetString()!;
                    C(ip2 == P2P.Ip[..^1] + "2", "Segundo miembro: " + ip2);
                    int port2 = P2PEngine.FreePort();
                    j = await Cloud.CallAsync("p2p_sync", new { p_token = token2, p_public_port = (int?)null, p_lan_ip = Upnp.Lan()!.Value.Local.ToString(), p_lan_port = port2 });
                    var peers = j.GetProperty("peers").EnumerateArray().Select(p => p.GetString()!).ToList();
                    C(peers.Count == 2, $"El servidor reparte {peers.Count} direcciones del primero");
                    other.Start("rnx-" + j.GetProperty("room").GetString(), k.Secret, ip2, "zz_b", port2, peers, adapter: false);
                    for (int i = 0; i < 12 && !P2P.Members.Any(m => m.Linked); i++) await Task.Delay(3000);
                    C(P2P.Members.Count == 2 && P2P.Members[1].Linked, $"Conectados: {string.Join(" | ", P2P.Members.Select(m => $"{m.Name} {m.Ip} enlace={m.Linked} directa={m.Direct} {m.Ms} ms"))}");
                    using (var ping = new System.Net.NetworkInformation.Ping())
                        log.AppendLine("INFO ping a " + ip2 + ": " + (await ping.SendPingAsync(ip2, 2000)).Status);
                    await P2P.LeaveAsync(true);
                    other.Stop();
                    C(P2P.State == P2P.Phase.Off, "Sala cerrada");
                    C((await Cloud.CallAsync("p2p_sync", new { p_token = token2 })).GetProperty("error").GetString() == "not_member", "Al cerrarla, el otro miembro queda fuera");
                    await Task.Delay(1500);
                    C((await PS("[bool](Get-NetAdapter -Name 'RNX P2P' -IncludeHidden -ErrorAction SilentlyContinue)")).Trim() == "False", "Adaptador quitado");
                    var left = (await PS(rules)).Trim();
                    C(left == "0", "Reglas del firewall quitadas (quedan " + left + ")");
                }
                catch (Exception ex) { C(false, ex.ToString()); }
                finally { other.Stop(); await P2P.LeaveAsync(true); }
                log.AppendLine("FIN");
                System.IO.File.WriteAllText(outFile, log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sus = Array.FindIndex(e.Args, a => a.Equals("--selftest-user", StringComparison.OrdinalIgnoreCase));
        if (sus >= 0 && sus + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outFile = e.Args[sus + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                void C(bool c, string w) => log.AppendLine((c ? "OK   " : "FALLO ") + w);
                string[] vals = ["User", "UserToken", "UserPending"];
                var saved = vals.Select(UserAccount.Read).ToArray();
                try
                {
                    foreach (var v in vals) UserAccount.Write(v, null);
                    C(!UserAccount.Exists, "Sin nombre: se pide");
                    C(!UserAccount.IsValid("ab") && !UserAccount.IsValid("a b c") && !UserAccount.IsValid("abc\n") && UserAccount.IsValid("Ren0X1"), "Reglas del nombre");
                    var n = "zz_" + Guid.NewGuid().ToString("N")[..10];
                    C(await UserAccount.SetAsync(n) == UserAccount.Result.Ok && UserAccount.Name == n && !UserAccount.Pending, "Registro en el servidor");
                    C(await UserAccount.SetAsync(n + "b") == UserAccount.Result.Ok && UserAccount.Name == n + "b", "Cambio de nombre");
                    UserAccount.Write("UserToken", null); UserAccount.Write("User", null);
                    C(await UserAccount.SetAsync(n + "B") == UserAccount.Result.Taken && !UserAccount.Exists, "Otro PC con el mismo nombre: ocupado y no se guarda");
                    UserAccount.Write("User", n + "b"); UserAccount.Write("UserPending", "1");
                    await UserAccount.CompletePendingAsync();
                    C(!UserAccount.Exists && !UserAccount.Pending, "Pendiente sin conexion que resulta ocupado: se vuelve a pedir");
                    UserAccount.Write("User", n + "c"); UserAccount.Write("UserPending", "1");
                    await UserAccount.CompletePendingAsync();
                    C(UserAccount.Name == n + "c" && !UserAccount.Pending, "Pendiente libre: queda registrado");
                    C(await Cloud.PingAsync(), "Consulta de mantenimiento");
                }
                catch (Exception ex) { C(false, ex.ToString()); }
                finally { for (int i = 0; i < vals.Length; i++) UserAccount.Write(vals[i], saved[i]); }
                C(vals.Select(UserAccount.Read).SequenceEqual(saved), "Registro de Windows restaurado");
                System.IO.File.WriteAllText(outFile, log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sup = Array.FindIndex(e.Args, a => a.Equals("--selftest-updates", StringComparison.OrdinalIgnoreCase));
        if (sup >= 0 && sup + 1 < e.Args.Length)
        {
            // Canales de actualizacion: eleccion de version con respuestas simuladas y una consulta real (solo lectura)
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var outFile = e.Args[sup + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                static string R(string v, bool pre, bool draft = false, bool assets = true) => System.Text.Json.JsonSerializer.Serialize(new
                {
                    tag_name = "v" + v, html_url = "x", body = "", prerelease = pre, draft,
                    assets = assets ? new[] { new { name = "RNX_Cache_Cleaner.exe", browser_download_url = "x", size = 1 } } : [],
                });
                try
                {
                    AppVer V(string v) => AppVer.Parse(v)!;
                    string P1 = "5.5.1-preview.2612062110", P2 = "5.5.1-preview.2612070900";
                    var cur = V("5.5.0");
                    var u = Updater.Pick("[" + R(P2, true) + "," + R(P1, true) + "," + R("5.5.0", false) + "]", cur);
                    C(u?.Tag == "v" + P2 && u.Beta, "Beta: elige la preview mas reciente");
                    C(Updater.Pick("[" + R(P2, true) + "," + R(P1, true) + "]", V(P1))?.Tag == "v" + P2, "Beta: de una preview a otra mas nueva");
                    C(Updater.Pick("[" + R(P2, true) + "," + R(P1, true) + "]", V(P2)) is null, "Beta: con la ultima preview esta al dia");
                    u = Updater.Pick("[" + R(P2, true) + "," + R("5.5.1", false) + "]", V(P2));
                    C(u?.Tag == "v5.5.1" && !u.Beta, "Beta: cuando la 5.5.1 sale de beta, se pasa a la final");
                    C(Updater.Pick("[" + R(P2, true) + "," + R("5.6.0", false) + "]", V(P1))?.Tag == "v5.6.0", "Beta: una estable mas nueva gana a la preview");
                    C(Updater.Pick("[" + R(P2, true) + "," + R("5.5.1", false) + "]", V("5.5.1")) is null, "Con la final no se vuelve a la preview");
                    C(Updater.Pick(R("5.5.0", false), V(P1)) is null, "Normal viniendo de una preview: no baja de version");
                    C(Updater.Pick(R("5.5.1", false), V(P1))?.Tag == "v5.5.1", "Normal viniendo de una preview: ofrece la final");
                    C(V(P1).ToString() == P1 && V("v5.5.0").ToString() == "5.5.0" && V("5.5.0+abc123").ToString() == "5.5.0", "Lectura y escritura de versiones");
                    C(Updater.Pick("[" + R("9.0.0", false, draft: true) + "," + R("8.0.0", false, assets: false) + "]", cur) is null, "Ignora borradores y releases sin archivos");
                    var st = await Updater.CheckAsync(false, CancellationToken.None);
                    var be = await Updater.CheckAsync(true, CancellationToken.None);
                    log.AppendLine($"GitHub real: actual {Updater.Current}, normal {st?.Tag ?? "al dia"}, beta {be?.Tag ?? "al dia"}");
                    C(st is null || !st.Beta, "GitHub real: el canal normal no trae betas");
                    var ws = await Updater.CheckWebAsync(false, V("5.4.0"), CancellationToken.None);
                    var wb = await Updater.CheckWebAsync(true, V("5.4.0"), CancellationToken.None);
                    C(ws is { Beta: false, MsiSize: > 1_000_000, ExeSize: > 1_000_000 }, $"Sin la API, normal: {ws?.Tag} ({ws?.MsiSize} bytes)");
                    C(wb is { MsiSize: > 1_000_000, ExeSize: > 1_000_000 } && wb.Version.CompareTo(ws!.Version) >= 0, $"Sin la API, beta: {wb?.Tag} ({wb?.MsiSize} bytes)");
                    C(await Updater.CheckWebAsync(true, wb!.Version, CancellationToken.None) is null, "Sin la API, con la ultima: al dia");
                    var (entries, online) = await Changelog.LoadAsync(true, CancellationToken.None);
                    C(online && entries.Count > 0, $"Novedades en canal beta sin rama beta: usa main ({entries.FirstOrDefault()?.Title})");
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(outFile, log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sdr = Array.FindIndex(e.Args, a => a.Equals("--selftest-drop", StringComparison.OrdinalIgnoreCase));
        if (sdr >= 0 && sdr + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[sdr + 1];
            PhoneDrop.Page = () => System.Text.Encoding.UTF8.GetBytes("<html>RNX Drop test</html>");
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                var recv = System.IO.Path.Combine(dir, "recv");
                try
                {
                    if (System.IO.Directory.Exists(recv)) System.IO.Directory.Delete(recv, true);
                    await PhoneDrop.StartAsync(recv, 0);
                    log.AppendLine("URL " + PhoneDrop.Url);
                    if (Unelevated.IsElevated)
                        C((await NetTweaks.PowerShellAsync($"[bool](Get-NetFirewallRule -DisplayName '{PhoneDrop.RuleName}' -ErrorAction SilentlyContinue)", CancellationToken.None)).Trim() == "True", "Regla del firewall creada (solo red local)");
                    var baseUrl = PhoneDrop.Url[..PhoneDrop.Url.IndexOf("/?")];
                    using var http = new System.Net.Http.HttpClient();
                    var page = await http.GetStringAsync(baseUrl + "/");
                    C(page.Contains("RNX Drop test"), "La pagina del movil carga por la IP de la red local");
                    C((await http.GetAsync(baseUrl + "/ping?k=" + PhoneDrop.Token)).IsSuccessStatusCode, "Ping con la clave correcta");
                    C((int)(await http.GetAsync(baseUrl + "/ping?k=mala")).StatusCode == 403, "Ping con clave incorrecta: 403");
                    async Task<int> Put(string name, byte[] body, string key, long t = 0)
                    {
                        var rq = new System.Net.Http.HttpRequestMessage(System.Net.Http.HttpMethod.Put, $"{baseUrl}/upload?name={Uri.EscapeDataString(name)}&t={t}") { Content = new System.Net.Http.ByteArrayContent(body) };
                        rq.Headers.Add("X-Key", key);
                        return (int)(await http.SendAsync(rq)).StatusCode;
                    }
                    var big = new byte[25 * 1024 * 1024]; new Random(3).NextBytes(big);
                    long ms = new DateTimeOffset(2024, 5, 17, 10, 30, 0, TimeSpan.Zero).ToUnixTimeMilliseconds();
                    C(await Put("IMG_0001.JPG", big, PhoneDrop.Token, ms) == 200, "Subida de 25 MB");
                    var f1 = System.IO.Path.Combine(recv, "IMG_0001.JPG");
                    C(System.IO.File.Exists(f1) && System.IO.File.ReadAllBytes(f1).AsSpan().SequenceEqual(big), "El archivo llega identico byte a byte");
                    C(System.IO.File.GetLastWriteTimeUtc(f1) == new DateTime(2024, 5, 17, 10, 30, 0, DateTimeKind.Utc), "Conserva la fecha original");
                    C(await Put("IMG_0001.JPG", [1, 2, 3], PhoneDrop.Token) == 200 && System.IO.File.Exists(System.IO.Path.Combine(recv, "IMG_0001 (1).JPG")), "Nombre repetido: IMG_0001 (1).JPG, sin sobrescribir");
                    C(await Put("..\\..\\evil:na<me>.txt", [9], PhoneDrop.Token) == 200 && System.IO.File.Exists(System.IO.Path.Combine(recv, "evil_na_me_.txt")), "Nombre peligroso saneado dentro de la carpeta");
                    C(await Put("x.txt", [1], "mala") == 403 && !System.IO.File.Exists(System.IO.Path.Combine(recv, "x.txt")), "Sin clave no se guarda nada");
                    // Envio cortado: se anuncian 10 MB y se cierra la conexion al mandar 1 MB
                    var uri = new Uri(baseUrl);
                    using (var tc = new System.Net.Sockets.TcpClient(uri.Host, uri.Port))
                    {
                        var st = tc.GetStream();
                        var head = $"PUT /upload?name=cut.mov HTTP/1.1\r\nHost: x\r\nX-Key: {PhoneDrop.Token}\r\nContent-Length: {10 * 1024 * 1024}\r\n\r\n";
                        st.Write(System.Text.Encoding.ASCII.GetBytes(head));
                        st.Write(new byte[1024 * 1024]);
                        await Task.Delay(500);
                    }
                    await Task.Delay(1500);
                    C(!System.IO.Directory.GetFiles(recv).Any(f => f.Contains("cut")), "Envio cortado: no queda ni cut.mov ni cut.mov.part");
                    C(PhoneDrop.Items.Count(i => i.Finished) == 3 && PhoneDrop.Items.Count(i => i.Failed) == 1, "La lista: 3 recibidos y 1 fallido");
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                finally { await PhoneDrop.StopAsync(); }
                C(!PhoneDrop.Running, "Recepcion detenida");
                if (Unelevated.IsElevated)
                    C((await NetTweaks.PowerShellAsync($"[bool](Get-NetFirewallRule -DisplayName '{PhoneDrop.RuleName}' -ErrorAction SilentlyContinue)", CancellationToken.None)).Trim() == "False", "Regla del firewall quitada al detener");
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "drop.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int slk = Array.FindIndex(e.Args, a => a.Equals("--selftest-lock", StringComparison.OrdinalIgnoreCase));
        if (slk >= 0 && slk + 1 < e.Args.Length)
        {
            // Por defecto solo lee (copia la imagen actual). Con "apply <imagen>" la cambia y despues devuelve la original.
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[slk + 1];
            bool apply = e.Args.Length > slk + 3 && e.Args[slk + 2] == "apply";
            var img = apply ? e.Args[slk + 3] : "";
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                System.IO.Directory.CreateDirectory(dir);
                var backup = System.IO.Path.Combine(dir, "lock-original.img");
                try
                {
                    log.AppendLine("RNX elevada: " + Unelevated.IsElevated);
                    bool saved = LockScreen.SaveCurrent(backup);
                    C(saved, $"Copia de la imagen actual de bloqueo ({(saved ? new System.IO.FileInfo(backup).Length / 1024 : 0)} KB)");
                    if (apply && saved)
                    {
                        try
                        {
                            await LockScreen.SetAsync(img);
                            var now = System.IO.Path.Combine(dir, "lock-now.img");
                            LockScreen.SaveCurrent(now);
                            C(new System.IO.FileInfo(now).Length != new System.IO.FileInfo(backup).Length, "Imagen nueva aplicada a la pantalla de bloqueo");
                        }
                        finally
                        {
                            await LockScreen.SetAsync(backup);
                            var back = System.IO.Path.Combine(dir, "lock-back.img");
                            LockScreen.SaveCurrent(back);
                            C(new System.IO.FileInfo(back).Length > 0, "Imagen original devuelta");
                        }
                    }
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex.Message); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "lock.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int sic = Array.FindIndex(e.Args, a => a.Equals("--selftest-icon", StringComparison.OrdinalIgnoreCase));
        if (sic >= 0 && sic + 1 < e.Args.Length)
        {
            var dir = e.Args[sic + 1];
            System.IO.Directory.CreateDirectory(dir);
            var log = new System.Text.StringBuilder();
            foreach (var pal in new[] { "ambar", "cobalto", "frambuesa", "#00FFAA" })
            {
                ThemeManager.Apply(pal, "dark");
                bool changed = AppIcon.Update();
                foreach (var size in new[] { 256, 32, 16 })
                {
                    var enc = new System.Windows.Media.Imaging.PngBitmapEncoder();
                    enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(AppIcon.Render(AppIcon.Accent(), size)));
                    using var f = System.IO.File.Create(System.IO.Path.Combine(dir, $"icon-{pal.TrimStart('#')}-{size}.png"));
                    enc.Save(f);
                }
                log.AppendLine($"{pal}: nuevo={changed} bandeja={(AppIcon.Tray is { } t ? t.Width + "x" + t.Height : "null")} color={ThemeManager.Hex(AppIcon.Accent())}");
            }
            System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "icon.txt"), log.ToString());
            Shutdown();
            return;
        }

        int swl = Array.FindIndex(e.Args, a => a.Equals("--selftest-walls", StringComparison.OrdinalIgnoreCase));
        if (swl >= 0 && swl + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[swl + 1];
            System.Threading.Tasks.Task.Run(async () =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                try
                {
                    List<Wallpapers.Item> gh = [];
                    foreach (var col in Wallpapers.Collections)
                    {
                        var items = await Wallpapers.CollectionAsync(col, CancellationToken.None);
                        var cats = Wallpapers.Styles(items, col.Id == Wallpapers.BingId);
                        C(items.Count >= 20, $"Coleccion {col.Name}: {items.Count} fondos, {cats.Count} categorias ({string.Join(", ", cats.Take(6).Select(c => c.Style))})");
                        if (col.Id == Wallpapers.BingId) C(items[0].Style == DateTime.Now.Year.ToString() || items[0].Style == (DateTime.Now.Year - 1).ToString(), "Bing empieza por lo mas reciente: " + items[0].Name);
                        gh.AddRange(items.Take(3));
                    }
                    var bingThumb = await Wallpapers.ThumbAsync(gh[0], CancellationToken.None);
                    C(bingThumb is not null && new System.IO.FileInfo(bingThumb).Length < 200_000, "Miniatura de Bing reducida");
                    var (wh, last) = await Wallpapers.WallhavenAsync(new Wallpapers.WhQuery(Cats: "111"), 1, CancellationToken.None);
                    C(wh.Count >= 20 && wh.All(i => i.Full.StartsWith("https://")), $"Wallhaven populares: {wh.Count} fondos (paginas: {last})");
                    var (blue, _) = await Wallpapers.WallhavenAsync(new Wallpapers.WhQuery(Text: "mountain", Color: "0066cc", MinRes: "2560x1440", Cats: "100"), 1, CancellationToken.None);
                    C(blue.All(i => i.Width >= 2560 && i.Height >= 1440), $"Wallhaven con filtros (montana, azul, 1440p+): {blue.Count} fondos, todos >= 2560x1440");
                    var th = await Wallpapers.ThumbAsync(gh[0], CancellationToken.None);
                    C(th is not null && new System.IO.FileInfo(th).Length is > 1000 and < 400_000, "Miniatura reducida de GitHub en cache");
                    var th2 = await Wallpapers.ThumbAsync(wh[0], CancellationToken.None);
                    C(th2 is not null, "Miniatura de Wallhaven en cache");
                    // El mas pequeno de un estilo, para no bajar mucho
                    var small = gh.First(i => i.Source == "gh");
                    var file = await Wallpapers.DownloadAsync(small, null, CancellationToken.None);
                    C(System.IO.File.Exists(file) && Wallpapers.Downloaded().Contains(file), "Descarga completa en Imagenes - RNX Wallpapers: " + System.IO.Path.GetFileName(file));
                    var mons = Wallpapers.Monitors();
                    C(mons.Count >= 1, "Monitores: " + string.Join(", ", mons.Select(m => $"{m.Width}x{m.Height}@{m.Left},{m.Top}")));
                    // Aplicar en el ultimo monitor y restaurar lo que habia
                    var pos = Wallpapers.Position();
                    var prev = mons.Select(m => (m.Id, Path: Wallpapers.Current(m.Id))).ToList();
                    log.AppendLine("antes: " + string.Join(" | ", prev.Select(p => p.Path)));
                    // Si el fondo actual ya no existe en disco (Windows lo muestra de su copia), no se puede devolver: no tocar nada
                    if (prev.Any(p => !string.IsNullOrEmpty(p.Path) && !System.IO.File.Exists(p.Path)))
                        log.AppendLine("(se omite aplicar: el fondo actual ya no esta en disco y no se podria restaurar)");
                    else
                    {
                        var target = mons[^1];
                        try
                        {
                            Wallpapers.Apply(file, target.Id, "fill");
                            C(string.Equals(Wallpapers.Current(target.Id), file, StringComparison.OrdinalIgnoreCase), "Fondo aplicado solo en el monitor elegido");
                            if (mons.Count > 1) C(string.Equals(Wallpapers.Current(mons[0].Id), prev[0].Path, StringComparison.OrdinalIgnoreCase), "El otro monitor conserva su fondo");
                        }
                        finally
                        {
                            foreach (var (id, path) in prev) if (!string.IsNullOrEmpty(path)) try { Wallpapers.Apply(path, id, "fill"); } catch { }
                            Wallpapers.SetPosition(pos);
                        }
                        C(Wallpapers.Position() == pos, "Ajuste original restaurado (" + pos + ")");
                        C(prev.All(p => string.IsNullOrEmpty(p.Path) || string.Equals(Wallpapers.Current(p.Id), p.Path, StringComparison.OrdinalIgnoreCase)), "Fondos originales restaurados");
                    }
                    try { System.IO.File.Delete(file); } catch { }
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "walls.txt"), log.ToString());
            }).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
            return;
        }

        int swc = Array.FindIndex(e.Args, a => a.Equals("--selftest-wincolors", StringComparison.OrdinalIgnoreCase));
        if (swc >= 0 && swc + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var dir = e.Args[swc + 1];
            System.Threading.Tasks.Task.Run(() =>
            {
                var log = new System.Text.StringBuilder();
                bool ok = true;
                void C(bool c, string w) { log.AppendLine((c ? "OK   " : "FALLO ") + w); ok &= c; }
                static string Snap()
                {
                    var sb = new System.Text.StringBuilder();
                    foreach (var (k, names) in new[] { (@"Control Panel\Colors", new[] { "Hilight", "HotTrackingColor", "MenuHilight" }),
                                                        (@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent", new[] { "AccentPalette", "AccentColorMenu", "StartColorMenu" }),
                                                        (@"Software\Microsoft\Windows\DWM", new[] { "AccentColor", "ColorizationColor", "ColorizationAfterglow" }),
                                                        (@"Control Panel\Desktop", new[] { "AutoColorization" }) })
                    {
                        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(k);
                        foreach (var n in names)
                        {
                            var v = key?.GetValue(n);
                            sb.Append(n).Append('=').Append(v is byte[] b ? Convert.ToHexString(b) : v?.ToString() ?? "<none>").Append("; ");
                        }
                    }
                    return sb.ToString();
                }
                static string UiAccent()
                {
                    var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe", "-NoProfile -Command \"[void][Windows.UI.ViewManagement.UISettings,Windows.UI.ViewManagement,ContentType=WindowsRuntime]; (New-Object Windows.UI.ViewManagement.UISettings).GetColorValue(5).ToString()\"")
                    { RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
                    using var p = System.Diagnostics.Process.Start(psi)!;
                    var o = p.StandardOutput.ReadToEnd().Trim();
                    p.WaitForExit();
                    return o;
                }
                [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSysColor(int i);
                string Hex(int r) => $"#{r & 0xFF:X2}{r >> 8 & 0xFF:X2}{r >> 16 & 0xFF:X2}";
                try
                {
                    WinColors.TestRoot = dir;
                    System.IO.Directory.CreateDirectory(dir);
                    var before = Snap(); var sysBefore = Hex(GetSysColor(13)) + Hex(GetSysColor(26)) + Hex(GetSysColor(29)); var uiBefore = UiAccent();
                    log.AppendLine("antes: " + before + " sys " + sysBefore + " ui " + uiBefore);
                    foreach (var pal in new[] { "cobalto", "#3FB950", "ambar", "grafito" })
                    {
                        WinColors.Apply(pal);
                        var (acc, hi, hot, _) = WinColors.For(pal);
                        System.Threading.Thread.Sleep(800);
                        var ui = UiAccent();
                        log.AppendLine($"{pal}: acento {ThemeManager.Hex(acc)} sel {ThemeManager.Hex(hi)} borde {ThemeManager.Hex(hot)} · contraste sel/blanco {ThemeManager.Contrast(hi, System.Windows.Media.Colors.White):0.0}");
                        C(Hex(GetSysColor(13)) == ThemeManager.Hex(hi) && Hex(GetSysColor(26)) == ThemeManager.Hex(hot) && Hex(GetSysColor(29)) == ThemeManager.Hex(hi), $"{pal}: colores de seleccion aplicados al momento");
                        C(ui.EndsWith(ThemeManager.Hex(acc)[1..], StringComparison.OrdinalIgnoreCase), $"{pal}: color de enfasis de Windows al momento ({ui})");
                        C(WinColors.Applied == pal, $"{pal}: queda anotado como aplicado");
                    }
                    WinColors.Restore();
                    System.Threading.Thread.Sleep(800);
                    var after = Snap(); var sysAfter = Hex(GetSysColor(13)) + Hex(GetSysColor(26)) + Hex(GetSysColor(29)); var uiAfter = UiAccent();
                    log.AppendLine("despues: " + after + " sys " + sysAfter + " ui " + uiAfter);
                    C(after == before, "Restaurar deja el registro exactamente como estaba");
                    C(sysAfter == sysBefore, "Restaurar devuelve los colores de seleccion al momento");
                    C(uiAfter == uiBefore, "Restaurar devuelve el color de enfasis");
                    C(WinColors.Applied is null, "Sin copia pendiente tras restaurar");
                }
                catch (Exception ex) { C(false, "Excepcion: " + ex); }
                log.AppendLine(ok ? "TODO OK" : "HAY FALLOS");
                System.IO.File.WriteAllText(System.IO.Path.Combine(dir, "wincolors.txt"), log.ToString());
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

        int sdk = Array.FindIndex(e.Args, a => a.Equals("--selftest-disks", StringComparison.OrdinalIgnoreCase));
        if (sdk >= 0 && sdk + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.DisksAsync(e.Args[sdk + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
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

        int sdb = Array.FindIndex(e.Args, a => a.Equals("--selftest-dnsbat", StringComparison.OrdinalIgnoreCase));
        if (sdb >= 0 && sdb + 1 < e.Args.Length)
        {
            SnapMode = true;
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            _ = SelfTest.DnsBatteryAsync(e.Args[sdb + 1]).ContinueWith(_ => Dispatcher.Invoke(() => Shutdown()));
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

#if DEBUG
        // Solo en desarrollo: la ventana nueva junto a la RNX instalada, sin HUD, bandeja ni reloj
        if (e.Args.Contains("--preview"))
        {
            SnapMode = true;
            Loc.Set(Shared.Language);
            ThemeManager.Apply(Shared.Palette, Shared.ThemeMode);
            if (e.Args.Contains("--huds"))
            {
                MainWindow = new HudBoard { Topmost = true };
                MainWindow.Show(); MainWindow.Activate();
                Dispatcher.BeginInvoke(async () => { await Task.Delay(1500); MainWindow.Topmost = false; });
                return;
            }
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            // Las dos ventanas de primer uso, sin activar ni guardar nada (el codigo que vale es 123456)
            if (e.Args.Contains("--gates")) { GateWindow.Demo = true; new ActivationWindow().ShowDialog(); new UserWindow().ShowDialog(); GateWindow.Demo = false; }
            MainWindow = new MainWindow(null) { SnapMode = true };
            ShutdownMode = ShutdownMode.OnMainWindowClose;
            MainWindow.Show();
            MainWindow.Topmost = true; MainWindow.Activate();   // que no quede detras de las demas
            Dispatcher.BeginInvoke(async () => { await Task.Delay(1500); MainWindow.Topmost = false; });
            if (e.Args.Contains("--update")) ((MainWindow)MainWindow).DemoUpdate();
            if (e.Args.Contains("--bootupdate"))
            {
                UpdateWindow.Demo = true;
                var body = "<!--notes-->\n- **Cleanup profiles**: save what you tick with a name.\n- **HUD**: the Dials design can show the GPU power draw.\n- Fixed: the total was not updated after emptying the Recycle Bin.\n<!--/notes-->";
                var u = new UpdateInfo(AppVer.Parse("9.9.9")!, "v9.9.9", "", body, null, 0, null, null, 0, null, false);
                MainWindow.Hide();
                new UpdateWindow(u, Updater.NoteLines(u.Notes)).Show();
            }
            return;
        }
#endif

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
        // Demasiado tiempo sin poder comprobar con el servidor (o dado de baja): se intenta una vez antes de abrir
        else if (!SnapMode && Online.Expired())
        {
            Online.State? onl = null;
            try { var t = Task.Run(Online.RefreshAsync); if (t.Wait(TimeSpan.FromSeconds(8))) onl = t.Result; } catch { }
            if (onl is not { Active: true })
            {
                if (auto is not null || trayStart) { Logger.Info("ACTIVATION: could not be checked with the server, start blocked"); Shutdown(); return; }
                Online.Deactivate();
                Loc.Set(Shared.Language);
                ThemeManager.Apply(Shared.Palette, Shared.ThemeMode);
                ShutdownMode = ShutdownMode.OnExplicitShutdown;
                if (new ActivationWindow(onl?.Reason is "admin" or "idle" ? onl.Reason : "stale").ShowDialog() != true) { Shutdown(); return; }
                ShutdownMode = ShutdownMode.OnMainWindowClose;
            }
        }

        // Nombre de usuario obligatorio, tambien en los PCs que ya estaban activados. Con Windows (/bandeja) y en los
        // modos automaticos no se interrumpe: se pide al abrir la ventana.
        if (auto is null && !trayStart && !UserAccount.Exists)
        {
            Loc.Set(Shared.Language);
            ThemeManager.Apply(Shared.Palette, Shared.ThemeMode);
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            if (!EnsureUser()) { Shutdown(); return; }
            ShutdownMode = ShutdownMode.OnMainWindowClose;
        }

        Oem.RepairLogo();

        var w = new MainWindow(auto, scheduled);
        if (scheduled) { w.ShowActivated = false; w.WindowState = WindowState.Minimized; }
        MainWindow = w;
        if (auto is null) StartBackground();
        // Inicio con Windows (/bandeja): solo el icono y el observador de color
        if (trayStart) { if (!KeepInTray) Shutdown(); else _ = UpdateWindow.CheckAtBootAsync(); return; }
        w.Show();
    }

    private static string? _lastError;
    private static DateTime _lastErrorAt;

    private static int _repeats;

    private static void OnUnhandled(object s, DispatcherUnhandledExceptionEventArgs e)
    {
        var msg = e.Exception.Message;
        bool again = msg == _lastError && DateTime.UtcNow - _lastErrorAt < TimeSpan.FromSeconds(30);
        // El mismo fallo en cada dibujado se apunta una vez (antes eran miles de lineas y la ventana se quedaba pillada)
        if (!again) { if (_repeats > 0) Logger.Warn($"(el error anterior se repitio {_repeats} veces)"); _repeats = 0; Logger.Error("Error inesperado: " + e.Exception); }
        else _repeats++;
        if (SnapMode) { e.Handled = true; Current.Shutdown(1); return; }
        e.Handled = true;
        // Una fuente que ya no existe (la han borrado mientras se veia): la ventana vuelve a la fuente normal
        if (e.Exception is System.IO.FileNotFoundException && e.Exception.StackTrace?.Contains("FontCache") == true && Current.MainWindow is MainWindow fw)
            try { fw.ResetMissingFonts(); } catch { }
        if (again) return;
        _lastError = msg; _lastErrorAt = DateTime.UtcNow;
        // Con la ventana abierta, un aviso dentro de la app; si no, el cuadro de siempre
        if (Current.MainWindow is MainWindow { IsVisible: true } mw) { try { mw.ShowError(); return; } catch { } }
        MessageBox.Show(msg, "RNX Cache Cleaner", MessageBoxButton.OK, MessageBoxImage.Error);
    }
}
