using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Pestana "Video CS2": editar cs2_video.txt con opciones en lenguaje normal y bloquearlo.</summary>
public partial class MainWindow
{
    private List<Cs2Video.Account> _vidAccounts = [];
    private Cs2Video.Account? _vidAcc;
    private Dictionary<string, string> _vid = new(StringComparer.OrdinalIgnoreCase);

    private void LoadVideo()
    {
        try { _vidAccounts = Cs2Video.Accounts(); }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); _vidAccounts = []; }
        if (_vidAcc is null || !_vidAccounts.Any(a => a.Id == _vidAcc.Id))
            _vidAcc = _vidAccounts.FirstOrDefault(a => a.Id == _settings.VideoAccount) ?? _vidAccounts.FirstOrDefault();
        RenderVideo();
    }

    private void RenderVideo()
    {
        // Cuentas (solo si hay mas de una)
        VidAccounts.Children.Clear();
        foreach (var a in _vidAccounts)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = a.Name, IsChecked = a.Id == _vidAcc?.Id, GroupName = "vidacc", ToolTip = a.File };
            var acc = a;
            rb.Click += (_, _) => { _vidAcc = acc; _settings.VideoAccount = acc.Id; _settings.Save(); RenderVideo(); };
            VidAccounts.Children.Add(rb);
        }
        VidAccountsBox.Visibility = _vidAccounts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

        bool has = _vidAcc is not null;
        VidEmpty.Visibility = has ? Visibility.Collapsed : Visibility.Visible;
        VidLockCard.Visibility = VidForm.Visibility = VidRnxCard.Visibility = has ? Visibility.Visible : Visibility.Collapsed;
        VidCs2Warn.Visibility = has && SystemInfo.IsRunning("cs2") ? Visibility.Visible : Visibility.Collapsed;
        if (!has) return;

        try { _vid = Cs2Video.Read(_vidAcc!.File); }
        catch (Exception ex) { ShowToast(T("lg.vid.fail", ex.Message)); return; }

        VidRnxRestore.Visibility = Cs2Video.HasConfigBackup(_vidAcc!) ? Visibility.Visible : Visibility.Collapsed;
        VidSyncCard.Visibility = _vidAccounts.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        VidSync.IsChecked = _settings.VidSyncAll;
        VidSyncGame.IsChecked = _settings.VidSyncGame;
        var bkDate = Cs2Video.BackupDate(_vidAcc!);
        VidBackupCard.Visibility = bkDate is null ? Visibility.Collapsed : Visibility.Visible;
        if (bkDate is { } bd) VidBackupSub.Text = T("vid.bk.x", bd.ToString("g", Culture));
        RenderLaunch();
        VidSyncSub.Text = T(_settings.VidSyncAll ? "vid.sync.on" : "vid.sync.off", _vidAccounts.Count);
        bool locked = Cs2Video.IsLocked(_vidAcc!.File);
        VidLock.IsChecked = locked;
        VidLockTitle.Text = T(locked ? "vid.lock.on.t" : "vid.lock.off.t");
        VidLockSub.Text = T(locked ? "vid.lock.on.x" : "vid.lock.off.x");
        VidLockTitle.SetResourceReference(TextBlock.ForegroundProperty, locked ? "Accent" : "Ink");
        VidForm.IsEnabled = !locked;
        VidForm.Opacity = locked ? 0.5 : 1;

        // Presets
        VidPresets.Children.Clear();
        foreach (var p in Cs2Video.Presets)
        {
            var preset = Cs2Video.Preset(p);
            bool on = IsVid(preset);
            var sp = new StackPanel { Margin = new Thickness(2) };
            var t = new TextBlock { Text = T("vid.preset." + p), FontWeight = FontWeights.SemiBold, FontSize = 14.5 };
            if (on) t.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            sp.Children.Add(t);
            sp.Children.Add(new TextBlock { Text = T("vid.preset." + p + ".d"), Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 4, 0, 0) });
            var b = new Button { Style = (Style)FindResource("GhostButton"), Content = sp, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 10, 0), Height = double.NaN };
            if (on) b.SetResourceReference(Control.BorderBrushProperty, "Accent");
            b.Click += (_, _) => ApplyVid(preset, T("vid.preset." + p));
            VidPresets.Children.Add(b);
        }

        // Pantalla
        VidScreen.Children.Clear();
        var (modes, hzs) = Cs2Video.DisplayModes();
        int.TryParse(Get("setting.defaultres"), out var w);
        int.TryParse(Get("setting.defaultresheight"), out var h);
        if (w > 0 && h > 0 && !modes.Contains((w, h))) modes.Insert(0, (w, h));
        // Hz: los exactos del monitor a esa resolucion (DXGI, como CS2). Si no se pueden leer, los redondos de Windows
        var rates = DisplayRates.All();
        List<int> RatesAt(int rw, int rh) => rates.Count > 0 ? DisplayRates.For(rw, rh, rates) : [.. hzs.Select(z => z * 1000)];
        double curHz = double.TryParse(Get("setting.refreshrate_numerator"), out var num) && double.TryParse(Get("setting.refreshrate_denominator"), out var den) && den > 0 ? num / den : 0;
        int curMilli = (int)Math.Round(curHz * 1000);
        // Al cambiar de resolucion, la frecuencia pasa a la exacta de esa resolucion (la mas parecida a la de ahora)
        Dictionary<string, string> ResChange(int rw, int rh)
        {
            var d = D(("setting.defaultres", rw.ToString()), ("setting.defaultresheight", rh.ToString()));
            if (curHz > 0 && DisplayRates.Closest(RatesAt(rw, rh), curHz) is > 0 and var c && Math.Abs(c - curMilli) > 1)
            { d["setting.refreshrate_numerator"] = c.ToString(); d["setting.refreshrate_denominator"] = "1000"; }
            return d;
        }
        AddVidRow(VidScreen, "vid.res", "vid.res.h", PickButton($"{w} × {h}",
            modes.Select(m => ($"{m.W} × {m.H}", m.W == w && m.H == h, ResChange(m.W, m.H))).ToList()));
        AddVidRow(VidScreen, "vid.aspect", "vid.aspect.h", Seg(
            ("4:3", D(("setting.aspectratiomode", "0"))), ("16:9", D(("setting.aspectratiomode", "1"))), ("16:10", D(("setting.aspectratiomode", "2")))));
        // Modo de pantalla como lo guarda CS2: completa = fullscreen 1; completa en ventana = coop_fullscreen 1 (sin bordes);
        // ventana = todo a 0. Antes RNX no tocaba coop_fullscreen y su "sin bordes" no era el modo de CS2.
        int mode = Get("setting.fullscreen") == "1" ? 0 : Get("setting.coop_fullscreen") == "1" || Get("setting.nowindowborder") == "1" ? 1 : 2;
        AddVidRow(VidScreen, "vid.mode", "vid.mode.h", SegAt(mode,
            (T("vid.mode.full"), Cs2Video.DisplayMode(0)),
            (T("vid.mode.borderless"), Cs2Video.DisplayMode(1)),
            (T("vid.mode.window"), Cs2Video.DisplayMode(2))));
        var here = RatesAt(w, h);
        bool exact = curMilli <= 0 || DisplayRates.Matches(here, curMilli);
        var hzItems = here.Select(z => (DisplayRates.Label(z, Culture), Math.Abs(z - curMilli) <= 1, Math.Abs(z - curMilli) <= 1
                ? new Dictionary<string, string>()
                : D(("setting.refreshrate_numerator", z.ToString()), ("setting.refreshrate_denominator", "1000")))).ToList();
        var hzPick = PickButton(curMilli > 0 ? DisplayRates.Label(curMilli, Culture) : "-", hzItems);
        FrameworkElement hzCtl = hzPick;
        if (!exact && here.Count > 0)
        {
            // Lo que hay no es un modo real del monitor (p. ej. 240,000 en un monitor de 240,084): un clic lo arregla
            int fix = DisplayRates.Closest(here, curHz);
            var sp = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
            sp.Children.Add(hzPick);
            var warn = new Button { Style = (Style)FindResource("GhostButton"), Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Right,
                                    Content = T("vid.hz.fix", DisplayRates.Label(fix, Culture), (fix / 1000.0).ToString("0.000", Culture)) };
            warn.SetResourceReference(Control.ForegroundProperty, "Warn");
            warn.Click += (_, _) => ApplyVid(D(("setting.refreshrate_numerator", fix.ToString()), ("setting.refreshrate_denominator", "1000")), T("vid.hz"));
            sp.Children.Add(warn);
            hzCtl = sp;
        }
        AddVidRow(VidScreen, "vid.hz", "vid.hz.h", hzCtl);
        AddVidRow(VidScreen, "vid.vsync", "vid.vsync.h", Seg(
            (T("vid.off"), D(("setting.mat_vsync", "0"))), (T("vid.on"), D(("setting.mat_vsync", "1")))));
        // Minimizar al perder el foco: RNX lo recomienda desactivado (Alt+Tab sin que CS2 se minimice)
        AddVidRow(VidScreen, "vid.minfocus", "vid.minfocus.h", Seg(
            (T("vid.off"), D(("setting.fullscreen_min_on_focus_loss", "0"))), (T("vid.on"), D(("setting.fullscreen_min_on_focus_loss", "1")))), last: true);

        // Calidad
        VidQuality.Children.Clear();
        string[] lmhv = [T("vid.low"), T("vid.medium"), T("vid.high"), T("vid.veryhigh")];
        AddVidRow(VidQuality, "vid.shadows", "vid.shadows.h", Levels("setting.videocfg_shadow_quality", lmhv));
        AddVidRow(VidQuality, "vid.dynshadows", "vid.dynshadows.h", Seg(
            (T("vid.dyn.sun"), D(("setting.videocfg_dynamic_shadows", "0"))), (T("vid.dyn.all"), D(("setting.videocfg_dynamic_shadows", "1")))));
        AddVidRow(VidQuality, "vid.textures", "vid.textures.h", Levels("setting.videocfg_texture_detail", lmhv[..3]));
        AddVidRow(VidQuality, "vid.filter", "vid.filter.h", Levels("setting.r_texturefilteringquality",
            [T("vid.filter.bi"), T("vid.filter.tri"), "2x", "4x", "8x", "16x"]));
        AddVidRow(VidQuality, "vid.shader", "vid.shader.h", Seg(
            (T("vid.low"), D(("setting.shaderquality", "0"))), (T("vid.high"), D(("setting.shaderquality", "1")))));
        AddVidRow(VidQuality, "vid.particles", "vid.particles.h", Levels("setting.videocfg_particle_detail", lmhv));
        AddVidRow(VidQuality, "vid.ao", "vid.ao.h", Levels("setting.videocfg_ao_detail", [T("vid.off"), T("vid.medium"), T("vid.high")]));
        AddVidRow(VidQuality, "vid.hdr", "vid.hdr.h", Seg(
            (T("vid.hdr.perf"), D(("setting.videocfg_hdr_detail", "-1"))), (T("vid.hdr.quality"), D(("setting.videocfg_hdr_detail", "3")))));
        AddVidRow(VidQuality, "vid.aa", "vid.aa.h", Seg(
            (T("vid.off"), D(("setting.msaa_samples", "0"), ("setting.r_csgo_cmaa_enable", "0"))),
            ("CMAA2", D(("setting.msaa_samples", "0"), ("setting.r_csgo_cmaa_enable", "1"))),
            ("2x", D(("setting.msaa_samples", "2"), ("setting.r_csgo_cmaa_enable", "0"))),
            ("4x", D(("setting.msaa_samples", "4"), ("setting.r_csgo_cmaa_enable", "0"))),
            ("8x", D(("setting.msaa_samples", "8"), ("setting.r_csgo_cmaa_enable", "0")))));
        AddVidRow(VidQuality, "vid.fsr", "vid.fsr.h", Levels("setting.videocfg_fsr_detail",
            [T("vid.off"), T("vid.fsr.ultra"), T("vid.fsr.quality"), T("vid.fsr.balanced"), T("vid.fsr.perf")]));
        AddVidRow(VidQuality, "vid.reflex", "vid.reflex.h", Levels("setting.r_low_latency",
            [T("vid.off"), T("vid.on"), T("vid.reflex.boost")]), last: true);
    }

    private string Get(string key) => _vid.TryGetValue(key, out var v) ? v : "";

    private bool IsVid(IReadOnlyDictionary<string, string> ch) =>
        ch.Count > 0 && ch.All(kv => _vid.TryGetValue(kv.Key, out var v) && v == kv.Value);

    private static Dictionary<string, string> D(params (string K, string V)[] p) =>
        p.ToDictionary(x => x.K, x => x.V, StringComparer.OrdinalIgnoreCase);

    /// <summary>Opciones 0..n-1 de una misma clave.</summary>
    private FrameworkElement Levels(string key, string[] labels) =>
        Seg(labels.Select((l, i) => (l, D((key, i.ToString())))).ToArray());

    private FrameworkElement Seg(params (string Label, Dictionary<string, string> Changes)[] opts)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "vid" + Guid.NewGuid().ToString("N")[..8];
        foreach (var (label, ch) in opts)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = label, IsChecked = IsVid(ch), GroupName = group };
            rb.Click += (_, _) => ApplyVid(ch, label);
            sp.Children.Add(rb);
        }
        return new Border { Style = (Style)FindResource("SegBox"), Child = sp, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Como Seg, pero la opcion marcada la decide quien llama (cuando no basta con comparar las claves).</summary>
    private FrameworkElement SegAt(int current, params (string Label, Dictionary<string, string> Changes)[] opts)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        string group = "vid" + Guid.NewGuid().ToString("N")[..8];
        for (int i = 0; i < opts.Length; i++)
        {
            var (label, ch) = opts[i];
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = label, IsChecked = i == current, GroupName = group };
            rb.Click += (_, _) => ApplyVid(ch, label);
            sp.Children.Add(rb);
        }
        return new Border { Style = (Style)FindResource("SegBox"), Child = sp, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Boton con el valor actual que abre una lista (resolucion, Hz).</summary>
    private FrameworkElement PickButton(string current, List<(string Label, bool On, Dictionary<string, string> Changes)> items)
    {
        var list = new StackPanel();
        var popup = new Popup { StaysOpen = false, AllowsTransparency = true, Placement = PlacementMode.Bottom, VerticalOffset = 6 };
        var border = new Border { BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(10), Padding = new Thickness(6), MinWidth = 190 };
        border.SetResourceReference(Border.BackgroundProperty, "Sheet");
        border.SetResourceReference(Border.BorderBrushProperty, "Edge");
        border.Child = new ScrollViewer { MaxHeight = 320, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Content = list };
        popup.Child = border;
        foreach (var (label, on, ch) in items)
        {
            var changes = ch;
            list.Children.Add(MenuRow(label, on, null, () => { if (changes.Count > 0) ApplyVid(changes, label); }, popup));
        }
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(new TextBlock { Text = current, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(new TextBlock { Text = "\uE70D", Style = (Style)FindResource("Icon"), FontSize = 10, Margin = new Thickness(10, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        var b = new Button { Style = (Style)FindResource("GhostButton"), Content = content, MinWidth = 150 };
        popup.PlacementTarget = b;
        b.Click += (_, _) => popup.IsOpen = true;
        var host = new Grid { VerticalAlignment = VerticalAlignment.Center };
        host.Children.Add(b);
        host.Children.Add(popup);
        return host;
    }

    private void AddVidRow(Panel parent, string titleKey, string hintKey, FrameworkElement control, bool last = false)
    {
        var dp = new DockPanel();
        DockPanel.SetDock(control, Dock.Right);
        dp.Children.Add(control);
        var left = new StackPanel { Margin = new Thickness(0, 0, 18, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(new TextBlock { Text = T(titleKey), FontWeight = FontWeights.SemiBold, FontSize = 14 });
        left.Children.Add(new TextBlock { Text = T(hintKey), Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        dp.Children.Add(left);
        parent.Children.Add(dp);
        if (!last)
        {
            var sep = new Border { Height = 1, Margin = new Thickness(0, 12, 0, 12) };
            sep.SetResourceReference(Border.BackgroundProperty, "Line2");
            parent.Children.Add(sep);
        }
    }

    /// <summary>Guarda al momento (solo si no esta bloqueado).</summary>
    private void ApplyVid(IReadOnlyDictionary<string, string> changes, string what)
    {
        if (_vidAcc is null) return;
        try
        {
            if (Cs2Video.IsLocked(_vidAcc.File)) { ShowToast(T("vid.toast.locked")); RenderVideo(); return; }
            Cs2Video.BackupOnce(_vidAcc.File);
            Cs2Video.Write(_vidAcc.File, changes);
            Logger.Detail(T("lg.vid.saved", _vidAcc.Name, what));
            int others = SyncOthers(a => { Cs2Video.BackupOnce(a.File); Cs2Video.Write(a.File, changes); });
            ShowToast((others > 0 ? T("vid.toast.savedAll", what, others + 1) : T("vid.toast.saved", what)) + SyncNote()
                      + (SystemInfo.IsRunning("cs2") ? " " + T("vid.toast.cs2open") : ""));
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    private void VidLock_Click(object s, RoutedEventArgs e)
    {
        if (_vidAcc is null) return;
        bool lockIt = VidLock.IsChecked == true;
        try
        {
            Cs2Video.SetLocked(_vidAcc.File, lockIt);
            Logger.Info(T(lockIt ? "lg.vid.locked" : "lg.vid.unlocked", _vidAcc.Name));
            SyncOthers(a => Cs2Video.SetLocked(a.File, lockIt));
            ShowToast(T(lockIt ? "vid.toast.lockOn" : "vid.toast.lockOff") + SyncNote());
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    private void VidRefresh_Click(object s, RoutedEventArgs e) => LoadVideo();

    // ---- Todas las cuentas

    /// <summary>Con "aplicar a todas" activado, hace lo mismo en las demas cuentas. Devuelve en cuantas lo hizo.</summary>
    /// <summary>Cuentas en las que fallo la ultima sincronizacion (para decirlo en el aviso, no darlo por bueno).</summary>
    private readonly List<string> _syncFails = [];
    private string SyncNote() => _syncFails.Count == 0 ? "" : " " + T("vid.sync.failed", string.Join(", ", _syncFails));

    private int SyncOthers(Action<Cs2Video.Account> act)
    {
        _syncFails.Clear();
        if (!_settings.VidSyncAll || _vidAcc is null) return 0;
        int n = 0;
        foreach (var a in _vidAccounts.Where(a => a.Id != _vidAcc.Id))
        {
            try { act(a); n++; }
            catch (Exception ex) { _syncFails.Add(a.Name); Logger.Warn(T("lg.vid.fail", a.Name + ": " + ex.Message)); }
        }
        return n;
    }

    /// <summary>Copia la configuracion de video de la cuenta elegida (y si esta bloqueada) a las demas.</summary>
    private int CopyVideoToOthers()
    {
        _syncFails.Clear();
        if (_vidAcc is null) return 0;
        var src = Cs2Video.Read(_vidAcc.File);
        bool locked = Cs2Video.IsLocked(_vidAcc.File);
        int n = 0;
        foreach (var a in _vidAccounts.Where(a => a.Id != _vidAcc.Id))
        {
            try
            {
                Cs2Video.BackupOnce(a.File);
                Cs2Video.Write(a.File, src);
                Cs2Video.SetLocked(a.File, locked);
                if (_settings.VidSyncGame) Logger.Detail($"VIDEO: {a.Name}: {Cs2Video.CopyGameConfig(_vidAcc, a)} archivos de juego copiados");
                n++;
            }
            catch (Exception ex) { _syncFails.Add(a.Name); Logger.Warn(T("lg.vid.fail", a.Name + ": " + ex.Message)); }
        }
        Logger.Ok(T("lg.vid.synced", _vidAcc.Name, n));
        return n;
    }

    private async Task<bool> AskSyncAsync() =>
        _vidAcc is not null && await Confirm(T("vid.sync.t").ToUpper(Culture), T("vid.sync.dlg.t", _vidAcc.Name, _vidAccounts.Count - 1),
                                             T(_settings.VidSyncGame ? "vid.sync.dlg.game" : "vid.sync.dlg.x"), T("vid.sync.now"), T("dlg.cancel"));

    private async void VidSyncGame_Click(object s, RoutedEventArgs e)
    {
        _settings.VidSyncGame = VidSyncGame.IsChecked == true;
        _settings.Save();
        // Con la sincronizacion ya activada, se copia ahora (preguntando)
        if (_settings.VidSyncGame && _settings.VidSyncAll && await AskSyncAsync() && await CloseCs2ForConfigAsync())
        {
            try { ShowToast(T("vid.sync.done", CopyVideoToOthers() + 1) + SyncNote()); }
            catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        }
        RenderVideo();
    }

    // ---- Volver a la config de CS2 del ultimo backup

    private async void VidBackupRestore_Click(object s, RoutedEventArgs e)
    {
        if (_vidAcc is null || Cs2Video.BackupDate(_vidAcc) is not { } when) return;
        var acc = _vidAcc;
        if (!await Confirm(T("vid.bk.t").ToUpper(Culture), T("vid.bk.dlg.t", acc.Name, when.ToString("g", Culture)), T("vid.bk.dlg.x"), T("vid.bk.btn"), T("dlg.cancel"))) return;
        if (!await CloseCs2ForConfigAsync()) return;
        try
        {
            int n = Cs2Video.RestoreFromBackup(acc);
            Logger.Ok(T("lg.vid.bk", acc.Name, n, when.ToString("g", Culture)));
            // Opciones de lanzamiento: solo si eran otras (y con Steam cerrado; si no se quiere cerrar, se dejan como estan)
            var launch = Cs2Video.BackupLaunchOptions(acc);
            bool launchOk = true;
            if (launch is not null && launch.Trim() != Cs2Launch.Read(acc).Trim())
            {
                launchOk = !Cs2Launch.SteamRunning()
                           || (await Confirm(T("launch.t").ToUpper(Culture), T("launch.steam.t"), T("vid.bk.steam"), T("launch.steam.yes"), T("vid.bk.skip")) && await Cs2Launch.CloseSteamAsync());
                if (launchOk) Cs2Launch.Write(acc, launch);
            }
            ShowToast(T(launchOk ? "vid.bk.done" : "vid.bk.done.nolaunch", acc.Name));
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    // ---- Opciones de lanzamiento (localconfig.vdf de Steam)

    private string _launchSaved = "";
    private bool _launchLoading;

    private bool _launchReadFailed;

    private void RenderLaunch()
    {
        if (_vidAcc is null) return;
        _launchLoading = true;
        string? readError = null;
        try { _launchSaved = Cs2Launch.Read(_vidAcc); }
        catch (Exception ex) { Logger.Warn("LAUNCH: " + ex.Message); _launchSaved = ""; readError = ex.Message; }
        VidLaunchCard.Visibility = Cs2Launch.ConfigFile(_vidAcc) is null ? Visibility.Collapsed : Visibility.Visible;
        // Si no se pudo leer, el cuadro no se deja editar: guardar uno vacio borraria las opciones que ya tienes
        _launchReadFailed = readError is not null;
        VidLaunchBox.IsEnabled = !_launchReadFailed;
        VidLaunchBox.Text = _launchReadFailed ? T("launch.readfail", readError!) : _launchSaved;
        _launchLoading = false;
        RenderLaunchChips();
    }

    private void RenderLaunchChips()
    {
        VidLaunchChips.Children.Clear();
        foreach (var (opt, key) in Cs2Launch.Common)
        {
            bool on = Cs2Launch.Has(VidLaunchBox.Text, opt);
            var chip = new Button { Style = (Style)FindResource("GhostButton"), Height = 30, Margin = new Thickness(0, 0, 8, 8),
                                                                               Padding = new Thickness(10, 0, 10, 0), ToolTip = T(key) };
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = on ? "\uE73E" : "\uE710", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            sp.Children.Add(new TextBlock { Text = opt, FontFamily = (System.Windows.Media.FontFamily)FindResource("Mono"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            chip.Content = sp;
            if (on) chip.SetResourceReference(Control.BorderBrushProperty, "Accent");
            System.Windows.Automation.AutomationProperties.SetName(chip, opt + ": " + T(key));
            var o = opt;
            chip.Click += (_, _) => VidLaunchBox.Text = Cs2Launch.Toggle(VidLaunchBox.Text, o, !Cs2Launch.Has(VidLaunchBox.Text, o));
            VidLaunchChips.Children.Add(chip);
        }
        // Opciones de CS:GO que CS2 no usa: se avisan y se quitan con un clic (nunca solas)
        VidLaunchOld.Children.Clear();
        var old = Cs2Launch.ObsoleteIn(VidLaunchBox.Text);
        VidLaunchOldBox.Visibility = old.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (opt, key) in old)
        {
            var chip = new Button { Style = (Style)FindResource("GhostButton"), Height = 30, Margin = new Thickness(0, 0, 8, 8),
                                    Padding = new Thickness(10, 0, 10, 0), ToolTip = T(key) + " " + T("launch.old.click") };
            chip.SetResourceReference(Control.BorderBrushProperty, "Warn");
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = "\uE711", FontFamily = new System.Windows.Media.FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 10, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) });
            sp.Children.Add(new TextBlock { Text = opt, FontFamily = (System.Windows.Media.FontFamily)FindResource("Mono"), FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center });
            chip.Content = sp;
            System.Windows.Automation.AutomationProperties.SetName(chip, opt + ": " + T(key));
            var o = opt;
            chip.Click += (_, _) => VidLaunchBox.Text = Cs2Launch.Remove(VidLaunchBox.Text, o);
            VidLaunchOld.Children.Add(chip);
        }
        VidLaunchChips.IsEnabled = !_launchReadFailed;
        VidLaunchSave.IsEnabled = !_launchReadFailed && VidLaunchBox.Text.Trim() != _launchSaved.Trim();
        VidLaunchRec.IsEnabled = !_launchReadFailed && !string.Equals(string.Join(" ", Cs2Launch.Split(VidLaunchBox.Text)), Cs2Launch.Recommended, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Pone las recomendadas en el cuadro; se guardan con Guardar (como cualquier cambio).</summary>
    private void VidLaunchRec_Click(object s, RoutedEventArgs e) => VidLaunchBox.Text = Cs2Launch.Recommended;

    private void VidLaunchBox_TextChanged(object s, TextChangedEventArgs e) { if (!_launchLoading) RenderLaunchChips(); }

    private async void VidLaunchSave_Click(object s, RoutedEventArgs e)
    {
        if (_vidAcc is null || _launchReadFailed) return;
        var opts = VidLaunchBox.Text.Trim();
        // Steam reescribe localconfig.vdf al cerrarse: hay que guardarlo con Steam cerrado
        if (Cs2Launch.SteamRunning())
        {
            if (!await Confirm(T("launch.t").ToUpper(Culture), T("launch.steam.t"), T("launch.steam.x"), T("launch.steam.yes"), T("dlg.cancel"))) return;
            VidLaunchSave.IsEnabled = false;
            if (!await Cs2Launch.CloseSteamAsync()) { ShowToast(T("launch.steam.fail")); VidLaunchSave.IsEnabled = true; return; }
        }
        int n = 0;
        try
        {
            Cs2Launch.Write(_vidAcc, opts); n = 1;
            n += SyncOthers(a => { if (Cs2Launch.ConfigFile(a) is not null) Cs2Launch.Write(a, opts); });
            ShowToast((n > 1 ? T("launch.saved.all", n) : T("launch.saved")) + SyncNote());
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderLaunch();
    }

    private async void VidSync_Click(object s, RoutedEventArgs e)
    {
        bool on = VidSync.IsChecked == true;
        if (on)
        {
            if (!await AskSyncAsync()) { VidSync.IsChecked = false; return; }
            if (!await CloseCs2ForConfigAsync()) { VidSync.IsChecked = false; return; }
            try { ShowToast(T("vid.sync.done", CopyVideoToOthers() + 1) + SyncNote()); }
            catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); VidSync.IsChecked = false; return; }
        }
        _settings.VidSyncAll = on;
        _settings.Save();
        RenderVideo();
    }

    private async void VidSyncNow_Click(object s, RoutedEventArgs e)
    {
        if (!await AskSyncAsync()) return;
        if (!await CloseCs2ForConfigAsync()) return;
        try { ShowToast(T("vid.sync.done", CopyVideoToOthers() + 1) + SyncNote()); }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    // ---- Config completa de RNX
    private async Task<bool> CloseCs2ForConfigAsync()
    {
        if (!SystemInfo.IsRunning("cs2")) return true;
        if (!await Confirm(T("dlg.warn"), T("dlg.cs2.t"), T("vid.rnx.cs2"), T("dlg.cs2.yes"), T("dlg.cancel"))) return false;
        Sys.KillProcess("cs2");
        // Si sigue abierto, al salir pisaria lo que se escriba: no se sigue
        for (int i = 0; i < 10 && SystemInfo.IsRunning("cs2"); i++) await Task.Delay(500);
        await Task.Delay(1000);
        if (SystemInfo.IsRunning("cs2")) { ShowToast(T("vid.cs2.stillopen")); return false; }
        return true;
    }

    private async void VidRnxApply_Click(object s, RoutedEventArgs e)
    {
        if (_vidAcc is null) return;
        if (!await Confirm(T("vid.rnx.title").ToUpper(Culture), T("vid.rnx.dlg.t", _vidAcc.Name), T("vid.rnx.dlg.x"), T("vid.rnx.btn"), T("dlg.cancel"))) return;
        // Mano del arma: la config de RNX viene con la izquierda; cerrar el dialogo la deja asi
        bool left = !await Confirm(T("vid.rnx.title").ToUpper(Culture), T("vid.hand.t"), T("vid.hand.x"), T("vid.hand.right"), T("vid.hand.left"));
        if (!await CloseCs2ForConfigAsync()) return;
        try
        {
            int n = Cs2Video.ApplyRnxConfig(_vidAcc, leftHanded: left);
            Logger.Ok(T("lg.vid.rnx", _vidAcc.Name, n) + " · " + T(left ? "vid.hand.left" : "vid.hand.right"));
            SyncOthers(a => Logger.Ok(T("lg.vid.rnx", a.Name, Cs2Video.ApplyRnxConfig(a, leftHanded: left))));
            ShowToast(T("vid.rnx.toast") + SyncNote());
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    private async void VidRnxRestore_Click(object s, RoutedEventArgs e)
    {
        if (_vidAcc is null || !Cs2Video.HasConfigBackup(_vidAcc)) return;
        if (!await Confirm(T("vid.rnx.title").ToUpper(Culture), T("vid.rnx.restore.t", _vidAcc.Name), T("vid.rnx.restore.x"), T("vid.rnx.restore"), T("dlg.cancel"))) return;
        if (!await CloseCs2ForConfigAsync()) return;
        try
        {
            int n = Cs2Video.RestoreConfig(_vidAcc);
            Logger.Ok(T("lg.vid.rnxRestored", _vidAcc.Name, n));
            SyncOthers(a => { if (Cs2Video.HasConfigBackup(a)) Logger.Ok(T("lg.vid.rnxRestored", a.Name, Cs2Video.RestoreConfig(a))); });
            ShowToast(T("vid.rnx.restored") + SyncNote());
        }
        catch (Exception ex) { Logger.Error(T("lg.vid.fail", ex.Message)); ShowToast(T("lg.vid.fail", ex.Message)); }
        RenderVideo();
    }

    // ===================================================================
    //  Resoluciones personalizadas (escaladas por la grafica)
    // ===================================================================
    private bool _resChanged;

    private void RenderRes()
    {
        var gpu = CustomRes.Gpus().FirstOrDefault();
        ResCard.Visibility = Visibility.Visible;
        ResList.Children.Clear();
        ResQuick.Children.Clear();
        ResReboot.Visibility = _resChanged ? Visibility.Visible : Visibility.Collapsed;
        if (gpu is null)
        {
            ResSub.Text = T("res.nogpu");
            ResGpu.Text = "-";
            ResRestoreBtn.Visibility = Visibility.Collapsed;
            ResW.IsEnabled = ResH.IsEnabled = false;
            return;
        }
        ResSub.Text = T("res.sub", gpu.Name);
        ResGpu.Text = gpu.Name;
        ResRestoreBtn.Visibility = CustomRes.HasBackup(gpu) ? Visibility.Visible : Visibility.Collapsed;
        List<CustomRes.Res> list;
        try { list = CustomRes.Read(gpu); }
        catch (Exception ex) { ResSub.Text = T("lg.res.fail", ex.Message); return; }

        foreach (var r in list)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal };
            sp.Children.Add(new TextBlock { Text = $"{r.W} × {r.H}", VerticalAlignment = VerticalAlignment.Center, FontSize = 13 });
            var del = new Button { Style = (Style)FindResource("LinkButton"), Content = "\u2715", FontSize = 11, Margin = new Thickness(8, 0, 0, 0), ToolTip = T("res.remove"), VerticalAlignment = VerticalAlignment.Center };
            var res = r;
            del.Click += async (_, _) => await ChangeResAsync(() => CustomRes.Remove(gpu, res));
            sp.Children.Add(del);
            var chip = new Border { Child = sp, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 5, 8, 5), Margin = new Thickness(0, 0, 8, 8), BorderThickness = new Thickness(1) };
            chip.SetResourceReference(Border.BackgroundProperty, "Track");
            chip.SetResourceReference(Border.BorderBrushProperty, "Line2");
            ResList.Children.Add(chip);
        }

        foreach (var q in new[] { new CustomRes.Res(1352, 1080), new CustomRes.Res(1440, 1080), new CustomRes.Res(1280, 960), new CustomRes.Res(1024, 768) })
        {
            if (list.Contains(q)) continue;
            var b = new Button { Style = (Style)FindResource("GhostButton"), Content = $"+ {q.W}×{q.H}", Margin = new Thickness(8, 0, 0, 0) };
            var res = q;
            b.Click += async (_, _) => await ChangeResAsync(() => CustomRes.Add(gpu, res));
            ResQuick.Children.Add(b);
        }
    }

    private async Task ChangeResAsync(Action change)
    {
        try
        {
            await Task.Run(change);
            // Lo que queda anadido es lo que se recuerda (y viaja en el backup)
            _settings.CustomResKept = await Task.Run(CustomRes.AddedAll);
            _settings.Save();
            _resChanged = true;
            ShowToast(T("res.toast"));
        }
        catch (Exception ex) { Logger.Error(T("lg.res.fail", ex.Message)); ShowToast(T("lg.res.fail", ex.Message)); }
        RenderRes();
    }

    private async void ResAdd_Click(object s, RoutedEventArgs e)
    {
        var gpu = CustomRes.Gpus().FirstOrDefault();
        if (gpu is null) return;
        if (!int.TryParse(ResW.Text.Trim(), out var w) || !int.TryParse(ResH.Text.Trim(), out var h) || !CustomRes.Valid(w, h))
        {
            ShowToast(T("res.invalid", CustomRes.Min, CustomRes.Max));
            return;
        }
        ResW.Text = ResH.Text = "";
        await ChangeResAsync(() => CustomRes.Add(gpu, new CustomRes.Res(w, h)));
    }

    private async void ResRestore_Click(object s, RoutedEventArgs e)
    {
        var gpu = CustomRes.Gpus().FirstOrDefault();
        if (gpu is null) return;
        if (!await Confirm(T("res.title").ToUpper(Culture), T("res.restore.t"), T("res.restore.x"), T("res.restore"), T("dlg.cancel"))) return;
        await ChangeResAsync(() => { if (CustomRes.RestoreDefault(gpu)) Logger.Ok(T("lg.res.restored", gpu.Name)); });
    }

    private async void ResReboot_Click(object s, RoutedEventArgs e)
    {
        if (!await Confirm(T("dlg.restart.o"), T("dlg.restart.t"), T("res.reboot"), T("dlg.restart.yes"), T("dlg.restart.no"))) return;
        Logger.Info(T("lg.restart"));
        // Solo se cierra RNX si Windows acepto el reinicio (si no, el PC no se reiniciaria y la app desapareceria)
        if (await Sys.RunAsync("shutdown.exe", $"/r /t 10 /c \"{T("restart.comment")}\"", 30) == 0) App.ExitApp();
        else ShowToast(T("restart.fail"));
    }
}
