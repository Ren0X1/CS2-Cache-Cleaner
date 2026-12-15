using System.ComponentModel;
using System.IO;
using System.Text.Json;

namespace RnxCleaner.Core;

/// <summary>
/// Carpetas vacias y archivos de 0 bytes de todos los discos fijos. Buscar solo lee; borrar vuelve a comprobar cada elemento
/// y guarda las rutas, asi que se pueden volver a crear. Windows y las carpetas del sistema no se recorren nunca.
/// </summary>
public static class EmptyItems
{
    public sealed class Item(string path, bool isDir, bool caution) : INotifyPropertyChanged
    {
        public string Path { get; } = path;
        public bool IsDir { get; } = isDir;
        /// <summary>Programas, juegos, datos de aplicaciones o proyectos: se ensena sin marcar.</summary>
        public bool Caution { get; } = caution;
        public string Kind => Loc.T(IsDir ? "ei.k.dir" : "ei.k.file");
        private bool _sel = !caution;
        public bool Selected { get => _sel; set { if (_sel == value) return; _sel = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    public sealed record Deleted(string Path, bool IsDir, int Attributes);
    public sealed record Result(int Files, int Dirs, int Skipped, int Failed);

    /// <summary>Con valor, la lista para deshacer va a otro archivo (prueba interna).</summary>
    internal static string? UndoOverride;
    private static string UndoFile => UndoOverride ?? Path.Combine(AppPaths.Root, "undo", "empty_items.json");

    private const FileAttributes Cloud = (FileAttributes)0x440000 | FileAttributes.Offline;   // RECALL_ON_OPEN / RECALL_ON_DATA_ACCESS: OneDrive solo en la nube

    private static readonly HashSet<string> RootNever = new(StringComparer.OrdinalIgnoreCase)
    {
        "$Recycle.Bin", "System Volume Information", "Recovery", "Boot", "EFI", "PerfLogs", "Config.Msi", "$WinREAgent", "$SysReset", "$Windows.~BT", "$Windows.~WS",
        "Windows", "Windows.old", "MSOCache", "Documents and Settings", "OneDriveTemp", "WindowsApps", "WpSystem", "WUDownloadCache", "DeliveryOptimization", "found.000",
    };
    private static readonly HashSet<string> RootCaution = new(StringComparer.OrdinalIgnoreCase)
        { "Program Files", "Program Files (x86)", "ProgramData", "XboxGames", "SteamLibrary", "Riot Games", "Games", "Juegos", "inetpub" };
    private static readonly HashSet<string> CautionNames = new(StringComparer.OrdinalIgnoreCase)
        { "AppData", "node_modules", "steamapps", "site-packages", "__pycache__", "venv", "Epic Games", "Saved Games", "My Games", "RNX", "WindowsPowerShell", "PowerShell" };
    private static readonly HashSet<string> ProjectMarks = new(StringComparer.OrdinalIgnoreCase)
        { ".git", ".svn", ".hg", "package.json", "pyproject.toml", "requirements.txt", "Cargo.toml", "go.mod", "pom.xml", "build.gradle", "CMakeLists.txt", "Makefile", "composer.json", ".gitignore", ".gitkeep" };

    public static List<string> Drives() =>
        DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady).Select(d => d.RootDirectory.FullName).ToList();

    // ------------------------------------------------------------------
    //  Buscar
    // ------------------------------------------------------------------
    private sealed class Scan(CancellationToken ct, IProgress<(int Dirs, int Found, string Path)>? progress)
    {
        public readonly List<Item> Items = [];
        private int _dirs;
        private long _last;
        private readonly string _win = Sys.WinDir.TrimEnd('\\');
        private readonly string _users = Path.GetDirectoryName(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)) ?? @"C:\Users";

        /// <summary>true si dentro no hay ningun archivo (solo, como mucho, carpetas tambien vacias).</summary>
        public bool Walk(DirectoryInfo dir, int depth, bool caution, bool userArea)
        {
            ct.ThrowIfCancellationRequested();
            _dirs++;
            if (Environment.TickCount64 - _last > 150) { _last = Environment.TickCount64; progress?.Report((_dirs, Items.Count, dir.FullName)); }

            List<FileSystemInfo> entries;
            // Sin permiso o con error: no se sabe que hay dentro, asi que no cuenta como vacia
            try { entries = [.. dir.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 })]; }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or System.Security.SecurityException) { return false; }

            if (!caution)
                caution = entries.Any(e => ProjectMarks.Contains(e.Name) || e.Name.EndsWith(".sln", StringComparison.OrdinalIgnoreCase) || e.Name.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)
                                           // Una carpeta con ejecutables es un programa o un juego (salvo Descargas, Escritorio...)
                                           || !userArea && depth > 0 && e is FileInfo && e.Extension.ToLowerInvariant() is ".exe" or ".dll");
            bool empty = true;
            var emptyDirs = new List<DirectoryInfo>();
            foreach (var e in entries)
            {
                FileAttributes a;
                try { a = e.Attributes; } catch { empty = false; continue; }
                if ((a & (FileAttributes.ReparsePoint | FileAttributes.System | Cloud)) != 0) { empty = false; continue; }
                if (e is DirectoryInfo d)
                {
                    if (depth == 0 && RootNever.Contains(d.Name) || Never(d.FullName)) { empty = false; continue; }
                    bool known = IsProfileChild(dir.FullName);   // Documentos, Descargas, Imagenes...: la carpeta en si se queda
                    bool c = caution || d.Name.StartsWith('.') || CautionNames.Contains(d.Name) || depth == 0 && RootCaution.Contains(d.Name);
                    bool sub = Walk(d, depth + 1, c, userArea || known && !c);
                    if (sub && !known && !ParentIsUsers(dir.FullName) && !(depth == 0 && RootCaution.Contains(d.Name))) emptyDirs.Add(d);
                    else empty = false;
                }
                else
                {
                    empty = false;
                    long len;
                    try { len = ((FileInfo)e).Length; } catch { continue; }
                    // En la raiz del disco no se toca ningun archivo
                    if (len == 0 && depth > 0) Items.Add(new Item(e.FullName, false, caution || e.Name.StartsWith('.') || e.Name.Equals("__init__.py", StringComparison.OrdinalIgnoreCase)));
                }
            }
            // Si la propia carpeta esta vacia ya la apunta quien la contiene; si no, se apuntan aqui las de dentro
            if (!empty || depth == 0)
                foreach (var d in emptyDirs)
                    Items.Add(new Item(d.FullName, true, caution || d.Name.StartsWith('.') || CautionNames.Contains(d.Name)));
            return empty;
        }

        private bool Never(string p) =>
            p.Equals(_win, StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(@"\ProgramData\Microsoft", StringComparison.OrdinalIgnoreCase) || p.EndsWith(@"\ProgramData\Packages", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(@"\ProgramData\Package Cache", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(@"\AppData\Local\Microsoft", StringComparison.OrdinalIgnoreCase) || p.EndsWith(@"\AppData\Roaming\Microsoft", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(@"\AppData\LocalLow\Microsoft", StringComparison.OrdinalIgnoreCase) || p.EndsWith(@"\AppData\Local\Packages", StringComparison.OrdinalIgnoreCase)
            || p.EndsWith(@"\Program Files\WindowsApps", StringComparison.OrdinalIgnoreCase) || p.EndsWith(@"\Program Files\Windows Defender", StringComparison.OrdinalIgnoreCase)
            || p.Equals(AppPaths.Root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

        private bool ParentIsUsers(string parent) => parent.TrimEnd('\\').Equals(_users, StringComparison.OrdinalIgnoreCase);
        private bool IsProfileChild(string parent) => Path.GetDirectoryName(parent.TrimEnd('\\')) is { } up && up.Equals(_users, StringComparison.OrdinalIgnoreCase);
    }

    public static List<Item> Find(IEnumerable<string> roots, IProgress<(int Dirs, int Found, string Path)>? progress, CancellationToken ct)
    {
        var s = new Scan(ct, progress);
        // Pila amplia: hay arboles de carpetas muy profundos
        Exception? error = null;
        var t = new Thread(() => { try { foreach (var r in roots) s.Walk(new DirectoryInfo(r), 0, false, false); } catch (Exception ex) { error = ex; } }, 64 * 1024 * 1024) { IsBackground = true, Name = "RNX carpetas vacias" };
        t.Start(); t.Join();
        if (error is OperationCanceledException) throw new OperationCanceledException(ct);
        if (error is not null) throw error;
        return [.. s.Items.OrderBy(i => i.Path, StringComparer.OrdinalIgnoreCase)];
    }

    // ------------------------------------------------------------------
    //  Borrar y volver a crear
    // ------------------------------------------------------------------
    public static Result Delete(IReadOnlyList<Item> items, IProgress<int>? progress, CancellationToken ct)
    {
        var done = new List<Deleted>();
        int files = 0, dirs = 0, skipped = 0, failed = 0, n = 0;
        try
        {
            foreach (var it in items)
            {
                if (ct.IsCancellationRequested) break;
                if (++n % 50 == 0) progress?.Report(n);
                try
                {
                    if (it.IsDir) { if (DeleteTree(new DirectoryInfo(it.Path), done)) dirs++; else skipped++; }
                    else
                    {
                        var f = new FileInfo(it.Path);
                        // Puede haber cambiado desde la busqueda
                        if (!f.Exists || f.Length != 0 || (f.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System | Cloud)) != 0) { skipped++; continue; }
                        var a = f.Attributes;
                        if (f.IsReadOnly) f.IsReadOnly = false;
                        f.Delete();
                        done.Add(new(it.Path, false, (int)a));
                        files++;
                    }
                }
                catch { failed++; }
            }
        }
        finally { if (done.Count > 0) Remember(done); }
        return new Result(files, dirs, skipped, failed);
    }

    /// <summary>Borra la carpeta solo si sigue sin ningun archivo dentro. Nunca borra recursivamente a ciegas: cada carpeta se quita vacia.</summary>
    private static bool DeleteTree(DirectoryInfo root, List<Deleted> done)
    {
        if (!root.Exists) return false;
        var all = new List<DirectoryInfo>();
        var stack = new Stack<DirectoryInfo>([root]);
        while (stack.Count > 0)
        {
            var d = stack.Pop();
            if ((d.Attributes & (FileAttributes.ReparsePoint | FileAttributes.System)) != 0) return false;
            all.Add(d);
            foreach (var e in d.EnumerateFileSystemInfos("*", new EnumerationOptions { IgnoreInaccessible = false, AttributesToSkip = 0 }))
            {
                if (e is not DirectoryInfo sub) return false;
                stack.Push(sub);
            }
        }
        foreach (var d in all.OrderByDescending(d => d.FullName.Length))
        {
            var a = d.Attributes;
            if (a.HasFlag(FileAttributes.ReadOnly)) d.Attributes = a & ~FileAttributes.ReadOnly;
            d.Delete(false);
            done.Add(new(d.FullName, true, (int)a));
        }
        return true;
    }

    private static List<List<Deleted>> History()
    {
        try { return JsonSerializer.Deserialize<List<List<Deleted>>>(File.ReadAllText(UndoFile)) ?? []; } catch { return []; }
    }

    private static void SaveHistory(List<List<Deleted>> h)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(UndoFile)!);
        var tmp = UndoFile + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(h));
        File.Move(tmp, UndoFile, true);
    }

    private static void Remember(List<Deleted> done)
    {
        var h = History();
        h.Add(done);
        if (h.Count > 10) h.RemoveRange(0, h.Count - 10);
        SaveHistory(h);
    }

    /// <summary>Elementos del ultimo borrado que se pueden volver a crear.</summary>
    public static int UndoCount => History() is { Count: > 0 } h ? h[^1].Count : 0;

    /// <summary>Vuelve a crear lo del ultimo borrado (lo que ya exista no se toca).</summary>
    public static (int Done, int Failed) Undo()
    {
        var h = History();
        if (h.Count == 0) return (0, 0);
        int ok = 0, bad = 0;
        // Primero las carpetas, de fuera a dentro
        foreach (var d in h[^1].OrderByDescending(x => x.IsDir).ThenBy(x => x.Path.Length))
        {
            try
            {
                if (d.IsDir)
                {
                    if (!Directory.Exists(d.Path)) { Directory.CreateDirectory(d.Path); new DirectoryInfo(d.Path).Attributes = (FileAttributes)d.Attributes; }
                }
                else if (!File.Exists(d.Path))
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(d.Path)!);
                    using (new FileStream(d.Path, FileMode.CreateNew)) { }
                    File.SetAttributes(d.Path, (FileAttributes)d.Attributes);
                }
                ok++;
            }
            catch { bad++; }
        }
        h.RemoveAt(h.Count - 1);
        SaveHistory(h);
        return (ok, bad);
    }
}
