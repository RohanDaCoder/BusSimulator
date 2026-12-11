using System;
using System.Collections.Generic;
using System.Linq;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Content;

namespace BusSimulator.Scenes.World;

/// <summary>
/// The world domain: everything the player drives through, built from the
/// loaded content source's REAL map. Port of src/world/* + src/flow.rs.
///
/// Zero content: without a content source nothing exists (reVC model). Sky
/// and light are engine infrastructure (colors from the content). Everything
/// lives in WORLD space; the camera and traffic are root children, never
/// entangled.
///
/// Frame chain (SimSet parity): Drive -> Traffic -> Collisions -> Stops ->
/// Camera -> Hud/Stats. Do not reorder without a reason. Region streaming
/// runs before the chain (it only toggles visibility of far groups).
///
/// Static geometry arrives as instances from the source (SCS sector items:
/// buildings, trees, road ribbons), grouped into MultiMeshes per
/// (mesh, material) and per REGION; regions around the bus are visible,
/// far ones hidden — the map streams without rebuilding nodes.
/// </summary>
public sealed partial class World : Node3D
{
    /// <summary>Visible radius around the bus, meters (regions outside are hidden).</summary>
    public const float StreamRadius = 700.0f;

    public ContentSource? Content;

    public RoadNetwork Net = new();

    public Bus? Bus;

    public TrafficManager? Traffic;

    public CameraRig? Camera;

    /// <summary>the F5 wireframe view of the collision solids, built lazily on first toggle.</summary>
    private CollisionDebugView? _collisionView;

    // stop/fuel zones + colliders (data, not nodes: the gameplay only needs
    // positions and radii - see CheckCollisions/ServeStops)
    public readonly List<StopZone> Stops = new();
    public readonly List<Vector3> FuelStations = new();
    public readonly List<SolidCircle> Solids = new();
    private readonly Dictionary<int, bool> _served = new();
    private readonly List<Node3D> _regionNodes = new();

    public AudioStreamPlayer? HornPlayer;
    public AudioStreamPlayer? EnginePlayer;

    /// <summary>Build everything from the content source. Call once after instancing.</summary>
    public void Build()
    {
        Content = Game.Instance.Content;
        if (Content == null || !Content.HasScene())
        {
            GD.PushError("[scene] World.Build() called without a drivable content scene");
            return;
        }
        ulong t0 = Time.GetTicksMsec();

        BuildEnvironment();
        BuildTerrain();
        // the road network precedes the instances: instance colliders are
        // classified against the road corridor (footprints)
        Net = BuildRoadNetwork();
        int nSpawned = BuildInstances();
        BuildStops();
        BuildFuelStations();
        Camera!.SetCollisionSolids(Solids);
        Traffic = new TrafficManager();
        Traffic.Name = "Traffic";
        AddChild(Traffic);
        int nTraffic = Traffic.Build(Content, Game.Instance.Cfg, Net);
        if (Content.HasBus())
        {
            Bus = new Bus();
            Bus.Name = "Bus";
            AddChild(Bus);
            Bus.Setup(Content, Game.Instance.Cfg);
        }
        SetupAudio();
        Camera.SetMenuSubject(Bus);
        SetMenuCamera();
        if (Game.Instance.Args.Contains("--debug-colliders"))
            SetCollisionView(true);
        Debug.Instance.Dlog($"[scene] map '{Content.MapName()}': {nSpawned} entities + {nTraffic} traffic in {Time.GetTicksMsec() - t0} ms");
    }

    // ---------------------------------------------------------------------------
    // per-frame chain (Drive state only)
    // ---------------------------------------------------------------------------

    public override void _PhysicsProcess(double dt)
    {
        if (Game.Instance.CurrentState != Game.State.Drive || Bus == null)
            return;
        float d = (float)dt;
        StreamRegions();
        Bus.UpdateBus(d, Content!);
        Traffic!.UpdateTraffic(d, Bus, Content!);
        CheckCollisions();
        ServeStops(d);
        Camera!.UpdateCamera(d, Bus, Bus.Spec());
        UpdateEngineAudio();
        PushStats();
    }

    /// <summary>
    /// Toggle far region groups by distance to the bus (the streaming half of
    /// the world build: geometry outside the radius costs nothing to render).
    /// </summary>
    private void StreamRegions()
    {
        if (_regionNodes.Count == 0 || Bus == null)
            return;
        float busX = Bus.GlobalPosition.X;
        float busZ = Bus.GlobalPosition.Z;
        foreach (Node3D region in _regionNodes)
        {
            Vector3 pos = region.GetMeta("center", Vector3.Zero).AsVector3();
            region.Visible = (pos.X - busX) * (pos.X - busX)
                + (pos.Z - busZ) * (pos.Z - busZ)
                <= StreamRadius * StreamRadius;
        }
    }

    private void CheckCollisions()
    {
        // port of check_collisions: the bus nose circle against the static
        // solid circles (Bus.HitsCircle owns the geometry: nose point,
        // clearance padding and the height band that keeps the bus from
        // crashing into thin air)
        if (Mathf.Abs(Bus!.Speed) < 0.5f)
            return;
        Vector3 nose = Bus.Nose();
        Vector3 fwd = Bus.GlobalTransform.Basis * new Vector3(0.0f, 0.0f, 1.0f);
        Vector3 vel = fwd * Bus.Speed;
        foreach (SolidCircle solid in Solids)
        {
            float radius = solid.Radius;
            if (radius <= 0.0f)
                continue;
            Vector3 q = solid.Pos;
            if (!Bus.HitsCircle(q, radius))
                continue;
            float dx = q.X - nose.X;
            float dz = q.Z - nose.Z;
            // only an actual impact: skip while the bounce already carries
            // the bus away from the obstacle (else one graze re-crashes
            // every frame and spams toasts)
            if (vel.X * dx + vel.Z * dz <= 0.0f)
                continue;
            Bus.Crashes += 1;
            Bus.Speed = -(Mathf.Min(Mathf.Abs(Bus.Speed), 2.0f) + 1.0f);
            int cost = Game.Instance.Cfg.CrashCost;
            Bus.Money = Mathf.Max(Bus.Money - cost, 0);
            Debug.Instance.Dlog($"[sim] crash #{Bus.Crashes} at ({nose.X:F1}, {nose.Z:F1}) - {Game.Instance.FmtMoney(cost)}");
            Game.Instance.EmitSignal(Game.SignalName.Toast, $"CRASH! Repair cost {Game.Instance.FmtMoney(cost)}");
            return;
        }
    }

    private void ServeStops(float dt)
    {
        // port of serve_stops: board at real stops, refuel at real fuel stations
        if (Stops.Count == 0)
            return;
        if (Bus!.Dwell <= 0.0f)
            Bus.CurrentTarget = NearestUnservedStop();
        int target = Bus.CurrentTarget;
        if (target < 0)
        {
            Bus.Dwell = 0.0f;
            return;
        }

        if (Bus.Dwell <= 0.0f)
        {
            StopZone zone = Stops[target];
            Vector3 spos = zone.Pos;
            float dx = spos.X - Bus.GlobalPosition.X;
            float dz = spos.Z - Bus.GlobalPosition.Z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < zone.Radius && Mathf.Abs(Bus.Speed) < 0.6f)
            {
                Bus.Dwell = 1.1f;
                int waiting = Mathf.Max(zone.Passengers.Count(p => p.Visible), 1);
                Bus.PendingBoard = waiting;
                Debug.Instance.Dlog($"[sim] stopping at stop #{target} '{zone.Name}' - {waiting} waiting");
            }
        }

        if (Bus.Dwell > 0.0f)
        {
            Bus.Dwell -= dt;
            if (Bus.Dwell <= 0.0f)
            {
                int n = Mathf.Min(Bus.PendingBoard, Game.Instance.Cfg.BoardBatch);
                Bus.Passengers += n;
                int fare = Game.Instance.Cfg.Fare * n;
                Bus.Money += fare;
                Debug.Instance.Dlog($"[sim] stop #{target} served: +{n} pax, +{Game.Instance.FmtMoney(fare)}");
                Game.Instance.EmitSignal(Game.SignalName.Toast,
                    $"+{Game.Instance.FmtMoney(fare)} ({n} passengers) - {Stops[target].Name}");
                foreach (MeshInstance3D p in Stops[target].Passengers)
                    p.Visible = false;
                _served[target] = true;
                if (_served.Count >= Mathf.Max(Stops.Count, 1))
                {
                    Game.Instance.EmitSignal(Game.SignalName.Toast, "All stops served - the route restarts.");
                    Debug.Instance.Dlog("[sim] all stops served - route restarted");
                    _served.Clear();
                }
                Bus.CurrentTarget = -1;
            }
        }

        // refuel at a real fuel station when stopped on one (XZ distance - stop
        // props sit on platforms at their own elevation)
        foreach (Vector3 p in FuelStations)
        {
            float dx = p.X - Bus.GlobalPosition.X;
            float dz = p.Z - Bus.GlobalPosition.Z;
            if (dx * dx + dz * dz < 8.0f * 8.0f && Mathf.Abs(Bus.Speed) < 0.6f && Bus.Fuel < 99.0f)
            {
                int cost = Game.Instance.Cfg.FuelRefillCost;
                if (Bus.Money >= cost)
                {
                    Bus.Money -= cost;
                    Bus.Fuel = 100.0f;
                    Bus.DryNotified = false;
                    Debug.Instance.Dlog($"[sim] refuelled for {Game.Instance.FmtMoney(cost)}");
                    Game.Instance.EmitSignal(Game.SignalName.Toast, $"Refuelled to full - {Game.Instance.FmtMoney(cost)}");
                }
            }
        }
    }

    private int NearestUnservedStop()
    {
        float bestD = Mathf.Inf;
        int bestI = -1;
        foreach (StopZone zone in Stops)
        {
            if (_served.ContainsKey(zone.Index))
                continue;
            Vector3 pos = zone.Pos;
            float dx = pos.X - Bus!.GlobalPosition.X;
            float dz = pos.Z - Bus.GlobalPosition.Z;
            float d = Mathf.Sqrt(dx * dx + dz * dz);
            if (d < bestD)
            {
                bestD = d;
                bestI = zone.Index;
            }
        }
        return bestI;
    }

    // ---------------------------------------------------------------------------
    // building (port of pack_scene.rs, now fed by the ContentSource interface)
    // ---------------------------------------------------------------------------

    private void BuildEnvironment()
    {
        ContentSource content = Content!;
        Godot.Collections.Array sky = content.GetSkyColor();
        Godot.Collections.Array ambient = content.GetAmbientColor();
        if (sky.Count == 0)
            sky = new Godot.Collections.Array { 0.55, 0.72, 0.94 };
        if (ambient.Count == 0)
            ambient = new Godot.Collections.Array { 1.0, 0.98, 0.92 };
        Color skyColor = new(sky[0].AsSingle(), sky[1].AsSingle(), sky[2].AsSingle());
        Godot.Environment env = new();
        env.BackgroundMode = Godot.Environment.BGMode.Color;
        env.BackgroundColor = skyColor;
        env.AmbientLightSource = Godot.Environment.AmbientSource.Color;
        env.AmbientLightColor = new Color(
            Mathf.Min(ambient[0].AsSingle(), 1.5f),
            Mathf.Min(ambient[1].AsSingle(), 1.5f),
            Mathf.Min(ambient[2].AsSingle(), 1.5f));
        env.AmbientLightEnergy = 1.7f;
        env.TonemapMode = Godot.Environment.ToneMapper.Linear;  // old engine: no tonemap
        WorldEnvironment we = new();
        we.Environment = env;
        AddChild(we);

        DirectionalLight3D sun = new();
        sun.LightColor = new Color(1.0f, 0.96f, 0.88f);
        sun.LightEnergy = 1.6f;
        sun.ShadowEnabled = false;
        AddChild(sun);
        sun.GlobalPosition = new Vector3(-30.0f, 60.0f, -40.0f);
        sun.LookAt(new Vector3(60.0f, 0.0f, 160.0f));

        Camera = new CameraRig();
        Camera.Name = "CameraRig";
        AddChild(Camera);
        Camera.SetMenuPose();
        if (sky.Count != 0)
            Debug.Instance.Dlog($"[sky] content sky color {((Variant)sky).AsString()}, ambient {((Variant)ambient).AsString()}");
    }

    private void BuildTerrain()
    {
        // the map's terrain arrives as content instances (SCS terrain quads);
        // the engine only adds the horizon plane the source cannot provide
        MeshInstance3D plane = new();
        BoxMesh box = new();
        box.Size = new Vector3(4000.0f, 0.1f, 4000.0f);
        plane.Mesh = box;
        StandardMaterial3D ground = new();
        ground.AlbedoColor = new Color(0.24f, 0.34f, 0.18f);
        ground.Roughness = 1.0f;
        plane.MaterialOverride = ground;
        plane.Position = new Vector3(0.0f, -0.06f, 0.0f);
        AddChild(plane);
        Debug.Instance.Dlog("[scene] ground plane 4000x4000 (content terrain instances ride on top)");
    }

    /// <summary>(mesh, material) pair group inside one region — the MultiMesh batching unit.</summary>
    private sealed class MeshGroup
    {
        public ArrayMesh Mesh = null!;
        public Material? Mat;
        public readonly List<Transform3D> Transforms = new();
    }

    /// <summary>
    /// Every static instance at its engine-space transform. Instances sharing a
    /// (mesh, material) pair go into ONE MultiMesh per REGION - the Godot
    /// equivalent of the old engine's draw-call batching, and the streaming unit
    /// (regions around the bus stay visible, far ones are hidden).
    /// </summary>
    private int BuildInstances()
    {
        ContentSource content = Content!;
        Godot.Collections.Array instances = content.GetStaticInstances();
        int nSolid = 0;
        int nFootprint = 0;
        int nBad = 0;
        // region -> mesh instance id -> {mesh, mat, transforms}
        Dictionary<Vector2I, Dictionary<ulong, MeshGroup>> groups = new();
        foreach (Variant instV in instances)
        {
            Godot.Collections.Dictionary inst = instV.AsGodotDictionary();
            string meshKey = inst.Get("mesh", "").AsString();
            ArrayMesh? mesh = content.GetMesh(meshKey);
            if (mesh == null)
            {
                nBad += 1;
                continue;
            }
            Material? mat = content.GetMaterial(inst.Get("material", "").AsString());
            Transform3D t = inst.Get("transform", Transform3D.Identity).AsTransform3D();
            Vector2I region = inst.Get("region", Vector2I.Zero).AsVector2I();
            if (!groups.TryGetValue(region, out Dictionary<ulong, MeshGroup>? regionGroups))
            {
                regionGroups = new Dictionary<ulong, MeshGroup>();
                groups[region] = regionGroups;
            }
            ulong mk = mesh.GetInstanceId();
            if (!regionGroups.TryGetValue(mk, out MeshGroup? group))
            {
                group = new MeshGroup { Mesh = mesh, Mat = mat };
                regionGroups[mk] = group;
            }
            group.Transforms.Add(t);
            // the instance's own collision circles (SCS .pmc proxies),
            // transformed into world space: big footprints that reach the
            // road corridor never block (the same rule the map's own
            // solids follow)
            Vector2[] colliders = inst.Get("colliders", new Vector2[] { }).AsVector2Array();
            int i = 0;
            while (i + 1 < colliders.Length)
            {
                Vector2 local = colliders[i];
                float radius = colliders[i + 1].X;
                if (radius > 0.0f && inst.Get("solid", true).AsBool())
                {
                    // the instance transform carries the map item's
                    // scale — the local circle center rides it, and
                    // so must the radius (a 2x building, a 2x circle)
                    Vector3 sc = t.Basis.Scale;
                    radius *= Mathf.Abs((sc.X + sc.Z) * 0.5f);
                    Vector3 world = t * new Vector3(local.X, 0.0f, local.Y);
                    if (radius >= 9.0f && Net.NearMarker(world.X, world.Z, radius + 6.0f))
                        nFootprint += 1;
                    else
                    {
                        Solids.Add(new SolidCircle
                        {
                            Pos = new Vector3(world.X, t.Origin.Y, world.Z),
                            Radius = radius,
                            Name = inst.Get("name", "").AsString(),
                        });
                        nSolid += 1;
                    }
                }
                i += 2;
            }
        }
        int spawned = 0;
        foreach (KeyValuePair<Vector2I, Dictionary<ulong, MeshGroup>> regionEntry in groups)
        {
            Node3D regionNode = new();
            regionNode.Name = $"Region_{regionEntry.Key.X}_{regionEntry.Key.Y}";
            AddChild(regionNode);
            Vector3 center = Vector3.Zero;
            int count = 0;
            foreach (MeshGroup g in regionEntry.Value.Values)
            {
                if (g.Transforms.Count == 0)
                    continue;
                MultiMeshInstance3D mmi = new();
                MultiMesh mm = new();
                mm.TransformFormat = MultiMesh.TransformFormatEnum.Transform3D;
                mm.Mesh = g.Mesh;
                mm.InstanceCount = g.Transforms.Count;
                for (int i = 0; i < g.Transforms.Count; i++)
                {
                    mm.SetInstanceTransform(i, g.Transforms[i]);
                    center += g.Transforms[i].Origin;
                    count += 1;
                }
                mmi.Multimesh = mm;
                if (g.Mat != null)
                    mmi.MaterialOverride = g.Mat;
                regionNode.AddChild(mmi);
                spawned += g.Transforms.Count;
            }
            regionNode.SetMeta("center", center / Mathf.Max(count, 1.0f));
            _regionNodes.Add(regionNode);
        }
        StreamRegions();
        Debug.Instance.Dlog($"[scene] {instances.Count} instances in {groups.Count} regions ({nSolid} solid circles, {nFootprint} footprints, {nBad} bad meshes)");
        return spawned;
    }

    private RoadNetwork BuildRoadNetwork()
    {
        // the content source's road samples are already engine-space
        // Vector3(x, z, yaw) — the packing RoadNetwork.from_markers expects
        Godot.Collections.Array samples = Content!.GetRoadNetwork();
        List<Vector3> markers = new();
        foreach (Variant v in samples)
            markers.Add(v.AsVector3());
        RoadNetwork roadNet = RoadNetwork.FromMarkers(markers.ToArray());
        Debug.Instance.Dlog($"[scene] road network: {roadNet.Length} samples");
        return roadNet;
    }

    private void BuildStops()
    {
        Godot.Collections.Array stopDefs = Content!.GetStops();
        StandardMaterial3D personMat = new();
        personMat.AlbedoColor = new Color(0.75f, 0.2f, 0.2f);
        personMat.Roughness = 0.8f;
        for (int i = 0; i < stopDefs.Count; i++)
        {
            Godot.Collections.Dictionary h = stopDefs[i].AsGodotDictionary();
            Vector3 pos = h.Get("pos", Vector3.Zero).AsVector3();
            float radius = h.Get("radius", 9.5).AsSingle();
            Node3D zone = new();
            zone.Position = pos;
            AddChild(zone);
            List<MeshInstance3D> passengers = new();
            int count = 2 + (i % 3);
            for (int k = 0; k < count; k++)
            {
                MeshInstance3D p = new();
                CapsuleMesh cap = new();
                cap.Radius = 0.18f;
                cap.Height = 0.6f;
                p.Mesh = cap;
                p.MaterialOverride = personMat;
                p.Position = new Vector3(-0.8f + k * 0.8f, 0.75f, 0.25f);
                zone.AddChild(p);
                passengers.Add(p);
            }
            Stops.Add(new StopZone
            {
                Index = i,
                Pos = pos,
                Radius = radius,
                Name = h.Get("name", "").AsString(),
                Passengers = passengers,
            });
        }
    }

    private void BuildFuelStations()
    {
        foreach (Variant p in Content!.GetFuelStations())
            FuelStations.Add(p.AsVector3());
    }

    private void SetupAudio()
    {
        AudioStream? horn = Content!.GetHorn();
        if (horn != null)
        {
            HornPlayer = new AudioStreamPlayer();
            HornPlayer.Stream = horn;
            HornPlayer.VolumeDb = -6.0f;
            AddChild(HornPlayer);
        }
        AudioStream? engine = Content.GetEngineSound();
        if (engine != null)
        {
            EnginePlayer = new AudioStreamPlayer();
            EnginePlayer.Stream = engine;
            EnginePlayer.VolumeDb = -14.0f;
            AddChild(EnginePlayer);
            EnginePlayer.Play();
        }
    }

    private void UpdateEngineAudio()
    {
        if (EnginePlayer == null)
            return;
        float targetPitch = 0.85f + Mathf.Clamp(Bus!.Kmh() / 90.0f, 0.0f, 1.2f) * 0.5f;
        EnginePlayer.PitchScale = Mathf.Lerp(EnginePlayer.PitchScale, targetPitch, 0.1f);
    }

    // ---------------------------------------------------------------------------
    // actions routed from main
    // ---------------------------------------------------------------------------

    public void SetMenuCamera()
    {
        Camera?.SetMenuPose();
    }

    public void CycleCamera()
    {
        Camera?.Cycle();
    }

    public void ResetBus()
    {
        Bus?.ResetBus();
    }

    public void PlayHorn()
    {
        HornPlayer?.Play();
    }

    /// <summary>
    /// Toggle the wireframe view of the collision solids (F5 in-game, or
    /// --debug-colliders at boot). Built lazily on first use.
    /// </summary>
    public void ToggleCollisionView()
    {
        _collisionView ??= BuildCollisionView();
        _collisionView.Toggle();
        Debug.Instance.Dlog($"[debug] collision view {(_collisionView.Enabled ? "ON" : "OFF")}");
    }

    public void SetCollisionView(bool on)
    {
        if (_collisionView == null)
        {
            if (!on)
                return;
            _collisionView = BuildCollisionView();
        }
        _collisionView.SetEnabled(on);
        Debug.Instance.Dlog($"[debug] collision view {(on ? "ON" : "OFF")}");
    }

    private CollisionDebugView BuildCollisionView()
    {
        CollisionDebugView view = new();
        view.Name = "CollisionDebugView";
        AddChild(view);
        view.Build(Solids, Bus);
        return view;
    }

    private void PushStats()
    {
        Debug.Instance.SetStat("fps", Engine.GetFramesPerSecond());
        Debug.Instance.SetStat("state", Game.StateNames[(int)Game.Instance.CurrentState]);
        Debug.Instance.SetStat("bus.kmh", (int)Bus!.Kmh());
        Debug.Instance.SetStat("bus.pos", $"({Bus.GlobalPosition.X:F1}, {Bus.GlobalPosition.Y:F1}, {Bus.GlobalPosition.Z:F1})");
        Debug.Instance.SetStat("bus.fuel", $"{Bus.Fuel:F1}%");
        Debug.Instance.SetStat("bus.money", Game.Instance.FmtMoney(Bus.Money));
        Debug.Instance.SetStat("bus.passengers", Bus.Passengers);
        Debug.Instance.SetStat("bus.crashes", Bus.Crashes);
        Debug.Instance.SetStat("traffic.count", Traffic!.Cars.Count);
        Debug.Instance.SetStat("camera", Camera!.ModeName());
        Debug.Instance.SetStat("stops.served", $"{_served.Count}/{Stops.Count}");
        Debug.Instance.SetStat("map", Content!.MapName());
        Debug.Instance.SetStat("colliders", $"{Solids.Count} circles{(_collisionView != null && _collisionView.Enabled ? " - F5 view ON" : "")}");
    }
}
