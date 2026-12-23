using Serilog;
using Serilog.Core;

namespace Arcana.Core.Logging;

public static class LogConfig
{
    public static LoggingLevelSwitch LevelSwitch { get; } = new(Serilog.Events.LogEventLevel.Warning);

    /// <summary>When false, events carrying an exception go to the log file only.</summary>
    public static bool ConsoleExceptions { get; set; } = true;

    public static string LogDirectory { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "Arcana", "logs");

    public static void Init()
    {
        Directory.CreateDirectory(LogDirectory);
        var logFile = Path.Combine(LogDirectory, "arcana-.log");
        Log.Logger = new LoggerConfiguration()
            .MinimumLevel.ControlledBy(LevelSwitch)
            .WriteTo.Conditional(e => ConsoleExceptions || e.Exception == null, sink => sink.Console(
                standardErrorFromLevel: Serilog.Events.LogEventLevel.Verbose,
                outputTemplate: "[{Timestamp:HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}"))
            .WriteTo.File(
                logFile,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: null, // LogMaintenance owns retention and compression
                outputTemplate: "[{Timestamp:yyyy-MM-dd HH:mm:ss.fff} {Level:u3}] {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
        Log.Information("Arcana logging initialized (file {LogFile})", logFile);
        LogMaintenance.RunInBackground(LogDirectory);
    }

    public static void SetLevel(string level)
    {
        LevelSwitch.MinimumLevel = level.ToLowerInvariant() switch
        {
            "trace" => Serilog.Events.LogEventLevel.Verbose,
            "debug" => Serilog.Events.LogEventLevel.Debug,
            "info" => Serilog.Events.LogEventLevel.Information,
            "warn" or "warning" => Serilog.Events.LogEventLevel.Warning,
            "error" => Serilog.Events.LogEventLevel.Error,
            "fatal" => Serilog.Events.LogEventLevel.Fatal,
            _ => Serilog.Events.LogEventLevel.Warning,
        };
    }
}
