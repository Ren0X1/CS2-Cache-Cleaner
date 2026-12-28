using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>
/// Administracion (5.8.0): usuarios, invitaciones, avisos, P2P, logs, historial y ajustes. Solo se ve con la sesion de
/// admin abierta y cada accion la vuelve a comprobar el servidor: tocar la app o el registro no da permisos.
/// Tambien aqui: el aviso para todos, la version minima y, en Ajustes, entrar como admin y enviar el log.
/// </summary>
public partial class MainWindow
{
    private JsonElement _adm;
    private string _admTab = "users";
    private string _admFilter = "all", _admSearch = "";
    private string? _admLogUser;
    private bool _admBusy;
    private bool _forcedUpdate;

    // ================================================================== estado del servidor en la ventana

    /// <summary>Aplica lo ultimo que dijo el servidor: boton Admin, aviso y version minima.</summary>
    private void ApplyOnline()
    {
        var s = Online.Last;
        bool admin = s?.Admin == true;
        RailAdmin.Visibility = admin ? Visibility.Visible : Visibility.Collapsed;
        if (!admin && PageAdmin.Visibility == Visibility.Visible) NavHome.IsChecked = true;

        if (s?.Notice is { } n && n.Id != _settings.NoticeHidden)
        {
            NoticeText.Text = n.Text;
            NoticeIcon.Text = n.Important ? "\uE7BA" : "\uE946";
            NoticeIcon.SetResourceReference(TextBlock.ForegroundProperty, n.Important ? "Warn" : "Accent");
            if (NoticeBar.Visibility != Visibility.Visible) { NoticeBar.Visibility = Visibility.Visible; Motion.SlideIn(NoticeBar, 0, -10, 260); }
        }
        else NoticeBar.Visibility = Visibility.Collapsed;

        if (s is not null && Online.BelowMinimum(s) && !_forcedUpdate)
        {
            _forcedUpdate = true;
            Logger.Info("UPDATE: this version is below the minimum set by the admin (" + s.MinVersion + ")");
            _ = ForceUpdateAsync();
        }
        if (!SnapMode && Settings_IsOpen()) RenderAdminSettings();
    }

    private bool Settings_IsOpen() => PageSettings.Visibility == Visibility.Visible;

    private void NoticeClose_Click(object s, RoutedEventArgs e)
    {
        if (Online.Last?.Notice is { } n) { _settings.NoticeHidden = n.Id; _settings.Save(); }
        NoticeBar.Visibility = Visibility.Collapsed;
    }

    /// <summary>Version por debajo de la minima: el panel de actualizar sin "Ahora no".</summary>
    private async Task ForceUpdateAsync()
    {
        for (int i = 0; i < 3 && _update is null; i++)
        {
            try { using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(20)); _update = await Updater.CheckAsync(Online.Beta(_settings), cts.Token); }
            catch (Exception ex) { Logger.Detail("UPDATE: " + ex.Message); await Task.Delay(5000); }
        }
        if (_update is null) return;
        await ShowUpdateNoticeAsync(_update);
        UpdateOpen_Click(this, new RoutedEventArgs());
        UpdateLaterBtn.Visibility = Visibility.Collapsed;
        UpdStatus(T("upd.forced", Online.Last?.MinVersion ?? ""), "Warn");
    }

    // ================================================================== Ajustes: entrar como admin y soporte

    private void RenderAdminSettings()
    {
        var s = Online.Last;
        SetAdminState.Text = s is null ? T("adm.set.offline") : s.Admin ? T("adm.set.on") : s.CanAdmin ? T("adm.set.can") : T("adm.set.off");
        SetAdminBtn.Content = T(s?.Admin == true ? "adm.set.logout" : "adm.set.login");
        SetAdminBtn.IsEnabled = s is not null;
    }

    private async void SetAdmin_Click(object sender, RoutedEventArgs e)
    {
        var s = Online.Last;
        if (s is null) return;
        SetAdminBtn.IsEnabled = false;
        try
        {
            Online.Result r;
            if (s.Admin) r = await Online.AdminSessionAsync(false);
            else if (s.CanAdmin) r = await Online.AdminSessionAsync(true);
            else
            {
                var code = await AskTextAsync(T("adm.login.title"), T("adm.login.text"), 6, digitsOnly: true);
                if (code is null) return;
                r = await Online.AdminLoginAsync(code);
            }
            ShowToast(r switch
            {
                Online.Result.Ok => T(Online.Last?.Admin == true ? "adm.login.ok" : "adm.logout.ok"),
                Online.Result.Wrong => T("act.wrong"),
                Online.Result.TooMany => T("act.rate"),
                Online.Result.Offline => T("act.offline"),
                _ => T("act.server"),
            });
            if (r == Online.Result.Ok) Logger.Info(Online.Last?.Admin == true ? "ADMIN: session opened" : "ADMIN: session closed");
        }
        finally { ApplyOnline(); RenderAdminSettings(); }
    }

    private async void SendLog_Click(object sender, RoutedEventArgs e)
    {
        var msg = await AskTextAsync(T("adm.sendlog.title"), T("adm.sendlog.text"), 500, allowEmpty: true);
        if (msg is null) return;
        SendLogBtn.IsEnabled = false;
        try
        {
            var body = Logger.ReadAll();
            if (body.Length > 900_000) body = body[^900_000..];
            var r = await Online.SendLogAsync(msg, body);
            ShowToast(r switch
            {
                Online.Result.Ok => T("adm.sendlog.ok"),
                Online.Result.TooMany => T("adm.sendlog.rate"),
                Online.Result.Offline => T("act.offline"),
                _ => T("act.server"),
            });
            if (r == Online.Result.Ok) Logger.Info("SUPPORT: log sent to the admin");
        }
        finally { SendLogBtn.IsEnabled = true; }
    }

    /// <summary>Pide un texto en el dialogo de la ventana. null si se cancela.</summary>
    private async Task<string?> AskTextAsync(string title, string text, int max, bool digitsOnly = false, bool allowEmpty = false)
    {
        var box = new TextBox { MaxLength = max, FontSize = digitsOnly ? 22 : 14, Margin = new Thickness(0, 14, 0, 0), Height = digitsOnly ? 48 : double.NaN, MinHeight = digitsOnly ? 0 : 70,
                                TextWrapping = digitsOnly ? TextWrapping.NoWrap : TextWrapping.Wrap, AcceptsReturn = !digitsOnly, VerticalContentAlignment = digitsOnly ? VerticalAlignment.Center : VerticalAlignment.Top,
                                HorizontalContentAlignment = digitsOnly ? HorizontalAlignment.Center : HorizontalAlignment.Left };
        if (digitsOnly) box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        else
        {
            // Texto libre: con margen dentro, y si es largo crece hasta un tope y luego se desplaza (no se sale del cuadro)
            box.Padding = new Thickness(8, 6, 8, 6);
            box.MaxHeight = 150;
            box.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        }
        DialogExtra.Children.Clear();
        DialogExtra.Children.Add(box);
        if (!digitsOnly)
        {
            var count = Txt($"0 / {max}", 11.5, "Faint");
            count.HorizontalAlignment = HorizontalAlignment.Right;
            count.Margin = new Thickness(0, 4, 0, 0);
            box.TextChanged += (_, _) => count.Text = $"{box.Text.Length} / {max}";
            DialogExtra.Children.Add(count);
        }
        _ = Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Input, () => box.Focus());
        bool ok = await Confirm(T("nav.admin"), title, text, T("adm.ok"), T("dlg.cancel"));
        DialogExtra.Children.Clear();
        var v = box.Text.Trim();
        if (!ok || (!allowEmpty && v.Length == 0) || (digitsOnly && v.Length != max)) return null;
        return v;
    }

    /// <summary>Panel de ejemplo para las capturas (--snap admin-*): datos inventados, nada del servidor.</summary>
    private static JsonElement AdminDemo()
    {
        string D(double days) => DateTime.UtcNow.AddDays(days).ToString("o");
        var o = new
        {
            ok = true, me = 1,
            users = new object[]
            {
                new { id = 1, name = "Ren0X1", pc = "Windows 11 · RTX 3060", version = "5.8.0", activated = D(-75), seen = D(0), active = true, reason = (string?)null, admin = true, beta = false, no_p2p = false },
                new { id = 2, name = "mario_cs", pc = "Windows 11 · RX 7800 XT", version = "5.8.0", activated = D(-54), seen = D(-0.09), active = true, reason = (string?)null, admin = false, beta = true, no_p2p = false },
                new { id = 3, name = "lucia.g", pc = "Windows 10 · GTX 1660", version = "5.7.6", activated = D(-41), seen = D(-3), active = true, reason = (string?)null, admin = false, beta = false, no_p2p = false },
                new { id = 4, name = "pakete99", pc = "Windows 11 ARM64 · Adreno", version = "5.8.0", activated = D(-6), seen = D(-1), active = true, reason = (string?)null, admin = false, beta = false, no_p2p = false },
                new { id = 5, name = "xXsniperXx", pc = "Windows 11 · RTX 4070", version = "5.7.9", activated = D(-25), seen = D(-9), active = false, reason = (string?)"admin", admin = false, beta = false, no_p2p = true },
            },
            invites = new object[]
            {
                new { id = 4, code = "M3XC7KLA", note = "equipo del torneo", created = D(-1), expires = D(29), used_by = (string?)"lucia.g", used = (string?)D(-0.5), revoked = false, uses = 2, max_uses = 5, names = new[] { "mario_cs", "lucia.g" } },
                new { id = 3, code = "K7Q4M2XP", note = "primo de mario", created = D(0), expires = D(7), used_by = (string?)null, used = (string?)null, revoked = false, uses = 0, max_uses = 1, names = (string[]?)null },
                new { id = 2, code = "B9TR4HWN", note = (string?)null, created = D(-8), expires = D(-1), used_by = (string?)"pakete99", used = (string?)D(-6), revoked = false, uses = 1, max_uses = 1, names = (string[]?)new[] { "pakete99" } },
                new { id = 1, code = "Z2LL8QCE", note = (string?)null, created = D(-15), expires = D(-8), used_by = (string?)null, used = (string?)null, revoked = false, uses = 0, max_uses = 1, names = (string[]?)null },
            },
            notice = new { id = 1, text = "Esta noche hay mantenimiento del P2P de 23:00 a 00:00.", level = "info", created = D(-0.2), expires = (string?)D(0.8), until = "5.8.6" },
            rooms = new object[]
            {
                new { id = "00000000-0000-0000-0000-000000000003", num = 3, name = "Mix viernes", owner = "mario_cs", expires = D(0.21), members = new[] { "mario_cs", "lucia.g", "pakete99" } },
                new { id = "00000000-0000-0000-0000-000000000007", num = 7, name = "retake", owner = "lucia.g", expires = D(0.92), members = new[] { "lucia.g" } },
            },
            logs = new object[]
            {
                new { id = 2, user = "lucia.g", message = "no me instala el driver de nvidia", version = "5.7.6", at = D(-0.04), seen = false, size = 48211 },
                new { id = 1, user = "mario_cs", message = (string?)null, version = "5.8.0", at = D(-1), seen = true, size = 30117 },
            },
            audit = new object[]
            {
                new { at = D(-0.01), admin = "Ren0X1", action = "invite_create", target = (string?)"K7Q4M2XP (7)" },
                new { at = D(-0.2), admin = "Ren0X1", action = "notice_set", target = (string?)"Esta noche hay mantenimiento del P2P de 23:00 a 00:00." },
                new { at = D(-16), admin = "Ren0X1", action = "active:off", target = (string?)"xXsniperXx" },
                new { at = D(-16.001), admin = "Ren0X1", action = "p2p:off", target = (string?)"xXsniperXx" },
                new { at = D(-18), admin = "Ren0X1", action = "beta:on", target = (string?)"mario_cs" },
                new { at = D(-75), admin = "Ren0X1", action = "admin_login", target = (string?)null },
            },
            pending = new object[]
            {
                new { id = 9, name = "nacho_rnx", created = D(-210), seen = D(-12), version = "5.7.2" },
                new { id = 8, name = "", created = D(-160), seen = D(-40), version = "5.6.8" },
                new { id = 7, name = "elcapi", created = D(-300), seen = D(-95), version = "5.5.1" },
            },
            config = new { min_version = "", offline_days = "21" },
        };
        return JsonDocument.Parse(JsonSerializer.Serialize(o)).RootElement.Clone();
    }

    // ================================================================== panel

    private static readonly string[] AdmTabs = ["users", "invites", "notice", "p2p", "logs", "audit", "config"];

    private async Task LoadAdminAsync(string tab, bool fetch = true)
    {
        _admTab = tab;
        AdmTitle.Text = T("adm." + tab + ".title");
        AdmSub.Text = T("adm." + tab + ".sub");
        AdmActions.Children.Clear();
        if (tab is "users" or "p2p" or "logs" or "audit") AdmActions.Children.Add(AdmButton(T("sv.refresh"), () => _ = LoadAdminAsync(_admTab)));
        if (tab == "invites") AdmActions.Children.Add(AdmButton(T("adm.inv.new"), CreateInvite, primary: true));
        if (fetch && !SnapMode)
        {
            AdmState.Visibility = Visibility.Visible;
            AdmState.Text = T("adm.loading");
            var (r, data) = await Online.AdminAsync("rnx_admin_overview", []);
            if (_admTab != tab) return;
            if (r != Online.Result.Ok)
            {
                AdmBody.Children.Clear();
                AdmState.Text = r == Online.Result.Offline ? T("act.offline") : T("adm.denied");
                if (r is not Online.Result.Offline) _ = App.CheckOnlineAsync().ContinueWith(_ => Dispatcher.Invoke(ApplyOnline));
                return;
            }
            _adm = data;
        }
        AdmState.Visibility = Visibility.Collapsed;
        RenderAdmin();
    }

    private void RenderAdmin()
    {
        AdmBody.Children.Clear();
        if (_adm.ValueKind != JsonValueKind.Object) return;
        switch (_admTab)
        {
            case "users": RenderAdmUsers(); break;
            case "invites": RenderAdmInvites(); break;
            case "notice": RenderAdmNotice(); break;
            case "p2p": RenderAdmP2P(); break;
            case "logs": RenderAdmLogs(); break;
            case "audit": RenderAdmAudit(); break;
            case "config": RenderAdmConfig(); break;
        }
    }

    /// <summary>Accion del panel: llama, avisa del resultado y vuelve a cargar la pestana.</summary>
    private async Task AdmDo(string function, Dictionary<string, object?> args, string? okMsg = null)
    {
        if (_admBusy) return;
        _admBusy = true;
        try
        {
            var (r, _) = await Online.AdminAsync(function, args);
            ShowToast(r switch
            {
                Online.Result.Ok => okMsg ?? T("adm.done"),
                Online.Result.Self => T("adm.self"),
                Online.Result.Offline => T("act.offline"),
                _ => T("adm.denied"),
            });
        }
        finally { _admBusy = false; }
        await LoadAdminAsync(_admTab);
    }

    // ------------------------------------------------------------------ piezas

    private static string? Str(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    private static bool Bool(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
    private static long Num(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Number ? v.GetInt64() : 0;
    private static DateTime? Date(JsonElement e, string n) => Str(e, n) is { } s && DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d.ToLocalTime() : null;
    private static IEnumerable<JsonElement> Arr(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.Array ? v.EnumerateArray() : [];

    private Button AdmButton(string text, Action click, bool primary = false, bool danger = false, bool small = false)
    {
        var b = new Button { Content = text, Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        if (small) { b.Height = 30; b.Padding = new Thickness(12, 0, 12, 0); b.FontSize = 12.5; }
        if (danger) b.SetResourceReference(ForegroundProperty, "Error");
        b.Click += (_, _) => { if (!_admBusy) click(); };
        return b;
    }

    /// <summary>Botones segmentados (como Normal / Beta en Ajustes) en lugar de un desplegable.</summary>
    /// <summary>Lista de versiones para la version minima: ninguna y de la mas nueva a la 5.8.0.</summary>
    internal static List<string> MinVersionChoices(IEnumerable<Version> known, Version current, string curMin)
    {
        var first = new Version(5, 8, 0);
        var vs = known.Append(new Version(current.Major, current.Minor, Math.Max(0, current.Build)))
                      .Where(v => v >= first).Distinct().OrderByDescending(v => v).Select(v => v.ToString(3)).ToList();
        if (curMin.Length > 0 && !vs.Contains(curMin)) vs.Add(curMin);
        return ["", .. vs];
    }

    private FrameworkElement MinVersionPicker(string curMin) =>
        VersionPicker(MinVersionChoices(Changelog.KnownVersions(), Updater.Current.Number, curMin), curMin, T("adm.cfg.min"),
                      v => { if (v != curMin) _ = AdmDo("rnx_admin_config", new() { ["p_key"] = "min_version", ["p_value"] = v }); },
                      v => v.Length == 0 ? T("adm.cfg.none") : v);

    /// <summary>"Hasta la version": todas (ninguna), la proxima que se publique y las publicadas desde la 5.8.0.</summary>
    internal static List<string> NoticeUntilChoices(IEnumerable<Version> known, Version current)
    {
        var first = new Version(5, 8, 1);
        var cur = new Version(current.Major, current.Minor, Math.Max(0, current.Build));
        var next = new Version(cur.Major, cur.Minor, cur.Build + 1);
        var vs = known.Append(cur).Append(next).Where(v => v >= first).Distinct().OrderByDescending(v => v).Select(v => v.ToString(3)).ToList();
        return ["", .. vs];
    }

    /// <summary>Desplegable de versiones: un boton con la elegida y una flecha que abre la lista.</summary>
    private FrameworkElement VersionPicker(List<string> versions, string current, string name, Action<string> picked, Func<string, string> label)
    {
        var b = new Button { Style = (Style)FindResource("GhostButton"), Height = 36, MinWidth = 150, HorizontalContentAlignment = HorizontalAlignment.Stretch, Padding = new Thickness(12, 0, 10, 0) };
        var dp = new DockPanel();
        var arrow = new TextBlock { Text = "\uE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        DockPanel.SetDock(arrow, Dock.Right);
        dp.Children.Add(arrow);
        var text = new TextBlock { Text = label(current), VerticalAlignment = VerticalAlignment.Center };
        dp.Children.Add(text);
        b.Content = dp;
        System.Windows.Automation.AutomationProperties.SetName(b, name + ": " + label(current));
        var menu = new ContextMenu { MaxHeight = 320 };
        foreach (var v in versions)
        {
            var mi = new MenuItem { Header = label(v), IsCheckable = true, IsChecked = v == current };
            mi.Click += (_, _) =>
            {
                foreach (var o in menu.Items.OfType<MenuItem>()) o.IsChecked = o == mi;
                text.Text = label(v);
                System.Windows.Automation.AutomationProperties.SetName(b, name + ": " + label(v));
                picked(v);
            };
            menu.Items.Add(mi);
        }
        b.Click += (_, _) => { menu.PlacementTarget = b; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true; };
        return b;
    }

    // ------------------------------------------------------------------ Usuarios sin migrar

    private bool _admPendingOpen;

    /// <summary>
    /// Debajo de los usuarios, plegado: las cuentas de antes de la 5.8.0 que aun no han abierto una version nueva.
    /// Se registran solas la primera vez que lo hacen (con la prueba de que estaban activadas).
    /// </summary>
    private void RenderAdmPending()
    {
        var pending = Arr(_adm, "pending").ToList();
        if (pending.Count == 0) return;
        var head = new Button { Style = (Style)FindResource("GhostButton"), Height = 36, Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
                                Padding = new Thickness(12, 0, 12, 0) };
        var hp = new StackPanel { Orientation = Orientation.Horizontal };
        var arrow = new TextBlock { Text = _admPendingOpen ? "\uE70E" : "\uE70D", FontFamily = new FontFamily("Segoe Fluent Icons, Segoe MDL2 Assets"), FontSize = 11, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 10, 0) };
        hp.Children.Add(arrow);
        hp.Children.Add(new TextBlock { Text = T("adm.pending", pending.Count), VerticalAlignment = VerticalAlignment.Center });
        head.Content = hp;
        AdmBody.Children.Add(head);
        var body = new StackPanel { Visibility = _admPendingOpen ? Visibility.Visible : Visibility.Collapsed };
        var rows = pending.Select(u => new UIElement[]
        {
            Txt(Str(u, "name") is { Length: > 0 } nm ? nm : T("adm.pending.noname"), bold: true),
            Txt(Str(u, "version") is { Length: > 0 } v ? v : "-", 13),
            Txt(Date(u, "created")?.ToString("d", Culture) ?? "-", 13, "Muted"),
            Txt(Date(u, "seen") is { } s ? Ago(s) : "-", 13),
        }).ToList();
        body.Children.Add(AdmCard(Table([Star(1.4), Px(80), Px(110), Px(130)], [T("adm.c.user"), T("adm.c.ver"), T("adm.pending.created"), T("adm.c.seen")], rows),
                                  new Thickness(16, 8, 16, 8)));
        body.Children.Add(Txt(T("adm.pending.x"), 12.5, "Faint", wrap: true));
        AdmBody.Children.Add(body);
        head.Click += (_, _) =>
        {
            _admPendingOpen = !_admPendingOpen;
            body.Visibility = _admPendingOpen ? Visibility.Visible : Visibility.Collapsed;
            arrow.Text = _admPendingOpen ? "\uE70E" : "\uE70D";
        };
    }

    /// <summary>
    /// Opciones rapidas y "Otro" con una casilla para escribir un numero (de min a max). picked recibe el valor elegido;
    /// con apply = true, "Otro" pide pulsar Aplicar (para lo que se guarda al momento), si no, vale con escribirlo.
    /// </summary>
    private FrameworkElement SegNumber(int[] quick, Func<int, string> label, int current, int min, int max, Action<int> picked, bool apply)
    {
        var sp = new StackPanel();
        int sel = Array.IndexOf(quick, current);
        bool other = sel < 0;
        var custom = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Right,
                                      Visibility = other ? Visibility.Visible : Visibility.Collapsed };
        var box = new TextBox { Width = 70, Height = 32, MaxLength = 3, Padding = new Thickness(8, 0, 8, 0), VerticalContentAlignment = VerticalAlignment.Center, Text = other ? current.ToString() : "" };
        box.PreviewTextInput += (_, e) => e.Handled = !e.Text.All(char.IsDigit);
        System.Windows.Automation.AutomationProperties.SetName(box, T("adm.custom.n", min, max));
        var hint = Txt(T("adm.custom.n", min, max), 12.5, "Muted");
        hint.Margin = new Thickness(0, 0, 8, 0);
        hint.VerticalAlignment = VerticalAlignment.Center;
        custom.Children.Add(hint);
        custom.Children.Add(box);
        bool Read(out int v) => int.TryParse(box.Text, out v) && v >= min && v <= max;
        if (apply)
        {
            var ok = AdmButton(T("dl.lim.apply"), () => { if (Read(out var v)) picked(v); else ShowToast(T("adm.custom.bad", min, max)); }, small: true);
            ok.Margin = new Thickness(8, 0, 0, 0);
            custom.Children.Add(ok);
        }
        else box.TextChanged += (_, _) => { if (Read(out var v)) picked(v); };
        var seg = Seg([.. quick.Select(label), T("dl.lim.other")], other ? quick.Length : sel, i =>
        {
            custom.Visibility = i == quick.Length ? Visibility.Visible : Visibility.Collapsed;
            if (i == quick.Length) { box.Focus(); box.SelectAll(); if (!apply && Read(out var v)) picked(v); return; }
            picked(quick[i]);
        });
        seg.HorizontalAlignment = HorizontalAlignment.Right;
        sp.Children.Add(seg);
        sp.Children.Add(custom);
        return sp;
    }

    private Border Seg(IReadOnlyList<string> labels, int selected, Action<int> changed)
    {
        var sp = new StackPanel { Orientation = Orientation.Horizontal };
        var group = "adm" + Guid.NewGuid().ToString("N");
        for (int i = 0; i < labels.Count; i++)
        {
            var rb = new RadioButton { Style = (Style)FindResource("SegItem"), Content = labels[i], IsChecked = i == selected, GroupName = group };
            int k = i;
            rb.Checked += (_, _) => changed(k);
            sp.Children.Add(rb);
        }
        return new Border { Style = (Style)FindResource("SegBox"), Child = sp, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center };
    }

    /// <summary>Caja de texto con el texto de ayuda dentro mientras esta vacia.</summary>
    private static Grid HintBox(TextBox box, string hint)
    {
        var g = new Grid();
        var h = new TextBlock { Text = hint, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0), FontSize = 13.5 };
        h.SetResourceReference(TextBlock.ForegroundProperty, "Faint");
        void Sync() => h.Visibility = box.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        box.TextChanged += (_, _) => Sync();
        Sync();
        g.Children.Add(box);
        g.Children.Add(h);
        return g;
    }

    private static Border Pill(string text, string brush, double left = 6)
    {
        var t = new TextBlock { Text = text, FontSize = 11.5 };
        t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        var b = new Border { CornerRadius = new CornerRadius(9), Padding = new Thickness(8, 1, 8, 2), Margin = new Thickness(left, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Child = t };
        b.SetResourceReference(Border.BackgroundProperty, "Seg");
        return b;
    }

    private Border AdmCard(UIElement child, Thickness? pad = null)
    {
        var c = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 0, 0, 12), Child = child };
        if (pad is { } p) c.Padding = p;
        return c;
    }

    private static TextBlock Txt(string text, double size = 13.5, string? brush = null, bool bold = false, bool wrap = false)
    {
        var t = new TextBlock { Text = text, FontSize = size, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        if (bold) t.FontWeight = FontWeights.SemiBold;
        if (wrap) { t.TextWrapping = TextWrapping.Wrap; t.TextTrimming = TextTrimming.None; }
        if (brush is not null) t.SetResourceReference(TextBlock.ForegroundProperty, brush);
        return t;
    }

    /// <summary>Tabla sencilla: cabecera en gris y filas separadas por una linea.</summary>
    private Grid Table(GridLength[] cols, string[] head, IEnumerable<UIElement[]> rows)
    {
        var g = new Grid();
        foreach (var c in cols) g.ColumnDefinitions.Add(new ColumnDefinition { Width = c });
        int r = 0;
        void Row(UIElement[] cells, bool header)
        {
            g.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            if (r > 0)
            {
                var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), VerticalAlignment = VerticalAlignment.Top };
                line.SetResourceReference(Border.BorderBrushProperty, "Line");
                Grid.SetRow(line, r); Grid.SetColumnSpan(line, cols.Length);
                g.Children.Add(line);
            }
            for (int i = 0; i < cells.Length; i++)
            {
                if (cells[i] is FrameworkElement fe) fe.Margin = new Thickness(i == 0 ? 0 : 8, header ? 4 : 9, 8, header ? 6 : 9);
                Grid.SetRow(cells[i], r); Grid.SetColumn(cells[i], i);
                g.Children.Add(cells[i]);
            }
            r++;
        }
        Row([.. head.Select(h => (UIElement)Txt(h, 12.5, "Faint"))], true);
        foreach (var row in rows) Row(row, false);
        return g;
    }

    private static GridLength Star(double v = 1) => new(v, GridUnitType.Star);
    private static GridLength Px(double v) => new(v);

    // ------------------------------------------------------------------ Usuarios

    private void RenderAdmUsers()
    {
        long me = Num(_adm, "me");
        var users = Arr(_adm, "users").ToList();
        string min = _adm.TryGetProperty("config", out var cfg0) ? Str(cfg0, "min_version") ?? "" : "";
        var latest = users.Select(u => AppVer.Parse(Str(u, "version"))).Where(v => v is not null).Max();
        bool Old(JsonElement u) => AppVer.Parse(Str(u, "version")) is { } v && (min.Length > 0 && AppVer.Parse(min) is { } m ? v.CompareTo(m) < 0 : latest is not null && v.CompareTo(latest) < 0);

        var stats = new UniformGrid { Columns = 4, Margin = new Thickness(-6, 0, -6, 12) };
        void Stat(string big, string small)
        {
            var sp = new StackPanel();
            sp.Children.Add(new TextBlock { Text = big, FontSize = 28, FontWeight = FontWeights.SemiBold, FontFamily = (FontFamily)FindResource("Display") });
            sp.Children.Add(Txt(small, 13, "Muted"));
            var c = AdmCard(sp); c.Margin = new Thickness(6, 0, 6, 0);
            stats.Children.Add(c);
        }
        int active = users.Count(u => Bool(u, "active"));
        Stat(active.ToString(), T("adm.st.active"));
        Stat(users.Count(u => Bool(u, "active") && Date(u, "seen") is { } d && d > DateTime.Now.AddDays(-1)).ToString(), T("adm.st.today"));
        Stat(users.Count(u => !Bool(u, "active")).ToString(), T("adm.st.revoked"));
        Stat($"{users.Count(u => Bool(u, "active") && !Old(u))} / {active}", T("adm.st.latest"));
        AdmBody.Children.Add(stats);

        // Buscar y filtrar
        var tools = new DockPanel { Margin = new Thickness(0, 0, 0, 12) };
        string[] keys = ["all", "active", "revoked", "admins", "beta"];
        Action? refill = null;
        var filter = Seg([.. keys.Select(k => T("adm.f." + k))], Array.IndexOf(keys, _admFilter), i => { _admFilter = keys[i]; refill?.Invoke(); });
        filter.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(filter, Dock.Right);
        tools.Children.Add(filter);
        var search = new TextBox { Text = _admSearch, Height = 36, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(8, 0, 8, 0) };
        System.Windows.Automation.AutomationProperties.SetName(search, T("adm.search"));
        tools.Children.Add(HintBox(search, T("adm.search")));
        AdmBody.Children.Add(tools);
        var listHost = new ContentControl();
        AdmBody.Children.Add(listHost);
        var note = Txt(T("adm.users.note"), 12.5, "Faint", wrap: true);
        AdmBody.Children.Add(note);

        void Fill()
        {
            var q = users.Where(u => _admFilter switch
            {
                "active" => Bool(u, "active"),
                "revoked" => !Bool(u, "active"),
                "admins" => Bool(u, "admin"),
                "beta" => Bool(u, "beta"),
                _ => true,
            }).Where(u => _admSearch.Length == 0 || (Str(u, "name") ?? "").Contains(_admSearch, StringComparison.OrdinalIgnoreCase)
                                                || (Str(u, "pc") ?? "").Contains(_admSearch, StringComparison.OrdinalIgnoreCase));
            var rows = q.Select(u =>
            {
                long id = Num(u, "id");
                bool act = Bool(u, "active"), self = id == me;
                var name = new StackPanel { Orientation = Orientation.Horizontal };
                name.Children.Add(Txt(Str(u, "name") ?? T("adm.noname"), bold: true));
                if (Bool(u, "admin")) name.Children.Add(Pill("admin", "Accent"));
                if (Bool(u, "beta")) name.Children.Add(Pill("beta", "Muted"));
                if (Bool(u, "no_p2p")) name.Children.Add(Pill(T("adm.nop2p"), "Error"));
                var ver = Str(u, "version") ?? "-";
                var status = act ? Pill(T("adm.s.active"), "Good", 0) : Pill(T(Str(u, "reason") == "idle" ? "adm.s.idle" : "adm.s.revoked"), "Error", 0);
                var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
                if (self) acts.Children.Add(Txt(T("adm.you"), 12.5, "Faint"));
                else
                {
                    var more = AdmButton("\u22EF", () => { }, small: true);
                    var menu = new ContextMenu();
                    void Item(string text, string field, bool value) { var mi = new MenuItem { Header = text }; mi.Click += (_, _) => _ = AdmDo("rnx_admin_user", new() { ["p_user"] = id, ["p_field"] = field, ["p_value"] = value }); menu.Items.Add(mi); }
                    Item(T(Bool(u, "admin") ? "adm.m.unadmin" : "adm.m.admin"), "admin", !Bool(u, "admin"));
                    Item(T(Bool(u, "beta") ? "adm.m.unbeta" : "adm.m.beta"), "beta", !Bool(u, "beta"));
                    Item(T(Bool(u, "no_p2p") ? "adm.m.p2p" : "adm.m.nop2p"), "p2p", Bool(u, "no_p2p"));
                    var logs = new MenuItem { Header = T("adm.m.logs") };
                    logs.Click += (_, _) => { _admLogUser = Str(u, "name"); NavAdmLogs.IsChecked = true; };
                    menu.Items.Add(logs);
                    more.Click += (_, _) => { menu.PlacementTarget = more; menu.IsOpen = true; };
                    acts.Children.Add(more);
                    acts.Children.Add(act
                        ? AdmButton(T("adm.revoke"), async () =>
                          {
                              if (await Confirm(T("nav.admin"), T("adm.revoke.q", Str(u, "name") ?? "#" + id), T("adm.revoke.x"), T("adm.revoke"), T("dlg.cancel")))
                                  await AdmDo("rnx_admin_user", new() { ["p_user"] = id, ["p_field"] = "active", ["p_value"] = false });
                          }, danger: true, small: true)
                        : AdmButton(T("adm.reactivate"), () => _ = AdmDo("rnx_admin_user", new() { ["p_user"] = id, ["p_field"] = "active", ["p_value"] = true }), small: true));
                }
                return new UIElement[]
                {
                    name, Txt(Str(u, "pc") ?? "-", 13, "Muted"), Old(u) ? Pill(ver, "Error", 0) : Txt(ver),
                    Txt(Date(u, "activated")?.ToString("d", Culture) ?? "-", 13, "Muted"), Txt(Date(u, "seen") is { } s ? Ago(s) : "-", 13),
                    status, acts,
                };
            }).ToList();
            listHost.Content = rows.Count == 0 ? AdmCard(Txt(T("adm.users.none"), 13.5, "Muted"))
                : AdmCard(Table([Star(1.3), Star(1.6), Px(70), Px(92), Px(110), Px(118), Px(230)],
                       [T("adm.c.user"), T("adm.c.pc"), T("adm.c.ver"), T("adm.c.activated"), T("adm.c.seen"), T("adm.c.state"), ""], rows), new Thickness(16, 8, 16, 8));
        }
        refill = Fill;
        search.TextChanged += (_, _) => { _admSearch = search.Text.Trim(); Fill(); };
        Fill();
        RenderAdmPending();
    }

    // ------------------------------------------------------------------ Invitaciones

    private async void CreateInvite()
    {
        int[] opts = [1, 7, 30];
        int pick = 1;
        var days = Seg([.. opts.Select(d => T("adm.inv.days", d))], 1, i => pick = i);
        days.Margin = new Thickness(0, 14, 0, 0);
        days.HorizontalAlignment = HorizontalAlignment.Left;
        int uses = 1;
        var usesSeg = SegNumber([1, 5, 10, 25], n => T("adm.inv.uses.n", n), 1, 1, 100, v => uses = v, apply: false);
        ((StackPanel)usesSeg).Children[0].SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        ((StackPanel)usesSeg).Children[1].SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Left);
        var note = new TextBox { Margin = new Thickness(0, 10, 0, 0), Height = 34, MaxLength = 80, VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(note, T("adm.inv.note"));
        DialogExtra.Children.Clear();
        DialogExtra.Children.Add(days);
        DialogExtra.Children.Add(Txt(T("adm.inv.uses"), 12.5, "Muted"));
        ((FrameworkElement)DialogExtra.Children[^1]).Margin = new Thickness(0, 12, 0, 6);
        DialogExtra.Children.Add(usesSeg);
        DialogExtra.Children.Add(Txt(T("adm.inv.note"), 12.5, "Muted"));
        ((FrameworkElement)DialogExtra.Children[^1]).Margin = new Thickness(0, 12, 0, 0);
        DialogExtra.Children.Add(note);
        bool ok = await Confirm(T("nav.admin"), T("adm.inv.new"), T("adm.inv.new.x"), T("adm.inv.create"), T("dlg.cancel"));
        DialogExtra.Children.Clear();
        if (!ok) return;
        var (r, data) = await Online.AdminAsync("rnx_admin_invite", new() { ["p_days"] = opts[pick], ["p_note"] = note.Text.Trim(), ["p_uses"] = uses });
        if (r == Online.Result.Ok && Str(data, "code") is { } code)
        {
            try { Clipboard.SetText(InviteText(code)); } catch { }
            ShowToast(T("adm.inv.created", InviteText(code)));
        }
        else ShowToast(r == Online.Result.Offline ? T("act.offline") : T("adm.denied"));
        await LoadAdminAsync("invites");
    }

    private static string InviteText(string code) => code.Length == 8 ? code[..4] + "-" + code[4..] : code;

    private void RenderAdmInvites()
    {
        var list = Arr(_adm, "invites").ToList();
        if (list.Count == 0) { AdmBody.Children.Add(AdmCard(Txt(T("adm.inv.none"), 13.5, "Muted"))); return; }
        var sp = new StackPanel();
        foreach (var i in list)
        {
            string code = Str(i, "code") ?? "", text = InviteText(code);
            // Con varios usos: "usada" es cuando ya no le quedan (uses = max_uses)
            long maxUses = Math.Max(1, Num(i, "max_uses")), uses = i.TryGetProperty("uses", out _) ? Num(i, "uses") : Str(i, "used") is not null ? 1 : 0;
            var names = Arr(i, "names").Select(x => x.ValueKind == JsonValueKind.String ? x.GetString() ?? "?" : "?").ToList();
            bool used = uses >= maxUses, revoked = Bool(i, "revoked"), expired = !used && !revoked && Date(i, "expires") is { } x && x < DateTime.Now;
            bool live = !used && !revoked && !expired;
            var row = new DockPanel { Margin = new Thickness(0, sp.Children.Count == 0 ? 0 : 12, 0, 0) };
            var right = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(right, Dock.Right);
            if (live)
            {
                right.Children.Add(AdmButton(T("gate.copy"), () => { try { Clipboard.SetText(text); ShowToast(T("copied")); } catch { } }, small: true));
                long id = Num(i, "id");
                right.Children.Add(AdmButton(T("adm.inv.revoke"), () => _ = AdmDo("rnx_admin_invite_revoke", new() { ["p_id"] = id }), danger: true, small: true));
            }
            else right.Children.Add(Pill(T(used ? "adm.inv.used" : revoked ? "adm.inv.revoked" : "adm.inv.expired"), used ? "Good" : "Muted"));
            row.Children.Add(right);
            var left = new StackPanel();
            var c = new TextBlock { Text = text, FontSize = 21, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Consolas") };
            c.SetResourceReference(TextBlock.ForegroundProperty, live ? "Accent" : "Faint");
            left.Children.Add(c);
            string meta = used && maxUses == 1 ? T("adm.inv.usedby", Date(i, "used")?.ToString("d", Culture) ?? "", Str(i, "used_by") ?? "?")
                        : used ? T("adm.inv.full", uses, maxUses)
                        : T(expired ? "adm.inv.expiredon" : "adm.inv.expires", Date(i, "expires")?.ToString("g", Culture) ?? "");
            if (maxUses > 1 && !used) meta += " · " + T("adm.inv.usesof", uses, maxUses);
            if (maxUses > 1 && names.Count > 0) meta += " · " + string.Join(", ", names);
            if (Str(i, "note") is { Length: > 0 } n) meta += " · «" + n + "»";
            left.Children.Add(Txt(meta, 12.5, "Faint"));
            row.Children.Add(left);
            if (sp.Children.Count > 0)
            {
                var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 12, 0, 0) };
                line.SetResourceReference(Border.BorderBrushProperty, "Line");
                sp.Children.Add(line);
                row.Margin = new Thickness(0, 12, 0, 0);
            }
            sp.Children.Add(row);
        }
        AdmBody.Children.Add(AdmCard(sp));
        AdmBody.Children.Add(Txt(T("adm.inv.note2"), 12.5, "Faint", wrap: true));
    }

    // ------------------------------------------------------------------ Avisos

    private void RenderAdmNotice()
    {
        var box = new TextBox { MaxLength = 300, AcceptsReturn = false, TextWrapping = TextWrapping.Wrap, MinHeight = 70, Padding = new Thickness(8), VerticalContentAlignment = VerticalAlignment.Top };
        System.Windows.Automation.AutomationProperties.SetName(box, T("adm.notice.title"));
        int lvl = 0, hi = 0;
        int[] hours = [0, 24, 168];
        var level = Seg([T("adm.n.info"), T("adm.n.important")], 0, i => lvl = i);
        var dur = Seg([T("adm.n.forever"), T("adm.n.24h"), T("adm.n.7d")], 0, i => hi = i);
        dur.Margin = new Thickness(10, 0, 0, 0);
        string until = "";
        var untilPick = VersionPicker(NoticeUntilChoices(Changelog.KnownVersions(), Updater.Current.Number), "", T("adm.n.allver"), v => until = v, v => v.Length == 0 ? T("adm.n.allver") : T("adm.n.below", v));
        untilPick.Margin = new Thickness(10, 0, 0, 0);
        var publish = AdmButton(T("adm.n.publish"), () =>
        {
            if (box.Text.Trim().Length == 0) return;
            _ = AdmDo("rnx_admin_notice", new() { ["p_text"] = box.Text.Trim(), ["p_level"] = lvl == 1 ? "important" : "info", ["p_hours"] = hours[hi], ["p_until"] = until }, T("adm.n.published"));
        }, primary: true);
        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        DockPanel.SetDock(publish, Dock.Right);
        bar.Children.Add(publish);
        var opts = new StackPanel { Orientation = Orientation.Horizontal };
        opts.Children.Add(level); opts.Children.Add(dur); opts.Children.Add(untilPick);
        bar.Children.Add(opts);
        var form = new StackPanel();
        form.Children.Add(box); form.Children.Add(bar);
        AdmBody.Children.Add(AdmCard(form));

        if (_adm.TryGetProperty("notice", out var n) && n.ValueKind == JsonValueKind.Object)
        {
            var row = new DockPanel();
            var quit = AdmButton(T("adm.n.clear"), () => _ = AdmDo("rnx_admin_notice", new() { ["p_text"] = "", ["p_level"] = null, ["p_hours"] = null, ["p_until"] = null }, T("adm.n.cleared")), danger: true, small: true);
            DockPanel.SetDock(quit, Dock.Right);
            row.Children.Add(quit);
            var info = new StackPanel();
            info.Children.Add(Txt(T("adm.n.active"), bold: true));
            var exp = Date(n, "expires");
            info.Children.Add(Txt("«" + Str(n, "text") + "» · " + Ago(Date(n, "created") ?? DateTime.Now) + (exp is { } e ? " · " + T("adm.n.until", e.ToString("g", Culture)) : "")
                                     + (Str(n, "until") is { Length: > 0 } uv ? " · " + T("adm.n.below", uv) : ""), 12.5, "Faint", wrap: true));
            if (Str(n, "until") is { Length: > 0 }) info.Children.Add(Txt(T("adm.n.below.x"), 12, "Faint", wrap: true));
            row.Children.Add(info);
            AdmBody.Children.Add(AdmCard(row));
        }
        else AdmBody.Children.Add(Txt(T("adm.n.none"), 12.5, "Faint"));
    }

    // ------------------------------------------------------------------ P2P

    private void RenderAdmP2P()
    {
        var rooms = Arr(_adm, "rooms").ToList();
        if (rooms.Count == 0) AdmBody.Children.Add(AdmCard(Txt(T("adm.p2p.none"), 13.5, "Muted")));
        else
        {
            var rows = rooms.Select(r =>
            {
                string id = Str(r, "id") ?? "";
                var members = string.Join(", ", Arr(r, "members").Select(m => m.GetString()));
                var close = AdmButton(T("adm.p2p.close"), async () =>
                {
                    if (await Confirm(T("nav.admin"), T("adm.p2p.close.q", Str(r, "name") ?? ""), T("adm.p2p.close.x"), T("adm.p2p.close"), T("dlg.cancel")))
                        await AdmDo("rnx_admin_room_close", new() { ["p_room"] = id });
                }, danger: true, small: true);
                close.HorizontalAlignment = HorizontalAlignment.Right;
                return new UIElement[] { Txt($"#{Num(r, "num")} {Str(r, "name")}", bold: true), Txt(Str(r, "owner") ?? "-"), Txt(members.Length > 0 ? members : "-", 13, "Muted"),
                                         Txt(Date(r, "expires") is { } x ? T("adm.p2p.in", Math.Max(0, (int)(x - DateTime.Now).TotalHours)) : "-", 13, "Muted"), close };
            });
            AdmBody.Children.Add(AdmCard(Table([Star(1.2), Star(1), Star(2), Px(90), Px(130)], [T("adm.c.room"), T("adm.c.owner"), T("adm.c.inside"), T("adm.c.expires"), ""], rows), new Thickness(16, 8, 16, 8)));
        }
        var banned = Arr(_adm, "users").Where(u => Bool(u, "no_p2p")).ToList();
        var sp = new StackPanel();
        sp.Children.Add(Txt(T("adm.p2p.banned"), bold: true));
        if (banned.Count == 0) sp.Children.Add(Txt(T("adm.p2p.banned.none"), 12.5, "Faint"));
        foreach (var u in banned)
        {
            var row = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
            long id = Num(u, "id");
            var allow = AdmButton(T("adm.m.p2p"), () => _ = AdmDo("rnx_admin_user", new() { ["p_user"] = id, ["p_field"] = "p2p", ["p_value"] = true }), small: true);
            DockPanel.SetDock(allow, Dock.Right);
            row.Children.Add(allow);
            row.Children.Add(Txt(Str(u, "name") ?? "#" + id));
            sp.Children.Add(row);
        }
        AdmBody.Children.Add(AdmCard(sp));
    }

    // ------------------------------------------------------------------ Logs

    private void RenderAdmLogs()
    {
        var logs = Arr(_adm, "logs").Where(l => _admLogUser is null || Str(l, "user") == _admLogUser).ToList();
        if (_admLogUser is not null)
        {
            var f = new DockPanel { Margin = new Thickness(0, 0, 0, 10) };
            var all = AdmButton(T("adm.logs.all"), () => { _admLogUser = null; RenderAdmin(); }, small: true);
            DockPanel.SetDock(all, Dock.Right);
            f.Children.Add(all);
            f.Children.Add(Txt(T("adm.logs.of", _admLogUser), 13, "Muted"));
            AdmBody.Children.Add(f);
        }
        if (logs.Count == 0) { AdmBody.Children.Add(AdmCard(Txt(T("adm.logs.none"), 13.5, "Muted"))); AdmBody.Children.Add(Txt(T("adm.logs.note"), 12.5, "Faint", wrap: true)); return; }
        var rows = logs.Select(l =>
        {
            long id = Num(l, "id");
            var who = new StackPanel { Orientation = Orientation.Horizontal };
            who.Children.Add(Txt(Str(l, "user") ?? "?", bold: true));
            if (!Bool(l, "seen")) who.Children.Add(Pill(T("adm.logs.new"), "Accent"));
            var acts = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
            acts.Children.Add(AdmButton(T("adm.logs.view"), () => _ = OpenLogAsync(id, Str(l, "user") ?? "log", false), small: true));
            acts.Children.Add(AdmButton(T("adm.logs.save"), () => _ = OpenLogAsync(id, Str(l, "user") ?? "log", true), small: true));
            string sender = Str(l, "user") ?? "?";
            acts.Children.Add(AdmButton(T("adm.logs.discard"), async () =>
            {
                if (!await Confirm(T("nav.admin"), T("adm.logs.discard.q", sender), T("adm.logs.discard.x"), T("adm.logs.discard"), T("dlg.cancel"))) return;
                _ = AdmDo("rnx_admin_log_delete", new() { ["p_id"] = id }, T("adm.logs.discarded"));
            }, danger: true, small: true));
            var msg = Str(l, "message");
            return new UIElement[] { who, Txt(string.IsNullOrWhiteSpace(msg) ? T("adm.logs.nomsg") : "«" + msg + "»", 13, string.IsNullOrWhiteSpace(msg) ? "Faint" : null),
                                     Txt(Str(l, "version") ?? "-", 13), Txt(Date(l, "at") is { } d ? Ago(d) : "-", 13, "Muted"), acts };
        });
        AdmBody.Children.Add(AdmCard(Table([Star(1), Star(2.2), Px(70), Px(100), Px(270)], [T("adm.c.user"), T("adm.c.msg"), T("adm.c.ver"), T("adm.c.sent"), ""], rows), new Thickness(16, 8, 16, 8)));
        AdmBody.Children.Add(Txt(T("adm.logs.note"), 12.5, "Faint", wrap: true));
    }

    /// <summary>Descarga un log y lo abre (Bloc de notas) o lo guarda en el escritorio.</summary>
    private async Task OpenLogAsync(long id, string user, bool save)
    {
        var (r, data) = await Online.AdminAsync("rnx_admin_log", new() { ["p_id"] = id });
        if (r != Online.Result.Ok || Str(data, "body") is not { } body) { ShowToast(r == Online.Result.Offline ? T("act.offline") : T("adm.denied")); return; }
        var name = $"RNX log - {string.Concat(user.Where(c => !Path.GetInvalidFileNameChars().Contains(c)))} - {id}.txt";
        var path = save ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), name) : Path.Combine(Path.GetTempPath(), name);
        try
        {
            await File.WriteAllTextAsync(path, body);
            if (save) ShowToast(T("adm.logs.saved", name));
            else OpenUnelevated(path);
        }
        catch (Exception ex) { ShowToast(ex.Message); }
        await LoadAdminAsync("logs");
    }

    // ------------------------------------------------------------------ Historial

    private void RenderAdmAudit()
    {
        var list = Arr(_adm, "audit").ToList();
        if (list.Count == 0) { AdmBody.Children.Add(AdmCard(Txt(T("adm.audit.none"), 13.5, "Muted"))); return; }
        var rows = list.Select(a => new UIElement[]
        {
            Txt(Date(a, "at")?.ToString("g", Culture) ?? "-", 13, "Muted"), Txt(Str(a, "admin") ?? "?"), Txt(AuditText(Str(a, "action") ?? "", Str(a, "target")), 13, wrap: true),
        });
        AdmBody.Children.Add(AdmCard(Table([Px(150), Px(140), Star()], [T("adm.c.when"), "Admin", T("adm.c.action")], rows), new Thickness(16, 8, 16, 8)));
    }

    /// <summary>"Dio de baja a mario_cs" a partir de "active:off" + "mario_cs".</summary>
    internal static string AuditText(string action, string? target)
    {
        var key = "adm.a." + action.Replace(':', '.');
        var t = T(key, target ?? "");
        return t == key ? action + (target is null ? "" : " " + target) : t;
    }

    // ------------------------------------------------------------------ Ajustes

    private void RenderAdmConfig()
    {
        if (!_adm.TryGetProperty("config", out var cfg) || cfg.ValueKind != JsonValueKind.Object) return;
        var sp = new StackPanel();
        void Row(string title, string sub, UIElement right)
        {
            var row = new DockPanel { Margin = new Thickness(0, sp.Children.Count == 0 ? 0 : 14, 0, 0) };
            if (sp.Children.Count > 0)
            {
                var line = new Border { BorderThickness = new Thickness(0, 1, 0, 0), Margin = new Thickness(0, 14, 0, 0) };
                line.SetResourceReference(Border.BorderBrushProperty, "Line");
                sp.Children.Add(line);
            }
            DockPanel.SetDock(right, Dock.Right);
            ((FrameworkElement)right).VerticalAlignment = VerticalAlignment.Center;
            ((FrameworkElement)right).Margin = new Thickness(20, 0, 0, 0);
            row.Children.Add(right);
            var left = new StackPanel();
            left.Children.Add(Txt(title, bold: true));
            left.Children.Add(Txt(sub, 12.5, "Faint", wrap: true));
            row.Children.Add(left);
            sp.Children.Add(row);
        }

        // Version minima: un desplegable con ninguna y todas las versiones desde la 5.8.0 (las de antes no saben de esto)
        string curMin = Str(cfg, "min_version") ?? "";
        Row(T("adm.cfg.min"), T("adm.cfg.min.x"), MinVersionPicker(curMin));

        Row(T("adm.cfg.code"), T("adm.cfg.code.x"), AdmButton(T("adm.cfg.code.btn"), RotateCode));

        int curDays = int.TryParse(Str(cfg, "offline_days"), out var cd) ? cd : 30;
        var days = SegNumber([3, 7, 14, 30], d => T("adm.cfg.days.n", d), curDays, 1, 365,
                             v => { if (v != curDays) _ = AdmDo("rnx_admin_config", new() { ["p_key"] = "offline_days", ["p_value"] = v.ToString() }); }, apply: true);
        Row(T("adm.cfg.days"), T("adm.cfg.days.x"), days);

        Row(T("adm.cfg.session"), T("adm.cfg.session.x"), AdmButton(T("adm.set.logout"), async () =>
        {
            if (await Online.AdminSessionAsync(false) == Online.Result.Ok) { Logger.Info("ADMIN: session closed"); ShowToast(T("adm.logout.ok")); }
            ApplyOnline();
        }));
        AdmBody.Children.Add(AdmCard(sp));
    }

    /// <summary>Codigo general nuevo: se ensena el QR una sola vez para escanearlo.</summary>
    private async void RotateCode()
    {
        if (!await Confirm(T("nav.admin"), T("adm.cfg.code.q"), T("adm.cfg.code.qx"), T("adm.cfg.code.btn"), T("dlg.cancel"))) return;
        var (r, data) = await Online.AdminAsync("rnx_admin_rotate", []);
        if (r != Online.Result.Ok || Str(data, "uri") is not { } uri) { ShowToast(r == Online.Result.Offline ? T("act.offline") : T("adm.denied")); return; }
        Logger.Info("ADMIN: general code changed");
        var qr = new Border { Width = 230, Height = 230, Background = Brushes.White, Padding = new Thickness(8), Margin = new Thickness(0, 14, 0, 0), HorizontalAlignment = HorizontalAlignment.Center,
                              Child = new Image { Source = QrImage(uri), Stretch = Stretch.Uniform } };
        DialogExtra.Children.Clear();
        DialogExtra.Children.Add(qr);
        await Confirm(T("nav.admin"), T("adm.cfg.code.done"), T("adm.cfg.code.donex"), T("adm.ok"), T("dlg.cancel"));
        DialogExtra.Children.Clear();
        await LoadAdminAsync("config");
    }
}
