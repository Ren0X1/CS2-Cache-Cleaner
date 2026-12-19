using Microsoft.Win32;

namespace RnxCleaner.Core;

/// <summary>
/// Que Windows Update no instale drivers: la directiva "No incluir controladores con las actualizaciones de Windows"
/// y la busqueda automatica de drivers de los dispositivos. Se activa y desactiva cuando el usuario quiera.
/// </summary>
public static class WuDrivers
{
    private const string Policy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
    private const string Search = @"SOFTWARE\Microsoft\Windows\CurrentVersion\DriverSearching";

    public static bool Blocked()
    {
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(Policy);
            return k?.GetValue("ExcludeWUDriversInQualityUpdate") is int v && v == 1;
        }
        catch { return false; }
    }

    /// <summary>true = Windows Update deja de instalar drivers. Necesita administrador.</summary>
    public static void Set(bool block)
    {
        using (var k = Registry.LocalMachine.CreateSubKey(Policy))
        {
            if (block) k.SetValue("ExcludeWUDriversInQualityUpdate", 1, RegistryValueKind.DWord);
            else k.DeleteValue("ExcludeWUDriversInQualityUpdate", false);
        }
        using (var k = Registry.LocalMachine.CreateSubKey(Search))
            k.SetValue("SearchOrderConfig", block ? 0 : 1, RegistryValueKind.DWord);
        Logger.Info(Loc.T(block ? "lg.wud.on" : "lg.wud.off"));
    }
}
