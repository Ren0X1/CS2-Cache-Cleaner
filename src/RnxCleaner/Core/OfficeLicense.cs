using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace RnxCleaner.Core;

/// <summary>
/// Limpieza de licencias de Office con el script oficial de Microsoft (OLicenseCleanup.vbs, del articulo
/// "Reset Microsoft 365 Apps for enterprise activation state"). No se incluye en RNX: se descarga de
/// download.microsoft.com al pulsar el boton y solo se ejecuta si coincide byte a byte con la version revisada.
/// Quita las licencias de Office 2013/2016/365 y las cuentas guardadas; al abrir Office pide iniciar sesion otra vez.
/// </summary>
public static class OfficeLicense
{
    private const string CleanupUrl = "https://download.microsoft.com/download/e/1/b/e1bbdc16-fad4-4aa2-a309-2ba3cae8d424/OLicenseCleanup.zip";
    private const string CleanupSha256 = "69c0b8bbcef254b8b656743a9258140bc5153b40614e618374491c5b140e08df";
    private const string WamUrl = "https://download.microsoft.com/download/f/8/7/f8745d3b-49ad-4eac-b49a-2fa60b929e7d/signoutofwamaccounts.zip";
    private const string WamSha256 = "ba1c78fd722b5e16ef0c80778894cfb71d7096b167363ef79f3a2ec630209b8c";

    public static string Dir => Path.Combine(AppPaths.Tools, "OLicenseCleanup");

    /// <summary>Descarga y comprueba los dos scripts oficiales. Devuelve la ruta del .vbs.</summary>
    public static async Task<string> PrepareAsync(CancellationToken ct)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromMinutes(2) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("RNX-Cache-Cleaner/" + Updater.Current);
        if (Directory.Exists(Dir)) Directory.Delete(Dir, true);
        Directory.CreateDirectory(Dir);
        foreach (var (url, sha) in new[] { (CleanupUrl, CleanupSha256), (WamUrl, WamSha256) })
        {
            var bytes = await http.GetByteArrayAsync(url, ct);
            if (!Convert.ToHexString(SHA256.HashData(bytes)).Equals(sha, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("El archivo de Microsoft ha cambiado: " + Path.GetFileName(url));
            using var zip = new ZipArchive(new MemoryStream(bytes));
            foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
                e.ExtractToFile(Path.Combine(Dir, e.Name), true); // solo el nombre: nada fuera de la carpeta
        }
        var vbs = Path.Combine(Dir, "OLicenseCleanup.vbs");
        return File.Exists(vbs) ? vbs : throw new FileNotFoundException("OLicenseCleanup.vbs");
    }

    /// <summary>Ejecuta la limpieza (sin preguntas, como la deja Microsoft) y espera a que termine.</summary>
    public static async Task<int> RunAsync(string vbs, CancellationToken ct)
    {
        // El script busca SignOutOfWAMAccounts.ps1 en la carpeta actual
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cscript.exe"), $"//nologo \"{vbs}\"")
            { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Path.GetDirectoryName(vbs)! };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("cscript");
        await p.WaitForExitAsync(ct);
        return p.ExitCode;
    }
}
