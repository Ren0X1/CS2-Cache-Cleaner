using System.IO;
using System.Management;
using System.Xml.Linq;

namespace RnxCleaner.Core;

/// <summary>
/// Salud de la bateria de un portatil: capacidad de fabrica frente a la de ahora, ciclos de carga y estado.
/// Lee WMI (root\wmi) y, si falta algun dato, el informe XML de "powercfg /batteryreport". Solo lee: no cambia nada.
/// </summary>
public static class Battery
{
    public sealed record Info(string Name, string Maker, string Chemistry, int DesignMWh, int FullMWh, int? Cycles,
                              int? ChargePct, bool? Plugged, bool? Charging, int? RateMW)
    {
        /// <summary>Salud en % (capacidad de ahora / de fabrica), 0 si no se sabe.</summary>
        public int HealthPct => DesignMWh > 0 && FullMWh > 0 ? (int)Math.Round(Math.Min(FullMWh * 100.0 / DesignMWh, 100)) : 0;
        public int WearPct => HealthPct > 0 ? 100 - HealthPct : 0;
    }

    /// <summary>¿Tiene bateria este PC? (los de sobremesa no: la pagina se oculta).</summary>
    public static bool Present()
    {
        try
        {
            using var q = new ManagementObjectSearcher("SELECT DeviceID FROM Win32_Battery");
            using var r = q.Get();
            return r.Count > 0;
        }
        catch { return false; }
    }

    private static List<ManagementObject> Wmi(string cls)
    {
        try
        {
            using var q = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM {cls}");
            return [.. q.Get().Cast<ManagementObject>()];
        }
        catch { return []; }
    }

    private static int? Int(ManagementObject? o, string prop)
    {
        try { return o?[prop] is { } v ? Convert.ToInt32(v) : null; }
        catch { return null; }
    }

    private static bool? Bool(ManagementObject? o, string prop)
    {
        try { return o?[prop] is bool b ? b : null; }
        catch { return null; }
    }

    private static string Str(ManagementObject? o, string prop)
    {
        try { return o?[prop]?.ToString()?.Trim() ?? ""; }
        catch { return ""; }
    }

    /// <summary>Las baterias del PC (normalmente una). Vacio si no hay o no se pueden leer.</summary>
    public static async Task<List<Info>> ReadAsync(CancellationToken ct = default)
    {
        if (!Present()) return [];
        var stat = Wmi("BatteryStaticData");
        var full = Wmi("BatteryFullChargedCapacity");
        var cyc = Wmi("BatteryCycleCount");
        var st = Wmi("BatteryStatus");
        var res = new List<Info>();
        for (int i = 0; i < Math.Max(stat.Count, full.Count); i++)
        {
            var s = stat.ElementAtOrDefault(i);
            var f = full.ElementAtOrDefault(i);
            var c = cyc.ElementAtOrDefault(i);
            var b = st.ElementAtOrDefault(i);
            int? rate = Int(b, "DischargeRate") is > 0 and var d ? -d : Int(b, "ChargeRate");
            int? remaining = Int(b, "RemainingCapacity");
            int fullCap = Int(f, "FullChargedCapacity") ?? 0;
            res.Add(new Info(Str(s, "DeviceName"), Str(s, "ManufactureName"), Chem(Int(s, "Chemistry")),
                Int(s, "DesignedCapacity") ?? 0, fullCap, Int(c, "CycleCount") is > 0 and var cc ? cc : null,
                remaining is { } rc && fullCap > 0 ? Math.Clamp((int)Math.Round(rc * 100.0 / fullCap), 0, 100) : null,
                Bool(b, "PowerOnline"), Bool(b, "Charging"), rate));
        }
        // Lo que WMI no dio (pasa en muchos portatiles) se completa con el informe de powercfg
        if (res.Count == 0 || res.Any(r => r.DesignMWh == 0 || r.FullMWh == 0 || r.Cycles is null))
        {
            var xml = await ReportXmlAsync(ct);
            if (xml is not null)
            {
                var fromXml = ParseReport(xml);
                if (res.Count == 0) res = fromXml;
                else for (int i = 0; i < res.Count && i < fromXml.Count; i++)
                    {
                        var x = fromXml[i];
                        var r = res[i];
                        res[i] = r with
                        {
                            Name = r.Name.Length > 0 ? r.Name : x.Name, Maker = r.Maker.Length > 0 ? r.Maker : x.Maker,
                            Chemistry = r.Chemistry.Length > 0 ? r.Chemistry : x.Chemistry,
                            DesignMWh = r.DesignMWh > 0 ? r.DesignMWh : x.DesignMWh, FullMWh = r.FullMWh > 0 ? r.FullMWh : x.FullMWh,
                            Cycles = r.Cycles ?? x.Cycles,
                        };
                    }
            }
        }
        return res;
    }

    private static string Chem(int? code) => code switch
    {
        0x4E4F494C or 0x4C494F4E => "Li-ion",       // "LION" segun el orden de bytes del fabricante
        0x504F494C or 0x4C49504F => "Li-Po",
        0x484D694E or 0x4E694D48 => "NiMH",
        _ => "",
    };

    /// <summary>Informe XML de powercfg en una carpeta temporal propia (se borra al leerlo).</summary>
    public static async Task<string?> ReportXmlAsync(CancellationToken ct = default)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rnx_battery");
        Directory.CreateDirectory(dir);
        var file = Path.Combine(dir, "battery.xml");
        try
        {
            if (File.Exists(file)) File.Delete(file);
            var code = await Sys.RunAsync(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), $"/batteryreport /xml /output \"{file}\"", 60, ct);
            return code == 0 && File.Exists(file) ? await File.ReadAllTextAsync(file, ct) : null;
        }
        catch { return null; }
        finally { try { if (File.Exists(file)) File.Delete(file); } catch { } }
    }

    /// <summary>Lee las baterias del XML de "powercfg /batteryreport /xml".</summary>
    public static List<Info> ParseReport(string xml)
    {
        var res = new List<Info>();
        try
        {
            var doc = XDocument.Parse(xml);
            foreach (var b in doc.Descendants().Where(e => e.Name.LocalName == "Battery" && e.Parent?.Name.LocalName == "Batteries"))
            {
                string V(string n) => b.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? "";
                int I(string n) => int.TryParse(V(n), out var x) ? x : 0;
                var chem = V("Chemistry").ToUpperInvariant() switch { "LION" or "LI-I" => "Li-ion", "LIP" or "LIPO" => "Li-Po", "" => "", var o => o };
                res.Add(new Info(V("Id"), V("Manufacturer"), chem, I("DesignCapacity"), I("FullChargeCapacity"),
                    I("CycleCount") > 0 ? I("CycleCount") : null, null, null, null, null));
            }
        }
        catch { }
        return res;
    }

    /// <summary>Genera el informe completo de Windows (HTML) en la carpeta de RNX; null si falla.</summary>
    public static async Task<string?> FullReportAsync(CancellationToken ct = default)
    {
        var file = Path.Combine(AppPaths.Root, "battery-report.html");
        Directory.CreateDirectory(AppPaths.Root);
        var code = await Sys.RunAsync(Path.Combine(Environment.SystemDirectory, "powercfg.exe"), $"/batteryreport /output \"{file}\"", 60, ct);
        return code == 0 && File.Exists(file) ? file : null;
    }
}
