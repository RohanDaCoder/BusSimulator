using System;
using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Content;

namespace BusSimulator.Scenes.World;

/// <summary>
/// AI traffic: the content set's own vehicle models placed as WORLD-space
/// cars on the map's road network. Port of build_traffic (pack_scene.rs) +
/// update_traffic (world/mod.rs), now fed by the ContentSource interface
/// (AI vehicle defs from the mod's def/vehicle traffic units).
///
/// Cars are children of this node, which sits at the world origin — their
/// positions are world positions, never anchored to the bus or the camera.
/// Each frame every car samples the road network around itself, steers
/// toward the local road heading, eases into its left-hand lane and moves
/// forward under its own steam. Cars the player leaves ~300 m behind (or
/// that lose the mapped road) are recycled to a fresh road spot near the
/// bus — traffic drives the map's real roads and nothing else.
///
/// Multiplayer note: car placement goes through RoadNetwork.respawn's
/// deterministic LCG and per-frame motion is closed-form — a host can own
/// this list and replicate {heading, speed, lane} + spawn seeds later.
/// </summary>
public sealed partial class TrafficManager : Node3D
{
    /// <summary>One traffic car and everything the per-frame update needs.</summary>
    public sealed class Car
    {
        public MeshInstance3D Node = null!;
        public float Speed;
        public float Lane;
        public float Heading;
        public float Lost;
    }

    public readonly List<Car> Cars = new();

    private RoadNetwork? _net;
    private ContentSource? _content;

    /// <summary>Spawn cars around the content's own bus placement. Returns cars spawned.</summary>
    public int Build(ContentSource content, GameplayConfig cfg, RoadNetwork net)
    {
        Cars.Clear();
        _content = content;
        _net = net;
        Godot.Collections.Array defs = content.GetTrafficVehicles();
        if (defs.Count == 0)
            return 0;
        if (net.Length < 8)
        {
            Debug.Instance.Dlog($"[scene] only {net.Length} road samples — no AI traffic (nothing to steer by)");
            return 0;
        }
        // the content's own placement of the player bus: traffic spawns on
        // the road around it, facing along the same road
        Godot.Collections.Dictionary spawn = content.GetSpawn();
        Vector2 basePos = Vector2.Zero;
        float baseYaw = Mathf.Pi;
        if (spawn.Count != 0 && spawn.ContainsKey("pos"))
        {
            Vector3 pos = spawn["pos"].AsVector3();
            basePos = new Vector2(pos.X, pos.Z);
            baseYaw = spawn.Get("yaw", Mathf.Pi).AsSingle();
        }
        int count = Mathf.Max(cfg.TrafficCount, 1);
        int per = Mathf.Max(count / Math.Max(defs.Count, 1), 1);

        for (int i = 0; i < defs.Count; i++)
        {
            Godot.Collections.Dictionary def = defs[i].AsGodotDictionary();
            ArrayMesh? mesh = content.GetMesh(def.Get("mesh", "").AsString());
            if (mesh == null)
                continue;
            for (int k = 0; k < per; k++)
            {
                RoadNetwork.SpawnSpot? spot = net.Respawn(basePos, baseYaw);
                if (spot == null)
                    break;  // no road spot left to place this car on
                float heading = spot.Heading;
                Vector2 p = spot.Pos;
                MeshInstance3D car = new();
                car.Mesh = mesh;
                Material? mat = content.GetMaterial(def.Get("material", "").AsString());
                if (mat != null)
                    car.MaterialOverride = mat;
                AddChild(car);
                car.GlobalPosition = new Vector3(p.X, _content!.GroundHeight(p.X, p.Y) + 0.05f, p.Y);
                car.Basis = new Basis(Vector3.Up, heading);
                float cruise = cfg.TrafficSpeedKmh / 3.6f
                    * (0.8f + (i * 7 + k * 3) % 5 * 0.1f);
                float lane = 2.4f + (i + k) % 3 * 0.45f;
                Cars.Add(new Car { Node = car, Speed = cruise, Lane = lane, Heading = heading, Lost = 0.0f });
            }
        }
        Debug.Instance.Dlog($"[scene] {Cars.Count} traffic cars placed on the road network");
        return Cars.Count;
    }

    /// <summary>
    /// Per-frame steering + recycling (update_traffic port). dt is clamped at
    /// 0.1 s so a hitch never teleports a car through a bend.
    /// </summary>
    public void UpdateTraffic(float dt, Bus bus, ContentSource content)
    {
        if (_net == null || _net.IsEmpty || Cars.Count == 0)
            return;
        float dts = Mathf.Min(dt, 0.1f);
        Vector2 busXz = new(bus.GlobalPosition.X, bus.GlobalPosition.Z);
        float busYaw = bus.Yaw;

        foreach (Car car in Cars)
        {
            MeshInstance3D node = car.Node;
            Vector2 pxz = new(node.GlobalPosition.X, node.GlobalPosition.Z);
            // recycle: too far from the bus, or lost the road for too long
            if (pxz.DistanceSquaredTo(busXz) > 300.0f * 300.0f || car.Lost > 1.5f)
            {
                RoadNetwork.SpawnSpot? spot = _net.Respawn(busXz, busYaw);
                if (spot != null)
                {
                    car.Heading = spot.Heading;
                    car.Lost = 0.0f;
                    pxz = spot.Pos;
                    node.GlobalPosition = new Vector3(pxz.X, node.GlobalPosition.Y, pxz.Y);
                }
                else
                {
                    // no road near the bus at all — park the car where it is
                    // (out of sight) and try again next frame
                    car.Lost = 0.0f;
                    continue;
                }
            }
            // steer along the road: samples around the car set its heading and
            // pull it laterally into its lane
            RoadNetwork.RoadSample? sampled = _net.Sample(node.GlobalPosition.X, node.GlobalPosition.Z, 26.0f, car.Heading);
            if (sampled != null)
            {
                if (sampled.N >= 2)
                {
                    car.Lost = 0.0f;
                    car.Heading = RoadNetwork.LerpAngle(car.Heading, sampled.Heading, Mathf.Min(6.0f * dts, 1.0f));
                    Vector2 d = new(Mathf.Sin(car.Heading), Mathf.Cos(car.Heading));
                    Vector2 left = new(d.Y, -d.X);
                    // lateral error only: distance off the lane line
                    Vector2 center = sampled.Center;
                    float err = (pxz - center).Dot(left) - car.Lane;
                    float k = Mathf.Min(2.5f * dts, 1.0f);
                    node.GlobalPosition = new Vector3(
                        node.GlobalPosition.X - left.X * err * k,
                        node.GlobalPosition.Y,
                        node.GlobalPosition.Z - left.Y * err * k);
                }
                else
                    car.Lost += dts;
            }
            else
            {
                // off the mapped road (parking lot, unmapped stretch): keep the
                // heading; a car without marker support for 1.5 s is recycled
                car.Lost += dts;
            }
            // move forward under its own steam, in world space
            Vector2 d2 = new(Mathf.Sin(car.Heading), Mathf.Cos(car.Heading));
            node.GlobalPosition = new Vector3(
                node.GlobalPosition.X + d2.X * car.Speed * dts,
                node.GlobalPosition.Y,
                node.GlobalPosition.Z + d2.Y * car.Speed * dts);
            node.GlobalPosition = new Vector3(
                node.GlobalPosition.X,
                _content!.GroundHeight(node.GlobalPosition.X, node.GlobalPosition.Z) + 0.05f,
                node.GlobalPosition.Z);
            node.Basis = new Basis(Vector3.Up, car.Heading);
        }
    }
}
