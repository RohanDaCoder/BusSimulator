using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using Godot;

namespace BusSimulator.Core;

/// <summary>
/// The game's one logging path (a separate file, on purpose): leveled lines
/// written to user://logs/buslog-<stamp>.txt immediately (autoflush, so a
/// live tail keeps up), mirrored to the Godot console for Info+ (Debug only
/// in verbose mode) and to GD.PushError for Error/Fatal. TruckLib's Trace
/// output is bridged in as Debug lines. The live log console window
/// (<see cref="AttachLiveConsole"/>) tails the file in verbose mode at
/// game start, and the crash handler copies the log folder via
/// <see cref="CopyLogsForCrash"/>.
///
/// Godot's own engine log is enabled in project.godot alongside this file
/// so a crash report carries both the game log and engine-side errors.
/// </summary>
public static class GameLog
{
    /// <summary>Log levels, lowest to highest severity.</summary>
    public enum Level { Debug, Info, Warn, Error, Fatal }

    /// <summary>
    /// Globalized log directory (user://logs), shared with Godot's own
    /// engine log and the crash copies under crashes/.
    /// </summary>
    public static readonly string LogDir = ProjectSettings.GlobalizePath("user://logs");

    /// <summary>
    /// Mirror Debug lines to the Godot console (the --debug flag, set by the
    /// Game autoload; the FILE always carries them — the live log window is
    /// verbose by design).
    /// </summary>
    public static bool Verbose;

    private static readonly object Gate = new();
    private static StreamWriter? _writer;
    private static string _file = "";

    static GameLog()
    {
        // TruckLib (and any System.Diagnostics.Trace user) flows into the
        // game log as Debug lines
        Trace.Listeners.Add(new TraceBridge());
    }

    /// <summary>The log file of this run (created on the first line).</summary>
    public static string CurrentLogFile
    {
        get
        {
            EnsureFile();
            return _file;
        }
    }

    public static void Debug(string msg) => Write(Level.Debug, msg, mirror: Verbose);
    public static void Info(string msg) => Write(Level.Info, msg, mirror: true);
    public static void Warn(string msg) => Write(Level.Warn, msg, mirror: true);

    public static void Error(string msg) => Write(Level.Error, msg, mirror: true, error: true);
    public static void Fatal(string msg) => Write(Level.Fatal, msg, mirror: true, error: true);

    /// <summary>
    /// Launch the live log console on game start (release builds only):
    /// a cmd window tailing the current log file. The window is verbose by
    /// construction — the file always carries Debug lines. Headless runs
    /// (CI, tests) and the editor never spawn it.
    /// </summary>
    public static void AttachLiveConsole()
    {
        if (!OperatingSystem.IsWindows() || OS.HasFeature("editor")
            || DisplayServer.GetName() == "headless")
            return;
        try
        {
            string file = EnsureFile();
            // cmd /k keeps the window; PowerShell's Get-Content -Wait is the
            // live tail (-Tail 500 backfills the boot lines)
            ProcessStartInfo psi = new()
            {
                FileName = "cmd.exe",
                Arguments = "/k title Bus Simulator - live log & powershell.exe -NoProfile "
                    + "-ExecutionPolicy Bypass -Command \"Get-Content -LiteralPath '"
                    + file + "' -Wait -Tail 500\"",
                UseShellExecute = true,
                WorkingDirectory = LogDir,
            };
            Process.Start(psi);
            Info($"[log] live log window: {file}");
        }
        catch (Exception ex)
        {
            Error($"[log] could not open the live log window: {ex.Message}");
        }
    }

    /// <summary>
    /// Copy the log files for a crash and write report.txt (exception, OS,
    /// build). Returns the crash folder, or "" when nothing could be
    /// written — the caller then reports without a path.
    /// </summary>
    public static string CopyLogsForCrash(Exception ex)
    {
        string stamp = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        string dir = Path.Combine(LogDir, "crashes", $"crash-{stamp}");
        try
        {
            string file = EnsureFile();
            Directory.CreateDirectory(dir);
            File.Copy(file, Path.Combine(dir, Path.GetFileName(file)), overwrite: true);
            // the engine log (godot.*): engine-side errors — resource load
            // failures, C# callback stack traces — live there, not in the
            // game log
            foreach (string engineLog in Directory.GetFiles(LogDir, "godot.*"))
                File.Copy(engineLog, Path.Combine(dir, Path.GetFileName(engineLog)),
                    overwrite: true);
            string report = "Bus Simulator crash report\n"
                + "time: " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss",
                    CultureInfo.InvariantCulture) + "\n"
                + $"os: {OS.GetName()} {OS.GetVersion()}\n"
                + "version: " + ProjectSettings.GetSetting("application/config/version",
                    "0.0.0").AsString() + "\n"
                + $"log: {file}\n\n{ex}\n";
            File.WriteAllText(Path.Combine(dir, "report.txt"), report);
            return dir;
        }
        catch (Exception)
        {
            return "";
        }
    }

    // ------------------------------------------------------------------ core

    private static void Write(Level level, string msg, bool mirror, bool error = false)
    {
        try
        {
            lock (Gate)
            {
                EnsureFile();
                _writer!.WriteLine($"{Time()} {Tag(level)} {msg}");
            }
        }
        catch (Exception)
        {
            // a broken log sink must never take the game down
        }
        if (mirror)
        {
            if (error)
                GD.PushError(msg);
            else
                GD.Print(msg);
        }
    }

    private static string EnsureFile()
    {
        lock (Gate)
        {
            if (_writer != null)
                return _file;
            Directory.CreateDirectory(LogDir);
            _file = Path.Combine(LogDir, "buslog-"
                + DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture)
                + ".txt");
            // FileShare.Read: the tailing console window reads it live
            var stream = new FileStream(_file, FileMode.Create, System.IO.FileAccess.Write,
                System.IO.FileShare.Read);
            _writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
            return _file;
        }
    }

    private static string Time() =>
        DateTime.Now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture);

    private static string Tag(Level level) => level switch
    {
        Level.Debug => "DEBUG",
        Level.Info => "INFO ",
        Level.Warn => "WARN ",
        Level.Error => "ERROR",
        _ => "FATAL",
    };

    /// <summary>Trace.WriteLine (TruckLib) forwarder — one Debug line per trace.</summary>
    private sealed class TraceBridge : TraceListener
    {
        public override void Write(string? message) => Forward(message);

        public override void WriteLine(string? message) => Forward(message);

        private static void Forward(string? message)
        {
            if (!string.IsNullOrEmpty(message))
                Debug(message!.TrimEnd());
        }
    }
}
