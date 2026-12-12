using Godot;

namespace BusSimulator.Core;

/// <summary>
/// The guarded read for the JSON/Dictionary boundary: the C# twin of
/// GDScript's dict.get(key, default) — the value coerced by the caller with
/// AsString()/AsInt32()/…, never an exception when the key is missing
/// (AGENTS.md §3c: anything crossing a JSON boundary gets an explicit type).
/// </summary>
public static class VariantRead
{
    public static Variant Get(this Godot.Collections.Dictionary d, string key, Variant fallback)
    {
        return d.ContainsKey(key) ? d[key] : fallback;
    }
}
