using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>CS2 → Servidor local: descargar, arrancar, parar y configurar un servidor propio para calentar con bots.</summary>
public partial class MainWindow
{
    private Cs2ServerConfig? _sv;
    private Cs2Server.Status? _svSt;
    private Cs2Server.Info? _svInfo;
    private CancellationTokenSource? _svCts;
    private DispatcherTimer? _svTimer, _svApply;
    private string _svMsg = "", _svStartKey = "", _svConsole = "";
    private double _svPct = -1;
    private bool _svMods = true, _svPolling;

    private Cs2ServerConfig Sv => _sv ??= Cs2ServerConfig.Load();

    private async Task LoadCs2ServerAsync()
    {
        _svSt = await Task.Run(() => Cs2Server.Read(Sv));
        if (_svSt.Running) _svInfo = await Cs2Server.InfoAsync(Sv, CancellationToken.None);
        RenderSvTop();
        RenderSvConfig();
        if (_svTimer is not null) return;
        _svTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4) };
        _svTimer.Tick += async (_, _) =>
        {
            if (PageCs2Server.Visibility != Visibility.Visible || !IsVisible || _svCts is not null || _svPolling) return;
            _svPolling = true;
            try
            {
                bool run = await Task.Run(() => Cs2Server.Running(Sv));
                var info = run ? await Cs2Server.InfoAsync(Sv, CancellationToken.None) : null;
                if (_svCts is null && _svSt is not null && (run != _svSt.Running || info != _svInfo)) { _svSt = _svSt with { Running = run }; _svInfo = info; RenderSvTop(); }
            }
            finally { _svPolling = false; }
        };
        _svTimer.Start();
    }

    // ------------------------------------------------------------------
    //  Estado y acciones
    // ------------------------------------------------------------------
    private void RenderSvTop()
    {
        SvTop.Children.Clear();
        if (_svSt is not { } st) return;
        bool busy = _svCts is not null;
        var sp = new StackPanel();
        var actions = new WrapPanel { Margin = new Thickness(0, 14, 0, 0) };
        void Btn(string text, bool primary, Action act, bool enabled = true)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled };
            b.Click += (_, _) => act();
            actions.Children.Add(b);
        }

        string state = !st.Installed ? T(st.Partial ? "sv.s.partial" : "sv.s.none") : st.Running ? T("sv.s.on") : T("sv.s.off");
        sp.Children.Add(SpRow(T("sv.l.state"), state, st.Running ? "ok" : st.Installed ? "Ink" : "Warn"));
        if (st.Running && _svInfo is { } i)
        {
            sp.Children.Add(SpRow(T("sv.l.map"), i.Map, "Ink"));
            sp.Children.Add(SpRow(T("sv.l.players"), Sv.PlayerLook ? (i.Players + i.Bots).ToString() : T("sv.v.players", i.Players, i.Bots), "Ink"));
        }
        sp.Children.Add(SpRow(T("sv.l.folder"), Sv.Folder, "Ink"));

        if (busy) Btn(T("dlg.cancel"), false, () => _svCts?.Cancel());
        else if (!st.Installed)
        {
            Btn(T(st.Partial ? "sv.b.resume" : "sv.b.install"), true, async () =>
            {
                if (!st.Partial && !await Confirm(T("csv.title").ToUpper(Culture), T("sv.in.t"), T("sv.in.x", Sv.Folder, (st.FreeBytes >> 30).ToString("N0", Culture)), T("sv.b.install"), T("dlg.cancel"))) return;
                await SvInstall();
            });
        }
        else if (st.Running)
        {
            Btn(T("sv.b.join"), true, async () =>
            {
                try { await Cs2Server.JoinAsync(Sv, CancellationToken.None); ShowToast(T("sv.joining")); } catch (Exception ex) { ShowToast(ex.Message); }
            });
            Btn(T("sv.b.stop"), false, () => _ = SvDo(T("sv.p.stop"), _ => Cs2Server.StopAsync(Sv), T("sv.s.off")));
            var copy = new Button { Style = (Style)FindResource("GhostButton"), Content = T("sv.b.copy"), Margin = new Thickness(0, 0, 8, 8), ToolTip = Cs2Server.ConnectCommand(Sv) };
            copy.Click += (_, _) => CopyFrom(copy, Cs2Server.ConnectCommand(Sv));
            actions.Children.Add(copy);
        }
        else
        {
            Btn(T("sv.b.start"), true, () => _ = SvStart(true));
            Btn(T("sv.b.startv"), false, () => _ = SvStart(false));
            Btn(T("sv.b.update"), false, () => _ = SvInstall());
        }
        if (!busy && !st.Running && (st.Installed || st.Partial))
            actions.Children.Add(HoldButton(T("sv.b.delete"),
                () => Confirm(T("csv.title").ToUpper(Culture), T("sv.del.t"), T("sv.del.x"), T("sv.b.delete"), T("dlg.cancel"), Sv.Folder),
                () => SvDo(T("sv.p.delete"), ct => Cs2Server.DeleteAsync(Sv, ct), T("sv.deleted"))));
        sp.Children.Add(actions);

        if (st.Running && !busy && _svStartKey.Length > 0 && _svStartKey != Sv.RestartKey)
        {
            var row = new DockPanel { Margin = new Thickness(0, 4, 0, 4) };
            var rb = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("sv.b.restart"), VerticalAlignment = VerticalAlignment.Center };
            rb.Click += async (_, _) => { await SvDo(T("sv.p.stop"), _ => Cs2Server.StopAsync(Sv), ""); await SvStart(_svMods); };
            DockPanel.SetDock(rb, Dock.Right);
            row.Children.Add(rb);
            var n = Note(T("sv.n.restart"), "Warn"); n.Margin = new Thickness(0, 0, 12, 0); n.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(n);
            sp.Children.Add(row);
        }
        if (_svMsg.Length > 0)
        {
            var m = Note(_svMsg, busy ? "Accent" : "Muted"); m.Margin = new Thickness(0, 4, 0, 0);
            sp.Children.Add(m);
        }
        if (busy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = _svPct < 0, Maximum = 100, Value = Math.Max(0, _svPct), Margin = new Thickness(0, 8, 0, 0) });
        if (st.Running && !busy) { var n = Note(T("sv.n.stop"), "Muted"); n.Margin = new Thickness(0, 6, 0, 0); sp.Children.Add(n); }
        SvTop.Children.Add(new Border { Style = (Style)FindResource("Card"), Child = sp });
        SvFolderBtn.IsEnabled = !busy && !st.Running;
        SvConfig.IsEnabled = !busy;
    }

    private Task SvInstall() => SvDo(T("sv.p.steamcmd"), ct =>
        Cs2Server.InstallAsync(Sv, new Progress<(string Step, double Percent)>(p =>
        {
            if (_svCts is null) return;
            _svMsg = T("sv.p." + p.Step) + (p.Percent >= 0 ? $" {p.Percent.ToString("0.0", Culture)} %" : "");
            _svPct = p.Percent;
            RenderSvTop();
        }), ct), T("sv.ready"));

    private async Task SvStart(bool mods)
    {
        SvFlush();
        _svMods = mods;
        _svStartKey = Sv.RestartKey;
        await SvDo(T("sv.p.start"), async ct =>
        {
            if (mods && _svSt is { ModsInstalled: false }) await Cs2Server.InstallModsAsync(Sv, null, ct);
            await Cs2Server.StartAsync(Sv, mods, ct);
        }, T("sv.started"));
    }

    private async Task SvDo(string what, Func<CancellationToken, Task> act, string done)
    {
        if (_svCts is not null) return;
        _svCts = new CancellationTokenSource();
        var ct = _svCts.Token;
        _svMsg = what; _svPct = -1; RenderSvTop();
        string end;
        try { await act(ct); end = done; if (done.Length > 0) Logger.Info(T("csv.title") + ": " + done); }
        catch (OperationCanceledException) { end = T("sv.cancelled"); }
        catch (Exception ex) { end = T("lg.wt.fail", ex.Message); Logger.Error(T("csv.title") + ": " + ex.Message); }
        _svCts.Dispose(); _svCts = null;
        _svMsg = end;
        await LoadCs2ServerAsync();
    }

    // ------------------------------------------------------------------
    //  Configuracion
    // ------------------------------------------------------------------
    /// <summary>Guarda y, si el servidor esta en marcha, aplica tras un momento sin mas cambios.</summary>
    private void SvChanged()
    {
        Sv.Fix(); Sv.Save();
        if (_svSt is not { Running: true }) return;
        RenderSvTop();
        if (_svStartKey.Length > 0 && _svStartKey.Split('|')[0] != Sv.Mode) return;   // otro modo usa otro .cfg: se aplica al reiniciar
        if (_svApply is null)
        {
            _svApply = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(900) };
            _svApply.Tick += async (_, _) =>
            {
                _svApply.Stop();
                try { await Cs2Server.ApplyAsync(Sv, _svMods, CancellationToken.None); ShowToast(T("sv.applied")); }
                catch (Exception ex) { Logger.Detail("CS2 server: " + ex.Message); }
            };
        }
        _svApply.Stop(); _svApply.Start();
    }

    private void SvFlush() { _svApply?.Stop(); Sv.Fix(); Sv.Save(); }

    private void RenderSvConfig()
    {
        SvConfig.Children.Clear();
        var c = Sv;

        StackPanel Section(string title)
        {
            var p = new StackPanel();
            p.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, FontSize = 15, Margin = new Thickness(0, 0, 0, 6) });
            SvConfig.Children.Add(new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0), Child = p });
            return p;
        }
        void Row(Panel host, string label, string? sub, FrameworkElement control, bool below = false)
        {
            var text = new StackPanel { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
            text.Children.Add(new TextBlock { Text = label, FontSize = 13.5 });
            if (sub is not null) text.Children.Add(new TextBlock { Text = sub, Style = (Style)FindResource("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
            if (below)
            {
                control.Margin = new Thickness(0, 8, 0, 0);
                host.Children.Add(new StackPanel { Margin = new Thickness(0, 10, 0, 0), Children = { text, control } });
                return;
            }
            var d = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
            control.VerticalAlignment = VerticalAlignment.Center;
            DockPanel.SetDock(control, Dock.Right);
            d.Children.Add(control); d.Children.Add(text);
            host.Children.Add(d);
        }
        Border Choice(string group, (string V, string Label)[] items, string current, Action<string> set)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal };
            Seg(p, "sv" + group, items, current, v => { set(v); SvChanged(); });
            return new Border { Style = (Style)FindResource("SegBox"), Child = p, HorizontalAlignment = HorizontalAlignment.Left };
        }
        CheckBox Switch(bool on, Action<bool> set)
        {
            var t = new CheckBox { Style = (Style)FindResource("Toggle"), IsChecked = on };
            t.Click += (_, _) => { set(t.IsChecked == true); SvChanged(); };
            return t;
        }
        FrameworkElement Number(int min, int max, int step, int value, Func<int, string> show, Action<int> set)
        {
            var d = new DockPanel { Width = 300 };
            var v = new TextBlock { Text = show(value), Width = 76, TextAlignment = TextAlignment.Right, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(v, Dock.Right);
            var s = new Slider { Style = (Style)FindResource("RnxSlider"), Minimum = min, Maximum = max, TickFrequency = step, IsSnapToTickEnabled = true, SmallChange = step, LargeChange = step, Value = value, VerticalAlignment = VerticalAlignment.Center };
            s.ValueChanged += (_, _) => { v.Text = show((int)s.Value); set((int)s.Value); SvChanged(); };
            d.Children.Add(v); d.Children.Add(s);
            return d;
        }
        FrameworkElement Text(string value, string hint, double width, Action<string> set)
        {
            var b = new TextBox { Text = value, Width = width, Padding = new Thickness(10, 6, 10, 6) };
            bool dirty = false;
            b.TextChanged += (_, _) => dirty = true;
            void Commit() { if (!dirty) return; dirty = false; set(b.Text); SvChanged(); }
            b.LostFocus += (_, _) => Commit();
            b.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Commit(); };
            var g = new Grid(); g.Children.Add(b); g.Children.Add(Placeholder(b, hint));
            return g;
        }
        WrapPanel Pills((string V, string Label)[] items, string current, Action<string> pick)
        {
            var w = new WrapPanel();
            foreach (var (v, label) in items)
            {
                var b = new Button { Style = (Style)FindResource(v == current ? "PrimaryButton" : "GhostButton"), Content = label, Padding = new Thickness(12, 5, 12, 5), Margin = new Thickness(0, 0, 6, 6), FontSize = 12.5 };
                b.Click += (_, _) => pick(v);
                w.Children.Add(b);
            }
            return w;
        }

        // ---- Partida
        var g1 = Section(T("sv.g.match"));
        Row(g1, T("sv.mode"), T("sv.mode.d"), Choice("mode", [("dm", "Deathmatch"), ("tdm", T("sv.mode.tdm")), ("casual", "Casual"), ("comp", T("sv.mode.comp"))], c.Mode, v => { c.Mode = v; Dispatcher.BeginInvoke(RenderSvConfig); }), true);
        async void PickMap(string m)
        {
            c.Map = m; Sv.Save(); RenderSvConfig();
            if (_svSt is { Running: true }) await SvDo(T("sv.p.map"), ct => Cs2Server.ChangeMapAsync(Sv, ct), T("sv.map.done"));
        }
        Row(g1, T("sv.l.map"), null, Pills([.. Cs2Server.Maps(c).Select(m => (m, m))], c.Map, PickMap), true);
        Row(g1, T("sv.ws"), T("sv.ws.d"), Text(Cs2Server.IsWorkshop(c.Map) ? c.Map : "", T("sv.ws.hint"), 300, v =>
        {
            if (v.Trim().Length == 0) return;
            if (Cs2Server.WorkshopId(v) is { } id) Dispatcher.BeginInvoke(() => PickMap(id)); else ShowToast(T("sv.ws.bad"));
        }));
        if (c.Mode is "dm" or "tdm")
        {
            Row(g1, T("sv.time"), null, Number(5, 60, 5, c.RoundMinutes, v => v + " min", v => c.RoundMinutes = v));
            Row(g1, T("sv.prot"), T("sv.prot.d"), Number(0, 10, 1, c.RespawnProtection, v => v + " s", v => c.RespawnProtection = v));
            Row(g1, T("sv.buy"), null, Switch(c.BuyAnywhere, v => c.BuyAnywhere = v));
        }
        Row(g1, T("sv.ammo"), null, Choice("ammo", [("normal", "Normal"), ("reserve", T("sv.ammo.reserve")), ("infinite", T("sv.ammo.inf"))], c.Ammo, v => c.Ammo = v));
        Row(g1, T("sv.name"), null, Text(c.Name, "RNX Warmup", 300, v => c.Name = v));

        // ---- Bots
        var g2 = Section("Bots");
        Row(g2, T("sv.smart"), T("sv.smart.d"), Switch(c.SmartBots, v => { c.SmartBots = v; Dispatcher.BeginInvoke(RenderSvConfig); }));
        Row(g2, T("sv.bots"), null, Number(0, Math.Min(31, c.MaxPlayers - 1), 1, c.Bots, v => v.ToString(), v => c.Bots = v));
        if (c.SmartBots)
        {
            Row(g2, T("sv.level"), T("sv.level.d"), Choice("level", [("Low", T("sv.lv.0")), ("Medium", T("sv.lv.1")), ("High", T("sv.lv.3"))], c.Level, v => c.Level = v));
            Row(g2, T("sv.aim"), null, Choice("aim", [("body", T("sv.aim.body")), ("mixed", T("sv.aim.mixed")), ("head", T("sv.aim.head"))], c.Aim, v => c.Aim = v));
            Row(g2, T("sv.nades"), null, Choice("nades", [("off", T("sv.nd.off")), ("less", T("sv.nd.less")), ("normal", "Normal"), ("more", T("sv.nd.more")), ("max", T("sv.nd.max"))], c.Nades, v => c.Nades = v));
            Row(g2, T("sv.weapon"), T("sv.weapon.d"), Pills([("", T("sv.weapon.any")), .. Cs2Server.Weapons.Select(w => (w.Id, w.Name))], c.Weapon, v => { c.Weapon = v; SvChanged(); RenderSvConfig(); }), true);
            Row(g2, T("sv.look"), T("sv.look.d"), Switch(c.PlayerLook, v => c.PlayerLook = v));
        }
        else Row(g2, T("sv.level"), null, Choice("vlevel", [("0", T("sv.lv.0")), ("1", T("sv.lv.1")), ("2", T("sv.lv.2")), ("3", T("sv.lv.4"))], c.ValveLevel.ToString(), v => c.ValveLevel = int.Parse(v)));

        // ---- Al matar
        var g3 = Section(T("sv.g.kill"));
        Row(g3, T("sv.clip"), null, Switch(c.RefillClip, v => c.RefillClip = v));
        Row(g3, T("sv.hp"), null, Number(0, 100, 5, c.HealthPerKill, v => "+" + v, v => c.HealthPerKill = v));
        Row(g3, T("sv.hs"), T("sv.hs.d"), Number(0, 100, 5, c.HealthPerHeadshot, v => "+" + v, v => c.HealthPerHeadshot = v));
        Row(g3, T("sv.max"), null, Number(100, 300, 10, c.MaxHealth, v => v.ToString(), v => c.MaxHealth = v));
        Row(g3, T("sv.snd"), T("sv.snd.d"), Switch(c.Sounds, v => c.Sounds = v));

        // ---- Red y avanzado
        var g4 = Section(T("sv.g.net"));
        Row(g4, T("sv.lan"), T("sv.lan.d"), Switch(c.Lan, v => { c.Lan = v; Dispatcher.BeginInvoke(RenderSvConfig); }));
        if (c.Lan) g4.Children.Add(new TextBlock { Text = T("sv.lan.how", c.Port), Style = (Style)FindResource("Sub"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        Row(g4, T("sv.pass"), T("sv.pass.d"), Text(c.Password, T("sv.pass.none"), 200, v => c.Password = v));
        Row(g4, T("sv.port"), null, Text(c.Port.ToString(), "27015", 110, v => { if (int.TryParse(v, out var p)) c.Port = p; }));
        Row(g4, T("sv.slots"), null, Number(2, 64, 2, c.MaxPlayers, v => v.ToString(), v => c.MaxPlayers = v));
        var extra = new TextBox { Text = c.Extra, AcceptsReturn = true, MinHeight = 90, MaxHeight = 240, Padding = new Thickness(10, 8, 10, 8), FontFamily = new FontFamily("Consolas"), FontSize = 12.5, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        extra.LostFocus += (_, _) => { if (extra.Text == c.Extra) return; c.Extra = extra.Text; SvChanged(); };
        Row(g4, T("sv.extra"), T("sv.extra.d"), extra, true);

        // ---- Consola
        var g5 = Section(T("sv.g.console"));
        var output = new TextBox { Text = _svConsole, IsReadOnly = true, Height = 170, Padding = new Thickness(10, 8, 10, 8), FontFamily = new FontFamily("Consolas"), FontSize = 12, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, TextWrapping = TextWrapping.Wrap };
        var line = new TextBox { Padding = new Thickness(10, 7, 10, 7), FontFamily = new FontFamily("Consolas"), FontSize = 12.5 };
        line.KeyDown += async (_, e) =>
        {
            if (e.Key != System.Windows.Input.Key.Enter || line.Text.Trim().Length == 0) return;
            var cmd = line.Text.Trim(); line.Clear();
            string r;
            try { r = _svSt is { Running: true } ? (await Cs2Server.RconAsync(Sv, CancellationToken.None, cmd)).Trim() : T("sv.s.off"); } catch (Exception ex) { r = ex.Message; }
            _svConsole += "> " + cmd + "\n" + (r.Length > 0 ? r + "\n" : "");
            if (_svConsole.Length > 20000) _svConsole = _svConsole[^20000..];
            output.Text = _svConsole; output.ScrollToEnd();
        };
        var lg = new Grid(); lg.Children.Add(line); lg.Children.Add(Placeholder(line, T("sv.cmd.hint")));
        Row(g5, T("sv.cmd"), T("sv.cmd.d"), new StackPanel { Children = { output, new Border { Height = 8 }, lg } }, true);
    }

    private async void SvFolder_Click(object s, RoutedEventArgs e)
    {
        if (_svCts is not null || _svSt is { Running: true }) return;
        var dlg = new Microsoft.Win32.OpenFolderDialog { Title = T("sv.folder.pick") };
        if (dlg.ShowDialog(this) != true) return;
        var target = Cs2Server.FolderFor(dlg.FolderName);
        if (string.Equals(target, Sv.Folder, StringComparison.OrdinalIgnoreCase)) return;
        if (!target.All(char.IsAscii)) { ShowToast(T("sv.e.ascii")); return; }
        if (Cs2Server.InOneDrive(target) && !await Confirm("ONEDRIVE", T("sv.od.t"), T("sv.od.x"), T("sv.od.y"), T("dlg.cancel"))) return;
        bool existing = Directory.Exists(Path.Combine(target, "server"));   // ya hay un servidor ahi: solo se cambia a el
        if (!existing && _svSt is { } st && (st.Installed || st.Partial))
        {
            if (!await Confirm(T("csv.title").ToUpper(Culture), T("sv.mv.t"), T("sv.mv.x"), T("sv.mv.y"), T("dlg.cancel"), Sv.Folder + "\n→ " + target)) return;
            await SvDo(T("sv.p.move"), ct => Cs2Server.MoveAsync(Sv, target, ct), T("sv.moved"));
        }
        else { Sv.Folder = target; Sv.Save(); await LoadCs2ServerAsync(); }
    }

    private void SvOpen_Click(object s, RoutedEventArgs e)
    {
        var d = Directory.Exists(Sv.Folder) ? Sv.Folder : null;
        if (d is null) { ShowToast(T("sv.s.none")); return; }
        OpenUrl(d);
    }
}
