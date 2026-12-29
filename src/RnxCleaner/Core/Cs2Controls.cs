using System.Globalization;
using System.IO;
using System.Numerics;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

// =====================================================================================================
//  Mira de CS2: codigos para compartir (formato "CS..." de CS2 desde el 30/09/2026 y los "CSGO-..." de antes)
//  Formato tomado de akiver/csgo-sharecode (MIT), con sus mismos codigos de prueba (ver SelfTest).
// =====================================================================================================

/// <summary>Una mira de CS2 (los mismos valores que las variables cl_crosshair* del juego).</summary>
public sealed record Crosshair
{
    public int Style { get; init; } = 4;            // cl_crosshairstyle 0-9
    public bool Recoil { get; init; }
    public bool Dot { get; init; }
    public bool TStyle { get; init; }
    public int Outline { get; init; }                // 0 sin, 1 entero, 2 medio
    public int R { get; init; } = 0;
    public int G { get; init; } = 255;
    public int B { get; init; } = 0;
    public int A { get; init; } = 255;
    public int OR { get; init; } = 0;
    public int OG { get; init; } = 0;
    public int OB { get; init; } = 0;
    public int OA { get; init; } = 255;
    public int Gap { get; init; }                    // -3840..3840 (pixeles a la altura de pantalla)
    public int Length { get; init; } = 4;            // 0..255
    public int Thickness { get; init; } = 2;         // 0..32
    public int Spread { get; init; } = 255;          // cl_crosshair_dynamic_spread_limit
    public int SplitDist { get; init; } = 7;
    public double Inner { get; init; } = 1;
    public double Outer { get; init; } = 0.45;
    public double Ratio { get; init; } = 0.3;
    public int ScreenHeight { get; init; } = 1080;
    public double ScopeDot { get; init; } = 1;
    public bool ScopeUseColor { get; init; }

    // ---------------- Codigos ----------------
    private const string Dict = "ABCDEFGHJKLMNOPQRSTUVWXYZabcdefhijkmnopqrstuvwxyz23456789";

    private static byte[] CharsToBytes(string chars, int len)
    {
        BigInteger big = 0;
        for (int i = chars.Length - 1; i >= 0; i--)
        {
            int idx = Dict.IndexOf(chars[i]);
            if (idx < 0) throw new FormatException();
            big = big * 57 + idx;
        }
        var raw = big.ToByteArray(isUnsigned: true, isBigEndian: true);
        if (raw.Length > len) throw new FormatException();
        var res = new byte[len];
        Array.Copy(raw, 0, res, len - raw.Length, raw.Length);
        return res;
    }

    private static string BytesToChars(byte[] bytes, int count)
    {
        var total = new BigInteger(bytes, isUnsigned: true, isBigEndian: true);
        var sb = new System.Text.StringBuilder(count);
        for (int i = 0; i < count; i++) { sb.Append(Dict[(int)(total % 57)]); total /= 57; }
        return sb.ToString();
    }

    private static bool ChecksumOk(byte[] b) => b.Skip(1).Sum(x => x) % 256 == b[0];
    private static int Clamp(int v, int min, int max) => Math.Min(Math.Max(v, min), max);

    /// <summary>Lee un codigo (CS... de CS2 o CSGO-... antiguo). Error si no es valido.</summary>
    public static Crosshair Decode(string code)
    {
        code = Regex.Replace(code ?? "", "\\s", "");
        if (Regex.IsMatch(code, $"^CS[{Dict}]{{44}}$"))
        {
            var b = CharsToBytes(code[2..], 32);
            if (!ChecksumOk(b) || b[1] != 1) throw new FormatException();
            int sh = b[2] | (b[3] << 8);
            if (sh == 0) throw new FormatException();
            uint bits = (uint)(b[18] | (b[19] << 8) | (b[20] << 16) | (b[21] << 24));
            return new Crosshair
            {
                Style = Math.Min(b[4] & 0x1f, 9), Recoil = (b[4] & 0x20) != 0, Dot = (b[4] & 0x40) != 0, TStyle = (b[4] & 0x80) != 0,
                Outline = Math.Min(b[13] >> 6, 2),
                R = b[5], G = b[6], B = b[7], A = b[8], OR = b[9], OG = b[10], OB = b[11], OA = b[12],
                Gap = Clamp((short)(b[14] | (b[15] << 8)), -3840, 3840), Length = b[16], Thickness = Math.Min(b[13] & 0x3f, 32), Spread = b[17],
                SplitDist = (int)(bits & 0x7f),
                Inner = Math.Min((int)((bits >> 7) & 0x7f), 100) / 100.0,
                Outer = (Math.Min((int)((bits >> 14) & 0x7f), 70) + 30) / 100.0,
                Ratio = Math.Min((int)((bits >> 21) & 0x7f), 100) / 100.0,
                ScreenHeight = Math.Max(sh, 240),
                ScopeDot = Math.Min((b[22] + 10) / 100.0, 2), ScopeUseColor = ((bits >> 28) & 1) == 1,
            };
        }
        if (Regex.IsMatch(code, $"^CSGO(-?[{Dict}]{{5}}){{5}}$"))
        {
            var b = CharsToBytes(code.Replace("CSGO", "").Replace("-", ""), 18);
            if (!ChecksumOk(b) || (b[1] != 3 && b[1] != 4)) throw new FormatException();   // 1 = CS:GO, otras variables
            uint bits = (uint)(b[10] | (b[11] << 8) | (b[12] << 16) | (b[13] << 24));
            return new Crosshair
            {
                Style = b[2] & 0xf, Recoil = (b[2] & 0x10) != 0, Dot = (b[2] & 0x40) != 0, TStyle = (b[2] & 0x80) != 0,
                Outline = b[1] == 4 ? (b[13] >> 4) & 3 : (b[2] & 0x20) != 0 ? 1 : 0,
                R = b[3], G = b[4], B = b[5], A = b[6],
                Gap = b[7], Length = b[8], Spread = b[9],
                SplitDist = (int)(bits & 0x7f),
                Inner = ((bits >> 7) & 0x1f) / 20.0,
                Outer = (((bits >> 12) & 0xf) + 6) / 20.0,
                Ratio = ((bits >> 16) & 0x7f) / 100.0,
                Thickness = (int)((bits >> 23) & 0x1f),
                ScreenHeight = Math.Max(b[14] | (b[15] << 8), 240),
            };
        }
        throw new FormatException();
    }

    /// <summary>El codigo de esta mira en el formato que da CS2 ahora (CS...).</summary>
    public string Encode()
    {
        int inner = (int)Math.Round(Math.Clamp(Inner, 0, 1) * 100);
        int outer = (int)Math.Round(Math.Clamp(Outer, 0.3, 1) * 100) - 30;
        int ratio = (int)Math.Round(Math.Clamp(Ratio, 0, 1) * 100);
        uint bits = (uint)Clamp(SplitDist, 0, 127) | ((uint)inner << 7) | ((uint)outer << 14) | ((uint)ratio << 21) | ((ScopeUseColor ? 1u : 0u) << 28);
        int sh = Clamp(ScreenHeight, 0, 65535);
        int gap = Clamp(Gap, -3840, 3840);
        var b = new byte[32];
        b[1] = 1;
        b[2] = (byte)(sh & 0xff); b[3] = (byte)(sh >> 8);
        b[4] = (byte)(Clamp(Style, 0, 9) | (Recoil ? 0x20 : 0) | (Dot ? 0x40 : 0) | (TStyle ? 0x80 : 0));
        b[5] = (byte)Clamp(R, 0, 255); b[6] = (byte)Clamp(G, 0, 255); b[7] = (byte)Clamp(B, 0, 255); b[8] = (byte)Clamp(A, 0, 255);
        b[9] = (byte)Clamp(OR, 0, 255); b[10] = (byte)Clamp(OG, 0, 255); b[11] = (byte)Clamp(OB, 0, 255); b[12] = (byte)Clamp(OA, 0, 255);
        b[13] = (byte)(Clamp(Thickness, 0, 32) | (Clamp(Outline, 0, 2) << 6));
        b[14] = (byte)(gap & 0xff); b[15] = (byte)((gap >> 8) & 0xff);
        b[16] = (byte)Clamp(Length, 0, 255); b[17] = (byte)Clamp(Spread, 0, 255);
        b[18] = (byte)(bits & 0xff); b[19] = (byte)((bits >> 8) & 0xff); b[20] = (byte)((bits >> 16) & 0xff); b[21] = (byte)(bits >> 24);
        b[22] = (byte)((int)Math.Round(Math.Clamp(ScopeDot, 0.1, 2) * 100) - 10);
        b[0] = (byte)(b.Sum(x => x) & 0xff);
        return "CS" + BytesToChars(b, 44);
    }

    // ---------------- Variables del juego ----------------
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private static string F(double v) => v.ToString("0.##", Inv);
    private static string Bool(bool v) => v ? "true" : "false";

    /// <summary>Variables cl_* de esta mira (las mismas que escribe CS2 en cs2_user_convars).</summary>
    public Dictionary<string, string?> ToConvars() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["cl_crosshair_drawoutline"] = Outline.ToString(Inv),
        ["cl_crosshair_dynamic_maxdist_splitratio"] = F(Ratio),
        ["cl_crosshair_dynamic_splitalpha_innermod"] = F(Inner),
        ["cl_crosshair_dynamic_splitalpha_outermod"] = F(Outer),
        ["cl_crosshair_dynamic_splitdist"] = SplitDist.ToString(Inv),
        ["cl_crosshair_dynamic_spread_limit"] = Spread.ToString(Inv),
        ["cl_crosshair_gap"] = Gap.ToString(Inv),
        ["cl_crosshair_length"] = Length.ToString(Inv),
        ["cl_crosshair_recoil"] = Bool(Recoil),
        ["cl_crosshair_screen_height"] = ScreenHeight.ToString(Inv),
        ["cl_crosshair_t"] = Bool(TStyle),
        ["cl_crosshair_thickness"] = Thickness.ToString(Inv),
        ["cl_crosshaircolor_a"] = A.ToString(Inv), ["cl_crosshaircolor_b"] = B.ToString(Inv),
        ["cl_crosshaircolor_g"] = G.ToString(Inv), ["cl_crosshaircolor_r"] = R.ToString(Inv),
        ["cl_crosshairdot"] = Bool(Dot),
        ["cl_crosshairoutline_a"] = OA.ToString(Inv), ["cl_crosshairoutline_b"] = OB.ToString(Inv),
        ["cl_crosshairoutline_g"] = OG.ToString(Inv), ["cl_crosshairoutline_r"] = OR.ToString(Inv),
        ["cl_crosshairstyle"] = Style.ToString(Inv),
        ["cl_ironsight_dot_scale"] = F(ScopeDot),
        ["cl_ironsight_usecrosshaircolor"] = Bool(ScopeUseColor),
    };

    public static Crosshair FromConvars(IReadOnlyDictionary<string, string> m)
    {
        var d = new Crosshair();
        int I(string k, int def) => m.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, Inv, out var x) ? (int)Math.Round(x) : def;
        double D(string k, double def) => m.TryGetValue(k, out var v) && double.TryParse(v, NumberStyles.Float, Inv, out var x) ? x : def;
        bool B(string k, bool def) => m.TryGetValue(k, out var v) ? v is "1" || v.Equals("true", StringComparison.OrdinalIgnoreCase) : def;
        return new Crosshair
        {
            Style = I("cl_crosshairstyle", d.Style), Recoil = B("cl_crosshair_recoil", false), Dot = B("cl_crosshairdot", false), TStyle = B("cl_crosshair_t", false),
            Outline = I("cl_crosshair_drawoutline", 0),
            R = I("cl_crosshaircolor_r", d.R), G = I("cl_crosshaircolor_g", d.G), B = I("cl_crosshaircolor_b", d.B), A = I("cl_crosshaircolor_a", d.A),
            OR = I("cl_crosshairoutline_r", 0), OG = I("cl_crosshairoutline_g", 0), OB = I("cl_crosshairoutline_b", 0), OA = I("cl_crosshairoutline_a", 255),
            Gap = I("cl_crosshair_gap", d.Gap), Length = I("cl_crosshair_length", d.Length), Thickness = I("cl_crosshair_thickness", d.Thickness),
            Spread = I("cl_crosshair_dynamic_spread_limit", d.Spread), SplitDist = I("cl_crosshair_dynamic_splitdist", d.SplitDist),
            Inner = D("cl_crosshair_dynamic_splitalpha_innermod", d.Inner), Outer = D("cl_crosshair_dynamic_splitalpha_outermod", d.Outer),
            Ratio = D("cl_crosshair_dynamic_maxdist_splitratio", d.Ratio), ScreenHeight = I("cl_crosshair_screen_height", d.ScreenHeight),
            ScopeDot = D("cl_ironsight_dot_scale", 1), ScopeUseColor = B("cl_ironsight_usecrosshaircolor", false),
        };
    }

    // ---------------- Cuentas ----------------
    public static readonly string[] ConvarFiles = [Path.Combine("local", "cfg", "cs2_user_convars_0_slot0.vcfg"), Path.Combine("remote", "cs2_user_convars.vcfg")];

    /// <summary>La mira de una cuenta (de su cs2_user_convars).</summary>
    public static Crosshair Read(string root730)
    {
        var f = ConvarFiles.Select(r => Path.Combine(root730, r)).FirstOrDefault(File.Exists);
        return f is null ? new Crosshair() : FromConvars(Cs2Cfg.ReadMap(f, "convars"));
    }

    /// <summary>Pone la mira en una cuenta (guardando antes lo que habia para poder deshacer).</summary>
    public void Apply(Cs2Video.Account a, string? root730 = null)
    {
        var root = root730 ?? Cs2Video.Folder730(a);
        var rels = ConvarFiles.Where(r => File.Exists(Path.Combine(root, r))).ToList();
        if (rels.Count == 0) throw new FileNotFoundException("cs2_user_convars");
        Cs2Video.BackupConfigOnce(a, root, rels);
        var vars = ToConvars();
        foreach (var r in rels) Cs2Cfg.Write(Path.Combine(root, r), "convars", vars);
    }
}

// =====================================================================================================
//  Teclas (binds) de CS2: las de fabrica (user_keys_default.vcfg del juego) + las cambiadas por el usuario
// =====================================================================================================
public static class Cs2Binds
{
    public const string Unbound = "<unbound>";
    public static readonly string[] KeyFiles = [Path.Combine("local", "cfg", "cs2_user_keys_0_slot0.vcfg"), Path.Combine("remote", "cs2_user_keys.vcfg")];
    private static readonly StringComparer Cmp = StringComparer.OrdinalIgnoreCase;

    public static string? DefaultsFile()
    {
        var lib = Cs2Modules.Cs2Library();
        if (lib is null) return null;
        var f = Path.Combine(lib, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg", "user_keys_default.vcfg");
        return File.Exists(f) ? f : null;
    }

    public static Dictionary<string, string> Defaults(string? file = null)
    {
        file ??= DefaultsFile();
        return file is null ? new(Cmp) : Cs2Cfg.ReadMap(file, "bindings", Cmp);
    }

    /// <summary>Lo que cambio el usuario (incluido "&lt;unbound&gt;" en teclas que de fabrica hacian algo).</summary>
    public static Dictionary<string, string> UserChanges(string root730)
    {
        var f = KeyFiles.Select(r => Path.Combine(root730, r)).FirstOrDefault(File.Exists);
        return f is null ? new(Cmp) : Cs2Cfg.ReadMap(f, "bindings", Cmp);
    }

    /// <summary>Lo que hace cada tecla ahora (fabrica + cambios). Sin las que no hacen nada.</summary>
    public static Dictionary<string, string> Effective(IReadOnlyDictionary<string, string> defaults, IReadOnlyDictionary<string, string> user)
    {
        var res = new Dictionary<string, string>(defaults, Cmp);
        foreach (var (k, v) in user) res[k] = v;
        foreach (var k in res.Where(p => p.Value.Equals(Unbound, StringComparison.OrdinalIgnoreCase) || p.Value.Length == 0).Select(p => p.Key).ToList()) res.Remove(k);
        return res;
    }

    /// <summary>
    /// Cambios para el archivo del usuario a partir de lo que debe hacer cada tecla: lo que coincide con fabrica
    /// se quita del archivo, lo distinto se escribe, y las teclas de fabrica que ya no hacen nada quedan "&lt;unbound&gt;".
    /// </summary>
    public static Dictionary<string, string?> Diff(IReadOnlyDictionary<string, string> defaults, IReadOnlyDictionary<string, string> user, IReadOnlyDictionary<string, string> wanted)
    {
        var res = new Dictionary<string, string?>(Cmp);
        foreach (var k in defaults.Keys.Concat(user.Keys).Concat(wanted.Keys).Distinct(Cmp))
        {
            wanted.TryGetValue(k, out var w);
            defaults.TryGetValue(k, out var d);
            bool hasDefault = d is not null && !d.Equals(Unbound, StringComparison.OrdinalIgnoreCase);
            string? fileValue = w is { Length: > 0 }
                ? (hasDefault && d == w ? null : w)
                : (hasDefault ? Unbound : null);
            user.TryGetValue(k, out var u);
            if (u != fileValue) res[k] = fileValue;
        }
        return res;
    }

    public static void Save(Cs2Video.Account a, IReadOnlyDictionary<string, string> wanted, string? defaultsFile = null, string? root730 = null)
    {
        var root = root730 ?? Cs2Video.Folder730(a);
        var defaults = Defaults(defaultsFile);
        if (defaults.Count == 0) throw new FileNotFoundException("user_keys_default.vcfg");
        var rels = KeyFiles.Where(r => File.Exists(Path.Combine(root, r))).ToList();
        if (rels.Count == 0) rels = [KeyFiles[0]];
        Cs2Video.BackupConfigOnce(a, root, rels);
        foreach (var r in rels)
        {
            var f = Path.Combine(root, r);
            var changes = Diff(defaults, Cs2Cfg.ReadMap(f, "bindings", Cmp), wanted);
            if (changes.Count > 0) Cs2Cfg.Write(f, "bindings", changes, Cmp);
        }
    }

    /// <summary>Grupo de una accion (para ordenar la lista).</summary>
    public static string Group(string cmd)
    {
        var c = cmd.Trim().ToLowerInvariant();
        if (c is "+forward" or "+back" or "+left" or "+right" or "+jump" or "+duck" or "+sprint" or "+speed") return "move";
        if (c.StartsWith("slot") || c is "+attack" or "+attack2" or "+reload" or "lastinv" or "invnext" or "invprev" or "drop" or "+lookatweapon" or "switchhands" or "+use" or "+inspect") return "weapon";
        if (c.StartsWith("buy") || c is "autobuy" or "rebuy" or "sellbackall" or "buymenu" || c.Contains("grenade")) return "buy";
        if (c.StartsWith("say") || c.StartsWith("messagemode") || c.Contains("radio") || c is "+voicerecord" or "player_ping" or "+spray_menu" || c.Contains("voice")) return "comm";
        return "ui";
    }

    /// <summary>Texto de "say ..." / "say_team ..." para mostrarlo (null si no es un mensaje).</summary>
    public static string? ChatText(string cmd)
    {
        var m = Regex.Match(cmd.Trim(), "^(say|say_team)\\s+(.*)$", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[2].Value.Trim().Trim('"') : null;
    }

    /// <summary>Binds tipicos que se pueden poner con un clic (clave de texto, comando).</summary>
    public static readonly (string Key, string Cmd)[] Typical =
    [
        ("bind.t.hands", "switchhands"),
        ("bind.t.decals", "r_cleardecals"),
        ("bind.t.fps", "toggle cl_showfps 0 1"),
        ("bind.t.vest", "buy vesthelm"),
        ("bind.t.defuser", "buy defuser"),
        ("bind.t.voice", "toggle voice_enable 0 1"),
        ("bind.t.console", "toggleconsole"),
    ];
}

// =====================================================================================================
//  autoexec.cfg de CS2 (game\csgo\cfg) y +exec autoexec en las opciones de lanzamiento
// =====================================================================================================
public static class Cs2Autoexec
{
    public const string Launch = "+exec autoexec";

    public static string? CfgDir()
    {
        var lib = Cs2Modules.Cs2Library();
        if (lib is null) return null;
        var d = Path.Combine(lib, "steamapps", "common", "Counter-Strike Global Offensive", "game", "csgo", "cfg");
        return Directory.Exists(d) ? d : null;
    }

    public static string? FilePath() => CfgDir() is { } d ? Path.Combine(d, "autoexec.cfg") : null;

    public static string Read(string? file = null)
    {
        file ??= FilePath();
        return file is not null && File.Exists(file) ? File.ReadAllText(file).Replace("\r\n", "\n").TrimEnd('\n') : "";
    }

    /// <summary>Guarda con saltos CRLF y sin BOM (como los cfg del juego). Vacio = se borra el archivo.</summary>
    public static void Save(string text, string? file = null)
    {
        file ??= FilePath() ?? throw new DirectoryNotFoundException("cs2 cfg");
        var body = (text ?? "").Replace("\r\n", "\n").TrimEnd('\n');
        if (body.Trim().Length == 0) { if (File.Exists(file)) File.Delete(file); return; }
        Cs2Cfg.Save(file, body.Replace("\n", "\r\n") + "\r\n");
    }

    public static readonly string[] Snippets =
        ["fps_max 0", "cl_showfps 0", "r_fullscreen_gamma 2.2", "snd_mute_losefocus 1", "cl_hud_color 0", "cl_radar_scale 0.4", "cl_radar_always_centered 0", "host_writeconfig"];
}
