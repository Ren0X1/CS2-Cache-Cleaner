using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Juegos → Steam → Cromos: conseguir los cromos que faltan dejando los juegos "abiertos" (como Idle Master).</summary>
public partial class MainWindow
{
    private SteamCards.Account? _icAcc;
    private List<SteamCards.Badge>? _icBadges;
    private SteamCards.QrStart? _icQr;
    private bool _icScanned, _icBusy, _icLoaded, _icMulti;
    private string _icStatus = "";
    private CancellationTokenSource? _icQrCts, _icRunCts;
    private readonly Dictionary<uint, (SteamStats.Session s, DateTime since)> _icIdling = [];
    private System.Windows.Threading.DispatcherTimer? _icClock;

    private const int IcMaxGames = 30;

    private static string CardErr(Exception ex) => ex is SteamStats.SteamError { Code: "relogin" } ? T("ic.e.relogin")
        : ex is SteamStats.SteamError { Code: "qrexpired" } ? T("ic.e.qr")
        : ex is System.Net.Http.HttpRequestException or TaskCanceledException ? T("ic.e.net")
        : SteamErr(ex);

    private async Task LoadSteamCardsAsync()
    {
        if (!_icLoaded)
        {
            _icLoaded = true;
            _icAcc = SteamCards.Load();
            if (_icAcc is not null) { await RefreshBadgesAsync(); return; }
        }
        RenderSteamCards();
    }

    private async Task RefreshBadgesAsync()
    {
        if (_icAcc is null || _icBusy) return;
        _icBusy = true;
        if (_icRunCts is null) _icStatus = T("ic.reading");
        RenderSteamCards();
        try
        {
            _icBadges = await SteamCards.BadgesAsync(_icAcc, CancellationToken.None);
            if (_icRunCts is null) _icStatus = "";
        }
        catch (Exception ex)
        {
            _icStatus = CardErr(ex);
            Logger.Warn(T("lg.ic.fail", ex.Message));
            if (ex is SteamStats.SteamError { Code: "relogin" }) { SteamCards.Logout(); _icAcc = null; }
        }
        finally { _icBusy = false; }
        RenderSteamCards();
    }

    private static ImageSource QrImage(bool[,] m)
    {
        int n = m.GetLength(0), quiet = 4, scale = 6, size = (n + quiet * 2) * scale;
        var px = new byte[size * size];
        for (int i = 0; i < px.Length; i++) px[i] = 255;
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                if (m[y, x])
                    for (int dy = 0; dy < scale; dy++)
                        for (int dx = 0; dx < scale; dx++) px[((y + quiet) * scale + dy) * size + (x + quiet) * scale + dx] = 0;
        var bmp = BitmapSource.Create(size, size, 96, 96, PixelFormats.Gray8, null, px, size);
        bmp.Freeze();
        return bmp;
    }

    private async Task StartQrAsync()
    {
        _icQrCts?.Cancel();
        _icQrCts = new CancellationTokenSource();
        var ct = _icQrCts.Token;
        _icScanned = false;
        _icStatus = "";
        try
        {
            _icQr = await SteamCards.BeginQrAsync(ct);
            RenderSteamCards();
            var until = DateTime.UtcNow.AddMinutes(10);
            while (!ct.IsCancellationRequested && DateTime.UtcNow < until)
            {
                await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(_icQr.Interval, 1, 10)), ct);
                var (acc, renewed, scanned) = await SteamCards.PollQrAsync(_icQr, ct);
                if (acc is not null)
                {
                    _icAcc = acc;
                    _icQr = null;
                    Logger.Info(T("lg.ic.login", acc.Name));
                    ShowToast(T("ic.loggedin", acc.Name));
                    await RefreshBadgesAsync();
                    return;
                }
                if (renewed is not null) _icQr = renewed;
                if (scanned != _icScanned || renewed is not null) { _icScanned = scanned; RenderSteamCards(); }
            }
            if (!ct.IsCancellationRequested) { _icQr = null; _icStatus = T("ic.e.qr"); }
        }
        catch (OperationCanceledException) { return; }
        catch (Exception ex) { _icQr = null; _icStatus = CardErr(ex); Logger.Warn(T("lg.ic.fail", ex.Message)); }
        RenderSteamCards();
    }

    private void RenderSteamCards()
    {
        SteamCardsHost.Children.Clear();
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        card.Child = sp;
        SteamCardsHost.Children.Add(card);
        var actions = new WrapPanel();
        Button Btn(string text, bool primary, Func<Task> act, bool enabled = true)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = enabled };
            b.Click += async (_, _) => await act();
            actions.Children.Add(b);
            return b;
        }

        // ---- Sin sesion: QR
        if (_icAcc is null)
        {
            sp.Children.Add(new TextBlock { Text = T("ic.login"), Style = (Style)FindResource("H2") });
            sp.Children.Add(new TextBlock { Text = T("ic.login.sub"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap });
            if (_icStatus.Length > 0) sp.Children.Add(Note(_icStatus, "Warn"));
            if (_icQr is not null)
            {
                var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 14) };
                var frame = new Border { CornerRadius = new CornerRadius(8), Background = Brushes.White, Padding = new Thickness(4), Width = 212, Height = 212 };
                try { frame.Child = new Image { Source = QrImage(QrCode.Encode(_icQr.Url)), Stretch = Stretch.Uniform }; } catch (Exception ex) { Logger.Warn("QR: " + ex.Message); }
                RenderOptions.SetBitmapScalingMode(frame, BitmapScalingMode.NearestNeighbor);
                row.Children.Add(frame);
                var steps = new StackPanel { Margin = new Thickness(20, 4, 0, 0), MaxWidth = 380 };
                foreach (var k in new[] { "ic.qr.1", "ic.qr.2", "ic.qr.3" })
                {
                    var t = new TextBlock { Text = T(k), FontSize = 13, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
                    t.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                    steps.Children.Add(t);
                }
                steps.Children.Add(Note(_icScanned ? T("ic.qr.scanned") : T("ic.qr.wait"), "Accent"));
                row.Children.Add(steps);
                sp.Children.Add(row);
                Btn(T("dlg.cancel"), false, () => { _icQrCts?.Cancel(); _icQr = null; RenderSteamCards(); return Task.CompletedTask; });
            }
            else Btn(T("ic.b.qr"), true, StartQrAsync);
            sp.Children.Add(actions);
            return;
        }

        // ---- Con sesion
        int pending = _icBadges?.Count(b => b.Drops > 0) ?? 0, drops = _icBadges?.Sum(b => b.Drops) ?? 0;
        var head = new DockPanel();
        var acct = new TextBlock { Text = T("ic.account", _icAcc.Name.Length > 0 ? _icAcc.Name : _icAcc.SteamId.ToString()), Style = (Style)FindResource("Sub"), VerticalAlignment = VerticalAlignment.Top };
        DockPanel.SetDock(acct, Dock.Right);
        head.Children.Add(acct);
        head.Children.Add(new TextBlock { Text = _icBadges is null ? T("ic.title") : T("ic.summary", drops, pending), Style = (Style)FindResource("H2"), TextWrapping = TextWrapping.Wrap });
        sp.Children.Add(head);
        sp.Children.Add(new TextBlock { Text = T("ic.how"), Style = (Style)FindResource("Sub"), Margin = new Thickness(0, 4, 0, 14), TextWrapping = TextWrapping.Wrap });
        if (_icStatus.Length > 0) sp.Children.Add(Note(_icStatus, _icRunCts is not null || _icBusy ? "Accent" : "Muted"));
        if (_icBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 0, 0, 12) });

        // Modo
        if (_icRunCts is null && pending > 0)
        {
            var modes = new WrapPanel { Margin = new Thickness(0, 0, 0, 10) };
            void Chip(bool multi, string label)
            {
                var rb = new RadioButton { Style = (Style)FindResource("Chip"), Content = label, GroupName = "icmode", IsChecked = multi == _icMulti };
                rb.Click += (_, _) => { _icMulti = multi; RenderSteamCards(); };
                modes.Children.Add(rb);
            }
            Chip(false, T("ic.mode.one"));
            Chip(true, T("ic.mode.multi", IcMaxGames));
            sp.Children.Add(modes);
            sp.Children.Add(Note(_icMulti ? T("ic.mode.multi.sub") : T("ic.mode.one.sub"), "Muted"));
        }

        if (_icRunCts is not null) Btn(T("ic.b.stop"), true, () => { StopIdle(); return Task.CompletedTask; });
        else if (pending > 0) Btn(T("ic.b.start"), true, () => { _ = RunIdleAsync(); return Task.CompletedTask; }, !_icBusy);
        Btn(T("ic.b.refresh"), false, RefreshBadgesAsync, !_icBusy);
        Btn(T("ic.b.logout"), false, async () =>
        {
            if (!await Confirm("STEAM", T("ic.logout.t"), T("ic.logout.x"), T("ic.b.logout"), T("dlg.cancel"))) return;
            StopIdle();
            SteamCards.Logout();
            Logger.Info(T("lg.ic.logout"));
            _icAcc = null; _icBadges = null; _icStatus = "";
            RenderSteamCards();
        }, !_icBusy);
        sp.Children.Add(actions);

        // ---- Jugando ahora
        if (_icIdling.Count > 0)
        {
            SteamCardsHost.Children.Add(new TextBlock { Text = T("ic.idling", _icIdling.Count), Style = (Style)FindResource("Overline"), Margin = new Thickness(0, 22, 0, 8) });
            foreach (var (app, (_, since)) in _icIdling)
            {
                var b = _icBadges?.FirstOrDefault(x => x.AppId == app);
                SteamCardsHost.Children.Add(IcRow(app, b?.Name ?? app.ToString(), b?.Drops ?? 0, b?.Hours ?? 0, DateTime.Now - since));
            }
        }

        // ---- Lista
        if (_icBadges is null) return;
        var rest = _icBadges.Where(b => b.Drops > 0 && !_icIdling.ContainsKey(b.AppId)).ToList();
        SteamCardsHost.Children.Add(new TextBlock { Text = T("ic.list", rest.Count), Style = (Style)FindResource("Overline"), Margin = new Thickness(0, 22, 0, 8) });
        if (rest.Count == 0) SteamCardsHost.Children.Add(Note(pending == 0 ? T("ic.none") : T("ic.allidling"), "Muted"));
        foreach (var b in rest.Take(200)) SteamCardsHost.Children.Add(IcRow(b.AppId, b.Name, b.Drops, b.Hours, null));
    }

    private Border IcRow(uint app, string name, int drops, double hours, TimeSpan? idle)
    {
        var row = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 12, 8), Margin = new Thickness(0, 0, 0, 6), BorderThickness = new Thickness(1) };
        row.SetResourceReference(Border.BackgroundProperty, "Scope");
        row.SetResourceReference(Border.BorderBrushProperty, idle is null ? "Edge" : "Accent");
        var dp = new DockPanel();
        var pic = new Border { Width = 120, Height = 45, CornerRadius = new CornerRadius(4), ClipToBounds = true, Margin = new Thickness(0, 0, 12, 0) };
        pic.SetResourceReference(Border.BackgroundProperty, "Line2");
        if (SaImage($"https://shared.cloudflare.steamstatic.com/store_item_assets/steam/apps/{app}/capsule_231x87.jpg", 240) is { } img) pic.Child = new Image { Source = img, Stretch = Stretch.UniformToFill };
        DockPanel.SetDock(pic, Dock.Left);
        dp.Children.Add(pic);
        var right = new TextBlock { Text = T("ic.drops", drops), FontSize = 13, FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        right.SetResourceReference(TextBlock.ForegroundProperty, idle is null ? "Ink" : "Accent");
        DockPanel.SetDock(right, Dock.Right);
        dp.Children.Add(right);
        var txt = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var n = new TextBlock { Text = name, FontSize = 13.5, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        n.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
        txt.Children.Add(n);
        var meta = T("ic.hours", hours.ToString("0.#")) + (idle is { } t ? " · " + T("ic.idletime", $"{(int)t.TotalHours}:{t.Minutes:00}") : "");
        txt.Children.Add(new TextBlock { Text = meta, Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 2, 0, 0) });
        dp.Children.Add(txt);
        row.Child = dp;
        return row;
    }

    private void IdleStart(uint app)
    {
        if (_icIdling.ContainsKey(app)) return;
        try { _icIdling[app] = (SteamStats.Session.Open(app), DateTime.Now); }
        catch (Exception ex) { Logger.Warn(T("lg.ic.fail", ex.Message)); }
    }

    private void IdleStop(uint app)
    {
        if (_icIdling.Remove(app, out var v)) v.s.Dispose();
    }

    private void StopIdle()
    {
        _icRunCts?.Cancel();
        _icRunCts = null;
        foreach (var app in _icIdling.Keys.ToList()) IdleStop(app);
        _icClock?.Stop();
        _icStatus = "";
        if (IsLoaded) RenderSteamCards();
    }

    /// <summary>Bucle de farmeo: abre juegos con cromos pendientes y cada pocos minutos mira cuantos quedan.</summary>
    private async Task RunIdleAsync()
    {
        if (_icAcc is null || _icRunCts is not null) return;
        _icRunCts = new CancellationTokenSource();
        var ct = _icRunCts.Token;
        bool multi = _icMulti;
        Logger.Info(T("lg.ic.start", multi ? T("ic.mode.multi", IcMaxGames) : T("ic.mode.one")));
        _icClock ??= new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(30) };
        _icClock.Tick -= IcClockTick;
        _icClock.Tick += IcClockTick;
        _icClock.Start();
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var todo = (_icBadges ?? []).Where(b => b.Drops > 0).ToList();
                if (todo.Count == 0) break;
                foreach (var app in _icIdling.Keys.Where(a => !todo.Any(b => b.AppId == a)).ToList()) IdleStop(app);
                foreach (var b in todo.Take(multi ? IcMaxGames : 1)) IdleStart(b.AppId);
                _icStatus = T("ic.running", todo.Sum(b => b.Drops), DateTime.Now.AddMinutes(multi ? 10 : 5).ToString("t"));
                RenderSteamCards();
                await Task.Delay(TimeSpan.FromMinutes(multi ? 10 : 5), ct);
                try { _icBadges = await SteamCards.BadgesAsync(_icAcc, ct); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    Logger.Warn(T("lg.ic.fail", ex.Message));
                    if (ex is SteamStats.SteamError { Code: "relogin" }) { _icStatus = T("ic.e.relogin"); break; }
                }
            }
            if (!ct.IsCancellationRequested && (_icBadges ?? []).All(b => b.Drops == 0))
            {
                Logger.Info(T("lg.ic.done"));
                ShowToast(T("ic.done"));
            }
        }
        catch (OperationCanceledException) { }
        if (_icRunCts?.Token == ct)
        {
            string keep = _icStatus.StartsWith(T("ic.e.relogin")) ? _icStatus : "";
            StopIdle();
            _icStatus = keep;
            RenderSteamCards();
        }
    }

    private void IcClockTick(object? s, EventArgs e)
    {
        if (PageSteamCards.Visibility == Visibility.Visible && _icIdling.Count > 0) RenderSteamCards();
    }
}
