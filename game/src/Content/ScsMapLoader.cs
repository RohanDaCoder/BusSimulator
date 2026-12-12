using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TruckLib.ScsMap;
using BusSimulator.Core;

namespace BusSimulator.Content;

/// <summary>
/// Loads an SCS map (the .scs ZIP the mod ships as "BSN MAP.scs", i.e. a
/// map/&lt;name&gt;.mbd plus its sector files) through TruckLib and converts
/// the sector items into the engine's world data: static instances with
/// model references and collider circles, road network samples for the
/// deterministic traffic, terrain height samples, and map-native stops and
/// fuel pumps.
///
/// The reader is pinned to map format 898 (ETS2 1.47-1.48): the map's
/// version is checked up front and anything else is rejected with a
/// readable, actionable reason.
///
/// Coordinates: SCS is left-handed; every position this class hands out is
/// already mirrored to the engine's right-handed space (x' = -x). Gameplay
/// code never mirrors by hand.
/// </summary>
public sealed class ScsMapLoader
{
    /// <summary>The only map format this build reads (ETS2 1.47–1.48).</summary>
    public const uint SupportedMapVersion = 898;

    /// <summary>Size of one streaming region, meters (a map sector is 150 m).</summary>
    public const float RegionSize = 300f;

    private readonly ScsArchiveSet _archives;
    private readonly ModelConverter _models;
    private readonly List<string> _problems = new();

    public string LastError { get; private set; } = "";
    public uint DetectedMapVersion { get; private set; }
    public string MapName { get; private set; } = "";

    /// <summary>Static world geometry: mesh base path + transform + collider circles.</summary>
    public List<WorldInstance> Instances { get; } = new();

    /// <summary>Road samples in engine space: (x, z, road heading).</summary>
    public List<(float X, float Z, float Yaw)> RoadSamples { get; } = new();

    /// <summary>Terrain height samples in engine space (sparse grid).</summary>
    public List<(float X, float Y, float Z)> HeightSamples { get; } = new();

    /// <summary>Map-native bus stops in engine space.</summary>
    public List<(string Name, Vector3 Pos)> MapStops { get; } = new();

    /// <summary>Map-native fuel pumps in engine space.</summary>
    public List<Vector3> MapFuelPumps { get; } = new();

    /// <summary>Road spline segments in engine space (a, b) — for road meshes.</summary>
    public List<(Vector3 A, Vector3 B, float Width)> RoadSegments { get; } = new();

    public IReadOnlyList<string> Problems => _problems;

    /// <summary>A static instance placed in the world.</summary>
    public sealed class WorldInstance
    {
        /// <summary>Model base path (no extension) — the mesh cache key.</summary>
        public string Model = "";

        /// <summary>Engine-space transform.</summary>
        public Transform3D Transform = Transform3D.Identity;

        /// <summary>Local-space collision circles (already engine-handed).</summary>
        public List<(Vector2 Center, float Radius)> Colliders = new();

        /// <summary>Region key for streaming.</summary>
        public Vector2I Region;

        /// <summary>Diagnostic name (unit token / item type).</summary>
        public string Name = "";

        /// <summary>True when the model's own collision proxy should block.</summary>
        public bool Solid = true;
    }

    public ScsMapLoader(ScsArchiveSet archives, ModelConverter models)
    {
        _archives = archives;
        _models = models;
    }

    private void Log(string message)
    {
        _problems.Add(message);
        GameLog.Info($"[scs/map] {message}");
    }

    // ------------------------------------------------------------------- load

    /// <summary>
    /// Loads the map named <paramref name="mapName"/> (or the first map in
    /// the archive set when empty). Returns false with <see cref="LastError"/>
    /// set on any rejection.
    /// </summary>
    public bool Load(string mapName)
    {
        try
        {
            string? mbd = FindMbd(mapName);
            if (mbd == null)
            {
                LastError = "no map found in the loaded archives — the map .scs " +
                    "(the ZIP with map/<name>.mbd) is missing from the content directory";
                return false;
            }

            // version check before anything heavy, with an actionable message
            byte[] mbdBytes = _archives.ReadAllBytes(mbd);
            if (mbdBytes.Length < 4)
            {
                LastError = $"'{mbd}' is truncated";
                return false;
            }
            DetectedMapVersion = BitConverter.ToUInt32(mbdBytes, 0);
            if (DetectedMapVersion != SupportedMapVersion)
            {
                LastError = $"map format version {DetectedMapVersion} is not supported — " +
                    $"this build reads version {SupportedMapVersion} (ETS2 1.47–1.48). " +
                    "Re-export the map from ETS2 1.48 or use a matching content set";
                return false;
            }

            string mbdDiskPath = ExtractMapToCache(mbd);
            var map = TruckLib.ScsMap.Map.Open(mbdDiskPath);
            MapName = map.Name;
            // sectors dropped by TruckLib (unsupported item types, corrupt
            // sector files) are load holes the player must be told about —
            // the alternative was the whole map failing to load
            foreach (string dropped in map.DroppedSectors)
                Log($"sector dropped, map has a hole there: {dropped}");
            ConvertMap(map);
            GameLog.Info($"[scs/map] map '{MapName}' (v{DetectedMapVersion}): " +
                $"{Instances.Count} instances, {RoadSamples.Count} road samples, " +
                $"{MapStops.Count} map stops, {MapFuelPumps.Count} fuel pumps" +
                (map.DroppedSectors.Count > 0
                    ? $", {map.DroppedSectors.Count} sectors dropped" : ""));
            return true;
        }
        catch (Exception ex) when (ex is FileNotFoundException or NotSupportedException
            or FormatException or InvalidDataException or IOException
            or NotImplementedException or KeyNotFoundException)
        {
            LastError = $"the map could not be read: {ex.Message}";
            return false;
        }
    }

    private string? FindMbd(string mapName)
    {
        // the map archive is a ZIP; .mbd paths live under map/
        if (mapName.Length > 0)
        {
            string direct = $"map/{mapName}.mbd";
            return _archives.FileExists(direct) ? direct : null;
        }
        foreach (var entry in _archives.ListDirectory("map"))
        {
            if (entry.EndsWith(".mbd", StringComparison.OrdinalIgnoreCase))
                return "map/" + entry;
        }
        return null;
    }

    /// <summary>
    /// TruckLib reads .mbd + sectors from a directory; the map's files are
    /// extracted into the mod's cache folder once (a few MB) so the archives
    /// themselves stay read-only.
    /// </summary>
    private string ExtractMapToCache(string mbdPath)
    {
        string cacheRoot = ProjectSettings.GlobalizePath("user://cache/map-extract");
        // Content-addressed: the key hashes every map/ entry's name and BYTES
        // across the archive set. A path or mod-hash key (names + sizes)
        // cannot see same-size sector edits, and two mods may share a map
        // name — any content change must re-extract, never serve the stale
        // sectors extracted last time. (The asset cache keeps the cheaper
        // index identity: hashing the multi-GB ASSETS archives per load
        // would cost more than it saves.)
        string target = Path.Combine(cacheRoot,
            ScsArchiveSet.Sha256(mbdPath + "|" + MapContentStamp())[..16], "map");
        string mbdDiskPath = Path.Combine(target, Path.GetFileName(mbdPath));
        if (File.Exists(mbdDiskPath))
            return mbdDiskPath; // already extracted, for exactly this content

        Directory.CreateDirectory(target);
        foreach (var arc in _archives.Archives)
        {
            foreach (var entry in arc.ListDirectory("map"))
                WalkMapTree(arc, "map", entry, target, null);
        }
        return mbdDiskPath;
    }

    /// <summary>SHA-256 over every map/ entry (name + bytes) in the set.</summary>
    private string MapContentStamp()
    {
        using var sha = System.Security.Cryptography.IncrementalHash.CreateHash(
            System.Security.Cryptography.HashAlgorithmName.SHA256);
        foreach (var arc in _archives.Archives)
            foreach (var entry in arc.ListDirectory("map"))
                WalkMapTree(arc, "map", entry, null, sha);
        return Convert.ToHexString(
            sha.GetHashAndReset()).ToLowerInvariant();
    }

    /// <summary>
    /// One walk of the archive set's map/ tree: extracts every file under
    /// <paramref name="target"/> (when given) and/or feeds name + bytes into
    /// <paramref name="sha"/> (when given).
    /// </summary>
    private int WalkMapTree(ScsArchive arc, string parent, string entryName, string? target,
        System.Security.Cryptography.IncrementalHash? sha)
    {
        string full = entryName.StartsWith("*")
            ? parent + "/" + entryName[1..]
            : parent + "/" + entryName;
        string? diskPath = target == null ? null : Path.Combine(target, entryName.TrimStart('*'));
        int count = 0;
        if (entryName.StartsWith('*'))
        {
            if (diskPath != null)
                Directory.CreateDirectory(diskPath);
            foreach (var child in arc.ListDirectory(full))
                count += WalkMapTree(arc, full, child, diskPath, sha);
        }
        else
        {
            try
            {
                byte[] bytes = arc.ReadAllBytes(full);
                if (sha != null)
                {
                    sha.AppendData(System.Text.Encoding.UTF8.GetBytes(full));
                    sha.AppendData(BitConverter.GetBytes(bytes.Length));
                    sha.AppendData(bytes);
                }
                if (diskPath != null)
                {
                    File.WriteAllBytes(diskPath, bytes);
                    count++;
                }
            }
            catch (FileNotFoundException)
            {
                // a listing fragment naming a file whose entry is missing
            }
        }
        return count;
    }

    // --------------------------------------------------------------- conversion

    private void ConvertMap(Map map)
    {
        // unit-name -> model base path, from /model/**/*.sii (model_data units)
        var modelUnits = LoadModelUnits();

        var items = map.GetAllItems();
        int skipped = 0;
        foreach (var item in items.Values)
        {
            try
            {
                switch (item)
                {
                    case Model modelItem:
                        AddModelInstance(modelItem, modelUnits);
                        break;
                    case Buildings buildings:
                        AddBuildings(buildings, modelUnits);
                        break;
                    case Road road:
                        AddRoad(road);
                        break;
                    case BusStop busStop:
                        AddStop(busStop);
                        break;
                    case FuelPump fuelPump:
                        MapFuelPumps.Add(EnginePos(fuelPump.Node.Position));
                        break;
                    case Terrain terrain:
                        AddTerrain(terrain);
                        break;
                    case Prefab prefab:
                        skipped++; // prefab interiors need .ppd parsing — phase 2
                        break;
                    default:
                        skipped++;
                        break;
                }
            }
            catch (Exception ex)
            {
                // anything an item throws (a missing model def, a dangling
                // node reference in a dropped sector) skips that item — one
                // bad item must never lose the map
                skipped++;
                Log($"item {item.ItemType} skipped: {ex.Message}");
            }
        }
        _ = skipped;
    }

    /// <summary>
    /// /model/**/*.sii files define model units: the map's Model/Buildings
    /// items reference them by token; the unit names the .pmd to instance.
    /// </summary>
    private Dictionary<string, string> LoadModelUnits()
    {
        var units = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var arc in _archives.Archives)
        {
            foreach (var root in arc.ListDirectory("/"))
            {
                if (!root.StartsWith("*model") && root != "*model")
                    continue;
                WalkModelSii(arc, root[1..], units);
            }
        }
        GameLog.Info($"[scs/map] {units.Count} model units resolved from /model definitions");
        return units;
    }

    private void WalkModelSii(ScsArchive arc, string dir, Dictionary<string, string> units)
    {
        foreach (var entry in arc.ListDirectory(dir))
        {
            if (entry.StartsWith('*'))
            {
                WalkModelSii(arc, $"{dir}/{entry[1..]}", units);
            }
            else if (entry.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    string text = System.Text.Encoding.UTF8.GetString(
                        arc.ReadAllBytes($"{dir}/{entry}"));
                    var sii = TruckLib.Sii.SiiFile.Load(text);
                    foreach (var unit in sii.Units)
                    {
                        if (!unit.Attributes.TryGetValue("model", out dynamic? modelPath))
                            continue;
                        string path = modelPath?.ToString() ?? "";
                        if (path.EndsWith(".pmd", StringComparison.OrdinalIgnoreCase))
                        {
                            // unit names are ".directory.name"; map items
                            // reference the SHORT name (tokens cannot contain
                            // dots) — register both, short wins collisions
                            string full = unit.Name.TrimStart('.');
                            units[full] = path[..^4];
                            int lastDot = full.LastIndexOf('.');
                            if (lastDot >= 0)
                                units[full[(lastDot + 1)..]] = path[..^4];
                        }
                    }
                }
                catch (Exception ex) when (ex is FormatException or FileNotFoundException)
                {
                    // an unparseable definition file only loses its own models
                    Log($"model definition '{dir}/{entry}' unreadable: {ex.Message}");
                }
            }
        }
    }

    private void AddModelInstance(Model item, Dictionary<string, string> modelUnits)
    {
        string unit = item.Name.String;
        if (!modelUnits.TryGetValue(unit, out string? basePath))
        {
            Log($"model unit '{unit}' has no definition in /model — item skipped");
            return;
        }
        var instance = new WorldInstance
        {
            Model = basePath,
            Name = unit,
            Transform = ToEngineTransform(item.Node.Position, item.Node.Rotation,
                new System.Numerics.Vector3(item.Scale.X, item.Scale.Y, item.Scale.Z)),
            Colliders = _models.CollisionCircles(basePath),
            Region = RegionOf(item.Node.Position),
        };
        Instances.Add(instance);
    }

    private void AddBuildings(Buildings item, Dictionary<string, string> modelUnits)
    {
        string unit = item.Name.String;
        if (!modelUnits.TryGetValue(unit, out string? basePath))
        {
            Log($"building unit '{unit}' has no definition in /model — item skipped");
            return;
        }
        // Buildings items are polyline rows of the same model along the segment
        var a = item.Node.Position;
        var b = item.ForwardNode.Position;
        float length = System.Numerics.Vector3.Distance(a, b);
        int count = Math.Max(1, (int)MathF.Round(length / MathF.Max(item.Stretch, 1f)));
        for (int i = 0; i < count; i++)
        {
            float t = count == 1 ? 0f : i / (float)(count - 1);
            var pos = System.Numerics.Vector3.Lerp(a, b, t);
            var instance = new WorldInstance
            {
                Model = basePath,
                Name = unit,
                Transform = ToEngineTransform(pos, item.Node.Rotation,
                    System.Numerics.Vector3.One),
                Colliders = _models.CollisionCircles(basePath),
                Region = RegionOf(pos),
                Solid = item.Collision,
            };
            Instances.Add(instance);
        }
    }

    private void AddRoad(Road road)
    {
        var a = road.Node.Position;
        var b = road.ForwardNode.Position;
        var engineA = EnginePos(a);
        var engineB = EnginePos(b);
        // lane width total: the template's width is not always resolvable;
        // 2 lanes + shoulders is the honest default the traffic simulator uses
        const float defaultWidth = 7.5f;
        RoadSegments.Add((engineA, engineB, defaultWidth));

        // road samples for the traffic network: one per ~25 m plus the ends
        float length = System.Numerics.Vector3.Distance(a, b);
        int samples = Math.Max(1, (int)(length / 25f));
        for (int i = 0; i <= samples; i++)
        {
            var p = System.Numerics.Vector3.Lerp(a, b, samples == 0 ? 0f : i / (float)samples);
            Vector3 engine = EnginePos(p);
            // heading in ENGINE space: mirrored X flips the yaw's sign
            float dx = -(b.X - a.X);
            float dz = b.Z - a.Z;
            float yaw = MathF.Atan2(dx, dz);
            RoadSamples.Add((engine.X, engine.Z, yaw));
        }
    }

    private void AddStop(BusStop stop)
    {
        // PrefabSlaveItem.Node positions the stop pole; the parent prefab's
        // name is the best display name available
        MapStops.Add(("Bus stop", EnginePos(stop.Node.Position)));
    }

    private void AddTerrain(Terrain terrain)
    {
        // Terrain vertices per side quad grid; sampled into the sparse height
        // grid the ground-height query interpolates over
        CollectSide(terrain.Left);
        CollectSide(terrain.Right);

        void CollectSide(TerrainSide? side)
        {
            if (side?.Terrain?.QuadData is not { } quadData)
                return;
            for (int i = 0; i < quadData.Offsets.Count; i++)
            {
                var off = quadData.Offsets[i].Data;
                var world = terrain.Node.Position + new System.Numerics.Vector3(off.X, off.Y, off.Z);
                Vector3 engine = EnginePos(world);
                HeightSamples.Add((engine.X, engine.Y, engine.Z));
            }
        }
    }

    // ------------------------------------------------------------- coordinates

    /// <summary>SCS LH position -> engine RH position (X mirrored).</summary>
    public static Vector3 EnginePos(System.Numerics.Vector3 p) =>
        new(-p.X, p.Y, p.Z);

    /// <summary>
    /// SCS node transform (position + quaternion rotation, LH) -> engine
    /// Transform3D: mirror X, conjugate the rotation (the same convention the
    /// old .bspk loader established for Unity content).
    /// </summary>
    public static Transform3D ToEngineTransform(System.Numerics.Vector3 pos,
        System.Numerics.Quaternion rot, System.Numerics.Vector3 scale)
    {
        var q = new Quaternion(rot.X, -rot.Y, -rot.Z, rot.W);
        var basis = new Basis(q);
        basis = basis.Scaled(new Vector3(scale.X, scale.Y, scale.Z));
        return new Transform3D(basis, EnginePos(pos));
    }

    public static Vector2I RegionOf(System.Numerics.Vector3 pos) =>
        new((int)MathF.Floor(-pos.X / RegionSize), (int)MathF.Floor(pos.Z / RegionSize));
}
