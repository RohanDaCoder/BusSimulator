using System.Collections.Generic;
using Godot;
using BusSimulator.Core;
using BusSimulator.Autoloads;

namespace BusSimulator.Scenes;

/// <summary>
/// Camera rig: chase / driver / cinematic modes, cycle with C.
/// Port of src/camera.rs. The camera is its OWN root child of the world -
/// never a child of the bus (it would inherit every bump and fight the
/// chase smoothing). Updated after the bus moves each frame.
///
/// Camera collision: the game has NO physics bodies (collision is the
/// solids-circle model, see AGENTS.md), so the pull-in is resolved against
/// the world's own collider data - the segment subject->camera is shortened
/// to the first solid circle it would enter (XZ, the same circles the bus
/// crashes into), and the height is clamped to the content ground grid, so
/// the camera never sits inside a building or under the terrain. Driver mode
/// is exempt: the seat is inside the bus by design. Road-furniture circles
/// never reach this rig or the bus at all — world classifies them out of
/// the solids at build time (see _build_instances).
/// </summary>
public sealed partial class CameraRig : Camera3D
{
    public static readonly string[] Modes = { "chase", "driver", "cinematic" };

    /// <summary>
    /// Meters kept clear of any solid circle and of the pack ground (a little
    /// over the camera near-plane half size - the probe radius idiom from the
    /// camera-systems skill).
    /// </summary>
    public const float CamClearance = 0.9f;

    /// <summary>
    /// Default XZ floor for the pull-in on poses that carry no bus dims (the
    /// menu pose): the camera never crosses this close to the subject, so a
    /// degenerate case (a solid overlapping the subject itself) still frames
    /// the pivot instead of collapsing onto it. The drive modes raise this to
    /// the bus's own half-extent: the camera never enters the bus bodywork.
    /// </summary>
    public const float MinSubjectDist = 1.2f;

    public int Mode;

    /// <summary>Test seam: the first-frame snap flag (tests force it true).</summary>
    public bool FirstFrame = true;

    /// <summary>
    /// Weak link to the bus (menu-pose framing only; the drive modes take the
    /// bus as an explicit argument - see AGENTS.md invariants).
    /// </summary>
    public Node3D? BusRef;

    /// <summary>
    /// The world's blocking circles — set once by world after the solids are
    /// built. Empty means no collision resolution (tests, packless boot).
    /// </summary>
    public List<SolidCircle> Solids = new();

    public CameraRig()
    {
        Current = true;
        Fov = 60.0f;
    }

    public void SetMenuSubject(Node3D? bus)
    {
        BusRef = bus;
    }

    /// <summary>
    /// Collision data: the world's blocking circles (the same list the crash
    /// check uses).
    /// </summary>
    public void SetCollisionSolids(List<SolidCircle> list)
    {
        Solids = list;
    }

    /// <summary>
    /// Static menu pose (the camera idles here while the menu is up), framed
    /// relative to the bus so the menu always shows the content's spawn area -
    /// the bus itself, close enough to read, sitting right-of-center because
    /// the menu board hangs on the left edge of the screen.
    /// </summary>
    public void SetMenuPose()
    {
        Vector3 c = new(9.0f, 11.0f, -20.0f);
        Vector3 look = new(-7.0f, 2.2f, 40.0f);
        if (BusRef != null)
        {
            Vector3 b = BusRef.GlobalPosition;
            c = b + new Vector3(9.0f, 11.0f, -20.0f);
            look = b + new Vector3(-7.0f, 2.2f, 40.0f);
            c = ResolveCamPos(b, c);
        }
        GlobalPosition = c;
        LookAt(look, Vector3.Up);
        FirstFrame = true;
    }

    public void Cycle()
    {
        Mode = (Mode + 1) % Modes.Length;
        FirstFrame = true;
        Debug.Instance.Dlog($"[input] camera -> {Modes[Mode]}");
    }

    public string ModeName() => Modes[Mode];

    /// <summary>
    /// Port of update_camera. dt = physics delta; spec = the bus dims. The
    /// bus model's nose is local +Z.
    /// </summary>
    public void UpdateCamera(float dt, Node3D bus, BusSpec spec)
    {
        Vector3 p = bus.GlobalPosition;
        Vector3 fwd = bus.GlobalTransform.Basis * new Vector3(0.0f, 0.0f, 1.0f);
        float length = spec.Length;
        float height = spec.Height;
        switch (Mode)
        {
            case 0:
            {
                // chase: behind and above the bus, smoothed (frame-rate independent)
                Vector3 want = p - fwd * (length * 1.15f + 6.0f) + Vector3.Up * (height * 1.35f + 2.6f);
                Vector3 look = p + fwd * 12.0f + Vector3.Up * 1.8f;
                // the camera never pulls in past the bus's own rear
                float camFloor = Mathf.Max(length * 0.5f + CamClearance, MinSubjectDist);
                if (FirstFrame || GlobalPosition == Vector3.Zero)
                {
                    GlobalPosition = ResolveCamPos(p, want, camFloor);
                    FirstFrame = false;
                }
                else
                {
                    float k = 1.0f - Mathf.Exp(-dt * 3.2f);
                    GlobalPosition = ResolveCamPos(p, GlobalPosition.Lerp(want, k), camFloor);
                }
                LookAt(look, Vector3.Up);
                break;
            }
            case 1:
            {
                // driver: in the cab behind the windshield, right-hand seat
                Vector3 local = new(-0.45f, height * 0.52f, length * 0.29f);
                Vector3 worldPos = bus.GlobalTransform * local;
                GlobalPosition = worldPos;
                LookAt(worldPos + fwd * 30.0f + Vector3.Up * -1.2f, Vector3.Up);
                break;
            }
            case 2:
            {
                // cinematic: fixed tripods every ~400 m along Z
                float tripod = Mathf.Floor(p.Z / 400.0f) * 400.0f + 200.0f;
                Vector3 want = new(-14.0f, 6.5f, tripod);
                Vector3 look = p + Vector3.Up * 2.0f;
                float camFloor = Mathf.Max(spec.Width * 0.5f + CamClearance, MinSubjectDist);
                if (GlobalPosition.DistanceTo(want) > 60.0f)
                    GlobalPosition = ResolveCamPos(p, want, camFloor);
                LookAt(look, Vector3.Up);
                break;
            }
        }
    }

    /// <summary>
    /// Resolve a camera position against the world's colliders: the segment
    /// subject->cam is pulled in front of the first solid circle it would enter
    /// (XZ segment-vs-circle, the same collider model as the bus crash check),
    /// and the height is lifted onto the content ground when the terrain rises
    /// above the camera. Taking the NEAREST entry along the segment in one pass
    /// leaves the shortened segment clear of every circle, so a single pass
    /// suffices. The occlusion-ray pattern from the camera-systems skill,
    /// bound to this game's own collision data instead of physics bodies.
    /// `minDist` is the pull-in floor (the bus's own half-extent in drive
    /// modes): the camera never crosses it, and a circle whose entry sits
    /// closer than that has NO pocket between the obstacle and the bus - the
    /// subject is grazing it (overlapping urban circles, a wall the bus stands
    /// against, road-furniture shells) - such a circle could only glue the
    /// camera onto the bus, never frame it, so it is skipped and the deeper
    /// circles decide the pull-in.
    /// </summary>
    public Vector3 ResolveCamPos(Vector3 subject, Vector3 cam, float minDist = MinSubjectDist)
    {
        Vector3 pos = cam;
        Vector2 seg = new(cam.X - subject.X, cam.Z - subject.Z);
        float dist = seg.Length();
        if (dist > 0.001f && Solids.Count != 0)
        {
            Vector2 dir = seg / dist;
            float keep = dist;
            foreach (SolidCircle s in Solids)
            {
                Vector3 c = s.Pos;
                float raw = s.Radius;
                if (raw <= 0.0f)
                    continue;
                float radius = raw + CamClearance;
                Vector2 toC = new(c.X - subject.X, c.Z - subject.Z);
                float t = toC.Dot(dir);
                if (t < -radius || t > keep + radius)
                    continue;  // circle center behind the subject or past the camera
                float perp2 = toC.LengthSquared() - t * t;
                float rr = radius * radius;
                if (perp2 > rr)
                    continue;  // the segment passes the circle clear
                float entry = t - Mathf.Sqrt(rr - perp2);
                if (entry < minDist)
                    continue;  // no pocket between bus and obstacle: grazing clutter
                keep = Mathf.Min(keep, entry);
            }
            float u = Mathf.Clamp(keep, Mathf.Min(minDist, dist), dist) / dist;
            pos = subject + (cam - subject) * u;
        }
        if (Game.Instance.Content != null)
        {
            float ground = Game.Instance.Content.GroundHeight(pos.X, pos.Z);
            pos.Y = Mathf.Max(pos.Y, ground + CamClearance);
        }
        return pos;
    }
}
