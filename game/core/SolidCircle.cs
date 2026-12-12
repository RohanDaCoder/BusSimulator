using Godot;

namespace BusSimulator.Core;

/// <summary>
/// One static collider of the solids-circle model (AGENTS.md §3): an XZ
/// circle that carries its own Y — one outside the bus's own vertical band
/// (a rooftop, a collider buried under a hill) can never touch the
/// bodywork. Built by the world at load time from the placed models' .pmc
/// collision proxies; the bus crash test, the camera pull-in and the F5
/// wireframe view all read the same list.
/// </summary>
public sealed class SolidCircle
{
    public Vector3 Pos;
    public float Radius;
    public string Name = "";
}
