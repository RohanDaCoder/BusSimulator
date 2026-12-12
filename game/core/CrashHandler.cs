using System;
using System.Threading.Tasks;
using Godot;

namespace BusSimulator.Core;

/// <summary>
/// Fatal-error hook, installed at boot: an exception the runtime cannot
/// recover from (a background thread blowing up, an unobserved task) is
/// written to the log with its stack, the log folder is copied into
/// user://logs/crashes/&lt;stamp&gt; (game log + Godot's engine log + a
/// report.txt — see GameLog.CopyLogsForCrash) and a native alert box shows
/// the player-readable error message. Godot-callback exceptions are NOT
/// process-fatal (the engine logs them and keeps running); this handler
/// covers everything else.
/// </summary>
public static class CrashHandler
{
    public static bool Installed { get; private set; }

    public static void Install()
    {
        if (Installed)
            return;
        Installed = true;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandled;
        TaskScheduler.UnobservedTaskException += OnUnobserved;
    }

    private static void OnUnhandled(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.ExceptionObject is not Exception ex)
            return;
        // full detail into the log first, then the copy, then the message
        GameLog.Fatal($"[crash] {ex}");
        string dir = GameLog.CopyLogsForCrash(ex);
        string where = dir != "" ? $"\n\nThe crash log was copied to:\n{dir}" : "";
        string message = "Bus Simulator hit an unexpected error and must close.\n\n"
            + $"{ex.Message}{where}";
        // never a modal in headless runs — it would hang CI
        if (DisplayServer.GetName() != "headless")
            OS.Alert(message, "Bus Simulator");
        System.Environment.ExitCode = 1;
    }

    private static void OnUnobserved(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        // a fire-and-forget task: logged, marked observed, never fatal
        e.SetObserved();
        GameLog.Error($"[crash] unobserved task exception: {e.Exception}");
    }
}
