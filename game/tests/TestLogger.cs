using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Tests;

/// <summary>
/// Logger self-check: every level lands in the log file immediately (the
/// live log window tails that file; the crash report copies it), and a
/// crash copy carries the log plus a report.
/// </summary>
public sealed partial class TestLogger : TestCase
{
    public override Task RunAsync()
    {
        GameLog.Info("logger self-check: info line");
        GameLog.Debug("logger self-check: debug line");
        GameLog.Error("logger self-check: error line");

        Check("log file exists after the first line", File.Exists(GameLog.CurrentLogFile));
        // GameLog keeps the file open for writing (FileShare.Read, see its
        // EnsureFile) and File.ReadAllText asks for FileShare.Read itself, so
        // it is refused with "used by another process" while the game runs.
        // Read through a stream that shares write and delete as well.
        string text;
        using (FileStream stream = new(GameLog.CurrentLogFile, FileMode.Open,
            System.IO.FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
        {
            using StreamReader reader = new(stream);
            text = reader.ReadToEnd();
        }
        Check("info line recorded with its level tag",
            text.Contains("INFO") && text.Contains("info line"));
        Check("debug lines always reach the file (the live window is verbose)",
            text.Contains("DEBUG") && text.Contains("debug line"));
        Check("error lines are tagged",
            text.Contains("ERROR") && text.Contains("error line"));

        string crashDir = GameLog.CopyLogsForCrash(
            new InvalidOperationException("logger self-check"));
        Check("crash copy holds the log and the report",
            File.Exists(Path.Combine(crashDir, "report.txt"))
            && File.Exists(Path.Combine(crashDir,
                Path.GetFileName(GameLog.CurrentLogFile))));
        Directory.Delete(crashDir, true); // the self-check copy only

        return Task.CompletedTask;
    }
}
