using Godot;

namespace BusSimulator.Content;

/// <summary>
/// The engine-side content interface. The world/bus/traffic builders consume
/// THIS — never a concrete format — so the engine stays content-agnostic
/// (the reVC model AGENTS.md mandates): today it is fed by <see
/// cref="ScsContent"/> (direct .scs mod loading); anything that can answer
/// these queries can drive the whole game.
///
/// All positions and transforms handed out are already in ENGINE space
/// (right-handed, X mirrored from the source's left-handed coordinates):
/// gameplay code never mirrors by hand. Mesh keys are opaque strings the
/// implementation understands (SCS model base paths); a key the
/// implementation cannot resolve yields null and the builder skips the
/// instance, exactly like a missing mesh in the old .bspk path.
///
/// Cross-language note: these are called from GDScript by their PascalCase
/// names (GDScript does not translate C# names).
/// </summary>
public interface ContentSource
{
    /// <summary>Why a load failed; "" when the last load succeeded.</summary>
    string LastError();

    /// <summary>Filesystem path (for the recents list / debug overlay).</summary>
    string SourcePath();

    // ------------------------------------------------------------ load status

    bool HasScene();
    bool HasBus();
    bool CanDrive();
    string MapName();
    string BusName();

    // --------------------------------------------------------- world building

    /// <summary>Sky color as [r, g, b]; empty array = engine default.</summary>
    Godot.Collections.Array GetSkyColor();

    /// <summary>Ambient color as [r, g, b]; empty array = engine default.</summary>
    Godot.Collections.Array GetAmbientColor();

    /// <summary>
    /// Every static world instance:
    /// { "mesh": String, "material": String ("" = mesh's own surfaces),
    ///   "transform": Transform3D, "solid": bool, "radius": float,
    ///   "colliders": PackedVector2Array(x, z, radius, ...), "name": String,
    ///   "region": Vector2I }
    /// </summary>
    Godot.Collections.Array GetStaticInstances();

    /// <summary>
    /// Road network samples as Vector3(x, z, yaw) — the z position lives in
    /// .y, the yaw in .z (the packing RoadNetwork.from_markers expects).
    /// </summary>
    Godot.Collections.Array GetRoadNetwork();

    /// <summary>Stops: { "name": String, "pos": Vector3, "radius": float }.</summary>
    Godot.Collections.Array GetStops();

    /// <summary>Fuel station positions.</summary>
    Godot.Collections.Array GetFuelStations();

    /// <summary>Traffic vehicle defs: { "mesh": String, "material": String }.</summary>
    Godot.Collections.Array GetTrafficVehicles();

    /// <summary>Spawn: { "pos": Vector3, "yaw": float }.</summary>
    Godot.Collections.Dictionary GetSpawn();

    /// <summary>Ground height at an engine-space position (meters).</summary>
    float GroundHeight(float x, float z);

    // -------------------------------------------------------------- the bus

    /// <summary>Bus body spec: length, width, height, max_speed_kmh.</summary>
    Godot.Collections.Dictionary GetBusDef();

    /// <summary>Bus parts: { "mesh": String, "material": String, "transform": Transform3D }.</summary>
    Godot.Collections.Array GetBusParts();

    /// <summary>Wheels: { "pos": Vector3, "radius": float, "steered": bool }.</summary>
    Godot.Collections.Array GetBusWheels();

    // -------------------------------------------------------------- assets

    /// <summary>Converted mesh by key (null when unresolvable).</summary>
    ArrayMesh? GetMesh(string key);

    /// <summary>Material by key (null when the mesh carries its own).</summary>
    Material? GetMaterial(string key);

    // --------------------------------------------------------------- audio

    /// <summary>The bus horn, or null.</summary>
    AudioStream? GetHorn();

    /// <summary>The engine loop, or null.</summary>
    AudioStream? GetEngineSound();

    /// <summary>Economy/rules values from the sidecar (gameplay.json).</summary>
    Godot.Collections.Dictionary GetGameplay();

    /// <summary>Board-level counters for the title screen manifest:
    /// objects, roads, stops, fuel.</summary>
    Godot.Collections.Dictionary GetStats();
}
