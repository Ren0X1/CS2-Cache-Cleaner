using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;

namespace RnxCleaner.Core;

/// <summary>
/// Ejecuta un comando como el usuario normal (sin administrador) aunque RNX este elevada: se le pide al
/// Explorador que lo lance (el mismo metodo que recomienda Microsoft). Para herramientas que no deben ir
/// como administrador, como Spicetify. La salida se recoge en un archivo temporal.
/// </summary>
public static class Unelevated
{
    public static bool IsElevated
    {
        get { using var id = WindowsIdentity.GetCurrent(); return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator); }
    }

    public sealed record Result(int ExitCode, string Output);

    /// <summary>Ejecuta una linea de cmd.exe oculta y espera a que termine (con limite de tiempo).</summary>
    public static async Task<Result> RunAsync(string commandLine, TimeSpan timeout, CancellationToken ct)
    {
        var dir = Path.Combine(Path.GetTempPath(), "rnx_run_" + Guid.NewGuid().ToString("N")[..10]);
        Directory.CreateDirectory(dir);
        var outFile = Path.Combine(dir, "out.txt");
        var doneFile = Path.Combine(dir, "done.txt");
        var script = Path.Combine(dir, "run.cmd");
        // chcp 65001: salida en UTF-8; el codigo de salida se escribe al final
        await File.WriteAllTextAsync(script,
            "@echo off\r\nchcp 65001 >nul\r\n" + commandLine + " > \"" + outFile + "\" 2>&1\r\necho %errorlevel% > \"" + doneFile + "\"\r\n",
            new UTF8Encoding(false), ct);
        try
        {
            if (IsElevated) ShellExecuteAsUser("cmd.exe", "/c \"" + script + "\"", dir);
            else Process.Start(new ProcessStartInfo("cmd.exe", "/c \"" + script + "\"") { CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = dir });

            var end = DateTime.Now + timeout;
            while (!File.Exists(doneFile))
            {
                if (DateTime.Now > end) throw new TimeoutException();
                await Task.Delay(400, ct);
            }
            await Task.Delay(200, ct);
            int code = int.TryParse((await ReadShared(doneFile)).Trim(), out var c) ? c : -1;
            var output = File.Exists(outFile) ? await ReadShared(outFile) : "";
            return new Result(code, Clean(output));
        }
        finally
        {
            try { Directory.Delete(dir, true); } catch { }
        }
    }

    private static async Task<string> ReadShared(string file)
    {
        for (int i = 0; ; i++)
        {
            try
            {
                await using var fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                using var sr = new StreamReader(fs, Encoding.UTF8);
                return await sr.ReadToEndAsync();
            }
            catch (IOException) when (i < 10) { await Task.Delay(200); }
        }
    }

    /// <summary>Quita los codigos de color de consola (ESC[...m).</summary>
    private static string Clean(string s) => System.Text.RegularExpressions.Regex.Replace(s, @"\x1B\[[0-9;]*[A-Za-z]", "").Trim();

    /// <summary>ShellExecute a traves del escritorio del Explorador: el proceso nace con el token normal del usuario.</summary>
    private static void ShellExecuteAsUser(string file, string args, string dir)
    {
        var t = Type.GetTypeFromCLSID(new Guid("9BA05972-F6A8-11CF-A442-00A0C90A8F39"))!; // ShellWindows
        dynamic windows = Activator.CreateInstance(t)!;
        try
        {
            object loc = 0 /* CSIDL_DESKTOP */, empty = Type.Missing;
            dynamic desktop = windows.FindWindowSW(ref loc, ref empty, 8 /* SWC_DESKTOP */, out int hwnd, 1 /* SWFO_NEEDDISPATCH */);
            dynamic view = desktop.Document;           // IShellFolderViewDual
            dynamic shell = view.Application;          // IShellDispatch2
            shell.ShellExecute(file, args, dir, "open", 0 /* SW_HIDE */);
        }
        finally { Marshal.FinalReleaseComObject(windows); }
    }
}
