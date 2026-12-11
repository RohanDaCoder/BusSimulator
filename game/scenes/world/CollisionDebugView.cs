using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;

namespace BusSimulator.Scenes.World;

/// <summary>
/// Wireframe debug view of the collision solids (F5 / --debug-colliders).
/// The game has NO physics bodies — collisions are the solids-circle model
/// (world's _check_collisions), so Godot's own --debug-collisions shows
/// nothing. This is that view for this model: one wireframe ring per solid
/// circle, drawn at the circle's own height and radius, plus the bus's nose
/// probe (the NOSE_CLEARANCE ring riding the bumper point — a crash fires
/// exactly when the probe ring overlaps a solid's ring). Unlit, drawn over
/// everything: a collider hidden behind a building still shows. Purely a
/// viewer — it never feeds anything back into gameplay.
/// </summary>
public sealed partial class CollisionDebugView : Node3D
{
    public const int RingSegments = 16;

    /// <summary>
    /// Height of the four vertical depth ticks on every ring: a flat circle at
    /// roof height only reads as "floating in the air" if it is drawn in space.
    /// </summary>
    public const float Tick = 0.6f;

    public static readonly Color RingColor = new(1.0f, 0.25f, 0.1f, 0.9f);
    public static readonly Color ProbeColor = new(1.0f, 0.95f, 0.85f, 0.95f);

    public bool Enabled;

    private Bus? _bus;   // or null: packs without a bus show no probe
    private MeshInstance3D? _probe;

    /// <summary>
    /// Bake the static wireframe: every solid circle as a ring + depth ticks,
    /// then the nose probe ring (built OFF — world turns it on).
    /// </summary>
    public void Build(List<SolidCircle> solids, Bus? bus)
    {
        _bus = bus;
        List<Vector3> pts = new();
        List<Color> cols = new();
        foreach (SolidCircle s in solids)
        {
            Vector3 c = s.Pos;
            float r = Mathf.Max(s.Radius, 0.3f);
            AppendRing(pts, cols, c, r, RingColor);
        }
        AddChild(LinesMesh(pts.ToArray(), cols.ToArray()));
        List<Vector3> ppts = new();
        List<Color> pcols = new();
        AppendRing(ppts, pcols, Vector3.Zero, Bus.NoseClearance, ProbeColor);
        float k = Bus.NoseClearance * 0.4f;
        foreach (Vector3 d in new[]
        {
            new Vector3(-k, 0.0f, 0.0f), new Vector3(k, 0.0f, 0.0f),
            new Vector3(0.0f, 0.0f, -k), new Vector3(0.0f, 0.0f, k),
        })
        {
            ppts.Add(d);
            pcols.Add(ProbeColor);
        }
        _probe = LinesMesh(ppts.ToArray(), pcols.ToArray());
        AddChild(_probe);
        SetEnabled(false);
    }

    public void SetEnabled(bool on)
    {
        Enabled = on;
        Visible = on;
        SetProcess(on);
    }

    public void Toggle()
    {
        SetEnabled(!Enabled);
    }

    public override void _Process(double dt)
    {
        // the probe rides the bus's bumper point while driving
        if (_bus != null && GodotObject.IsInstanceValid(_bus))
            _probe!.GlobalPosition = _bus.Nose();
        else if (_probe != null)
            _probe.Visible = false;
    }

    // ---------------------------------------------------------------------------
    // wireframe baking
    // ---------------------------------------------------------------------------

    /// <summary>One ring (line segments) + four vertical depth ticks, all colored alike.</summary>
    private static void AppendRing(List<Vector3> pts, List<Color> cols, Vector3 center, float r, Color color)
    {
        for (int i = 0; i < RingSegments; i++)
        {
            float a0 = Mathf.Tau * i / RingSegments;
            float a1 = Mathf.Tau * (i + 1) / RingSegments;
            pts.Add(center + new Vector3(Mathf.Cos(a0) * r, 0.0f, Mathf.Sin(a0) * r));
            pts.Add(center + new Vector3(Mathf.Cos(a1) * r, 0.0f, Mathf.Sin(a1) * r));
            cols.Add(color);
            cols.Add(color);
        }
        for (int k = 0; k < 4; k++)
        {
            Vector3 d = new(Mathf.Cos(Mathf.Pi * k / 2.0f) * r, 0.0f, Mathf.Sin(Mathf.Pi * k / 2.0f) * r);
            pts.Add(center + d);
            pts.Add(center + d + new Vector3(0.0f, Tick, 0.0f));
            cols.Add(color);
            cols.Add(color);
        }
    }

    private static MeshInstance3D LinesMesh(Vector3[] pts, Color[] cols)
    {
        Godot.Collections.Array arrays = new();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = pts;
        arrays[(int)Mesh.ArrayType.Color] = cols;
        ArrayMesh mesh = new();
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Lines, arrays);
        MeshInstance3D mi = new();
        mi.Mesh = mesh;
        mi.MaterialOverride = LineMaterial();
        return mi;
    }

    private static StandardMaterial3D LineMaterial()
    {
        StandardMaterial3D m = new();
        m.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
        m.VertexColorUseAsAlbedo = true;
        m.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
        m.NoDepthTest = true;  // colliders must show through buildings — that is the point
        return m;
    }
}
