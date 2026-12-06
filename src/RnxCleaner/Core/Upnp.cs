using System.Net;
using System.Net.Http;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace RnxCleaner.Core;

/// <summary>Abre y cierra un puerto en el router por UPnP (solo el puerto de la sala y solo mientras esta abierta).</summary>
public sealed class Upnp
{
    private readonly Uri _control;
    private readonly string _service;
    public IPAddress Local { get; }

    private static readonly HttpClient Http = new(new SocketsHttpHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };

    private Upnp(Uri control, string service, IPAddress local) { _control = control; _service = service; Local = local; }

    /// <summary>IPv4 de este PC en la red de casa y su puerta de enlace, sin contar el adaptador de la sala.</summary>
    public static (IPAddress Local, IPAddress Gateway)? Lan()
    {
        foreach (var n in NetworkInterface.GetAllNetworkInterfaces()
                     .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType is not (NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) && n.Name != P2P.Adapter)
                     .OrderBy(n => n.Description.Contains("virtual", StringComparison.OrdinalIgnoreCase)))
        {
            var p = n.GetIPProperties();
            var gw = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
            var ip = p.UnicastAddresses.Select(u => u.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.ToString().StartsWith("169.254."));
            if (gw is not null && ip is not null) return (ip, gw);
        }
        return null;
    }

    public static async Task<Upnp?> FindAsync(CancellationToken ct)
    {
        if (Lan() is not { } lan) return null;
        using var u = new UdpClient(new IPEndPoint(lan.Local, 0));
        // Por la red de casa, aunque haya otros adaptadores (maquinas virtuales, VPN)
        u.Client.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, lan.Local.GetAddressBytes());
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(9000);
        _ = AskAsync(u, limit.Token);
        var seen = new HashSet<string>();
        try
        {
            while (true)
            {
                UdpReceiveResult r;
                try { r = await u.ReceiveAsync(limit.Token); }
                catch (SocketException) { await Task.Delay(50, limit.Token); continue; }
                // Solo el router de esta red, y solo una direccion que sea la suya
                if (!r.RemoteEndPoint.Address.Equals(lan.Gateway)) continue;
                var m = Regex.Match(Encoding.ASCII.GetString(r.Buffer), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline);
                if (!m.Success || !Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out var loc) || loc.Scheme != "http"
                    || loc.Host != lan.Gateway.ToString() || !seen.Add(loc.AbsoluteUri)) continue;
                try
                {
                    var x = XDocument.Parse(await Http.GetStringAsync(loc, limit.Token));
                    foreach (var s in x.Descendants().Where(e => e.Name.LocalName == "service"))
                    {
                        string V(string n) => s.Elements().FirstOrDefault(e => e.Name.LocalName == n)?.Value.Trim() ?? "";
                        var type = V("serviceType");
                        if (!type.Contains(":WANIPConnection:") && !type.Contains(":WANPPPConnection:")) continue;
                        var ctl = new Uri(loc, V("controlURL"));
                        if (ctl.Host != loc.Host) continue;
                        var dev = new Upnp(ctl, type, lan.Local);
                        if (await dev.ExternalIpAsync(limit.Token) is not null) return dev;
                    }
                }
                catch (Exception ex) when (!limit.IsCancellationRequested) { Logger.Detail("UPNP: " + ex.Message); }
            }
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
    }

    /// <summary>
    /// Pregunta varias veces: por Wi-Fi los mensajes a toda la red se pierden a menudo. No preguntar ademas a la IP del router:
    /// comprobado que entonces dejan de llegar las respuestas (contesta desde otro puerto y el firewall las descarta).
    /// </summary>
    private static async Task AskAsync(UdpClient u, CancellationToken ct)
    {
        var all = new IPEndPoint(IPAddress.Parse("239.255.255.250"), 1900);
        try
        {
            foreach (var wait in new[] { 0, 700, 1300, 2000 })
            {
                await Task.Delay(wait, ct);
                foreach (var st in new[] { "urn:schemas-upnp-org:device:InternetGatewayDevice:1", "urn:schemas-upnp-org:device:InternetGatewayDevice:2", "upnp:rootdevice" })
                    try { await u.SendAsync(Encoding.ASCII.GetBytes($"M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: {st}\r\n\r\n"), all, ct); }
                    catch (SocketException) { }
            }
        }
        catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException) { }
    }

    private async Task<string?> SoapAsync(string action, CancellationToken ct, params (string Name, object Value)[] args)
    {
        var body = "<?xml version=\"1.0\"?><s:Envelope xmlns:s=\"http://schemas.xmlsoap.org/soap/envelope/\" s:encodingStyle=\"http://schemas.xmlsoap.org/soap/encoding/\"><s:Body>"
                   + $"<u:{action} xmlns:u=\"{_service}\">" + string.Concat(args.Select(a => $"<{a.Name}>{WebUtility.HtmlEncode(a.Value.ToString())}</{a.Name}>"))
                   + $"</u:{action}></s:Body></s:Envelope>";
        using var rq = new HttpRequestMessage(HttpMethod.Post, _control) { Content = new StringContent(body, Encoding.UTF8, "text/xml") };
        rq.Headers.TryAddWithoutValidation("SOAPAction", $"\"{_service}#{action}\"");
        using var r = await Http.SendAsync(rq, ct);
        var text = await r.Content.ReadAsStringAsync(ct);
        if (r.IsSuccessStatusCode) return text;
        Logger.Detail($"UPNP: {action} {(int)r.StatusCode} {Regex.Match(text, @"<errorCode>\s*(\d+)").Groups[1].Value}");
        return null;
    }

    public async Task<IPAddress?> ExternalIpAsync(CancellationToken ct)
    {
        var x = await SoapAsync("GetExternalIPAddress", ct);
        return x is not null && IPAddress.TryParse(Regex.Match(x, @"<NewExternalIPAddress>\s*([0-9.]+)").Groups[1].Value, out var ip) && !ip.Equals(IPAddress.Any) ? ip : null;
    }

    public async Task<bool> OpenAsync(int port, CancellationToken ct)
    {
        foreach (var proto in new[] { "UDP", "TCP" })
        {
            async Task<bool> Add(int lease) => await SoapAsync("AddPortMapping", ct, ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto),
                ("NewInternalPort", port), ("NewInternalClient", Local), ("NewEnabled", 1), ("NewPortMappingDescription", "RNX P2P"), ("NewLeaseDuration", lease)) is not null;
            // Con caducidad de 1 h (se renueva): si el PC se apaga de golpe, el router lo cierra solo. Algunos routers solo aceptan 0.
            if (!await Add(3600) && !await Add(0)) return false;
        }
        return true;
    }

    public async Task CloseAsync(int port, CancellationToken ct)
    {
        foreach (var proto in new[] { "UDP", "TCP" })
            try { await SoapAsync("DeletePortMapping", ct, ("NewRemoteHost", ""), ("NewExternalPort", port), ("NewProtocol", proto)); }
            catch (Exception ex) { Logger.Detail("UPNP: " + ex.Message); }
    }
}
