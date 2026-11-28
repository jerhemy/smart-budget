using System.Diagnostics;
using System.Text;
using Avalonia.Logging;

namespace SmartBudget.Desktop.Services;

/// <summary>
/// Minimal file logger. The app is a WinExe, so Console/Trace output goes nowhere when it is
/// launched normally; everything worth knowing about a crash ends up here instead.
/// Files: %AppData%/SmartBudget/logs/smartbudget-yyyyMMdd.log, the last <see cref="KeepDays"/> kept.
/// </summary>
public static class AppLog
{
    private const int KeepDays = 14;
    private static readonly object Gate = new();
    private static string? _path;

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "SmartBudget",
        "logs");

    public static string? CurrentFile => _path;

    public static void Initialize()
    {
        try
        {
            Directory.CreateDirectory(LogDirectory);
            _path = Path.Combine(LogDirectory, $"smartbudget-{DateTime.Now:yyyyMMdd}.log");
            PruneOldFiles();
        }
        catch
        {
            _path = null; // Logging must never be the thing that takes the app down.
        }

        // Infrastructure reports some errors with Console.WriteLine; capture those too.
        Console.SetOut(new LogWriter("console"));
        Console.SetError(new LogWriter("stderr"));

        AppDomain.CurrentDomain.UnhandledException += (_, e) =>
            Write("FATAL", "AppDomain", e.ExceptionObject as Exception,
                $"Unhandled exception (terminating: {e.IsTerminating})");

        TaskScheduler.UnobservedTaskException += (_, e) =>
            Write("ERROR", "Task", e.Exception, "Unobserved task exception");

        var asm = typeof(AppLog).Assembly.GetName();
        Info("App", $"--- {asm.Name} {asm.Version} starting | {Environment.OSVersion} | " +
                    $".NET {Environment.Version} | pid {Environment.ProcessId}");
    }

    public static void Info(string area, string message) => Write("INFO", area, null, message);
    public static void Warn(string area, string message, Exception? ex = null) => Write("WARN", area, ex, message);
    public static void Error(string area, string message, Exception? ex = null) => Write("ERROR", area, ex, message);
    public static void Fatal(string area, string message, Exception? ex = null) => Write("FATAL", area, ex, message);

    private static void Write(string level, string area, Exception? ex, string message)
    {
        var sb = new StringBuilder()
            .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff"))
            .Append(" [").Append(level).Append("] [").Append(area).Append("] ")
            .Append("(t").Append(Environment.CurrentManagedThreadId).Append(") ")
            .Append(message);
        if (ex is not null)
            sb.AppendLine().Append(ex); // ToString() includes inner exceptions and stack traces

        var line = sb.ToString();
        Debug.WriteLine(line);

        if (_path is null) return;
        try
        {
            lock (Gate)
                File.AppendAllText(_path, line + Environment.NewLine);
        }
        catch
        {
            // Disk full, file locked, etc. Nothing sensible to do.
        }
    }

    private static void PruneOldFiles()
    {
        foreach (var file in new DirectoryInfo(LogDirectory).GetFiles("smartbudget-*.log")
                     .OrderByDescending(f => f.Name)
                     .Skip(KeepDays))
        {
            try { file.Delete(); } catch { /* best effort */ }
        }
    }

    /// <summary>Routes Console output into the log, one entry per line.</summary>
    private sealed class LogWriter(string area) : TextWriter
    {
        private readonly StringBuilder _buffer = new();
        public override Encoding Encoding => Encoding.UTF8;

        public override void Write(char value)
        {
            lock (_buffer)
            {
                if (value == '\n')
                {
                    var text = _buffer.ToString().TrimEnd('\r');
                    _buffer.Clear();
                    if (text.Length > 0) AppLog.Write("INFO", area, null, text);
                }
                else
                {
                    _buffer.Append(value);
                }
            }
        }
    }

    /// <summary>Sends Avalonia's own diagnostics (binding errors, layout issues…) to the log.</summary>
    public sealed class AvaloniaSink(LogEventLevel minimum) : ILogSink
    {
        public bool IsEnabled(LogEventLevel level, string area) => level >= minimum;

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate) =>
            Log(level, area, source, messageTemplate, []);

        public void Log(LogEventLevel level, string area, object? source, string messageTemplate,
            params object?[] propertyValues)
        {
            if (!IsEnabled(level, area)) return;

            // Avalonia uses Serilog-style "{Name}" placeholders; substitute values in order.
            var sb = new StringBuilder();
            int arg = 0;
            for (int i = 0; i < messageTemplate.Length; i++)
            {
                var c = messageTemplate[i];
                int end;
                if (c == '{' && (end = messageTemplate.IndexOf('}', i)) > i)
                {
                    sb.Append(arg < propertyValues.Length ? propertyValues[arg++] : messageTemplate[i..(end + 1)]);
                    i = end;
                }
                else sb.Append(c);
            }
            if (source is not null) sb.Append(" (source: ").Append(source.GetType().Name).Append(')');

            var ex = propertyValues.OfType<Exception>().FirstOrDefault();
            AppLog.Write(level >= LogEventLevel.Error ? "ERROR" : level == LogEventLevel.Warning ? "WARN" : "INFO",
                $"Avalonia.{area}", ex, sb.ToString());
        }
    }
}
