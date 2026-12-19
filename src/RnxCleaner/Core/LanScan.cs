using System.Diagnostics;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text.RegularExpressions;

namespace RnxCleaner.Core;

/// <summary>
/// Dispositivos de tu red: un ping a cada direccion de la red local y la tabla ARP de Windows. Solo pregunta "quien
/// esta"; no abre puertos ni toca nada en los dispositivos.
/// </summary>
public static class LanScan
{
    public sealed record Device(string Ip, string Mac, string? Host, int? Ping, bool Gateway, bool Self)
    {
        /// <summary>MAC aleatoria (moviles y portatiles modernos): no identifica al fabricante.</summary>
        public bool PrivateMac => Mac.Length >= 2 && (Convert.ToInt32(Mac[..2], 16) & 0x02) != 0;
    }

    public sealed record Net(string Adapter, IPAddress Ip, IPAddress Gateway, int Prefix);

    /// <summary>La red por la que sale a internet: adaptador activo con puerta de enlace IPv4.</summary>
    public static Net? Current()
    {
        foreach (var ni in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not NetworkInterfaceType.Loopback and not NetworkInterfaceType.Tunnel)
                     .OrderBy(n => n.NetworkInterfaceType == NetworkInterfaceType.Ethernet ? 0 : 1))
        {
            var p = ni.GetIPProperties();
            var gw = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            var ua = p.UnicastAddresses.FirstOrDefault(u => u.Address.AddressFamily == AddressFamily.InterNetwork);
            if (gw is null || ua is null) continue;
            return new Net(ni.Name, ua.Address, gw, ua.PrefixLength);
        }
        return null;
    }

    /// <summary>Direcciones a probar: la red entera si es /24 o menor; si es mas grande, solo el /24 de este PC.</summary>
    public static List<IPAddress> Range(Net n)
    {
        int prefix = Math.Max(24, n.Prefix);
        uint ip = ToUInt(n.Ip), mask = prefix == 32 ? uint.MaxValue : ~((1u << (32 - prefix)) - 1);
        uint net = ip & mask, bcast = net | ~mask;
        var list = new List<IPAddress>();
        for (uint a = net + 1; a < bcast; a++) list.Add(FromUInt(a));
        return list;
    }

    private static uint ToUInt(IPAddress a) { var b = a.GetAddressBytes(); return (uint)(b[0] << 24 | b[1] << 16 | b[2] << 8 | b[3]); }
    private static IPAddress FromUInt(uint v) => new([(byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v]);

    public static async Task<List<Device>> ScanAsync(IProgress<double>? progress, CancellationToken ct)
    {
        var n = Current() ?? throw new InvalidOperationException("no network");
        var targets = Range(n);
        var pings = new System.Collections.Concurrent.ConcurrentDictionary<string, int>();
        int done = 0;
        await Parallel.ForEachAsync(targets, new ParallelOptions { MaxDegreeOfParallelism = 64, CancellationToken = ct }, async (ip, c) =>
        {
            using var p = new Ping();
            try
            {
                // Dos intentos: algunos moviles en reposo no contestan al primero
                for (int t = 0; t < 2; t++)
                {
                    var r = await p.SendPingAsync(ip, TimeSpan.FromMilliseconds(700), null, null, c);
                    if (r.Status == IPStatus.Success) { pings[ip.ToString()] = (int)r.RoundtripTime; break; }
                }
            }
            catch (PingException) { }
            progress?.Report(Interlocked.Increment(ref done) * 0.8 / targets.Count);
        });

        // La tabla ARP tambien tiene a los que no contestan al ping pero si hablaron con este PC
        var arp = await ArpAsync(ct);
        var inRange = targets.Select(t => t.ToString()).ToHashSet();
        var ips = pings.Keys.Concat(arp.Keys.Where(inRange.Contains)).Append(n.Ip.ToString()).Distinct().ToList();
        string selfMac = NetworkInterface.GetAllNetworkInterfaces().FirstOrDefault(x => x.Name == n.Adapter)?.GetPhysicalAddress().ToString() ?? "";
        selfMac = string.Join("-", Enumerable.Range(0, selfMac.Length / 2).Select(i => selfMac.Substring(i * 2, 2))).ToLowerInvariant();

        var hosts = new System.Collections.Concurrent.ConcurrentDictionary<string, string>();
        int dn = 0;
        await Parallel.ForEachAsync(ips, new ParallelOptions { MaxDegreeOfParallelism = 32, CancellationToken = ct }, async (ip, c) =>
        {
            try
            {
                var task = Dns.GetHostEntryAsync(ip, c);
                if (await Task.WhenAny(task, Task.Delay(2000, c)) == task && task.Result.HostName is { Length: > 0 } h && h != ip) hosts[ip] = h;
            }
            catch { }
            progress?.Report(0.8 + Interlocked.Increment(ref dn) * 0.2 / ips.Count);
        });

        return [.. ips.Select(ip =>
        {
            bool self = ip == n.Ip.ToString();
            return new Device(ip, self ? selfMac : arp.GetValueOrDefault(ip, ""), hosts.GetValueOrDefault(ip), pings.TryGetValue(ip, out var ms) ? ms : null, ip == n.Gateway.ToString(), self);
        }).OrderBy(d => ToUInt(IPAddress.Parse(d.Ip)))];
    }

    /// <summary>"arp -a" en cualquier idioma: direccion IPv4 seguida de una MAC.</summary>
    public static async Task<Dictionary<string, string>> ArpAsync(CancellationToken ct)
    {
        var psi = new ProcessStartInfo("arp", "-a") { UseShellExecute = false, RedirectStandardOutput = true, CreateNoWindow = true };
        using var p = Process.Start(psi)!;
        var output = await p.StandardOutput.ReadToEndAsync(ct);
        await p.WaitForExitAsync(ct);
        return Parse(output);
    }

    public static Dictionary<string, string> Parse(string output)
    {
        var d = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(output, @"^\s*(\d{1,3}(?:\.\d{1,3}){3})\s+([0-9a-fA-F]{2}(?:-[0-9a-fA-F]{2}){5})", RegexOptions.Multiline))
        {
            var mac = m.Groups[2].Value.ToLowerInvariant();
            if (mac == "ff-ff-ff-ff-ff-ff" || mac.StartsWith("01-00-5e")) continue;
            d[m.Groups[1].Value] = mac;
        }
        return d;
    }
}
