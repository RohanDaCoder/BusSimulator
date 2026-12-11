using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Content;

namespace BusSimulator.Scenes.World;

/// <summary>
/// The player bus: content-source mesh parts, content-defined wheels (or
/// estimated from the body dims) and the arcade driving physics. Port of
/// src/bus/mod.rs (drive_bus + BusState) + src/bus/pack_bus.rs, now fed by
/// the ContentSource interface (SCS models: PMD/PMG geometry, PMC collision,
/// materials and interior).
///
/// This node holds the whole RUN state (BusState parity: speed, steer, yaw,
/// fuel, money, passengers, dwell…) — it is the unit a future multiplayer
/// session replicates (MultiplayerSynchronizer on these fields; see the
/// AGENTS.md multiplayer roadmap). Services live on the autoloads instead.
///
/// Model orientation: content models face local +Z (SCS convention), so the
/// bus model's nose is local +Z and forward = (sin(yaw), 0, cos(yaw)); the
/// rotation is rebuilt from `yaw` every frame (drive_bus parity).
/// </summary>
public sealed partial class Bus : Node3D
{
    public float MaxSpeed = 25.0f;      // m/s (Setup() from the content)
    public const float ReverseSpeed = 12.0f / 3.6f;
    public float Length = 12.0f;
    public float Width = 2.5f;
    public float Height = 3.2f;

    // ---- run state (BusState parity) ----
    public float Speed;                // signed m/s
    public float Steer;                // -1..1
    public float Yaw = Mathf.Pi;       // heading, radians
    public float Fuel = 100.0f;        // 0..100
    public int Money = 50000;
    public int Passengers;
    public int CurrentTarget = -1;     // nearest unserved stop (-1 = none)
    public float Dwell;                // boarding countdown
    public int Crashes;
    public float Distance;
    public bool DryNotified;
    public int PendingBoard;

    /// <summary>Test/demo override (--demo; keyboard input still applies for anything left false here).</summary>
    public BusInput? TestInput;

    private Vector3 _spawnPos = new(2.25f, 0.0f, 30.0f);
    private float _spawnYaw = Mathf.Pi;

    /// <summary>One wheel: the pivot node plus everything UpdateBus drives it with.</summary>
    public sealed class Wheel
    {
        public Node3D Node = null!;
        public bool Steered;
        public float Radius;
        public float Spin;
    }

    public readonly List<Wheel> Wheels = new();

    /// <summary>
    /// Build visuals from the content source, resolve the spawn point, reset the run.
    /// </summary>
    public void Setup(ContentSource content, GameplayConfig cfg)
    {
        Godot.Collections.Dictionary def = content.GetBusDef();
        Length = def.Get("length", 12.0).AsSingle();
        Width = def.Get("width", 2.5).AsSingle();
        Height = def.Get("height", 3.2).AsSingle();
        MaxSpeed = Mathf.Max(def.Get("max_speed_kmh", 90.0).AsSingle(), 20.0f) / 3.6f;
        Money = cfg.StartMoney;

        // spawn: the content's own placement (already engine-space — the
        // source mirrors X for everything it hands out), else the config fallback
        Godot.Collections.Dictionary spawn = content.GetSpawn();
        if (spawn.Count != 0 && spawn.ContainsKey("pos"))
        {
            _spawnPos = spawn["pos"].AsVector3();
            _spawnYaw = spawn.Get("yaw", Mathf.Pi).AsSingle();
        }
        else
        {
            _spawnPos = cfg.BusStart;
            _spawnYaw = Mathf.Pi;
        }

        Speed = 0.0f;
        Steer = 0.0f;
        Yaw = _spawnYaw;
        Fuel = 100.0f;
        Passengers = 0;
        Crashes = 0;
        Distance = 0.0f;
        Dwell = 0.0f;
        CurrentTarget = -1;
        PendingBoard = 0;
        DryNotified = false;
        GlobalPosition = _spawnPos;

        ulong t0 = Time.GetTicksMsec();
        int built = 0;
        Godot.Collections.Array parts = content.GetBusParts();
        foreach (Variant partV in parts)
        {
            Godot.Collections.Dictionary part = partV.AsGodotDictionary();
            string meshKey = part.Get("mesh", "").AsString();
            ArrayMesh? mesh = content.GetMesh(meshKey);
            if (mesh == null)
            {
                Debug.Instance.Dlog($"[bus] skip part — model missing '{meshKey}'");
                continue;
            }
            MeshInstance3D mi = new();
            mi.Mesh = mesh;
            mi.Transform = part.Get("transform", Transform3D.Identity).AsTransform3D();
            AddChild(mi);
            built += 1;
        }
        bool bodyLike = false;
        foreach (Variant partV in parts)
        {
            Godot.Collections.Dictionary part = partV.AsGodotDictionary();
            ArrayMesh? mesh = content.GetMesh(part.Get("mesh", "").AsString());
            if (mesh != null)
            {
                Aabb aabb = mesh.GetAabb();
                if (Mathf.Max(aabb.Size.X, aabb.Size.Z) >= 4.0f)
                    bodyLike = true;
            }
        }
        if (!bodyLike)
        {
            // No resolved model spans a bus-like footprint (the installed
            // archives may only carry accessories — mirrors, lights —
            // like the partially-available BSN truck set): drive the
            // placeholder body so the run stays playable, with the real
            // accessory models riding at their own transforms
            BuildFallbackBody();
            Debug.Instance.Dlog("[bus] fallback body built (no body-sized model in the installed content)");
        }

        BuildWheels(content);
        Debug.Instance.Dlog($"[bus] bus '{content.BusName()}' built: {built} parts in {Time.GetTicksMsec() - t0} ms");
    }

    /// <summary>
    /// A plain bus-sized box with the content set's dimensions — the drivable
    /// placeholder when the bus models are missing from the installed archives.
    /// </summary>
    private void BuildFallbackBody()
    {
        MeshInstance3D mi = new();
        BoxMesh box = new();
        box.Size = new Vector3(Width, Height, Length);
        mi.Mesh = box;
        StandardMaterial3D mat = new();
        mat.AlbedoColor = new Color(0.82f, 0.16f, 0.12f);
        mat.Roughness = 0.5f;
        mat.Metallic = 0.2f;
        mi.MaterialOverride = mat;
        mi.Position = new Vector3(0.0f, Height * 0.5f, 0.0f);
        AddChild(mi);
        // windscreen + side stripe: two-tone so the nose direction reads
        MeshInstance3D trim = new();
        BoxMesh trimBox = new();
        trimBox.Size = new Vector3(Width * 1.01f, Height * 0.32f, Length * 0.99f);
        trim.Mesh = trimBox;
        StandardMaterial3D trimMat = new();
        trimMat.AlbedoColor = new Color(0.95f, 0.93f, 0.88f);
        trimMat.Roughness = 0.4f;
        trim.MaterialOverride = trimMat;
        trim.Position = new Vector3(0.0f, Height * 0.78f, 0.0f);
        AddChild(trim);
    }

    // ------------------------------------------------------------- driving loop

    public void UpdateBus(float dt, ContentSource content)
    {
        bool throttle = (TestInput?.Fwd ?? false) || Input.IsActionPressed("drive_forward");
        bool braking = (TestInput?.Brake ?? false) || Input.IsActionPressed("drive_back");
        float steerIn = 0.0f;
        if ((TestInput?.Left ?? false) || Input.IsActionPressed("steer_left"))
            steerIn = -1.0f;
        else if ((TestInput?.Right ?? false) || Input.IsActionPressed("steer_right"))
            steerIn = 1.0f;
        bool handbrake = (TestInput?.Handbrake ?? false) || Input.IsActionPressed("handbrake");

        // dry engine: limp home at 20 km/h
        bool dry = Fuel <= 0.0f;
        float limit = dry ? 20.0f / 3.6f : MaxSpeed;

        if (throttle && !handbrake && Speed < limit)
        {
            float accel = Speed < 0.0f ? 6.0f : Mathf.Max(3.8f - Speed / limit * 1.6f, 1.4f);
            Speed += accel * dt;
        }
        if (braking)
        {
            if (Speed > 0.05f)
                Speed -= 7.5f * dt;
            else if (!handbrake)
            {
                Speed -= 2.2f * dt;
                if (Speed < -ReverseSpeed)
                    Speed = -ReverseSpeed;
            }
        }
        if (handbrake)
            Speed *= Mathf.Max(1.0f - 3.2f * dt, 0.0f);
        Speed *= 1.0f - 0.18f * dt;  // drag
        // deadzone: below the 60 Hz accel step (3.8 / 60 = 0.063 m/s) the bus
        // would never leave the standstill — the Rust engine's 0.08 was tuned
        // for slower variable frame steps (Godot physics always ticks at 60 Hz)
        if (Mathf.Abs(Speed) < 0.05f)
            Speed = 0.0f;

        Steer += Mathf.Clamp(steerIn - Steer, -3.2f * dt, 3.2f * dt);
        float yawRate = Steer * Mathf.Max(1.35f - (Mathf.Abs(Speed) / MaxSpeed) * 0.75f, 0.35f)
            * Mathf.Clamp(Mathf.Abs(Speed) / 4.5f, 0.0f, 1.0f);
        Yaw -= yawRate * dt * (Speed >= 0.0f ? 1.0f : -1.0f);
        Transform3D tr = Transform;
        tr.Basis = new Basis(Vector3.Up, Yaw);
        Transform = tr;

        float dist = Speed * dt;
        // local +Z is the bus model's nose, so the bus drives the way it faces
        Vector3 fwd = new(Mathf.Sin(Yaw), 0.0f, Mathf.Cos(Yaw));
        GlobalPosition += fwd * dist;
        // follow the real terrain: the content's ground-height samples,
        // smoothed so the bus does not snap on grid steps
        float ground = content.GroundHeight(GlobalPosition.X, GlobalPosition.Z);
        Vector3 gp = GlobalPosition;
        gp.Y += (ground - gp.Y) * (1.0f - Mathf.Exp(-dt * 10.0f));
        GlobalPosition = gp;
        Distance += Mathf.Abs(dist);

        // ~4.5 km per liter
        Fuel -= (Mathf.Abs(dist) / 4500.0f) * 100.0f;
        if (Fuel <= 0.0f)
        {
            Fuel = 0.0f;
            if (!DryNotified)
            {
                DryNotified = true;
                Debug.Instance.Dlog("[sim] fuel empty — limp mode (20 km/h)");
                Game.Instance.EmitSignal(Game.SignalName.Toast,
                    "Out of fuel! Refuel at the nearest fuel station.");
            }
        }

        // wheels: spin around the axle (local X), steered wheels turn
        foreach (Wheel w in Wheels)
        {
            w.Spin += Speed / Mathf.Max(w.Radius, 0.1f) * dt;
            Quaternion spinQ = Quaternion.FromEuler(new Vector3(w.Spin, 0.0f, 0.0f));
            Quaternion steerQ = w.Steered
                ? Quaternion.FromEuler(new Vector3(0.0f, Steer * -0.45f, 0.0f))
                : Quaternion.Identity;
            Quaternion baseQ = Quaternion.FromEuler(new Vector3(0.0f, 0.0f, Mathf.Pi / 2.0f));
            w.Node.Quaternion = steerQ * spinQ * baseQ;
        }
    }

    public float Kmh()
    {
        return Mathf.Abs(Speed * 3.6f);
    }

    // ------------------------------------------------------------- collision probe

    /// <summary>
    /// Meters of clearance the crash test pads every solid circle with. The
    /// collision debug view draws this as the nose probe ring: a crash fires
    /// exactly when that ring overlaps a solid's own ring.
    /// </summary>
    public const float NoseClearance = 2.2f;

    /// <summary>
    /// The bumper point the crash test drives into solids (45% of the length
    /// ahead of the bus origin — port of the original nose calculation).
    /// </summary>
    public Vector3 Nose()
    {
        return GlobalPosition + GlobalTransform.Basis * new Vector3(0.0f, 0.0f, 1.0f) * (Length * 0.45f);
    }

    /// <summary>
    /// Does this solid circle hit the bus? Colliders are XZ circles that carry
    /// a Y: one outside the bus's own vertical band (a rooftop, a collider
    /// buried under a hill) can never touch the bodywork — height decides, XZ
    /// alone did not (that was the "crashes into thin air" bug).
    /// </summary>
    public bool HitsCircle(Vector3 pos, float radius)
    {
        if (radius <= 0.0f)
            return false;
        if (pos.Y > GlobalPosition.Y + Height + 1.0f || pos.Y < GlobalPosition.Y - 2.0f)
            return false;
        Vector3 n = Nose();
        float dx = pos.X - n.X;
        float dz = pos.Z - n.Z;
        float r = radius + NoseClearance;
        return dx * dx + dz * dz < r * r;
    }

    public BusSpec Spec()
    {
        return new BusSpec { Length = Length, Width = Width, Height = Height, MaxSpeed = MaxSpeed };
    }

    /// <summary>Snap the bus back to its spawn point (R key).</summary>
    public void ResetBus()
    {
        GlobalPosition = _spawnPos;
        Yaw = _spawnYaw;
        Speed = 0.0f;
        Steer = 0.0f;
    }

    // ------------------------------------------------------------- wheel build

    private void BuildWheels(ContentSource content)
    {
        Wheels.Clear();
        // content wheels are already engine-space (the source mirrors X);
        // the estimated set is engine-space too
        List<(Vector3 Pos, float Radius, bool Steered)> specs = new();
        Godot.Collections.Array defs = content.GetBusWheels();
        if (defs.Count == 0)
        {
            float wz = Length * 0.31f;
            float wx = Mathf.Max(Width * 0.5f - 0.15f, 0.8f);
            float r = Mathf.Clamp(Height * 0.14f, 0.4f, 0.62f);
            specs.Add((new Vector3(-wx, r, wz), r, true));
            specs.Add((new Vector3(wx, r, wz), r, true));
            specs.Add((new Vector3(-wx, r, -wz), r, false));
            specs.Add((new Vector3(wx, r, -wz), r, false));
            Debug.Instance.Dlog("[bus] wheels estimated from body dims");
        }
        else
        {
            foreach (Variant dV in defs)
            {
                Godot.Collections.Dictionary d = dV.AsGodotDictionary();
                specs.Add((
                    d.Get("pos", new Vector3(0.0f, 0.5f, 0.0f)).AsVector3(),
                    d.Get("radius", 0.5).AsSingle(),
                    d.Get("steered", false).AsBool()));
            }
        }

        foreach (var spec in specs)
        {
            float radius = Mathf.Max(spec.Radius, 0.1f);
            Node3D wheel = new();
            wheel.Position = spec.Pos;
            // axle axis = local X; spin and steer are applied by UpdateBus
            wheel.Quaternion = Quaternion.FromEuler(new Vector3(0.0f, 0.0f, Mathf.Pi / 2.0f));
            AddChild(wheel);

            MeshInstance3D tire = new();
            CylinderMesh tm = new();
            tm.TopRadius = radius;
            tm.BottomRadius = radius;
            tm.Height = 0.35f;
            tire.Mesh = tm;
            StandardMaterial3D tireMat = new();
            tireMat.AlbedoColor = new Color(0.06f, 0.06f, 0.07f);
            tire.MaterialOverride = tireMat;
            wheel.AddChild(tire);

            MeshInstance3D hub = new();
            CylinderMesh hm = new();
            hm.TopRadius = radius * 0.55f;
            hm.BottomRadius = radius * 0.55f;
            hm.Height = 0.37f;
            hub.Mesh = hm;
            StandardMaterial3D hubMat = new();
            hubMat.AlbedoColor = new Color(0.72f, 0.74f, 0.78f);
            hubMat.Metallic = 0.8f;
            hubMat.Roughness = 0.3f;
            hub.MaterialOverride = hubMat;
            wheel.AddChild(hub);

            Wheels.Add(new Wheel { Node = wheel, Steered = spec.Steered, Radius = radius, Spin = 0.0f });
        }
        if (Wheels.Count != 0)
            Debug.Instance.Dlog($"[bus] {Wheels.Count} wheels");
    }
}
