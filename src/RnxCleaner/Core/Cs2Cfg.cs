using System.IO;
using System.Text;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Lectura y escritura de un bloque de los .vcfg de CS2 ("config" { "convars" { "clave" "valor" } }).
/// Respeta el resto del archivo tal cual (saltos CRLF, tabuladores, BOM, solo lectura) y escribe de forma atomica
/// (archivo temporal + mover) para que un corte o un disco lleno no deje el archivo vacio.
/// </summary>
public static partial class Cs2Cfg
{
    [GeneratedRegex("^(\\s*)\"([^\"]+)\"(\\s+)\"([^\"]*)\"(.*)$")]
    private static partial Regex Kv();

    private sealed record Doc(List<string> Lines, string Nl, bool Bom);

    private static Doc Load(string file)
    {
        var bytes = File.ReadAllBytes(file);
        bool bom = bytes.Length >= 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF;
        var text = new UTF8Encoding(false).GetString(bytes, bom ? 3 : 0, bytes.Length - (bom ? 3 : 0));
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Replace("\r\n", "\n").Split('\n').ToList();
        if (lines.Count > 0 && lines[^1].Length == 0) lines.RemoveAt(lines.Count - 1);
        return new Doc(lines, nl, bom);
    }

    /// <summary>Linea del "{" y del "}" del bloque (null si no esta).</summary>
    private static (int Open, int Close)? Find(List<string> lines, string block)
    {
        for (int i = 0; i < lines.Count; i++)
        {
            if (lines[i].Trim() != $"\"{block}\"") continue;
            int open = i + 1;
            while (open < lines.Count && lines[open].Trim().Length == 0) open++;
            if (open >= lines.Count || lines[open].Trim() != "{") continue;
            int depth = 0;
            for (int j = open; j < lines.Count; j++)
            {
                var t = lines[j].Trim();
                if (t == "{") depth++;
                else if (t == "}" && --depth == 0) return (open, j);
            }
        }
        return null;
    }

    /// <summary>Pares clave/valor del bloque, en orden (solo el primer nivel).</summary>
    public static List<KeyValuePair<string, string>> Read(string file, string block)
    {
        var res = new List<KeyValuePair<string, string>>();
        if (!File.Exists(file)) return res;
        var d = Load(file);
        if (Find(d.Lines, block) is not { } b) return res;
        int depth = 0;
        for (int i = b.Open + 1; i < b.Close; i++)
        {
            var t = d.Lines[i].Trim();
            if (t == "{") { depth++; continue; }
            if (t == "}") { depth--; continue; }
            if (depth == 0 && Kv().Match(d.Lines[i]) is { Success: true } m)
                res.Add(new(m.Groups[2].Value, m.Groups[4].Value));
        }
        return res;
    }

    public static Dictionary<string, string> ReadMap(string file, string block, StringComparer? cmp = null)
    {
        var map = new Dictionary<string, string>(cmp ?? StringComparer.OrdinalIgnoreCase);
        foreach (var kv in Read(file, block)) map[kv.Key] = kv.Value;
        return map;
    }

    /// <summary>
    /// Cambia claves del bloque: valor = poner (o anadir al final del bloque), null = quitar.
    /// Si el archivo o el bloque no existen se crean ("config" { "bloque" { } }).
    /// </summary>
    public static void Write(string file, string block, IReadOnlyDictionary<string, string?> changes, StringComparer? cmp = null)
    {
        cmp ??= StringComparer.OrdinalIgnoreCase;
        Doc d = File.Exists(file) ? Load(file) : new Doc(["\"config\"", "{", "}"], "\r\n", false);
        var lines = d.Lines;
        if (Find(lines, block) is null)
        {
            int last = lines.FindLastIndex(l => l.Trim() == "}");
            if (last < 0) { lines.AddRange(["\"config\"", "{", "}"]); last = lines.Count - 1; }
            lines.InsertRange(last, [$"\t\"{block}\"", "\t{", "\t}"]);
        }
        var (open, close) = Find(lines, block)!.Value;
        var pending = new Dictionary<string, string?>(changes, cmp);
        int depth = 0;
        string indent = "\t\t";
        for (int i = open + 1; i < close; i++)
        {
            var t = lines[i].Trim();
            if (t == "{") { depth++; continue; }
            if (t == "}") { depth--; continue; }
            if (depth != 0 || Kv().Match(lines[i]) is not { Success: true } m) continue;
            indent = m.Groups[1].Value;
            if (!pending.Remove(m.Groups[2].Value, out var v)) continue;
            if (v is null) { lines.RemoveAt(i); i--; close--; }
            else lines[i] = $"{m.Groups[1].Value}\"{m.Groups[2].Value}\"{m.Groups[3].Value}\"{v}\"{m.Groups[5].Value}";
        }
        var add = pending.Where(p => p.Value is not null).Select(p => $"{indent}\"{p.Key}\"\t\t\"{p.Value}\"").ToList();
        lines.InsertRange(close, add);
        Save(file, string.Join(d.Nl, lines) + d.Nl, d.Bom);
    }

    /// <summary>Escribe texto de forma atomica conservando el atributo de solo lectura.</summary>
    public static void Save(string file, string text, bool bom = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(file)!);
        var tmp = file + ".rnxtmp";
        File.WriteAllText(tmp, text, new UTF8Encoding(bom));
        bool ro = File.Exists(file) && File.GetAttributes(file).HasFlag(FileAttributes.ReadOnly);
        if (ro) File.SetAttributes(file, File.GetAttributes(file) & ~FileAttributes.ReadOnly);
        try { File.Move(tmp, file, true); }
        finally
        {
            if (File.Exists(tmp)) File.Delete(tmp);
            if (ro) File.SetAttributes(file, File.GetAttributes(file) | FileAttributes.ReadOnly);
        }
    }
}
