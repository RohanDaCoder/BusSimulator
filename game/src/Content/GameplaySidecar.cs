using System;
using System.Collections.Generic;
using System.Text.Json;

namespace BusSimulator.Content;

/// <summary>
/// gameplay.json — the small, OPTIONAL sidecar next to the .scs archives:
/// economy/rules values, the stop list, fuel stations and the bus spawn.
/// It is the only file of a content set that is written for THIS game (the
/// archives themselves stay untouched, exactly as the player installed
/// them); without it the engine runs on documented defaults (map-native
/// stops/fuel pumps when the map provides them, else none).
///
/// Schema (all fields optional; wrong-typed values reject the load with a
/// readable reason, mirroring how the old .bspk validator behaved):
/// {
///   "format": 1,
///   "name": "BSN Bangladesh",             // content set display name
///   "map": "bsnnew",                      // map directory under map/
///   "vehicle": {                          // the player bus
///     "name": "man.sr2xhd",               // def/vehicle/truck/<name>
///     "unit": "",                         // optional variant token
///     "models": ["/vehicle/truck/…"],     // direct .pmd base paths (no ext)
///     "interior_models": [],
///     "wheels": [{"pos":[x,y,z],"radius":0.55,"steered":true}, …]
///   },
///   "spawn": {"pos": [x, y, z], "yaw": 0},   // SOURCE (left-handed) space
///   "stops":   [{"name": "…", "pos": [x,y,z], "radius": 10}],
///   "fuel_stations": [{"name": "…", "pos": [x,y,z]}],
///   "economy": {"fare": 3500, "crash_cost": 10000, "start_money": 50000,
///                "board_batch": 6, "fuel_refill_cost": 2000,
///                "currency_symbol": "", "traffic_count": 12,
///                "traffic_speed_kmh": 40},
///   "sky_color": [0.55, 0.72, 0.94], "ambient_color": [1, 0.98, 0.92]
/// }
/// Positions are in SOURCE (SCS left-handed) coordinates; the loader mirrors
/// X exactly like every other piece of content.
/// </summary>
public sealed class GameplaySidecar
{
    public string Name { get; private set; } = "";
    public string MapName { get; private set; } = "";
    public VehicleSpec Vehicle { get; } = new();
    public float[] SpawnPos { get; private set; } = Array.Empty<float>();
    public float SpawnYaw { get; private set; } = float.NaN;
    public List<StopSpec> Stops { get; } = new();
    public List<FuelSpec> FuelStations { get; } = new();
    public Dictionary<string, float> Economy { get; } = new();
    public string CurrencySymbol { get; private set; } = "";
    public float[] SkyColor { get; private set; } = Array.Empty<float>();
    public float[] AmbientColor { get; private set; } = Array.Empty<float>();

    public sealed class VehicleSpec
    {
        public string DefName = "";
        public string Unit = "";
        public List<string> Models = new();
        public List<string> InteriorModels = new();
        public List<WheelSpec> Wheels = new();
        public float MaxSpeedKmh = 90f;
    }

    public sealed class WheelSpec
    {
        public float[] Pos = new float[3];
        public float Radius = 0.55f;
        public bool Steered;
    }

    public sealed class StopSpec
    {
        public string Name = "Stop";
        public float[] Pos = new float[3];
        public float Radius = 9.5f;
    }

    public sealed class FuelSpec
    {
        public string Name = "Fuel";
        public float[] Pos = new float[3];
    }

    /// <summary>Parse error text; "" when the sidecar (or a field) is absent.</summary>
    public string LastError { get; private set; } = "";

    /// <summary>Loads gameplay.json from a content directory when present.</summary>
    /// <returns>false only on a present-but-malformed file.</returns>
    public bool Load(string contentDir)
    {
        string path = System.IO.Path.Combine(contentDir, "gameplay.json");
        if (!System.IO.File.Exists(path))
            return true;
        try
        {
            using var doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                throw new FormatException("gameplay.json is not a JSON object");

            Name = GetString(root, "name", "");
            MapName = GetString(root, "map", "");

            if (root.TryGetProperty("vehicle", out var vehicle)
                && vehicle.ValueKind == JsonValueKind.Object)
                ParseVehicle(vehicle);

            if (root.TryGetProperty("spawn", out var spawn)
                && spawn.ValueKind == JsonValueKind.Object)
            {
                SpawnPos = GetFloats(spawn, "pos", 3);
                if (spawn.TryGetProperty("yaw", out var yaw)
                    && yaw.ValueKind == JsonValueKind.Number)
                    SpawnYaw = yaw.GetSingle();
            }

            if (root.TryGetProperty("stops", out var stops)
                && stops.ValueKind == JsonValueKind.Array)
            {
                foreach (var stop in stops.EnumerateArray())
                {
                    if (stop.ValueKind != JsonValueKind.Object)
                        throw new FormatException("gameplay.json: 'stops' must contain objects");
                    Stops.Add(new StopSpec
                    {
                        Name = GetString(stop, "name", "Stop"),
                        Pos = GetFloats(stop, "pos", 3),
                        Radius = GetFloat(stop, "radius", 9.5f),
                    });
                }
            }

            if (root.TryGetProperty("fuel_stations", out var fuel)
                && fuel.ValueKind == JsonValueKind.Array)
            {
                foreach (var station in fuel.EnumerateArray())
                {
                    if (station.ValueKind != JsonValueKind.Object)
                        throw new FormatException("gameplay.json: 'fuel_stations' must contain objects");
                    FuelStations.Add(new FuelSpec
                    {
                        Name = GetString(station, "name", "Fuel"),
                        Pos = GetFloats(station, "pos", 3),
                    });
                }
            }

            if (root.TryGetProperty("economy", out var economy)
                && economy.ValueKind == JsonValueKind.Object)
            {
                foreach (var kv in economy.EnumerateObject())
                {
                    if (kv.Name == "currency_symbol")
                    {
                        CurrencySymbol = kv.Value.ValueKind == JsonValueKind.String
                            ? kv.Value.GetString() ?? ""
                            : "";
                        continue;
                    }
                    if (kv.Value.ValueKind == JsonValueKind.Number)
                        Economy[kv.Name] = kv.Value.GetSingle();
                }
            }

            SkyColor = GetFloats(root, "sky_color", 3);
            AmbientColor = GetFloats(root, "ambient_color", 3);
            return true;
        }
        catch (Exception ex) when (ex is JsonException or FormatException or
            InvalidOperationException or KeyNotFoundException)
        {
            LastError = $"gameplay.json is malformed: {ex.Message}";
            return false;
        }
    }

    private void ParseVehicle(JsonElement vehicle)
    {
        Vehicle.DefName = GetString(vehicle, "name", "");
        Vehicle.Unit = GetString(vehicle, "unit", "");
        Vehicle.MaxSpeedKmh = GetFloat(vehicle, "max_speed_kmh", 90f);
        if (vehicle.TryGetProperty("models", out var models)
            && models.ValueKind == JsonValueKind.Array)
            foreach (var m in models.EnumerateArray())
                if (m.ValueKind == JsonValueKind.String)
                    Vehicle.Models.Add(m.GetString() ?? "");
        if (vehicle.TryGetProperty("interior_models", out var interiors)
            && interiors.ValueKind == JsonValueKind.Array)
            foreach (var m in interiors.EnumerateArray())
                if (m.ValueKind == JsonValueKind.String)
                    Vehicle.InteriorModels.Add(m.GetString() ?? "");
        if (vehicle.TryGetProperty("wheels", out var wheels)
            && wheels.ValueKind == JsonValueKind.Array)
        {
            foreach (var wheel in wheels.EnumerateArray())
            {
                if (wheel.ValueKind != JsonValueKind.Object)
                    throw new FormatException("gameplay.json: vehicle 'wheels' must contain objects");
                Vehicle.Wheels.Add(new WheelSpec
                {
                    Pos = GetFloats(wheel, "pos", 3),
                    Radius = GetFloat(wheel, "radius", 0.55f),
                    Steered = GetBool(wheel, "steered", false),
                });
            }
        }
    }

    // ------------------------------------------------------------- json helpers

    private static string GetString(JsonElement obj, string name, string fallback)
    {
        if (obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString() ?? fallback;
        return fallback;
    }

    private static float GetFloat(JsonElement obj, string name, float fallback)
    {
        if (obj.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number)
            return v.GetSingle();
        return fallback;
    }

    private static bool GetBool(JsonElement obj, string name, bool fallback)
    {
        if (obj.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False)
            return v.GetBoolean();
        return fallback;
    }

    private static float[] GetFloats(JsonElement obj, string name, int expect)
    {
        if (!obj.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Array)
            return Array.Empty<float>();
        var outArr = new float[expect];
        int i = 0;
        foreach (var item in v.EnumerateArray())
        {
            if (i >= expect) break;
            if (item.ValueKind != JsonValueKind.Number)
                throw new FormatException($"'{name}' must contain numbers");
            outArr[i++] = item.GetSingle();
        }
        if (i < expect)
            throw new FormatException($"'{name}' needs {expect} numbers");
        return outArr;
    }
}
