using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Windows → Escritorio remoto: RustDesk gestionado desde RNX (la sesion remota es la ventana de RustDesk).</summary>
public partial class MainWindow
{
    private RemoteDesk.Status? _rd;
    private bool _rdBusy;
    private string _rdProgress = "", _rdConnectId = "";

    private async Task LoadRemoteAsync()
    {
        if (_rd is null) { RemoteHost.Children.Clear(); RemoteHost.Children.Add(new TextBlock { Text = T("rd.reading"), Style = (Style)FindResource("Sub") }); }
        try { _rd = await RemoteDesk.ReadAsync(CancellationToken.None); }
        catch (Exception ex) { Logger.Warn("RustDesk: " + ex.Message); _rd = new RemoteDesk.Status(RemoteDesk.InstalledVersion(), null, null, false); }
        RenderRemote();
    }

    private void RenderRemote()
    {
        RemoteHost.Children.Clear();
        var st = _rd;
        if (st is null) return;

        Button Btn(Panel host, string text, bool primary, Func<Task> act, bool enabled = true)
        {
            var b = new Button { Style = (Style)FindResource(primary ? "PrimaryButton" : "GhostButton"), Content = text, Margin = new Thickness(0, 0, 8, 8), IsEnabled = !_rdBusy && enabled };
            b.Click += async (_, _) => await act();
            host.Children.Add(b);
            return b;
        }

        // ---- Estado e ID
        var card = new Border { Style = (Style)FindResource("Card") };
        var sp = new StackPanel();
        if (st.Installed && st.Id is { Length: > 0 } id)
        {
            sp.Children.Add(new TextBlock { Text = T("rd.yourid"), Style = (Style)FindResource("Overline") });
            var idRow = new DockPanel { Margin = new Thickness(0, 4, 0, 14) };
            var copy = new Button { Style = (Style)FindResource("GhostButton"), Content = T("cs2.launch.copy"), VerticalAlignment = VerticalAlignment.Center };
            copy.Click += (_, _) => { try { Clipboard.SetText(id.Replace(" ", "")); ShowToast(T("rd.copied")); } catch (Exception ex) { ShowToast(ex.Message); } };
            DockPanel.SetDock(copy, Dock.Right);
            idRow.Children.Add(copy);
            var idText = new TextBlock { Text = FormatId(id), FontSize = 30, FontWeight = FontWeights.SemiBold, FontFamily = new FontFamily("Consolas"), VerticalAlignment = VerticalAlignment.Center };
            idText.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
            idRow.Children.Add(idText);
            sp.Children.Add(idRow);
        }
        string rustdesk = !st.Installed ? T("rd.v.none") : st.UpdateAvailable ? T("rd.v.update", st.Version!, st.Latest!) : st.Version!;
        sp.Children.Add(SpRow("RustDesk", rustdesk, st.Installed && !st.UpdateAvailable ? "Ink" : "Warn"));
        if (st.Installed) sp.Children.Add(SpRow(T("rd.l.service"), st.ServiceRunning ? T("rd.v.on") : T("rd.v.off"), st.ServiceRunning ? "Ink" : "Warn"));

        sp.Children.Add(new Border { Height = 1, Margin = new Thickness(0, 14, 0, 14), Background = (Brush)FindResource("Line2") });
        var actions = new WrapPanel();
        if (!st.Installed) Btn(actions, T("rd.b.install"), true, () => RemoteInstallAsync(false));
        else
        {
            if (st.UpdateAvailable) Btn(actions, T("rd.b.update", st.Latest!), true, () => RemoteInstallAsync(true));
            Btn(actions, T("rd.b.open"), !st.UpdateAvailable, () => RemoteLaunchAsync(""));
            if (st.ServiceRunning) Btn(actions, T("rd.b.stop"), false, () => RemoteDo(T("rd.p.stopping"), ct => RemoteDesk.SetServiceAsync(false, ct), T("rd.stopped")));
            else Btn(actions, T("rd.b.start"), true, () => RemoteDo(T("rd.p.starting"), ct => RemoteDesk.SetServiceAsync(true, ct), T("rd.started")));
            Btn(actions, T("rd.b.uninstall"), false, async () =>
            {
                if (!await Confirm("RUSTDESK", T("rd.un.t"), T("rd.un.x"), T("rd.b.uninstall"), T("dlg.cancel"))) return;
                await RemoteDo(T("rd.p.uninstall"), ct => RemoteDesk.UninstallAsync(ct));
            });
        }
        sp.Children.Add(actions);
        if (_rdBusy || _rdProgress.Length > 0)
        {
            var prog = new TextBlock { Text = _rdProgress, FontSize = 12.5, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
            prog.SetResourceReference(TextBlock.ForegroundProperty, _rdBusy ? "Accent" : "Muted");
            sp.Children.Add(prog);
            if (_rdBusy) sp.Children.Add(new ProgressBar { Style = (Style)FindResource("ThinBar"), IsIndeterminate = true, Margin = new Thickness(0, 8, 0, 0) });
        }
        if (!st.Installed) sp.Children.Add(Note(T("rd.n.what"), "Muted"));
        card.Child = sp;
        RemoteHost.Children.Add(card);
        if (!st.Installed) return;

        // ---- Conectar a otro equipo
        var cc = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var cp = new StackPanel();
        cp.Children.Add(new TextBlock { Text = T("rd.c.title"), FontWeight = FontWeights.SemiBold });
        cp.Children.Add(new TextBlock { Text = T("rd.c.sub"), Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap });
        var crow = new DockPanel();
        var idBox = new TextBox { Text = _rdConnectId, Padding = new Thickness(10, 7, 10, 7), MinWidth = 260, MaxWidth = 360, HorizontalAlignment = HorizontalAlignment.Left, FontFamily = new FontFamily("Consolas") };
        idBox.TextChanged += (_, _) => _rdConnectId = idBox.Text;
        var connect = new Button { Style = (Style)FindResource("PrimaryButton"), Content = T("rd.c.btn"), Margin = new Thickness(8, 0, 0, 0) };
        async Task Go()
        {
            var target = new string(idBox.Text.Where(char.IsLetterOrDigit).ToArray());
            if (target.Length < 6) { ShowToast(T("rd.c.bad")); return; }
            await RemoteLaunchAsync("--connect " + target);
        }
        connect.Click += async (_, _) => await Go();
        idBox.KeyDown += async (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) await Go(); };
        var g = new Grid { HorizontalAlignment = HorizontalAlignment.Left };
        g.Children.Add(idBox); g.Children.Add(Placeholder(idBox, T("rd.c.hint")));
        DockPanel.SetDock(connect, Dock.Right);
        crow.Children.Add(g); crow.Children.Add(connect);
        crow.LastChildFill = false;
        cp.Children.Add(crow);
        cc.Child = cp;
        RemoteHost.Children.Add(cc);

        // ---- Contraseña fija
        var pc = new Border { Style = (Style)FindResource("Card"), Margin = new Thickness(0, 16, 0, 0) };
        var pp = new StackPanel();
        pp.Children.Add(new TextBlock { Text = T("rd.p.title"), FontWeight = FontWeights.SemiBold });
        pp.Children.Add(new TextBlock { Text = T("rd.p.sub"), Style = (Style)FindResource("Sub"), FontSize = 12, Margin = new Thickness(0, 4, 0, 12), TextWrapping = TextWrapping.Wrap });
        var prow = new WrapPanel();
        var pw1 = new PasswordBox { Width = 220, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 8, 8) };
        var pw2 = new PasswordBox { Width = 220, Padding = new Thickness(10, 7, 10, 7), Margin = new Thickness(0, 0, 8, 8) };
        pw1.ToolTip = T("rd.p.new"); pw2.ToolTip = T("rd.p.repeat");
        prow.Children.Add(pw1); prow.Children.Add(pw2);
        Btn(prow, T("rd.p.btn"), false, async () =>
        {
            var a = pw1.Password; var b = pw2.Password;
            if (a != b) { ShowToast(T("rd.p.mismatch")); return; }
            if (a.Length < 8 || a.Any(char.IsWhiteSpace) || a.Contains('"')) { ShowToast(T("rd.p.weak")); return; }
            await RemoteDo(T("rd.p.saving"), ct => RemoteDesk.SetPasswordAsync(a, ct), T("rd.p.saved"));
            pw1.Clear(); pw2.Clear();
        });
        pp.Children.Add(prow);
        pp.Children.Add(Note(T("rd.p.warn"), "Warn"));
        pc.Child = pp;
        RemoteHost.Children.Add(pc);
    }

    private static string FormatId(string id) =>
        id.All(char.IsDigit) ? string.Join(" ", Enumerable.Range(0, (id.Length + 2) / 3).Select(i => id.Substring(i * 3, Math.Min(3, id.Length - i * 3)))) : id;

    /// <summary>Abre RustDesk como usuario normal (abierto desde RNX en modo administrador tambien lo seria).</summary>
    private async Task RemoteLaunchAsync(string args)
    {
        try
        {
            if (Unelevated.IsElevated) await Unelevated.RunAsync($"start \"\" \"{RemoteDesk.Exe}\" {args}", TimeSpan.FromSeconds(15), CancellationToken.None);
            else Process.Start(new ProcessStartInfo(RemoteDesk.Exe, args) { UseShellExecute = true });
        }
        catch (Exception ex) { ShowToast(T("rd.fail", ex.Message)); }
    }

    private async Task RemoteInstallAsync(bool update)
    {
        await RemoteDo(T("rd.p.download"), async ct =>
        {
            var p = new Progress<string>(s => { _rdProgress = T("rd.p." + s); RenderRemote(); });
            await RemoteDesk.InstallAsync(p, ct);
        }, update ? T("rd.updated") : T("rd.installed"));
    }

    private async Task RemoteDo(string what, Func<CancellationToken, Task> act, string? done = null)
    {
        if (_rdBusy) return;
        _rdBusy = true; _rdProgress = what; RenderRemote();
        try
        {
            await act(CancellationToken.None);
            _rdProgress = done ?? "";
            if (done is not null) { Logger.Info(done); ShowToast(done); }
        }
        catch (Exception ex) { Logger.Error(T("rd.fail", ex.Message)); _rdProgress = T("rd.fail", ex.Message); }
        finally { _rdBusy = false; }
        await LoadRemoteAsync();
    }
}
