using System;
using System.Collections.Generic;
using Godot;

namespace BusSimulator.Core;

/// <summary>
/// The map's road network, traced from the pack's own roadside markers
/// (fences, cracks, route signs — the same anchors the game's stop route
/// uses). Port of the RoadNetwork in src/world/mod.rs.
///
/// Traffic cars sample it to steer along real roads. A marker's yaw is the
/// road direction there (ambiguous by 180 degrees — resolved toward a
/// reference yaw at sample time, so a fence line never flips the result).
///
/// The LCG below is a line-for-line port of the Rust TRAFFIC_RNG: the same
/// golden-ratio increment, multiplier and increment, the same u32 window.
/// Traffic placement must stay deterministic — a future multiplayer
/// session depends on every peer simulating the identical traffic stream.
/// (C# longs are signed 64-bit: the constants exceed i64 max, so they are
/// written as their two's-complement negatives, like the GDScript did.)
/// </summary>
public sealed class RoadNetwork
{
    private const float Cell = 16.0f;

    /// <summary>The RNG seed: 0x9E3779B97F4A7C15 as i64.</summary>
    private const long RngSeed = -7046029254386353131;

    /// <summary>(engine x, engine z, road yaw) per roadside marker: the z
    /// position lives in .Y, the yaw in .Z (Vector3 has no (x, z) type).</summary>
    public Vector3[] Pts = Array.Empty<Vector3>();

    /// <summary>Uniform grid over Pts: (cell x, cell z) -> point indices.</summary>
    private readonly Dictionary<Vector2I, List<int>> _grid = new();

    /// <summary>The road around one spot: centroid, resolved heading, marker count.</summary>
    public sealed class RoadSample
    {
        public Vector2 Center;
        public float Heading;
        public int N;
    }

    /// <summary>A world-space traffic spawn spot on the road.</summary>
    public sealed class SpawnSpot
    {
        public Vector2 Pos;
        public float Heading;
    }

    /// <summary>
    /// Is this scene instance name a roadside marker that traces the road
    /// network? Mirrors the packer's ROAD_MARKER_RE.
    /// </summary>
    public static bool IsRoadMarker(string name)
    {
        string n = name.ToLowerInvariant();
        return n.Contains("roadfence") || n.Contains("roadcrack")
            || n.Contains("signrute") || n.Contains("signpertigaan")
            || n.Contains("barikade");
    }

    /// <summary>
    /// Deterministic LCG (port of TRAFFIC_RNG): golden-ratio increment,
    /// Knuth constants, top 32 bits over u32::MAX. Never seed differently —
    /// see the class doc.
    /// </summary>
    private static double Rand()
    {
        _rngState += RngSeed;
        long s = _rngState * 6364136223846793005 + 1442695040888963407;
        _rngState = s;
        return (double)((s >> 33) & 0x7FFFFFFF) / 4294967295.0;
    }

    private static long _rngState = RngSeed;

    /// <summary>Reset the LCG (tests only — the game never resets mid-run).</summary>
    public static void ResetRng()
    {
        _rngState = RngSeed;
    }

    /// <summary>Shortest-path angle interpolation.</summary>
    public static float LerpAngle(float a, float b, float t)
    {
        float d = Mathf.PosMod(b - a + Mathf.Pi, Mathf.Tau) - Mathf.Pi;
        return a + d * t;
    }

    public static RoadNetwork FromMarkers(Vector3[] points)
    {
        var net = new RoadNetwork { Pts = points };
        // Pts entries are Vector3(x, z, yaw): the z position is .Y, the yaw .Z
        for (int i = 0; i < points.Length; i++)
        {
            Vector3 p = points[i];
            var key = new Vector2I(Mathf.FloorToInt(p.X / Cell), Mathf.FloorToInt(p.Y / Cell));
            if (!net._grid.TryGetValue(key, out List<int>? arr))
            {
                arr = new List<int>();
                net._grid[key] = arr;
            }
            arr.Add(i);
        }
        return net;
    }

    public int Length => Pts.Length;

    public bool IsEmpty => Pts.Length == 0;

    /// <summary>
    /// Is any road marker within r of (x, z)? Used at build time to test
    /// whether a big collider's circle reaches the road corridor.
    /// </summary>
    public bool NearMarker(float x, float z, float r)
    {
        float r2 = r * r;
        for (int gx = Mathf.FloorToInt((x - r) / Cell); gx <= Mathf.FloorToInt((x + r) / Cell); gx++)
        {
            for (int gz = Mathf.FloorToInt((z - r) / Cell); gz <= Mathf.FloorToInt((z + r) / Cell); gz++)
            {
                if (!_grid.TryGetValue(new Vector2I(gx, gz), out List<int>? cellArr))
                    continue;
                foreach (int i in cellArr)
                {
                    Vector3 m = Pts[i];
                    if ((m.X - x) * (m.X - x) + (m.Y - z) * (m.Y - z) <= r2)
                        return true;
                }
            }
        }
        return false;
    }

    /// <summary>
    /// Sample the road around (x, z): the centroid of nearby markers, the
    /// road heading there (marker yaws resolved toward refYaw, so the 180°
    /// ambiguity of a fence line never flips the result) and how many
    /// markers were found. Null when no marker is in range (the GDScript
    /// version returned an empty Dictionary; callers tested is_empty()).
    /// </summary>
    public RoadSample? Sample(float x, float z, float radius, float refYaw)
    {
        float r2 = radius * radius;
        float cx = 0.0f;
        float cz = 0.0f;
        // The yaw resolution runs in double precision on purpose: GDScript
        // floats are 64-bit, and the 180° boundary case (markers yawed
        // against the reference) comes out as +PI only when sin() sees the
        // double PI — in float32 it flips to -PI and the heading inverts.
        double sy = 0.0;
        double cy = 0.0;
        int n = 0;
        for (int gx = Mathf.FloorToInt((x - radius) / Cell); gx <= Mathf.FloorToInt((x + radius) / Cell); gx++)
        {
            for (int gz = Mathf.FloorToInt((z - radius) / Cell); gz <= Mathf.FloorToInt((z + radius) / Cell); gz++)
            {
                if (!_grid.TryGetValue(new Vector2I(gx, gz), out List<int>? cellArr))
                    continue;
                foreach (int i in cellArr)
                {
                    Vector3 m = Pts[i];
                    float dx = m.X - x;
                    float dz = m.Y - z;
                    if (dx * dx + dz * dz > r2)
                        continue;
                    cx += m.X;
                    cz += m.Y;
                    // resolve the fence's 180° ambiguity toward the reference
                    double yaw = m.Z;
                    double delta = PosMod(yaw - refYaw + Math.PI, Math.Tau) - Math.PI;
                    double resolved = Math.Abs(delta) > Math.PI / 2.0 ? yaw + Math.PI : yaw;
                    sy += Math.Sin(resolved);
                    cy += Math.Cos(resolved);
                    n += 1;
                }
            }
        }
        if (n == 0)
            return null;
        return new RoadSample { Center = new Vector2(cx / n, cz / n), Heading = (float)Math.Atan2(sy, cy), N = n };
    }

    /// <summary>GDScript's fposmod (a mod b, always positive), in double.</summary>
    private static double PosMod(double a, double b)
    {
        return a - b * Math.Floor(a / b);
    }

    /// <summary>
    /// A fresh world-space spawn point for a recycled traffic car: a spot on
    /// the road 90–240 m from the bus, heading with or against the bus's own
    /// direction. Null when the map has no road near either candidate.
    /// </summary>
    public SpawnSpot? Respawn(Vector2 bus, float busYaw)
    {
        for (int i = 0; i < 10; i++)
        {
            double ang = Rand() * Mathf.Tau;
            double dist = 90.0 + Rand() * 150.0;
            Vector2 cand = bus + new Vector2(Mathf.Sin((float)ang), Mathf.Cos((float)ang)) * (float)dist;
            RoadSample? s = Sample(cand.X, cand.Y, 26.0f, busYaw);
            if (s != null && s.N >= 3)
                return Pick(s.Center, s.Heading);
        }
        // nothing off to the side: fall back to the road around the bus
        RoadSample? fallback = Sample(bus.X, bus.Y, 40.0f, busYaw);
        if (fallback == null)
            return null;
        return Pick(fallback.Center, fallback.Heading);
    }

    private static SpawnSpot Pick(Vector2 center, float heading)
    {
        // with or against the road's (bus-resolved) direction, 50/50
        float h = Rand() < 0.5 ? heading : heading + Mathf.Pi;
        // keep left: the lane offset is left of the car's own heading
        Vector2 d = new(Mathf.Sin(h), Mathf.Cos(h));
        Vector2 left = new(d.Y, -d.X);
        float lane = (float)(2.4 + Rand() * 0.9);
        return new SpawnSpot { Pos = center + left * lane, Heading = h };
    }
}
