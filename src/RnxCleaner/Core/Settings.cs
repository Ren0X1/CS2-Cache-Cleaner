using System.IO;
using System.Text.Json;

using static RnxCleaner.Core.Loc;

namespace RnxCleaner.Core;

/// <summary>Ajustes persistentes (sustituyen a las variables del .bat y a shadercache.txt).</summary>
public sealed class Settings
{
    public const string DefaultShaderPath = @"C:\Program Files (x86)\Steam\steamapps\shadercache\730";

    /// <summary>La casilla: si esta marcada, se hace backup de userdata y se sube a Google Drive.</summary>
    public bool BackupToDrive { get; set; }

    /// <summary>Carpeta de Google Drive donde se guardan los ZIP.</summary>
    public string DriveFolder { get; set; } = "RNX Cache Cleaner Backups";

    public string ShaderPath { get; set; } = DefaultShaderPath;

    /// <summary>.reg de raton propio (vacio = el incluido: configuracion de raton por defecto de Windows).</summary>
    public string RegPath { get; set; } = "";

    /// <summary>Tamano de la fuente personalizada de CS2 (1 = 100 %).</summary>
    public double FontSize { get; set; } = 0.95;

    /// <summary>Color en juegos (digital vibrance), como vibranceGUI.</summary>
    public bool VibranceEnabled { get; set; }
    public int VibranceDefault { get; set; } = 50;
    public bool VibrancePrimaryOnly { get; set; }
    public List<VibranceProfile> VibranceProfiles { get; set; } = [];

    /// <summary>Arrancar con Windows en segundo plano (tarea con permisos de admin).</summary>
    public bool Autostart { get; set; }
    public bool TrayHintShown { get; set; }

    /// <summary>HUD de rendimiento (apagado por defecto).</summary>
    public bool HudEnabled { get; set; }
    public bool HudVisible { get; set; } = true;
    public int HudHotkeyMods { get; set; }
    public int HudHotkeyVk { get; set; }
    public string HudStyle { get; set; } = "a1";
    /// <summary>Fondo de la vista previa del HUD: un juego, "light" o "dark".</summary>
    public string HudScene { get; set; } = "cs2";
    public string HudCorner { get; set; } = "tl";
    public double HudX { get; set; } = 40;
    public double HudY { get; set; } = 40;
    /// <summary>Monitor del HUD (nombre de dispositivo); vacio = el principal. HudX/HudY son pixeles dentro de ese monitor.</summary>
    public string HudMonitor { get; set; } = "";
    public bool HudLocked { get; set; } = true;
    public double HudScale { get; set; } = 1.0;
    public double HudOpacity { get; set; } = 0.58;
    /// <summary>Colores del HUD que cambia el usuario (clave → #RRGGBB). Lo que no este, usa el color por defecto.</summary>
    public Dictionary<string, string> HudColors { get; set; } = [];
    public int HudTempWarm { get; set; } = 70;
    public int HudTempHot { get; set; } = 85;
    /// <summary>Cada cuantos ms se actualiza el HUD (recomendado 250).</summary>
    public int HudRefreshMs { get; set; } = 250;
    /// <summary>Programas quitados del historial de rendimiento.</summary>
    public List<string> HudHistoryIgnore { get; set; } = [];
    /// <summary>Ajustes de Windows aplicados por el usuario desde RNX (ids de WinTweaks).</summary>
    public List<string> WinTweaks { get; set; } = [];
    /// <summary>Drivers PC descartados por el usuario ("dev:nombre|etiqueta" o "comp:id|etiqueta"): no vuelven a salir en los analisis.</summary>
    public List<string> PcIgnore { get; set; } = [];
    /// <summary>PC nuevo: programas de winget que el usuario quiere tener ("id|nombre"). Viaja con los ajustes a Drive.</summary>
    public List<string> NewPcApps { get; set; } = [];
    /// <summary>Dispositivos de tu red ya vistos (MAC), para marcar los nuevos, y los nombres que les pone el usuario.</summary>
    public List<string> LanKnown { get; set; } = [];
    /// <summary>Resultados de la prueba de rendimiento de CS2 (los ultimos 30).</summary>
    public List<BenchRun> BenchRuns { get; set; } = [];
    /// <summary>PC para jugar: puntos que el usuario quiere como estan ("id=valor"); si el valor cambia, se vuelve a revisar.</summary>
    public List<string> GcAccepted { get; set; } = [];
    /// <summary>Que Windows Update no instale drivers. Activado por defecto; RNX lo aplica al arrancar.</summary>
    public bool WuDriversBlock { get; set; } = true;
    /// <summary>Logros de Steam: ver solo los juegos a los que les faltan logros (y desbloquear todo solo en esos).</summary>
    public bool SteamAchMissing { get; set; }
    /// <summary>CS2: mantener desactivadas las optimizaciones de pantalla completa de cs2.exe (se revisa cada 2 min).</summary>
    public bool Cs2NoFso { get; set; } = true;
    /// <summary>Resoluciones personalizadas del usuario ("WxH"): se vuelven a crear si el driver las borra.</summary>
    public List<string> CustomResKept { get; set; } = [];
    public Dictionary<string, string> LanNames { get; set; } = [];
    // Reloj de la barra de tareas (Windows → Mods y arreglos)
    /// <summary>Llevar el color de la app a Windows (seleccion, recuadro del raton, menus, enfasis).</summary>
    public bool WinColors { get; set; }
    // Fondos de pantalla (Personalizacion)
    public List<Wallpapers.Item> WallFavs { get; set; } = [];
    public string WallFit { get; set; } = "fill";
    /// <summary>Monitor donde se aplica ("" = todos). Depende del equipo: no viaja con el backup.</summary>
    public string WallMonitor { get; set; } = "";
    public bool WallAuto { get; set; }
    /// <summary>RNX Drop: carpeta donde se guardan los archivos del movil ("" = Imagenes\RNX Drop) y puerto (0 = automatico).</summary>
    public string DropFolder { get; set; } = "";
    public int DropPort { get; set; }
    public int WallAutoMinutes { get; set; } = 60;
    public int WallAutoNext { get; set; }
    /// <summary>Spicetify: volver a aplicar solo cuando Spotify se actualice (mientras RNX este abierta).</summary>
    public bool SpiceAuto { get; set; } = true;
    /// <summary>Ultima version de Spotify en la que se reaplico automaticamente (para no repetir si falla).</summary>
    public string SpiceAutoDone { get; set; } = "";
    /// <summary>Descargas (Prism): calidad de video (best, 1080, 720, audio), limite (0 = sin limite) y carpeta ("" = la de Prism).
    /// DlLimit es el de antes (MB/s enteros); desde 5.8.4 manda DlLimitKb (KB/s), que admite cualquier valor.</summary>
    public string DlQuality { get; set; } = "best";
    public int DlLimit { get; set; }
    public int DlLimitKb { get; set; }
    /// <summary>Limite efectivo en KB/s: el nuevo, o el de antes pasado a KB/s.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public int DlLimitKbNow => DlLimitKb > 0 ? DlLimitKb : DlLimitKb < 0 ? 0 : DlLimit * 1024;
    public string DlFolder { get; set; } = "";
    public bool ClockEnabled { get; set; }
    public string ClockTop { get; set; } = "%time%";
    public string ClockBottom { get; set; } = "%date%";
    public string ClockTimeFormat { get; set; } = "HH:mm";
    public string ClockDateFormat { get; set; } = "dd/MM/yyyy";
    public string ClockFont { get; set; } = "Segoe UI Variable Text";
    public double ClockSize { get; set; } = 12;
    public bool ClockBold { get; set; }
    /// <summary>"" = automatico (color de texto de la barra), o #RRGGBB.</summary>
    public string ClockColor { get; set; } = "";
    /// <summary>true mientras RNX tiene oculto el reloj de Windows (para reponerlo siempre).</summary>
    public bool ClockHidNative { get; set; }
    /// <summary>Ultimo dia (yyyy-MM-dd) en que se comprobo sola la salud de los discos.</summary>
    public string DiskCheckDay { get; set; } = "";
    public bool HudCpu { get; set; } = true;
    public bool HudRam { get; set; } = true;
    public bool HudGpu { get; set; } = true;
    public bool HudFps { get; set; } = true;
    public bool HudGraph { get; set; } = true;

    /// <summary>Cuenta de Steam elegida en Video CS2.</summary>
    public string VideoAccount { get; set; } = "";

    /// <summary>Video CS2: cada cambio se guarda en todas las cuentas de Steam del PC (no solo en la elegida).</summary>
    public bool VidSyncAll { get; set; }

    /// <summary>Con VidSyncAll: copiar tambien binds, sensibilidad, mira y opciones de juego (no solo el video).</summary>
    public bool VidSyncGame { get; set; }

    /// <summary>Si CS2 pierde la fuente personalizada (al actualizarse), RNX la vuelve a poner sola.</summary>
    public bool FontAuto { get; set; }

    /// <summary>Archivo de la ultima fuente puesta en CS2 (para volver a ponerla). Es de este PC: no viaja.</summary>
    public string FontApplied { get; set; } = "";

    /// <summary>
    /// 5.8.7: arrancar con Windows pasa a venir activado. Se enciende una sola vez (tambien a quien lo tenia apagado);
    /// despues manda lo que elija el usuario. No viaja en el backup (es de este PC).
    /// </summary>
    public bool AutostartDefaulted { get; set; }

    /// <summary>Punto de restauracion de Windows antes de Completa y Todo.</summary>
    public bool RestorePoint { get; set; } = true;

    /// <summary>Limpieza programada: off, logon, daily, weekly; modo quick, full o todo.</summary>
    public string ScheduleFreq { get; set; } = "off";
    public string ScheduleMode { get; set; } = "full";

    /// <summary>Ultima vez que se importo el perfil NVIDIA desde la app.</summary>
    public DateTime? NvidiaApplied { get; set; }

    /// <summary>Huella del plan de energia importado por ultima vez (para reimportarlo si cambia).</summary>
    public string PowerPlanHash { get; set; } = "";

    /// <summary>Idioma (en, es, ru, de, fr, zh), color y apariencia (system, light, dark).</summary>
    public string Language { get; set; } = "en";
    public string Palette { get; set; } = "ambar";
    public string ThemeMode { get; set; } = "system";

    /// <summary>Animaciones de la interfaz: full, soft u off. No depende del ajuste de Windows.</summary>
    public string UiMotion { get; set; } = "full";

    /// <summary>Lo que el usuario ha desmarcado en la lista de Limpieza (solo afecta a su boton).</summary>
    public List<string> HomeSkip { get; set; } = [];

    /// <summary>Canal de actualizaciones: false = normal (solo versiones finales), true = beta (tambien las de prueba).</summary>
    public bool UpdateBeta { get; set; }
    /// <summary>Aviso del admin que el usuario ha cerrado (sale otra vez si el admin publica otro).</summary>
    public long NoticeHidden { get; set; }

    /// <summary>false hasta que el usuario pasa la pantalla de primer arranque.</summary>
    public bool FirstRunDone { get; set; }

    /// <summary>Ultimo modo elegido en la pantalla de inicio: quick, full o todo.</summary>
    public string LastMode { get; set; } = "todo";

    /// <summary>Archivos mas grandes que esto se quedan fuera del ZIP.</summary>
    public int BackupMaxMB { get; set; } = 500;

    /// <summary>Carpetas de userdata que no se guardan (capturas, clips, caches).</summary>
    public List<string> BackupExclude { get; set; } = ["760", "gamerecordings", "inventorymsgcache", "ugc", "ugcmsgcache"];

    /// <summary>Opciones marcadas en "Personalizada" (ids de CleanupCatalog).</summary>
    public List<string> CustomSelection { get; set; } = [];

    /// <summary>Hash del ultimo ZIP subido a Drive por SteamID (para no resubir lo mismo).</summary>
    public Dictionary<string, string> DriveUploaded { get; set; } = [];

    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true };

    /// <summary>
    /// Lo que viaja con el backup a Drive y se restaura en otro PC. Fuera queda lo que
    /// depende del equipo: rutas, plan de energia, .reg propio, tareas programadas...
    /// </summary>
    public sealed class Portable
    {
        public int Format { get; set; } = 1;
        public string? Language { get; set; }
        public string? Palette { get; set; }
        public string? ThemeMode { get; set; }
        public string? UiMotion { get; set; }
        public List<string>? HomeSkip { get; set; }
        public bool? UpdateBeta { get; set; }
        public string? LastMode { get; set; }
        public bool? BackupToDrive { get; set; }
        public string? DriveFolder { get; set; }
        public int? BackupMaxMB { get; set; }
        public List<string>? BackupExclude { get; set; }
        public List<string>? CustomSelection { get; set; }
        public bool? RestorePoint { get; set; }
        public double? FontSize { get; set; }
        public bool? VibranceEnabled { get; set; }
        public int? VibranceDefault { get; set; }
        public bool? VibrancePrimaryOnly { get; set; }
        public List<VibranceProfile>? VibranceProfiles { get; set; }
        public bool? HudEnabled { get; set; }
        public int? HudHotkeyMods { get; set; }
        public int? HudHotkeyVk { get; set; }
        public string? HudStyle { get; set; }
        public string? HudCorner { get; set; }
        public double? HudX { get; set; }
        public double? HudY { get; set; }
        public string? HudMonitor { get; set; }
        public double? HudScale { get; set; }
        public double? HudOpacity { get; set; }
        public Dictionary<string, string>? HudColors { get; set; }
        public int? HudTempWarm { get; set; }
        public int? HudTempHot { get; set; }
        public int? HudRefreshMs { get; set; }
        public List<string>? HudHistoryIgnore { get; set; }
        public bool[]? HudRows { get; set; }
        public List<string>? WinTweaks { get; set; }
        public List<string>? PcIgnore { get; set; }
        public List<string>? NewPcApps { get; set; }
        public bool? Autostart { get; set; }
        public string? ScheduleFreq { get; set; }
        public string? ScheduleMode { get; set; }
        public string? HudScene { get; set; }
        public bool? HudLocked { get; set; }
        public string? VideoAccount { get; set; }
        public bool? VidSyncAll { get; set; }
        public bool? VidSyncGame { get; set; }
        public bool? FontAuto { get; set; }
        public List<string>? LanKnown { get; set; }
        public Dictionary<string, string>? LanNames { get; set; }
        public List<BenchRun>? BenchRuns { get; set; }
        public List<string>? GcAccepted { get; set; }
        public bool? WuDriversBlock { get; set; }
        public List<string>? CustomResKept { get; set; }
        public bool? SteamAchMissing { get; set; }
        public bool? Cs2NoFso { get; set; }
        public bool? WinColors { get; set; }
        public List<Wallpapers.Item>? WallFavs { get; set; }
        public string? WallFit { get; set; }
        public bool? WallAuto { get; set; }
        public int? WallAutoMinutes { get; set; }
        public bool? SpiceAuto { get; set; }
        public string? DlQuality { get; set; }
        public int? DlLimit { get; set; }
        public int? DlLimitKb { get; set; }
        public string? DlFolder { get; set; }
        public string? DropFolder { get; set; }
        public int? DropPort { get; set; }
        public bool? ClockEnabled { get; set; }
        public string? ClockTop { get; set; }
        public string? ClockBottom { get; set; }
        public string? ClockTimeFormat { get; set; }
        public string? ClockDateFormat { get; set; }
        public string? ClockFont { get; set; }
        public double? ClockSize { get; set; }
        public bool? ClockBold { get; set; }
        public string? ClockColor { get; set; }
    }

    public string ExportPortable() => JsonSerializer.Serialize(new Portable
    {
        Language = Language, Palette = Palette, ThemeMode = ThemeMode, UiMotion = UiMotion, HomeSkip = HomeSkip, UpdateBeta = UpdateBeta, LastMode = LastMode,
        BackupToDrive = BackupToDrive, DriveFolder = DriveFolder, BackupMaxMB = BackupMaxMB,
        BackupExclude = BackupExclude, CustomSelection = CustomSelection, RestorePoint = RestorePoint,
        FontSize = FontSize, VibranceEnabled = VibranceEnabled, VibranceDefault = VibranceDefault,
        VibrancePrimaryOnly = VibrancePrimaryOnly, VibranceProfiles = VibranceProfiles,
        HudEnabled = HudEnabled, HudHotkeyMods = HudHotkeyMods, HudHotkeyVk = HudHotkeyVk, HudStyle = HudStyle, HudCorner = HudCorner,
        HudX = HudX, HudY = HudY, HudMonitor = HudMonitor, HudScale = HudScale, HudOpacity = HudOpacity, HudColors = HudColors, HudTempWarm = HudTempWarm, HudTempHot = HudTempHot, HudRefreshMs = HudRefreshMs, HudHistoryIgnore = HudHistoryIgnore, HudRows = [HudCpu, HudRam, HudGpu, HudFps, HudGraph],
        WinTweaks = WinTweaks, PcIgnore = PcIgnore, NewPcApps = NewPcApps, WinColors = WinColors,
        Autostart = Autostart, ScheduleFreq = ScheduleFreq, ScheduleMode = ScheduleMode, HudScene = HudScene, HudLocked = HudLocked, VideoAccount = VideoAccount, VidSyncAll = VidSyncAll, VidSyncGame = VidSyncGame, FontAuto = FontAuto, LanKnown = LanKnown, LanNames = LanNames, BenchRuns = BenchRuns, GcAccepted = GcAccepted, WuDriversBlock = WuDriversBlock, CustomResKept = CustomResKept, SteamAchMissing = SteamAchMissing, Cs2NoFso = Cs2NoFso,
        WallFavs = WallFavs, WallFit = WallFit, WallAuto = WallAuto, WallAutoMinutes = WallAutoMinutes, SpiceAuto = SpiceAuto, DlQuality = DlQuality, DlLimit = DlLimit, DlLimitKb = DlLimitKb, DlFolder = DlFolder, DropFolder = DropFolder, DropPort = DropPort,
        ClockEnabled = ClockEnabled, ClockTop = ClockTop, ClockBottom = ClockBottom, ClockTimeFormat = ClockTimeFormat, ClockDateFormat = ClockDateFormat,
        ClockFont = ClockFont, ClockSize = ClockSize, ClockBold = ClockBold, ClockColor = ClockColor,
    }, Json);

    /// <summary>Aplica lo que venga en el json (lo que no venga, se queda como esta).</summary>
    public void ImportPortable(string json)
    {
        var p = JsonSerializer.Deserialize<Portable>(json) ?? throw new InvalidDataException("rnx_settings.json");
        if (p.Language is { } l) Language = l;
        if (p.Palette is { } pa) Palette = pa;
        if (p.ThemeMode is { } tm) ThemeMode = tm;
        if (p.UiMotion is { } um) UiMotion = um;
        if (p.HomeSkip is { } hsk) HomeSkip = hsk;
        if (p.UpdateBeta is { } ub) UpdateBeta = ub;
        if (p.LastMode is { } lm) LastMode = lm;
        if (p.BackupToDrive is { } bd) BackupToDrive = bd;
        if (p.DriveFolder is { } df) DriveFolder = df;
        if (p.BackupMaxMB is { } mb) BackupMaxMB = mb;
        if (p.BackupExclude is { } be) BackupExclude = be;
        if (p.CustomSelection is { } cs) CustomSelection = cs;
        if (p.RestorePoint is { } rp) RestorePoint = rp;
        if (p.FontSize is { } fs) FontSize = fs;
        if (p.VibranceEnabled is { } ve) VibranceEnabled = ve;
        if (p.VibranceDefault is { } vd) VibranceDefault = vd;
        if (p.VibrancePrimaryOnly is { } vp) VibrancePrimaryOnly = vp;
        if (p.VibranceProfiles is { } vl) VibranceProfiles = vl;
        if (p.HudEnabled is { } he) HudEnabled = he;
        if (p.HudHotkeyMods is { } hm) HudHotkeyMods = hm;
        if (p.HudHotkeyVk is { } hk) HudHotkeyVk = hk;
        if (p.HudStyle is { } hs) HudStyle = hs;
        if (p.HudCorner is { } hc) HudCorner = hc;
        if (p.HudX is { } hx) HudX = hx;
        if (p.HudMonitor is { } hmon) HudMonitor = hmon;
        if (p.HudY is { } hy) HudY = hy;
        if (p.HudScale is { } hsc) HudScale = hsc;
        if (p.HudOpacity is { } ho) HudOpacity = ho;
        if (p.HudColors is { } hcol) HudColors = hcol;
        if (p.HudTempWarm is { } htw) HudTempWarm = htw;
        if (p.HudTempHot is { } hth) HudTempHot = hth;
        if (p.HudRefreshMs is { } hrm) HudRefreshMs = hrm;
        if (p.HudHistoryIgnore is { } hhi) HudHistoryIgnore = hhi;
        if (p.HudRows is { Length: 5 } hr) (HudCpu, HudRam, HudGpu, HudFps, HudGraph) = (hr[0], hr[1], hr[2], hr[3], hr[4]);
        if (p.WinTweaks is { } wt) WinTweaks = wt;
        if (p.PcIgnore is { } pi) PcIgnore = pi;
        if (p.NewPcApps is { } npa) NewPcApps = npa;
        if (p.Autostart is { } x0) Autostart = x0;
        if (p.ScheduleFreq is { } x1) ScheduleFreq = x1;
        if (p.ScheduleMode is { } x2) ScheduleMode = x2;
        if (p.HudScene is { } x3) HudScene = x3;
        if (p.HudLocked is { } x4) HudLocked = x4;
        if (p.VideoAccount is { } x5) VideoAccount = x5;
        if (p.VidSyncAll is { } vsa) VidSyncAll = vsa;
        if (p.VidSyncGame is { } vsg) VidSyncGame = vsg;
        if (p.FontAuto is { } fau) FontAuto = fau;
        if (p.LanKnown is { } x6) LanKnown = x6;
        if (p.LanNames is { } x7) LanNames = x7;
        if (p.BenchRuns is { } x8) BenchRuns = x8;
        if (p.GcAccepted is { } x9) GcAccepted = x9;
        if (p.CustomResKept is { } crk) CustomResKept = crk;
        if (p.SteamAchMissing is { } sam) SteamAchMissing = sam;
        if (p.Cs2NoFso is { } fso) Cs2NoFso = fso;
        if (p.WuDriversBlock is { } x10) WuDriversBlock = x10;
        if (p.WinColors is { } wc) WinColors = wc;
        if (p.WallFavs is { } wf) WallFavs = wf;
        if (p.WallFit is { } wfit) WallFit = wfit;
        if (p.WallAuto is { } wa) WallAuto = wa;
        if (p.WallAutoMinutes is { } wam) WallAutoMinutes = wam;
        if (p.SpiceAuto is { } spa) SpiceAuto = spa;
        if (p.DlQuality is { } dq) DlQuality = dq;
        if (p.DlLimit is { } dl) DlLimit = dl;
        if (p.DlLimitKb is { } dlk) DlLimitKb = dlk;
        if (p.DlFolder is { } dlf && (dlf.Length == 0 || Directory.Exists(dlf))) DlFolder = dlf;
        if (p.DropFolder is { } dfo) DropFolder = dfo;
        if (p.DropPort is { } dpo) DropPort = dpo;
        if (p.ClockEnabled is { } ce) ClockEnabled = ce;
        if (p.ClockTop is { } ct) ClockTop = ct;
        if (p.ClockBottom is { } cb) ClockBottom = cb;
        if (p.ClockTimeFormat is { } ctf) ClockTimeFormat = ctf;
        if (p.ClockDateFormat is { } cdf) ClockDateFormat = cdf;
        if (p.ClockFont is { } cf) ClockFont = cf;
        if (p.ClockSize is { } cs2) ClockSize = cs2;
        if (p.ClockBold is { } cbo) ClockBold = cbo;
        if (p.ClockColor is { } cc) ClockColor = cc;
        FirstRunDone = true;
    }

    public static Settings Load()
    {
        try
        {
            if (File.Exists(AppPaths.Settings))
                return JsonSerializer.Deserialize<Settings>(File.ReadAllText(AppPaths.Settings)) ?? new Settings();
        }
        catch (Exception ex)
        {
            // Ajustes rotos: se empieza de cero, pero antes se aparta una copia (el siguiente Save los pisaria)
            try { File.Copy(AppPaths.Settings, AppPaths.Settings + $".bad-{DateTime.Now:yyyyMMdd-HHmmss}", true); } catch { }
            try { Logger.Warn(T("lg.settingsFail", ex.Message)); } catch { }
        }
        return new Settings();
    }

    /// <summary>Guarda los ajustes; false si no se pudo (queda en el registro).</summary>
    public bool Save()
    {
        try
        {
            AppPaths.Ensure();
            var tmp = AppPaths.Settings + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(this, Json));
            File.Move(tmp, AppPaths.Settings, overwrite: true);
            return true;
        }
        catch (Exception ex) { Logger.Warn(T("lg.settingsFail", ex.Message)); return false; }
    }
}

public sealed class BenchRun
{
    public DateTime Date { get; set; }
    public string Note { get; set; } = "";
    public double Avg { get; set; }
    public double Low1 { get; set; }
    public double Low01 { get; set; }
    public double Seconds { get; set; }
    public int Frames { get; set; }
}
