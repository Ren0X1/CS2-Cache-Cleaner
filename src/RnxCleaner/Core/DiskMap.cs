using System.Collections.Concurrent;
using System.IO;

namespace RnxCleaner.Core;

/// <summary>
/// Mapa del disco: lo que ocupa cada carpeta. Solo lee; no borra nada. Los enlaces (puntos de union, OneDrive sin
/// descargar...) no se siguen, para no contar dos veces ni descargar archivos de la nube.
/// </summary>
public static class DiskMap
{
    public sealed class Node(string name, string path, Node? parent)
    {
        public string Name { get; } = name;
        public string Path { get; } = path;
        public Node? Parent { get; } = parent;
        public long Size;
        /// <summary>Lo que ocupan los archivos sueltos de esta carpeta (sin las subcarpetas).</summary>
        public long FilesSize;
        public int FileCount;
        public List<Node> Children { get; } = [];
        public bool Denied;
    }

    private static readonly EnumerationOptions Opts = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = false, ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline,
    };

    /// <summary>Recorre <paramref name="root"/> entero. <paramref name="progress"/> recibe cuantas carpetas lleva.</summary>
    public static Node Scan(string root, IProgress<int>? progress, CancellationToken ct)
    {
        var top = new Node(root, root, null);
        int seen = 0;
        void Walk(Node n, bool parallel)
        {
            ct.ThrowIfCancellationRequested();
            DirectoryInfo dir = new(n.Path);
            try
            {
                foreach (var f in dir.EnumerateFiles("*", Opts)) { n.FilesSize += f.Length; n.FileCount++; }
                foreach (var d in dir.EnumerateDirectories("*", Opts)) n.Children.Add(new Node(d.Name, d.FullName, n));
            }
            catch (UnauthorizedAccessException) { n.Denied = true; }
            catch (IOException) { n.Denied = true; }
            if (Interlocked.Increment(ref seen) % 500 == 0) progress?.Report(seen);
            // El primer nivel en paralelo: en un SSD el recorrido va mucho mas rapido
            if (parallel) Parallel.ForEach(n.Children, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 8 }, c => Walk(c, false));
            else foreach (var c in n.Children) Walk(c, false);
            n.Size = n.FilesSize + n.Children.Sum(c => c.Size);
            n.Children.Sort((a, b) => b.Size.CompareTo(a.Size));
        }
        Walk(top, true);
        progress?.Report(seen);
        return top;
    }

    /// <summary>Unidades fijas con su espacio, para elegir cual mirar.</summary>
    public static List<(string Root, string Label, long Size, long Free)> Drives() =>
        [.. DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed && d.IsReady)
            .Select(d => (d.RootDirectory.FullName, d.Name.TrimEnd('\\') + (string.IsNullOrWhiteSpace(d.VolumeLabel) ? "" : " " + d.VolumeLabel), d.TotalSize, d.TotalFreeSpace))];

    // ------------------------------------------------------------------
    //  Mapa de bloques (squarified, Bruls et al.)
    // ------------------------------------------------------------------
    public readonly record struct Tile(int Index, double X, double Y, double W, double H);

    /// <summary>Reparte el rectangulo entre los valores (de mayor a menor) con bloques lo mas cuadrados posible.</summary>
    public static List<Tile> Squarify(IReadOnlyList<double> values, double x, double y, double w, double h)
    {
        var tiles = new List<Tile>();
        double total = values.Sum();
        if (total <= 0 || w <= 0 || h <= 0) return tiles;
        var scaled = values.Select(v => v * w * h / total).ToList();
        int i = 0;
        while (i < scaled.Count)
        {
            double side = Math.Min(w, h);
            int end = i + 1;
            double Worst(int a, int b)
            {
                double s = 0, mx = 0, mn = double.MaxValue;
                for (int k = a; k < b; k++) { s += scaled[k]; mx = Math.Max(mx, scaled[k]); mn = Math.Min(mn, scaled[k]); }
                return Math.Max(side * side * mx / (s * s), s * s / (side * side * mn));
            }
            while (end < scaled.Count && Worst(i, end + 1) <= Worst(i, end)) end++;
            double rowSum = 0;
            for (int k = i; k < end; k++) rowSum += scaled[k];
            double thick = rowSum / side, pos = 0;
            for (int k = i; k < end; k++)
            {
                double len = scaled[k] / thick;
                tiles.Add(w >= h ? new Tile(k, x, y + pos, thick, len) : new Tile(k, x + pos, y, len, thick));
                pos += len;
            }
            if (w >= h) { x += thick; w -= thick; } else { y += thick; h -= thick; }
            i = end;
        }
        return tiles;
    }
}

/// <summary>
/// Archivos duplicados: mismo tamano, mismo comienzo y mismo contenido entero (SHA-256). Solo lee; borrar lo decide
/// el usuario y va a la Papelera.
/// </summary>
public static class Duplicates
{
    public sealed record FileEntry(string Path, long Size, DateTime Modified);
    public sealed record Group(long Size, List<FileEntry> Files)
    {
        public long Wasted => Size * (Files.Count - 1);
    }

    private static readonly EnumerationOptions Opts = new()
    {
        IgnoreInaccessible = true, RecurseSubdirectories = true, ReturnSpecialDirectories = false,
        AttributesToSkip = FileAttributes.ReparsePoint | FileAttributes.Offline | FileAttributes.System,
    };

    /// <summary>Las carpetas del usuario donde suelen acabar las copias.</summary>
    public static List<string> DefaultFolders()
    {
        var list = new[]
        {
            Environment.SpecialFolder.Desktop, Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures,
            Environment.SpecialFolder.MyVideos, Environment.SpecialFolder.MyMusic,
        }.Select(Environment.GetFolderPath).ToList();
        list.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"));
        return [.. list.Where(Directory.Exists).Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>Busca duplicados. <paramref name="progress"/>: (fase 0 = listar, 1 = comparar; avance 0-1).</summary>
    public static List<Group> Find(IEnumerable<string> folders, long minSize, IProgress<(int Phase, double Value)>? progress, CancellationToken ct)
    {
        // 1) Por tamano: dos archivos de distinto tamano nunca son iguales
        var bySize = new Dictionary<long, List<FileEntry>>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int listed = 0;
        foreach (var root in folders)
            foreach (var f in new DirectoryInfo(root).EnumerateFiles("*", Opts))
            {
                ct.ThrowIfCancellationRequested();
                if (f.Length < minSize || !seen.Add(f.FullName)) continue;
                if (!bySize.TryGetValue(f.Length, out var l)) bySize[f.Length] = l = [];
                l.Add(new FileEntry(f.FullName, f.Length, f.LastWriteTime));
                if (++listed % 2000 == 0) progress?.Report((0, listed));
            }
        var candidates = bySize.Values.Where(l => l.Count > 1).ToList();
        long totalBytes = candidates.Sum(l => l.Sum(f => f.Size)), doneBytes = 0;

        var result = new ConcurrentBag<Group>();
        // 2) Por el primer trozo y 3) por el contenido entero
        Parallel.ForEach(candidates, new ParallelOptions { CancellationToken = ct, MaxDegreeOfParallelism = 4 }, same =>
        {
            foreach (var byHead in same.GroupBy(f => Hash(f.Path, 64 * 1024)).Where(g => g.Key is not null && g.Count() > 1))
            {
                // Si el archivo cabe entero en el primer trozo, ya se ha comparado todo
                var full = same[0].Size <= 64 * 1024 ? [byHead] : byHead.GroupBy(f => Hash(f.Path, long.MaxValue)).Where(g => g.Key is not null && g.Count() > 1);
                foreach (var g in full)
                    result.Add(new Group(same[0].Size, [.. g.OrderBy(f => f.Modified)]));
            }
            progress?.Report((1, totalBytes == 0 ? 1 : (double)Interlocked.Add(ref doneBytes, same.Sum(f => f.Size)) / totalBytes));
        });
        return [.. result.OrderByDescending(g => g.Wasted)];
    }

    private static string? Hash(string path, long limit)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan);
            using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(System.Security.Cryptography.HashAlgorithmName.SHA256);
            var buf = new byte[1 << 16];
            long left = limit;
            int n;
            while (left > 0 && (n = fs.Read(buf, 0, (int)Math.Min(buf.Length, left))) > 0) { sha.AppendData(buf, 0, n); left -= n; }
            return Convert.ToHexString(sha.GetHashAndReset());
        }
        catch { return null; }
    }

    /// <summary>A la Papelera de reciclaje, para poder recuperarlos.</summary>
    public static (int Ok, int Failed) Recycle(IEnumerable<string> files)
    {
        int ok = 0, failed = 0;
        foreach (var f in files)
        {
            try
            {
                Microsoft.VisualBasic.FileIO.FileSystem.DeleteFile(f, Microsoft.VisualBasic.FileIO.UIOption.OnlyErrorDialogs, Microsoft.VisualBasic.FileIO.RecycleOption.SendToRecycleBin);
                ok++;
            }
            catch (Exception ex) { failed++; Logger.Detail("DUPLICADOS: " + f + ": " + ex.Message); }
        }
        return (ok, failed);
    }
}
