using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using RnxCleaner.Core;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner;

/// <summary>Aviso de version nueva en la esquina y, al pulsarlo, el panel con las novedades y la descarga.</summary>
public partial class MainWindow
{
    private List<string> _updNotes = [];
    /// <summary>Si se salta varias versiones (por ejemplo de 5.8.0 a 5.8.4), las novedades de cada una, la mas nueva primero.</summary>
    private List<(Version Version, List<string> Lines)> _updSections = [];

    private static Version V3(Version v) => new(v.Major, v.Minor, Math.Max(0, v.Build));

    /// <summary>Las versiones entre la instalada (sin contarla) y la nueva (contandola), sacadas del changelog.</summary>
    internal static List<(Version, List<string>)> SkippedVersions(IEnumerable<Changelog.Entry> entries, Version from, Version to) =>
        [.. entries.Where(e => V3(e.Version) > V3(from) && V3(e.Version) <= V3(to) && e.Lines.Count > 0)
                   .OrderByDescending(e => V3(e.Version)).Select(e => (V3(e.Version), e.Lines))];
    private bool _updBusy;

    /// <summary>Ensena el aviso. Si la release no trae las notas (se miro sin la API de GitHub), salen del changelog.</summary>
    private async Task ShowUpdateNoticeAsync(UpdateInfo u)
    {
        var notes = Updater.NoteLines(u.Notes);
        if (notes.Count == 0 && !SnapMode)
        {
            try { notes = (await Changelog.LoadAsync(u.Beta, CancellationToken.None)).Entries.FirstOrDefault(e => e.Version == u.Version.Number)?.Lines ?? []; }
            catch (Exception ex) { Logger.Detail("UPDATE NOTES: " + ex.Message); }
            if (_update != u) return;   // mientras tanto se cambio de canal
        }
        // Si se salta mas de una version, salen las novedades de todas (del changelog del README)
        var sections = new List<(Version, List<string>)>();
        if (!SnapMode)
        {
            try { sections = SkippedVersions((await Changelog.LoadAsync(u.Beta, CancellationToken.None)).Entries, Updater.Current.Number, u.Version.Number); }
            catch (Exception ex) { Logger.Detail("UPDATE NOTES: " + ex.Message); }
            if (_update != u) return;
        }
        _updSections = sections.Count > 1 ? sections : [];
        if (_updSections.Count > 1) notes = [.. _updSections.SelectMany(x => x.Lines)];
        _updNotes = notes;
        UpdateTitle.Text = T("upd.title", u.Version);
        // "Lo primero que trae y N mas"
        var first = notes.Count > 0 ? Regex.Match(notes[0], @"^\*\*(.+?)\*\*") : Match.Empty;
        UpdateSub.Text = _updSections.Count > 1 ? T("upd.multi", _updSections.Count, notes.Count)
                       : notes.Count == 0 ? T("upd.have", Updater.Current)
                       : first.Success && notes.Count > 1 ? T("upd.more", first.Groups[1].Value.TrimEnd('.', ':', ' '), notes.Count - 1)
                       : T("upd.count", notes.Count);
        UpdateBanner.Visibility = Visibility.Visible;
        Motion.SlideIn(UpdateBanner, 0, -16, 320);
    }

    private void HideUpdate()
    {
        UpdateBanner.Visibility = UpdateLayer.Visibility = Visibility.Collapsed;
    }

    private void UpdateOpen_Click(object s, RoutedEventArgs e)
    {
        if (_update is null) return;
        CloseNavMenu();
        CloseSearch();
        UpdVersion.Text = _update.Version.Number.ToString(3);
        UpdFrom.Text = T("upd.have", Updater.Current) + (_update.Beta ? "\n" + T("set.upd.beta") : "");
        UpdStatus(T("upd.keep"), "Muted");
        RenderUpdateNotes();
        UpdateBanner.Visibility = Visibility.Collapsed;
        UpdateLayer.Visibility = Visibility.Visible;
        Motion.From(UpdateLayer, OpacityProperty, 0, 160);
        Motion.SlideIn(UpdatePanel, 0, 18, 340);
        Motion.DrawLogo(UpdLogo);
        Dispatcher.BeginInvoke(DispatcherPriority.Input, () => UpdateNowBtn.Focus());
    }

    /// <summary>Las notas separadas en novedades y arreglos (los que empiezan por "Fixed").</summary>
    private void RenderUpdateNotes()
    {
        UpdNotesHost.Children.Clear();
        UpdNotesScroll.ScrollToTop();
        if (_updNotes.Count == 0)
        {
            UpdNotesHost.Children.Add(new TextBlock { Text = T("upd.nonotes"), Style = (Style)FindResource("Sub"), FontSize = 14 });
            return;
        }
        bool Fix(string l) => Regex.IsMatch(l, @"^(\*\*)?Fixed\b", RegexOptions.IgnoreCase);
        int n = 0;
        void Group(string title, List<string> lines)
        {
            if (lines.Count == 0) return;
            var h = new TextBlock { Text = title, Style = (Style)FindResource("H2"), Margin = new Thickness(0, n == 0 ? 0 : 14, 0, 10) };
            UpdNotesHost.Children.Add(h);
            foreach (var line in lines)
            {
                var g = new Grid { Margin = new Thickness(0, 0, 0, 12) };
                g.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                g.ColumnDefinitions.Add(new ColumnDefinition());
                var tick = new StrokeIcon { Data = "M4 10.5l4 4 8-9", Width = 17, Height = 17, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 0, 0) };
                tick.SetResourceReference(StrokeIcon.StrokeProperty, "Accent");
                g.Children.Add(tick);
                var tb = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 14, LineHeight = 20 };
                tb.SetResourceReference(TextBlock.ForegroundProperty, "Ink");
                AddMarkdown(tb.Inlines, line);
                Grid.SetColumn(tb, 1);
                g.Children.Add(tb);
                UpdNotesHost.Children.Add(g);
                double delay = 140 + Math.Min(n++, 10) * 55;   // las que quedan fuera de la vista no esperan mas
                Motion.SlideIn(g, 0, 10, 300, delay);
                tick.Build(delay + 120);
            }
        }
        List<string> Fixes(IEnumerable<string> lines) => lines.Where(Fix).Select(l =>
        {
            var t = Regex.Replace(l, @"^(\*\*)?Fixed\s*:\s*(\*\*)?\s*", m => m.Groups[1].Success && !m.Groups[2].Success ? "**" : "", RegexOptions.IgnoreCase);
            return t.Length > 0 && char.IsLower(t[0]) ? char.ToUpperInvariant(t[0]) + t[1..] : t;
        }).ToList();
        if (_updSections.Count > 1)
        {
            // Una seccion por version: "5.8.4", "5.8.3"... con sus novedades y arreglos
            foreach (var (ver, lines) in _updSections)
            {
                var vh = new TextBlock { Text = T("upd.ver", ver.ToString(3)), FontSize = 20, FontWeight = FontWeights.Bold, Margin = new Thickness(0, n == 0 ? 0 : 22, 0, 6) };
                vh.SetResourceReference(TextBlock.ForegroundProperty, "Accent");
                UpdNotesHost.Children.Add(vh);
                n++;
                Group(T("upd.g.new"), lines.Where(l => !Fix(l)).ToList());
                Group(T("upd.g.fix"), Fixes(lines));
            }
            return;
        }
        Group(T("upd.g.new"), _updNotes.Where(l => !Fix(l)).ToList());
        Group(T("upd.g.fix"), Fixes(_updNotes));
    }

    private void UpdStatus(string text, string brush)
    {
        UpdState.Text = text;
        UpdState.SetResourceReference(TextBlock.ForegroundProperty, brush);
    }

    private void UpdateLater_Click(object s, RoutedEventArgs e) { if (!_updBusy) HideUpdate(); }
    private void UpdateNotes_Click(object s, RoutedEventArgs e) { if (_update is { PageUrl.Length: > 0 }) OpenUnelevated(_update.PageUrl); }

    private async void UpdateNow_Click(object s, RoutedEventArgs e)
    {
        if (_update is null || _updBusy) return;
        if (_running) { UpdStatus(T("toast.waitRun"), "Warn"); return; }
        if (SnapMode)
        {
            // Vista previa de desarrollo: la descarga es simulada
            await RunUpdateAsync(async p => { for (int i = 0; i <= 50; i++) { p.Report(i / 50.0); await Task.Delay(60); } }, () => { });
            Motion.SetProgress(UpdateNowBtn, 0); UpdateNowBtn.Content = T("upd.now"); HideUpdate();
            return;
        }
        await RunUpdateAsync(p => Updater.ApplyAsync(_update, p, CancellationToken.None), App.ExitApp);
    }

    /// <summary>La descarga llena el propio boton. Si falla, se puede reintentar.</summary>
    private async Task RunUpdateAsync(Func<IProgress<double>, Task> apply, Action done)
    {
        _updBusy = true;
        UpdateLaterBtn.IsEnabled = false;
        UpdateNowBtn.IsHitTestVisible = false;
        UpdStatus(T("upd.keep"), "Muted");
        void Show(double p)
        {
            if (!_updBusy) return;
            Motion.SetProgress(UpdateNowBtn, p);
            UpdateNowBtn.Content = T("upd.downloading", (int)(p * 100));
        }
        Show(0);
        bool ok = false;
        try
        {
            await apply(new Progress<double>(Show));
            ok = true;
            UpdStatus(T("upd.installing"), "Good");
            await Task.Delay(800);
            done();
        }
        catch (Exception ex)
        {
            Logger.Error(T("lg.upd.fail", ex.Message));
            UpdStatus(T("upd.fail", ex.Message), "Error");
        }
        finally
        {
            _updBusy = false;
            if (!ok)
            {
                Motion.SetProgress(UpdateNowBtn, 0);
                UpdateNowBtn.Content = T("upd.now");
            }
            UpdateLaterBtn.IsEnabled = UpdateNowBtn.IsHitTestVisible = true;
        }
    }

    /// <summary>Actualizacion inventada para ver y probar el aviso: no descarga nada.</summary>
    internal void DemoUpdate()
    {
        const string body = """
            <!--notes-->
            - **Cleanup profiles**: save what you tick in the Cleanup page with a name and switch between them with one click.
            - **HUD**: the Dials design can now show the power draw of the graphics card in `watts`.
            - **Search** also finds games in your Steam library and opens their page.
            - The app opens about half a second faster.
            - Fixed: the total in the Cleanup page was not updated after emptying the Recycle Bin from Windows.
            - **Fixed:** long names were cut in the list of startup programs.
            <!--/notes-->
            """;
        _update = new UpdateInfo(AppVer.Parse("9.9.9")!, "v9.9.9", "", body, null, 0, null, null, 0, null, false);
        _ = ShowUpdateNoticeAsync(_update);
    }
}
