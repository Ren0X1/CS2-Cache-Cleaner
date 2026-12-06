using System.Reflection;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Version de RNX. Las finales son "5.5.1"; las de prueba "5.5.1-preview.2612062110" (fecha y hora UTC, aaMMddHHmm).
/// Orden: 5.5.0 &lt; 5.5.1-preview.(antigua) &lt; 5.5.1-preview.(nueva) &lt; 5.5.1 &lt; 5.5.2-preview...
/// </summary>
public sealed partial record AppVer(Version Number, long? Preview) : IComparable<AppVer>
{
    [GeneratedRegex(@"(\d+)\.(\d+)(?:\.(\d+))?(?:[-.]preview[-.](\d+))?", RegexOptions.IgnoreCase)]
    private static partial Regex Rx();

    public static AppVer? Parse(string? text)
    {
        var m = Rx().Match(text ?? "");
        if (!m.Success || !int.TryParse(m.Groups[1].Value, out var a) || !int.TryParse(m.Groups[2].Value, out var b)) return null;
        int c = m.Groups[3].Success && int.TryParse(m.Groups[3].Value, out var x) ? x : 0;
        return new AppVer(new Version(a, b, c), m.Groups[4].Success && long.TryParse(m.Groups[4].Value, out var p) ? p : null);
    }

    /// <summary>La version de este .exe.</summary>
    public static AppVer Running()
    {
        var asm = Assembly.GetExecutingAssembly();
        return Parse(asm.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion)
            ?? Parse(asm.GetName().Version?.ToString()) ?? new AppVer(new Version(0, 0, 0), null);
    }

    public int CompareTo(AppVer? o)
    {
        if (o is null) return 1;
        int c = Number.CompareTo(o.Number);
        return c != 0 ? c : (Preview ?? long.MaxValue).CompareTo(o.Preview ?? long.MaxValue);
    }

    public override string ToString() => Preview is { } p ? $"{Number}-preview.{p}" : Number.ToString();
}
