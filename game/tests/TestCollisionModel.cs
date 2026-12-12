using System.Linq;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Autoloads;
using BusSimulator.Content;
using BusSimulator.Scenes;

namespace BusSimulator.Tests;

/// <summary>
/// The solids-circle collision model (AGENTS.md §3): the bus's own hit test
/// (nose circle + height band — nothing collides in thin air), the
/// build-time collider classification (road ribbons never block, road
/// corridor footprints never block), and the F5 wireframe view that renders
/// exactly that model. Runs on the synthetic SCS fixture content (written
/// earlier by TestScsLoader).
/// </summary>
public sealed partial class TestCollisionModel : TestCase
{
    public override async Task RunAsync()
    {
        GD.Print("=== collision model ===");
        // ---- the bus hit test: nose circle + height band ----
        Bus bus = new();
        AddChild(bus);
        bus.Length = 10.0f;
        bus.Width = 2.5f;
        bus.Height = 3.0f;
        bus.GlobalPosition = Vector3.Zero;
        Transform3D tr = bus.Transform;
        tr.Basis = Basis.Identity;  // yaw 0: the nose points +Z
        bus.Transform = tr;
        Check("hit: nose sits 45% of the length ahead",
            bus.Nose().IsEqualApprox(new Vector3(0.0f, 0.0f, 4.5f)));
        Check("hit: in-band circle ahead of the nose hits",
            bus.HitsCircle(new Vector3(0.0f, 0.0f, 6.0f), 1.0f));
        Check("hit: same circle floating above the band never hits",
            !bus.HitsCircle(new Vector3(0.0f, 5.0f, 6.0f), 1.0f));
        Check("hit: same circle buried under the road never hits",
            !bus.HitsCircle(new Vector3(0.0f, -3.0f, 6.0f), 1.0f));
        Check("hit: clear circle misses", !bus.HitsCircle(new Vector3(0.0f, 0.0f, 20.0f), 1.0f));
        Check("hit: zero-radius circle never hits", !bus.HitsCircle(new Vector3(0.0f, 0.0f, 6.0f), 0.0f));
        bus.GlobalPosition = new Vector3(0.0f, 3.0f, 0.0f);
        Check("hit: the band follows the bus uphill",
            bus.HitsCircle(new Vector3(0.0f, 5.0f, 6.0f), 1.0f));
        bus.QueueFree();

        // ---- the world build classifies its colliders ----
        ContentSource? prevContent = Game.Instance.Content;
        Game.Instance.Content = null;
        Check("model: fixture content loads",
            Game.Instance.LoadContentPath(ProjectSettings.GlobalizePath("user://scs_fixture")));
        World world = new();
        AddChild(world);
        world.Build();
        Check("model: road ribbons never enter the bus colliders",
            world.Solids.All(s => s.Name != "road"));
        Check("model: the building instance solid stays",
            world.Solids.Any(s => s.Name == "building"));
        Check("model: the station footprint circle is dropped (reaches the road corridor)",
            !world.Solids.Any(s => s.Name == "station"));
        Check("model: the tree solid stays (small circle off the corridor)",
            world.Solids.Any(s => s.Name == "tree"));

        // ---- the F5 wireframe view ----
        world.ToggleCollisionView();
        CollisionDebugView? view = world.GetNodeOrNull<CollisionDebugView>("CollisionDebugView");
        Check("view: exists after the first toggle", view != null);
        if (view != null)
        {
            Check("view: the toggle turned it on", view.Enabled && view.Visible);
            System.Collections.Generic.List<MeshInstance3D> baked =
                view.GetChildren().OfType<MeshInstance3D>().ToList();
            bool wireOk = false;
            if (baked.Count == 2)
            {
                Vector3[] verts = ((ArrayMesh)baked[0].Mesh!).SurfaceGetArrays(0)
                    [(int)Mesh.ArrayType.Vertex].AsVector3Array();
                wireOk = verts.Length >= world.Solids.Count * 32;
            }
            Check("view: wireframe baked (ring + ticks per solid)", wireOk);
            // two frames: process_frame resumes before the view's own
            // _process of that frame has run
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
            Check("view: nose probe rides the bus bumper",
                baked[1].GlobalPosition.IsEqualApprox(world.Bus!.Nose()));
            world.ToggleCollisionView();
            Check("view: the second toggle hides it", !view.Visible && !view.Enabled);
        }

        Game.Instance.Content = prevContent;
        world.QueueFree();
        await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
    }
}
