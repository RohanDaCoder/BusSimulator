using System;
using System.Collections.Generic;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Autoloads;

/// <summary>
/// Debug service (autoload): verbose dlog ring buffer, F3 overlay flag,
/// live stats registry and a text dump for bug reports.
/// Ported from src/debug.rs (Bevy): `?debug=1` became `--debug` (CLI).
/// </summary>
public sealed partial class Debug : Node
{
    public static Debug Instance { get; private set; } = null!;

    public const int MaxLines = 200;

    /// <summary>One ring-buffered verbose-log line (t = seconds since boot).</summary>
    public sealed class LogLine
    {
        public double T;
        public string Msg = "";
    }

    /// <summary>
    /// Verbose logging (F4 / --debug). When off, Dlog() is a no-op (like the
    /// Rust `dlog!` macro gating on the same flag).
    /// </summary>
    public bool Enabled;

    /// <summary>Debug overlay visibility (F3).</summary>
    public bool OverlayVisible;

    private readonly List<LogLine> _lines = new();

    /// <summary>Live stats for the overlay: "bus.kmh" -> value. Systems push each frame.</summary>
    public readonly Dictionary<string, Variant> Stats = new();

    private double _t0 = -1.0;

    public override void _EnterTree()
    {
        Instance = this;
    }

    public override void _Ready()
    {
        _t0 = Time.GetTicksMsec() / 1000.0;
    }

    public void Dlog(string msg)
    {
        // the file log (and the live log window) always carry verbose
        // lines; the ring buffer and the Godot console stay gated on
        // --debug as before
        GameLog.Debug(msg);
        if (!Enabled)
            return;
        _lines.Add(new LogLine { T = Elapsed(), Msg = msg });
        if (_lines.Count > MaxLines)
            _lines.RemoveAt(0);
        GD.Print(msg);
    }

    public void SetStat(string key, Variant value)
    {
        Stats[key] = value;
    }

    /// <summary>Everything a bug report needs (matches the Rust dump() layout).</summary>
    public string Dump()
    {
        string result = "";
        result += "BUS SIM DEBUG  (F3 overlay - F4 log - --debug)\n";
        result += $"time: {Elapsed():F2}s after debug init\n\n";
        List<string> keys = new(Stats.Keys);
        keys.Sort(StringComparer.Ordinal);
        foreach (string k in keys)
            result += $"{k}: {Stats[k].AsString()}\n";
        result += "\nrecent log:\n";
        foreach (LogLine l in _lines)
            result += $"[{l.T,8:F2}s] {l.Msg}\n";
        return result;
    }

    public List<LogLine> RecentLines() => _lines;

    private double Elapsed()
    {
        if (_t0 < 0.0)
            return 0.0;
        return Time.GetTicksMsec() / 1000.0 - _t0;
    }
}
