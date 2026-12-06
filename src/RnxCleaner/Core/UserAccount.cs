using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Nombre de usuario de este PC. Se guarda en HKLM junto a la activacion, con una clave aleatoria que demuestra
/// al servidor que el nombre es de este PC (el servidor solo guarda su hash).
/// Sin conexion se acepta el nombre y se registra mas tarde (UserPending).
/// </summary>
public static partial class UserAccount
{
    private const string Key = @"SOFTWARE\RNX Cache Cleaner";

    public enum Result { Ok, Offline, Taken, Invalid, TooMany }

    [GeneratedRegex(@"^[A-Za-z0-9_.-]{3,20}\z")] private static partial Regex NameRx();
    public static bool IsValid(string? name) => name is not null && NameRx().IsMatch(name);

    public static event Action? Changed;

    public static string? Name => Read("User") is { } n && IsValid(n) ? n : null;
    public static bool Exists => Name is not null;
    public static bool Pending => Read("UserPending") == "1";

    /// <summary>Clave de este PC (64 caracteres hexadecimales). Se crea la primera vez.</summary>
    internal static string Token()
    {
        if (Read("UserToken") is { Length: 64 } t) return t;
        t = Convert.ToHexString(RandomNumberGenerator.GetBytes(32)).ToLowerInvariant();
        Write("UserToken", t);
        return t;
    }

    /// <summary>Registra el nombre (o lo cambia). Sin conexion queda guardado y pendiente.</summary>
    public static async Task<Result> SetAsync(string name)
    {
        if (!IsValid(name)) return Result.Invalid;
        var r = await RegisterAsync(name);
        if (r is Result.Ok or Result.Offline)
        {
            Write("User", name);
            Write("UserPending", r == Result.Offline ? "1" : null);
            Logger.Info("USER: " + name + (r == Result.Offline ? " (pending registration)" : ""));
            Changed?.Invoke();
        }
        return r;
    }

    /// <summary>Termina un registro que quedo pendiente. Si el nombre ya es de otro, se volvera a pedir.</summary>
    public static async Task CompletePendingAsync()
    {
        if (!Pending || Name is not { } name) return;
        var r = await RegisterAsync(name);
        if (r == Result.Ok) Write("UserPending", null);
        else if (r == Result.Taken)
        {
            Write("User", null);
            Write("UserPending", null);
            Logger.Info("USER: " + name + " already in use, a new name will be requested");
        }
        if (r is Result.Ok or Result.Taken) Changed?.Invoke();
    }

    private static async Task<Result> RegisterAsync(string name)
    {
        try
        {
            var j = await Cloud.CallAsync("rnx_register", new { p_token = Token(), p_name = name });
            if (j.GetProperty("ok").GetBoolean()) return Result.Ok;
            return j.GetProperty("error").GetString() switch
            {
                "name_taken" => Result.Taken,
                "rate" => Result.TooMany,
                _ => Result.Invalid,
            };
        }
        catch (Exception ex) { Logger.Detail("USER: " + ex.Message); return Result.Offline; }
    }

    /// <summary>Solo las pruebas internas: usuario en memoria, sin tocar el de este PC.</summary>
    internal static Dictionary<string, string?>? Fake;

    internal static string? Read(string value)
    {
        if (Fake is not null) return Fake.GetValueOrDefault(value);
        try { using var k = Registry.LocalMachine.OpenSubKey(Key); return k?.GetValue(value) as string; }
        catch { return null; }
    }

    internal static void Write(string value, string? data)
    {
        if (Fake is not null) { Fake[value] = data; return; }
        using var k = Registry.LocalMachine.CreateSubKey(Key, true);
        if (data is null) k.DeleteValue(value, false); else k.SetValue(value, data, RegistryValueKind.String);
    }
}
