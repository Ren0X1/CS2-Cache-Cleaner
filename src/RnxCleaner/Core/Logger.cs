using System.IO;
using System.Text;
using System.Threading;

namespace RnxCleaner.Core;

public enum LogLevel { Info, Ok, Warn, Error, Detail }

public sealed record LogEntry(DateTime Time, LogLevel Level, string Text);

/// <summary>
/// Log de la ejecucion actual (se sobrescribe en cada arranque, como el .bat)
/// y que ademas se muestra en vivo en la interfaz.
/// </summary>
public static class Logger
{
    private static readonly object Gate = new();
    public static event Action<LogEntry>? Written;

    // Las lineas se juntan y se escriben de una vez cada medio segundo (antes se abria y cerraba el archivo en cada linea,
    // y una limpieza escribe miles). Leer el log, cerrar la app o un error grave escriben antes lo pendiente.
    private static readonly StringBuilder Pending = new();
    private static readonly Timer FlushTimer = new(_ => Flush(), null, Timeout.Infinite, Timeout.Infinite);
    private static bool _flushArmed;

    static Logger()
    {
        AppDomain.CurrentDomain.ProcessExit += (_, _) => Flush();
        AppDomain.CurrentDomain.UnhandledException += (_, _) => Flush();
    }

    /// <summary>Escribe ya lo que este pendiente.</summary>
    public static void Flush()
    {
        lock (Gate)
        {
            _flushArmed = false;
            if (Pending.Length == 0) return;
            try { File.AppendAllText(AppPaths.Log, Pending.ToString(), Encoding.UTF8); }
            catch { /* el log nunca debe tumbar la limpieza */ }
            Pending.Clear();
        }
    }

    public static void StartSession(string mode)
    {
        AppPaths.Ensure();
        lock (Gate)
        {
            Pending.Clear();
            File.WriteAllText(AppPaths.Log,
                $"=== RNX Cache Cleaner v{AppPaths.Version} - {mode} - {DateTime.Now:dd/MM/yyyy HH:mm:ss} ==={Environment.NewLine}",
                Encoding.UTF8);
        }
    }

    public static void Info(string t) => Write(LogLevel.Info, t);
    public static void Ok(string t) => Write(LogLevel.Ok, t);
    public static void Warn(string t) => Write(LogLevel.Warn, t);
    public static void Error(string t) => Write(LogLevel.Error, t);
    public static void Detail(string t) => Write(LogLevel.Detail, t);

    public static void Write(LogLevel level, string text)
    {
        var e = new LogEntry(DateTime.Now, level, text);
        lock (Gate)
        {
            var tag = level switch { LogLevel.Error => "ERROR ", LogLevel.Warn => "AVISO ", _ => "" };
            Pending.Append('[').Append(e.Time.ToString("dd/MM/yyyy HH:mm:ss")).Append("] ").Append(tag).Append(text).Append(Environment.NewLine);
            // Un error se escribe al momento: si la app se cae justo despues, queda en el archivo
            if (level == LogLevel.Error) Flush();
            else if (!_flushArmed) { _flushArmed = true; FlushTimer.Change(500, Timeout.Infinite); }
        }
        Written?.Invoke(e);
    }

    public static string ReadAll()
    {
        Flush();
        try { return File.Exists(AppPaths.Log) ? File.ReadAllText(AppPaths.Log) : "No hay log todavia."; }
        catch (Exception ex) { return "No se pudo leer el log: " + ex.Message; }
    }
}
