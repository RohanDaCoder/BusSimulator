using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Tests;

/// <summary>
/// RoadNetwork units: marker network building, near_marker/sample queries
/// (with the (x, z, yaw) component-order trap — the z position must
/// differ from the yaw value or the bug cannot be caught), and the
/// deterministic traffic LCG: the respawn stream must be identical after
/// an RNG reset — multiplayer peers depend on it (RoadNetwork's class doc).
/// </summary>
public sealed partial class TestRoadNetwork : TestCase
{
    public override Task RunAsync()
    {
        GD.Print("=== units: road network + traffic LCG ===");
        // markers along X at z = 7 with yaw 0 — z position MUST differ from the
        // yaw value, else a (x, z, yaw) component-order bug cannot be caught
        List<Vector3> markers = new();
        for (int i = 0; i < 9; i++)
            markers.Add(new Vector3(i * 10.0f, 7.0f, 0.0f));  // (x, z, yaw) — road along X
        RoadNetwork net = RoadNetwork.FromMarkers(markers.ToArray());
        Check("road: length", net.Length == 9);
        Check("road: near_marker hit", net.NearMarker(5.0f, 7.0f, 6.0f));
        Check("road: near_marker miss", !net.NearMarker(100.0f, 100.0f, 10.0f));
        RoadNetwork.RoadSample? s = net.Sample(5.0f, 7.0f, 30.0f, Mathf.Pi);
        Check("road: sample found", s != null && s.N >= 3);
        if (s != null)
        {
            Check("road: sample centroid (z really is the z position)",
                Mathf.Abs(s.Center.X - 15.0f) < 0.5f && Mathf.Abs(s.Center.Y - 7.0f) < 0.01f);
            Check("road: 180° ambiguity resolved toward ref yaw",
                Mathf.Abs(s.Heading - Mathf.Pi) < 0.01f);
        }
        Check("road: empty sample", net.Sample(100.0f, 100.0f, 5.0f, 0.0f) == null);

        // the respawn stream must be identical after an RNG reset (multiplayer
        // depends on this determinism — see RoadNetwork's class doc)
        RoadNetwork.ResetRng();
        List<RoadNetwork.SpawnSpot?> a = new();
        for (int i = 0; i < 6; i++)
            a.Add(net.Respawn(new Vector2(5.0f, 0.0f), 0.0f));
        RoadNetwork.ResetRng();
        List<RoadNetwork.SpawnSpot?> b = new();
        for (int i = 0; i < 6; i++)
            b.Add(net.Respawn(new Vector2(5.0f, 0.0f), 0.0f));
        Check("road: LCG deterministic (respawn stream)", SpawnStreamsEqual(a, b));
        return Task.CompletedTask;
    }

    private static bool SpawnStreamsEqual(List<RoadNetwork.SpawnSpot?> a, List<RoadNetwork.SpawnSpot?> b)
    {
        if (a.Count != b.Count)
            return false;
        for (int i = 0; i < a.Count; i++)
        {
            if (a[i] == null || b[i] == null)
            {
                if (a[i] != null || b[i] != null)
                    return false;
                continue;
            }
            if (a[i]!.Pos != b[i]!.Pos || a[i]!.Heading != b[i]!.Heading)
                return false;
        }
        return true;
    }
}
