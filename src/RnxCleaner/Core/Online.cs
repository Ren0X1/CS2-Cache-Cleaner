using System.Text.Json;

namespace RnxCleaner.Core;

/// <summary>
/// Alta y baja en el servidor (5.8.0). El codigo se comprueba en el servidor: asi un admin puede dar de baja un PC,
/// crear invitaciones y cambiar el codigo general. RNX consulta su estado al arrancar y cada 30 minutos; sin conexion
/// sigue funcionando hasta los dias que diga el servidor (30 por defecto) desde la ultima comprobacion.
/// </summary>
public static class Online
{
    public sealed record Notice(long Id, string Text, bool Important);
    public sealed record State(bool Active, string? Reason, bool Admin, bool CanAdmin, bool Beta, bool NoP2P, int OfflineDays, string MinVersion, Notice? Notice);

    public enum Result { Ok, Wrong, Revoked, Offline, TooMany, NotConfigured, Self, Failed }

    /// <summary>Lo ultimo que dijo el servidor (null si aun no ha contestado en esta sesion).</summary>
    public static State? Last { get; private set; }
    public static event Action? Changed;

    private static string? _pc;

    /// <summary>"Windows 11 · RTX 3060": lo que ve el admin en la lista.</summary>
    private static string Pc()
    {
        if (_pc is not null) return _pc;
        try { var s = SystemInfo.Detect(); return _pc = s.Windows + " · " + s.GpuName.Replace("NVIDIA ", "").Replace("GeForce ", "").Replace("AMD ", ""); }
        catch { return _pc = "Windows"; }
    }

    internal static State Parse(JsonElement j)
    {
        static bool B(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.True;
        static string? S(JsonElement e, string n) => e.TryGetProperty(n, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        Notice? notice = null;
        if (j.TryGetProperty("notice", out var n) && n.ValueKind == JsonValueKind.Object && S(n, "text") is { Length: > 0 } t)
            notice = new(n.TryGetProperty("id", out var id) && id.ValueKind == JsonValueKind.Number ? id.GetInt64() : 0, t, S(n, "level") == "important");
        int days = j.TryGetProperty("offline_days", out var d) && d.ValueKind == JsonValueKind.Number ? d.GetInt32() : 30;
        return new(B(j, "active"), S(j, "reason"), B(j, "admin"), B(j, "can_admin"), B(j, "beta"), B(j, "no_p2p"), days, S(j, "min_version") ?? "", notice);
    }

    private static Result Error(JsonElement j) => (j.TryGetProperty("error", out var e) ? e.GetString() : null) switch
    {
        "wrong" => Result.Wrong,
        "revoked" => Result.Revoked,
        "rate" => Result.TooMany,
        "not_configured" => Result.NotConfigured,
        "self" => Result.Self,
        _ => Result.Failed,
    };

    private static bool Ok(JsonElement j) => j.ValueKind == JsonValueKind.Object && j.TryGetProperty("ok", out var o) && o.ValueKind == JsonValueKind.True;

    private static void Set(State s)
    {
        Last = s;
        if (s.Active) TouchOk();
        Changed?.Invoke();
    }

    /// <summary>Activa este PC con el codigo general, el de admin o una invitacion.</summary>
    public static async Task<(Result Result, State? State)> ActivateAsync(string code)
    {
        try
        {
            var j = await Cloud.CallAsync("rnx_activate", new { p_token = UserAccount.Token(), p_code = code, p_machine = Activation.MachineHash(), p_version = Updater.Current.ToString(), p_pc = Pc() });
            if (!Ok(j)) return (Error(j), null);
            var s = Parse(j);
            Activation.MarkActivated();
            Set(s);
            return (Result.Ok, s);
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); return (Result.Offline, null); }
    }

    /// <summary>Pregunta al servidor si este PC sigue dado de alta. null = sin conexion.</summary>
    public static async Task<State?> RefreshAsync()
    {
        try
        {
            var token = UserAccount.Token();
            var j = await Cloud.CallAsync("rnx_status", new { p_token = token, p_machine = Activation.MachineHash(), p_version = Updater.Current.ToString(), p_pc = Pc(), p_proof = Activation.MigrationProof(token) });
            if (!Ok(j)) return null;
            var s = Parse(j);
            Set(s);
            return s;
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); return null; }
    }

    /// <summary>Un PC ya activado entra como admin con el codigo de admin.</summary>
    public static async Task<Result> AdminLoginAsync(string code)
    {
        try
        {
            var j = await Cloud.CallAsync("rnx_admin_login", new { p_token = UserAccount.Token(), p_code = code });
            if (!Ok(j)) return Error(j);
            Set(Parse(j));
            return Result.Ok;
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); return Result.Offline; }
    }

    public static async Task<Result> AdminSessionAsync(bool on)
    {
        try
        {
            var j = await Cloud.CallAsync("rnx_admin_session", new { p_token = UserAccount.Token(), p_on = on });
            if (!Ok(j)) return Error(j);
            Set(Parse(j));
            return Result.Ok;
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); return Result.Offline; }
    }

    /// <summary>Manda el log de RNX al admin (solo cuando el usuario lo pide).</summary>
    public static async Task<Result> SendLogAsync(string message, string body)
    {
        try
        {
            var j = await Cloud.CallAsync("rnx_send_log", new { p_token = UserAccount.Token(), p_message = message, p_version = Updater.Current.ToString(), p_body = body });
            return Ok(j) ? Result.Ok : Error(j);
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); return Result.Offline; }
    }

    /// <summary>Llamada del panel de admin (la clave de este PC va siempre; el servidor comprueba que es admin).</summary>
    public static async Task<(Result Result, JsonElement Data)> AdminAsync(string function, Dictionary<string, object?> args)
    {
        try
        {
            args["p_token"] = UserAccount.Token();
            var j = await Cloud.CallAsync(function, args);
            return (Ok(j) ? Result.Ok : Error(j), j);
        }
        catch (Exception ex) { Logger.Detail("ADMIN: " + ex.Message); return (Result.Offline, default); }
    }

    // ------------------------------------------------------------------ sin conexion

    /// <summary>Ultima vez que el servidor confirmo que este PC esta dado de alta (firmada para este PC).</summary>
    public static DateTime? LastOk
    {
        get
        {
            var raw = UserAccount.Read("OnlineOk");
            if (raw?.Split('|') is not [var ticks, var sig] || Activation.Sign(ticks) != sig || !long.TryParse(ticks, out var t)) return null;
            return new DateTime(t, DateTimeKind.Utc);
        }
    }

    private static void TouchOk()
    {
        try
        {
            var ticks = DateTime.UtcNow.Ticks.ToString();
            if (Activation.Sign(ticks) is { } sig) UserAccount.Write("OnlineOk", ticks + "|" + sig);
        }
        catch (Exception ex) { Logger.Detail("ONLINE: " + ex.Message); }
    }

    /// <summary>Dias sin conexion que se aceptan (lo que dijo el servidor la ultima vez; 30 si nunca contesto).</summary>
    private static int OfflineDays
    {
        get => Last?.OfflineDays ?? (int.TryParse(UserAccount.Read("OnlineDays"), out var d) && d > 0 ? d : 30);
    }

    /// <summary>
    /// true si hace demasiado que no se comprueba. La primera vez que se abre la 5.8.0 (sin fecha) empieza a contar ahora:
    /// los PCs que ya estaban activados tienen todo el margen para conectarse una vez.
    /// </summary>
    public static bool Expired()
    {
        if (Last is { } s) UserAccount.Write("OnlineDays", s.OfflineDays.ToString());
        if (LastOk is not { } ok) { TouchOk(); return false; }
        return DateTime.UtcNow - ok > TimeSpan.FromDays(OfflineDays);
    }

    /// <summary>Quita la activacion de este PC (dado de baja o demasiado tiempo sin conectar).</summary>
    public static void Deactivate()
    {
        Activation.Remove();
        UserAccount.Write("OnlineOk", null);
        Logger.Info("ONLINE: this PC is no longer activated (" + (Last?.Reason ?? "offline") + ")");
    }

    /// <summary>La version de este RNX es mas antigua que la minima que ha puesto el admin.</summary>
    public static bool BelowMinimum(State s) =>
        s.MinVersion.Length > 0 && AppVer.Parse(s.MinVersion) is { } min && Updater.Current.CompareTo(min) < 0;

    /// <summary>Canal beta: el que elige el usuario o el que le pone el admin.</summary>
    public static bool Beta(Settings s) => s.UpdateBeta || Last?.Beta == true;

    internal static void SetForTest(State? s) => Last = s;
}
