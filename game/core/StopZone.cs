using System.Collections.Generic;
using Godot;

namespace BusSimulator.Core;

/// <summary>
/// A bus stop zone: data, not nodes — the gameplay only needs the position
/// and the radius (see world's serve_stops). The waiting passengers are the
/// capsule meshes standing at the stop; they turn invisible as they board.
/// </summary>
public sealed class StopZone
{
    public int Index;
    public Vector3 Pos;
    public float Radius;
    public string Name = "";
    public List<MeshInstance3D> Passengers = new();
}
