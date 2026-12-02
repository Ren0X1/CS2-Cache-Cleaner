using System.IO;
using System.Security.Principal;
using System.Text.Json;
using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Arreglo de la pantalla de bloqueo que al iniciar Windows vuelve a la imagen de serie: pasa cuando Windows
/// Spotlight sigue activo en la configuracion de inicio de sesion (LogonUI\Creative) pero esta desactivado en el
/// usuario (ContentDeliveryManager), normalmente por un script de optimizacion. Spotlight no tiene imagenes y Windows
/// cae en la suya. El arreglo deja las dos partes en modo "Imagen", vuelve a poner la imagen actual y guarda copia
/// de los valores para poder deshacerlo.
/// </summary>
public static class LockScreenFix
{
    private const string Cdm = @"Software\Microsoft\Windows\CurrentVersion\ContentDeliveryManager";
    private static string Creative => @"SOFTWARE\Microsoft\Windows\CurrentVersion\Authentication\LogonUI\Creative\" + Sid;
    private static string Sid { get { using var id = WindowsIdentity.GetCurrent(); return id.User?.Value ?? ""; } }
    private static string BackupFile => Path.Combine(AppPaths.Root, "lockscreen_fix.json");
    private static readonly string[] Names = ["RotatingLockScreenEnabled", "RotatingLockScreenOverlayEnabled"];

    public sealed record State(bool SystemSpotlight, bool UserSpotlight)
    {
        /// <summary>Spotlight activo en el inicio de sesion pero apagado en el usuario: aqui sale la imagen de Windows.</summary>
        public bool Broken => SystemSpotlight && !UserSpotlight;
    }

    public static bool CanUndo => File.Exists(BackupFile);

    private static int? Read(RegistryKey root, string path, string name)
    {
        using var k = root.OpenSubKey(path);
        return k?.GetValue(name) is int v ? v : null;
    }

    public static State Read() =>
        new(Read(Registry.LocalMachine, Creative, Names[0]) == 1, Read(Registry.CurrentUser, Cdm, Names[0]) == 1);

    private sealed class Backup
    {
        public Dictionary<string, int?> System { get; set; } = [];
        public Dictionary<string, int?> User { get; set; } = [];
    }

    /// <summary>Deja la pantalla de bloqueo en modo imagen y vuelve a aplicar la imagen actual.</summary>
    public static async Task FixAsync()
    {
        if (!File.Exists(BackupFile))
        {
            var b = new Backup();
            foreach (var n in Names) { b.System[n] = Read(Registry.LocalMachine, Creative, n); b.User[n] = Read(Registry.CurrentUser, Cdm, n); }
            Directory.CreateDirectory(AppPaths.Root);
            File.WriteAllText(BackupFile, JsonSerializer.Serialize(b));
        }
        using (var k = Registry.LocalMachine.CreateSubKey(Creative)) foreach (var n in Names) k.SetValue(n, 0, RegistryValueKind.DWord);
        using (var k = Registry.CurrentUser.CreateSubKey(Cdm)) foreach (var n in Names) k.SetValue(n, 0, RegistryValueKind.DWord);
        // La imagen que ya tenias, aplicada otra vez en modo imagen
        var tmp = Path.Combine(Path.GetTempPath(), "rnx_lock_" + Guid.NewGuid().ToString("N")[..8] + ".img");
        try { if (LockScreen.SaveCurrent(tmp)) await LockScreen.SetAsync(tmp); }
        finally { try { File.Delete(tmp); } catch { } }
    }

    /// <summary>Devuelve los valores que habia antes del arreglo.</summary>
    public static void Undo()
    {
        if (!File.Exists(BackupFile)) return;
        var b = JsonSerializer.Deserialize<Backup>(File.ReadAllText(BackupFile)) ?? new Backup();
        void Put(RegistryKey root, string path, Dictionary<string, int?> vals)
        {
            using var k = root.CreateSubKey(path);
            foreach (var (n, v) in vals) { if (v is { } x) k.SetValue(n, x, RegistryValueKind.DWord); else k.DeleteValue(n, false); }
        }
        Put(Registry.LocalMachine, Creative, b.System);
        Put(Registry.CurrentUser, Cdm, b.User);
        File.Delete(BackupFile);
    }
}
