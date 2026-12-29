using System.Diagnostics;
using System.IO;
using System.Text;

namespace RnxCleaner.Core;

/// <summary>
/// Opciones de lanzamiento de CS2 de cada cuenta: Steam\userdata\&lt;cuenta&gt;\config\localconfig.vdf,
/// UserLocalConfigStore > Software > Valve > Steam > apps > 730 > LaunchOptions.
/// Solo se cambia esa linea; el resto del archivo queda byte a byte. Steam lo reescribe al cerrarse,
/// asi que solo se guarda con Steam cerrado.
/// </summary>
public static class Cs2Launch
{
    private static readonly string[] AppPath = ["userlocalconfigstore", "software", "valve", "steam", "apps", "730"];

    public static string? ConfigFile(Cs2Video.Account a)
    {
        var f = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(a.File)!, "..", "..", "..", "config", "localconfig.vdf"));
        return File.Exists(f) ? f : null;
    }

    private sealed record Tok(string Text, int Start, int End, bool Quoted);

    private static List<Tok> Tokens(string t)
    {
        var list = new List<Tok>();
        for (int i = 0; i < t.Length;)
        {
            char c = t[i];
            if (char.IsWhiteSpace(c)) { i++; continue; }
            if (c == '/' && i + 1 < t.Length && t[i + 1] == '/') { while (i < t.Length && t[i] != '\n') i++; continue; }
            if (c is '{' or '}') { list.Add(new(c.ToString(), i, i + 1, false)); i++; continue; }
            if (c == '"')
            {
                var sb = new StringBuilder(); int s = i++;
                while (i < t.Length && t[i] != '"')
                {
                    if (t[i] == '\\' && i + 1 < t.Length) { sb.Append(t[i + 1] switch { 'n' => '\n', 't' => '\t', var x => x }); i += 2; }
                    else sb.Append(t[i++]);
                }
                i++;
                list.Add(new(sb.ToString(), s, i, true));
                continue;
            }
            int b = i;
            while (i < t.Length && !char.IsWhiteSpace(t[i]) && t[i] is not '{' and not '}' and not '"') i++;
            list.Add(new(t[b..i], b, i, false));
        }
        return list;
    }

    /// <summary>Donde estan el valor de LaunchOptions (si existe) y la llave que cierra el bloque 730.</summary>
    private static (Tok? Value, int CloseBrace, int Depth) Locate(string t)
    {
        var toks = Tokens(t);
        var stack = new List<string>();
        string? key = null;
        for (int i = 0; i < toks.Count; i++)
        {
            var k = toks[i];
            if (k.Text == "{" && !k.Quoted) { stack.Add((key ?? "").ToLowerInvariant()); key = null; continue; }
            if (k.Text == "}" && !k.Quoted)
            {
                if (stack.Count == AppPath.Length && stack.SequenceEqual(AppPath)) return (null, k.Start, stack.Count);
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                key = null; continue;
            }
            if (key is null) { key = k.Text; continue; }
            // key + valor
            if (stack.Count == AppPath.Length && stack.SequenceEqual(AppPath) && key.Equals("LaunchOptions", StringComparison.OrdinalIgnoreCase))
                return (k, -1, stack.Count);
            key = null;
        }
        return (null, -1, 0);
    }

    public static string Read(Cs2Video.Account a)
    {
        var f = ConfigFile(a);
        if (f is null) return "";
        return ReadText(File.ReadAllText(f));
    }

    internal static string ReadText(string vdf) => Locate(vdf).Value?.Text ?? "";

    private static string Escape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>Texto nuevo con las opciones cambiadas (null si no hay bloque de CS2 donde ponerlas).</summary>
    internal static string? WithOptions(string t, string options)
    {
        var (val, close, depth) = Locate(t);
        var q = "\"" + Escape(options.Trim()) + "\"";
        if (val is not null) return t[..val.Start] + q + t[val.End..];
        if (close < 0) return null;
        var nl = t.Contains("\r\n") ? "\r\n" : "\n";
        var indent = new string('\t', depth);
        // Antes de la llave: se respeta la sangria de la linea de la llave
        int lineStart = t.LastIndexOf('\n', Math.Max(0, close - 1)) + 1;
        return t[..lineStart] + indent + "\"LaunchOptions\"\t\t" + q + nl + t[lineStart..];
    }

    public static void Write(Cs2Video.Account a, string options)
    {
        var f = ConfigFile(a) ?? throw new FileNotFoundException("localconfig.vdf");
        var t = File.ReadAllText(f);
        var nt = WithOptions(t, options) ?? throw new InvalidDataException(Loc.T("launch.noblock"));
        if (nt == t) return;
        var bak = f + ".rnxbak";
        if (!File.Exists(bak)) File.Copy(f, bak);
        var tmp = f + ".rnxtmp";
        File.WriteAllText(tmp, nt, new UTF8Encoding(false));
        File.Move(tmp, f, true);
        Logger.Info(Loc.T("lg.launch.saved", a.Name, options.Trim().Length == 0 ? "-" : options.Trim()));
    }

    public static bool SteamRunning() => Process.GetProcessesByName("steam").Length > 0;

    /// <summary>Cierra Steam como el boton Salir (steam.exe -shutdown) y espera a que termine (hasta 30 s).</summary>
    public static async Task<bool> CloseSteamAsync()
    {
        if (!SteamRunning()) return true;
        var steam = SystemInfo.SteamPath();
        var exe = steam is null ? null : Path.Combine(steam, "steam.exe");
        if (exe is null || !File.Exists(exe)) return false;
        try { Process.Start(new ProcessStartInfo(exe, "-shutdown") { UseShellExecute = false })?.Dispose(); } catch { return false; }
        for (int i = 0; i < 60 && SteamRunning(); i++) await Task.Delay(500);
        return !SteamRunning();
    }

    /// <summary>Opciones habituales que SI hacen algo en CS2 (las de CS:GO como -tickrate o -high ya no).</summary>
    /// <summary>Las recomendadas por RNX (boton "Poner las recomendadas").</summary>
    public const string Recommended = "-console +mat_queue_mode 2 -high +fps_max 0 -nojoy -novid";

    public static readonly (string Opt, string Key)[] Common =
    [
        ("-console", "launch.o.console"),
        ("-fullscreen", "launch.o.fullscreen"),
        ("-allow_third_party_software", "launch.o.thirdparty"),
        ("+fps_max 0", "launch.o.fpsmax"),
        ("+exec autoexec", "launch.o.autoexec"),
        ("-nojoy", "launch.o.nojoy"),
        ("-vulkan", "launch.o.vulkan"),
    ];

    /// <summary>
    /// Opciones de CS:GO (Source 1) que CS2 no usa. Solo se avisan: las quita el usuario con un clic.
    /// -refresh / -freq si existen, pero piden Hz redondos que no son los exactos del monitor.
    /// </summary>
    public static readonly (string Head, string Key)[] Obsolete =
    [
        ("-refresh", "launch.old.hz"), ("-freq", "launch.old.hz"),
        ("-tickrate", "launch.old.x"), ("+cl_updaterate", "launch.old.x"), ("+cl_cmdrate", "launch.old.x"),
        ("+cl_interp", "launch.old.x"), ("+cl_interp_ratio", "launch.old.x"), ("+rate", "launch.old.x"),
        ("-panorama", "launch.old.x"), ("-d3d9ex", "launch.old.x"), ("-nod3d9ex", "launch.old.x"), ("-nod3d9ex1", "launch.old.x"),
        ("-gl", "launch.old.x"), ("-nofbo", "launch.old.x"), ("-nomsaa", "launch.old.x"), ("-noipx", "launch.old.x"), ("-noff", "launch.old.x"),
        ("-nohltv", "launch.old.x"), ("-nosync", "launch.old.x"), ("-processheap", "launch.old.x"), ("-noaafonts", "launch.old.x"), ("-limitvsconst", "launch.old.x"),
    ];

    /// <summary>Las opciones del texto que estan en <see cref="Obsolete"/>, tal cual estan escritas.</summary>
    public static List<(string Opt, string Key)> ObsoleteIn(string options) =>
        Split(options).Select(p => (p, Obsolete.FirstOrDefault(o => o.Head.Equals(p.Split(' ')[0], StringComparison.OrdinalIgnoreCase)).Key))
                      .Where(x => x.Key is not null).Select(x => (x.p, x.Key!)).ToList();

    /// <summary>Quita esa opcion exacta (con su valor).</summary>
    public static string Remove(string options, string opt) =>
        string.Join(" ", Split(options).Where(p => !Norm(p).Equals(Norm(opt), StringComparison.OrdinalIgnoreCase)));

    private static string Norm(string s) => string.Join(" ", s.Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Pone o quita una opcion del texto (respeta el resto tal cual).</summary>
    /// <summary>Opciones que pueden ir varias veces con valores distintos.</summary>
    private static readonly string[] Repeatable = ["+exec", "+bind", "+alias"];

    public static string Toggle(string options, string opt, bool on)
    {
        var parts = Split(options);
        var head = opt.Split(' ')[0];
        // +exec puede ir varias veces (un cfg cada una): solo cuenta la que es exactamente esta
        int idx = Repeatable.Contains(head, StringComparer.OrdinalIgnoreCase)
            ? parts.FindIndex(p => Norm(p).Equals(Norm(opt), StringComparison.OrdinalIgnoreCase))
            : parts.FindIndex(p => p.Split(' ')[0].Equals(head, StringComparison.OrdinalIgnoreCase));
        if (on && idx < 0) parts.Add(opt);
        else if (on) parts[idx] = opt;            // +fps_max inf -> +fps_max 0: se cambia el valor, no se duplica
        if (!on && idx >= 0) parts.RemoveAt(idx);
        return string.Join(" ", parts);
    }

    /// <summary>Esta puesta tal cual (con el mismo valor: "+fps_max inf" no cuenta como "+fps_max 0").</summary>
    public static bool Has(string options, string opt) =>
        Split(options).Any(p => Norm(p).Equals(Norm(opt), StringComparison.OrdinalIgnoreCase));

    /// <summary>"-novid +fps_max 0 -console" -> ["-novid", "+fps_max 0", "-console"] (cada opcion con sus valores).</summary>
    internal static List<string> Split(string options)
    {
        var res = new List<string>();
        foreach (var w in options.Split(' ', StringSplitOptions.RemoveEmptyEntries))
        {
            if (res.Count > 0 && !w.StartsWith('-') && !w.StartsWith('+')) res[^1] += " " + w;
            else res.Add(w);
        }
        return res;
    }
}
