using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;

namespace RnxCleaner.Core;

/// <summary>
/// Servicio en linea de RNX (Supabase): nombres de usuario. La clave es publica a proposito: solo deja llamar a
/// unas pocas funciones, nunca leer las tablas. Si no responde, el resto de la app sigue funcionando igual.
/// </summary>
public static class Cloud
{
    private const string Url = "https://takcuppqtsmkzmlntxjl.supabase.co/rest/v1/rpc/";
    private const string PublicKey = "sb_publishable_fUKf0i2mnikLJPpcvlTrfw_X631kz9V";

    private static readonly HttpClient Http = Create();

    private static HttpClient Create()
    {
        var h = new SocketsHttpHandler
        {
            PooledConnectionLifetime = TimeSpan.FromMinutes(10),
            // Siempre por IPv4
            ConnectCallback = async (ctx, ct) =>
            {
                var s = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
                try { await s.ConnectAsync(ctx.DnsEndPoint, ct); return new NetworkStream(s, true); }
                catch { s.Dispose(); throw; }
            },
        };
        var c = new HttpClient(h) { Timeout = TimeSpan.FromSeconds(15) };
        c.DefaultRequestHeaders.Add("apikey", PublicKey);
        c.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner");
        return c;
    }

    /// <summary>Llama a una funcion del servidor. Lanza una excepcion si no hay conexion o responde con error.</summary>
    public static async Task<JsonElement> CallAsync(string function, object args, CancellationToken ct = default)
    {
        using var body = new StringContent(JsonSerializer.Serialize(args), Encoding.UTF8, "application/json");
        using var r = await Http.PostAsync(Url + function, body, ct);
        r.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await r.Content.ReadAsStringAsync(ct));
        return doc.RootElement.Clone();
    }

    /// <summary>Consulta minima para que el servidor gratuito no se pare por falta de uso. No envia ningun dato.</summary>
    public static async Task<bool> PingAsync(CancellationToken ct = default)
        => (await CallAsync("rnx_ping", new { }, ct)).GetString() == "ok";
}
