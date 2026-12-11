using System.Collections.Generic;
using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;
using BusSimulator.Scenes;

namespace BusSimulator.Tests;

/// <summary>
/// Camera collision: the chase/cinematic pull-in against the world's solid
/// circles + the content ground samples (CameraRig.ResolveCamPos) —
/// cameras never sit inside geometry (AGENTS.md §3: the camera is its own
/// root child, updated after the bus moves).
/// </summary>
public sealed partial class TestCameraCollision : TestCase
{
    public override Task RunAsync()
    {
        GD.Print("=== camera collision ===");
        Check("cam: fixture content loads",
            Game.Instance.LoadContentPath(ProjectSettings.GlobalizePath("user://scs_fixture")));
        CameraRig rig = new();
        AddChild(rig);
        Node3D bus = new();
        AddChild(bus);
        // yaw 0 -> nose +Z, so the chase camera wants to sit 17.5 m BEHIND (-Z)
        // and 6.65 m above the bus; the fixture terrain is flat 0 around
        // x = -5, z = 5 (the 0-corner of the 2x2 height grid) - a clean corridor
        bus.GlobalPosition = new Vector3(-5.0f, 0.0f, 5.0f);
        BusSpec spec = new() { Length = 10.0f, Width = 2.5f, Height = 3.0f };

        // (the fixture terrain is flat y=0 everywhere: every ground clamp lands
        // at ground + 0.9)
        // no solids: the first-frame snap lands exactly at the raw wanted pose
        rig.SetCollisionSolids(new List<SolidCircle>());
        rig.UpdateCamera(1.0f / 60.0f, bus, spec);
        Check("cam: chase snap without solids is the raw want",
            rig.GlobalPosition.IsEqualApprox(new Vector3(-5.0f, 6.65f, -12.5f)));

        // a solid circle between the bus and the chase cam pulls the camera in
        // front of it: the 8 m circle sits 15 m behind the bus, so the camera
        // lands on its inflated boundary 6.1 m behind the bus center - 1.1 m
        // behind the rear bumper, 0.9 m clear of the wall, never inside the bus
        rig.FirstFrame = true;
        rig.SetCollisionSolids(new List<SolidCircle>
        {
            new() { Pos = new Vector3(-5.0f, 0.0f, -10.0f), Radius = 8.0f },
        });
        rig.UpdateCamera(1.0f / 60.0f, bus, spec);
        Check("cam: chase pulled in front of the solid circle",
            Mathf.Abs(rig.GlobalPosition.Z + 1.1f) < 0.15f);
        Check("cam: pulled-in camera sits outside the circle",
            new Vector2(rig.GlobalPosition.X + 5.0f, rig.GlobalPosition.Z + 10.0f).Length() >= 8.0f);

        // driver mode is never resolved: the seat stays exact even with a solid
        // parked right on top of the cab
        rig.SetCollisionSolids(new List<SolidCircle>
        {
            new() { Pos = new Vector3(-5.0f, 0.0f, 7.9f), Radius = 2.0f },
        });
        rig.Cycle();  // chase -> driver
        rig.UpdateCamera(1.0f / 60.0f, bus, spec);
        Check("cam: driver seat never collision-resolved",
            rig.GlobalPosition.IsEqualApprox(new Vector3(-5.45f, 1.56f, 7.9f)));

        // grazing-clutter rule: a circle whose entry starts AT or BEHIND the
        // subject (road-edge furniture shells, overlapping urban circles - like
        // a fence circle centered on the bus) can only glue the camera onto the
        // pivot, never frame it: it is skipped and the deeper circles decide
        rig.SetCollisionSolids(new List<SolidCircle>
        {
            new() { Pos = new Vector3(-5.0f, 0.0f, 5.0f), Radius = 13.4f },
        });
        rig.Mode = 0;
        rig.FirstFrame = true;
        rig.UpdateCamera(1.0f / 60.0f, bus, spec);
        Check("cam: circle around the subject never blocks (fence corridor)",
            rig.GlobalPosition.IsEqualApprox(new Vector3(-5.0f, 6.65f, -12.5f)));

        // the ground clamp: a camera below the content terrain is lifted onto it
        // (the fixture terrain is flat y=0, so the clamp lands at ground + 0.9)
        rig.SetCollisionSolids(new List<SolidCircle>());
        Vector3 lifted = rig.ResolveCamPos(new Vector3(-5.0f, 0.0f, 5.0f), new Vector3(-5.0f, -4.0f, 25.0f));
        Check("cam: under-terrain camera lifted onto the ground",
            Mathf.Abs(lifted.Y - 0.9f) < 0.01f && Mathf.Abs(lifted.X + 5.0f) < 0.01f && Mathf.Abs(lifted.Z - 25.0f) < 0.01f);

        // driving past the circle: the smoothed chase cam is resolved every
        // frame and must never enter the solid
        rig.SetCollisionSolids(new List<SolidCircle>
        {
            new() { Pos = new Vector3(-5.0f, 0.0f, -10.0f), Radius = 8.0f },
        });
        rig.Mode = 0;
        rig.FirstFrame = true;
        bool inside = false;
        for (int i = 0; i < 60; i++)
        {
            bus.GlobalPosition = new Vector3(-5.0f, 0.0f, 5.0f + 8.0f * i / 60.0f);
            rig.UpdateCamera(1.0f / 60.0f, bus, spec);
            if (new Vector2(rig.GlobalPosition.X + 5.0f, rig.GlobalPosition.Z + 10.0f).Length() < 7.9f)
                inside = true;
        }
        Check("cam: chase never enters the solid while driving", !inside);
        Check("cam: chase rides the pull-in boundary while blocked",
            Mathf.Abs(rig.GlobalPosition.Z + 1.1f) < 0.5f);

        rig.QueueFree();
        bus.QueueFree();
        return Task.CompletedTask;
    }
}
