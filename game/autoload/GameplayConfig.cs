using Godot;

namespace BusSimulator.Autoloads;

/// <summary>
/// Gameplay tunables (the old engine's loose Game.cfg Dictionary, now one
/// typed record). Defaults are fallbacks; the sidecar's economy section
/// overrides them at load time — a key the sidecar does not carry keeps its
/// default (exactly the six keys the GDScript version copied over).
/// </summary>
public sealed class GameplayConfig
{
    public int Fare = 3500;
    public int CrashCost = 10000;
    public int BoardBatch = 6;
    public int StartMoney = 50000;
    public int FuelRefillCost = 2000;
    public string CurrencySymbol = "";
    public int TrafficCount = 12;
    public float TrafficSpeedKmh = 40.0f;
    public Vector3 BusStart = new(2.25f, 0.0f, 30.0f);

    /// <summary>
    /// Override the economy keys from the sidecar's gameplay Dictionary.
    /// JSON hands back Variants (and doubles for numbers) — every read is
    /// presence-guarded and coerced, the same contract the old cfg
    /// Dictionary had.
    /// </summary>
    public void ApplySidecar(Godot.Collections.Dictionary g)
    {
        if (g.ContainsKey("fare"))
            Fare = g["fare"].AsInt32();
        if (g.ContainsKey("crash_cost"))
            CrashCost = g["crash_cost"].AsInt32();
        if (g.ContainsKey("start_money"))
            StartMoney = g["start_money"].AsInt32();
        if (g.ContainsKey("board_batch"))
            BoardBatch = g["board_batch"].AsInt32();
        if (g.ContainsKey("fuel_refill_cost"))
            FuelRefillCost = g["fuel_refill_cost"].AsInt32();
        if (g.ContainsKey("currency_symbol"))
            CurrencySymbol = g["currency_symbol"].AsString();
    }
}
