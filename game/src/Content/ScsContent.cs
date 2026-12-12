using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Content;

/// <summary>
/// <see cref="ContentSource"/> over a directory of SCS mod archives (.scs)
/// plus the optional gameplay.json sidecar — the direct BSN ETS2 1.48 mod
/// loading path. ZIP archives (the map) and HashFS archives (the split
/// ASSETS packs) are opened into one union index; the map is loaded when
/// present and rejected with an actionable reason when its format version
/// is not 898.
///
/// The bus comes from the vehicle definition chain when the mod provides
/// it (def/vehicle/truck/&lt;name&gt; accessory units reference the models),
/// or from the sidecar's explicit model list — the Laksana Legacy SR2 XDD
/// ("man.sr2xhd") ships its geometry across several ASSETS archives, so the
/// sidecar lists the model base paths that exist in the installed set.
/// </summary>
public sealed partial class ScsContent : GodotObject, ContentSource
{
    private ScsArchiveSet _archives = new();
    private ScsCache _cache = new("");
    private ModelConverter _models = null!;
    private MaterialConverter _materials = null!;
    private ScsMapLoader _map = null!;
    private readonly GameplaySidecar _sidecar = new();

    private string _lastError = "";
    private string _sourcePath = "";
    private string _busName = "no bus";

    private List<ScsMapLoader.WorldInstance> _instances = new();
    private readonly Dictionary<float, List<(float X, float Y, float Z)>> _heightGrid = new();
    private float _heightCell = 8f;

    private List<(string Mesh, string Material)> _trafficVehicles = new();
    private List<(string Name, Vector3 Pos, float Radius)> _stops = new();
    private List<Vector3> _fuelStations = new();
    private Vector3 _spawnPos = new(2.25f, 0f, 30f);
    private float _spawnYaw = Mathf.Pi;

    private List<(string Mesh, Transform3D Transform)> _busParts = new();
    private List<(Vector3 Pos, float Radius, bool Steered)> _busWheels = new();
    private float _busLength = 12f;
    private float _busWidth = 2.5f;
    private float _busHeight = 3.2f;
    private float _busMaxSpeedKmh = 90f;

    private AudioStream? _horn;
    private AudioStream? _engineSound;

    private bool _hasScene;
    private bool _hasBus;

    // ------------------------------------------------------------------ public

    public static string LoadFromDirectory(string dir)
    {
        var content = new ScsContent();
        return content.OpenDir(dir) ? "" : content._lastError;
    }

    /// <summary>Loads every .scs in the directory plus the sidecar. Not a Godot
    /// constructor: GDScript instantiates via preload("…ScsContent.cs").new()
    /// and calls <see cref="OpenDir"/>.</summary>
    public bool OpenDir(string dir)
    {
        _lastError = "";
        try
        {
            if (!Directory.Exists(dir))
            {
                return Reject($"no such content directory: {dir}");
            }
            var scsFiles = new List<string>(Directory.GetFiles(dir, "*.scs"));
            if (scsFiles.Count == 0)
            {
                return Reject($"'{dir}' contains no .scs archives — a content directory " +
                    "needs the mod's .scs files (map, models, definitions, assets)");
            }
            _sourcePath = dir;
            CloseArchives();
            _archives.AddDirectory(dir);

            _cache = new ScsCache(_archives.ModHash());
            _materials = new MaterialConverter(_archives, _cache);
            _models = new ModelConverter(_archives, _materials, _cache);

            if (!_sidecar.Load(dir))
                return Reject(_sidecar.LastError);

            _map = new ScsMapLoader(_archives, _models);
            bool mapOk = _map.Load(_sidecar.MapName);
            if (!mapOk)
            {
                GameLog.Error($"[scs] {_map.LastError}");
                _lastError = _map.LastError;
                // a missing/unreadable map is not a hard reject: the world
                // builder checks HasScene() and the UI shows the reason
                _hasScene = false;
            }
            else
            {
                _hasScene = true;
                _instances = _map.Instances;
                BuildHeightGrid();
            }

            ResolveStops();
            ResolveTraffic();
            ResolveBus();
            ResolveAudio();
            GameLog.Info($"[scs] content set '{dir}': {_archives.Archives.Count} archives, " +
                $"{_instances.Count} instances, bus: {(HasBus() ? _busName : "none")}, " +
                $"map: {(HasScene() ? _map.MapName : "none")}");
            return true;
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException
            or UnauthorizedAccessException)
        {
            return Reject($"the content directory could not be read: {ex.Message}");
        }
    }

    /// <summary>Releases the open .scs archive handles — the loader calls
    /// this when a new set takes over, and a rejected load calls it so a
    /// retry of the same directory is not blocked by its own half-open
    /// set. Without it the streams stay open until the GC finalizers run,
    /// which reads on Windows as "the file is being used by another
    /// process" even though nobody else touches the files.</summary>
    public void CloseArchives()
    {
        _archives.Dispose();
        _archives = new ScsArchiveSet();
    }

    private bool Reject(string reason)
    {
        _lastError = reason;
        GameLog.Error($"[scs] rejected - {reason}");
        // a rejected set must not keep its .scs handles open
        CloseArchives();
        return false;
    }

    // --------------------------------------------------------------- resolvers

    private void BuildHeightGrid()
    {
        _heightGrid.Clear();
        foreach (var (x, y, z) in _map.HeightSamples)
        {
            float cx = Mathf.Floor(x / _heightCell);
            float cz = Mathf.Floor(z / _heightCell);
            if (!_heightGrid.TryGetValue(cx * 100003f + cz, out var list))
            {
                list = new List<(float, float, float)>();
                _heightGrid[cx * 100003f + cz] = list;
            }
            list.Add((x, y, z));
        }
        if (_map.HeightSamples.Count > 0)
            GameLog.Info($"[scs] ground grid: {_map.HeightSamples.Count} samples " +
                $"across {_heightGrid.Count} cells ({_heightCell} m)");
    }

    private void ResolveStops()
    {
        _stops.Clear();
        // sidecar stops win; the map's own bus stops fill the gaps
        foreach (var stop in _sidecar.Stops)
        {
            _stops.Add((stop.Name, Mirror(stop.Pos), stop.Radius));
        }
        if (_stops.Count == 0)
        {
            foreach (var (name, pos) in _map.MapStops)
                _stops.Add((name, pos, 9.5f));
        }
        _fuelStations.Clear();
        // sidecar stations first, then the map's own fuel pumps (deduped by
        // proximity — a sidecar entry on a map pump is the same station)
        foreach (var station in _sidecar.FuelStations)
            _fuelStations.Add(Mirror(station.Pos));
        foreach (var pump in _map.MapFuelPumps)
        {
            bool duplicate = false;
            foreach (var existing in _fuelStations)
                if ((existing - pump).LengthSquared() < 4f)
                    duplicate = true;
            if (!duplicate)
                _fuelStations.Add(pump);
        }

        if (_sidecar.SpawnPos.Length == 3)
        {
            _spawnPos = Mirror(_sidecar.SpawnPos);
            if (!float.IsNaN(_sidecar.SpawnYaw))
                _spawnYaw = _sidecar.SpawnYaw;
        }
        else if (_map.MapStops.Count > 0)
        {
            // spawn near the first map stop, facing it — better than the void
            Vector3 first = _map.MapStops[0].Pos;
            _spawnPos = first + new Vector3(0f, 0f, 20f);
            _spawnYaw = Mathf.Pi;
        }
    }

    /// <summary>Source-space (SCS, left-handed) position -> engine space.</summary>
    private static Vector3 Mirror(float[] p) => new(-p[0], p[1], p[2]);

    private void ResolveTraffic()
    {
        _trafficVehicles.Clear();
        // AI traffic from def/vehicle/truck/*_traffic.sii (traffic_vehicle
        // units name a model + material list); bounded to keep the sim light
        const int maxVehicles = 6;
        foreach (var arc in _archives.Archives)
        {
            foreach (var entry in arc.ListDirectory("def/vehicle/truck"))
            {
                if (_trafficVehicles.Count >= maxVehicles)
                    return;
                if (entry.EndsWith("_traffic.sii", StringComparison.OrdinalIgnoreCase))
                    TryAddTrafficVehicle($"def/vehicle/truck/{entry}");
                else if (entry.EndsWith(".scs", StringComparison.OrdinalIgnoreCase))
                    continue;
            }
            foreach (var entry in arc.ListDirectory("def/vehicle/ai"))
            {
                if (_trafficVehicles.Count >= maxVehicles)
                    return;
                if (entry.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
                    TryAddTrafficVehicle($"def/vehicle/ai/{entry}");
            }
        }
        GameLog.Info($"[scs] {_trafficVehicles.Count} traffic vehicle models resolved");
    }

    private void TryAddTrafficVehicle(string defPath)
    {
        try
        {
            string text = System.Text.Encoding.UTF8.GetString(_archives.ReadAllBytes(defPath));
            var sii = TruckLib.Sii.SiiFile.Load(text);
            foreach (var unit in sii.Units)
            {
                if (!unit.Class.Contains("traffic_vehicle", StringComparison.Ordinal))
                    continue;
                if (!unit.Attributes.TryGetValue("model", out dynamic? model))
                    continue;
                string path = model?.ToString() ?? "";
                if (path.EndsWith(".pmd", StringComparison.OrdinalIgnoreCase))
                {
                    _trafficVehicles.Add((path[..^4], ""));
                    return;
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException)
        {
            // one unreadable traffic def never blocks the set
        }
    }

    private void ResolveBus()
    {
        _busParts.Clear();
        _busWheels.Clear();
        _busName = "no bus";
        _hasBus = false;

        var spec = _sidecar.Vehicle;
        List<string> models = new(spec.Models);
        models.AddRange(spec.InteriorModels);

        // the def chain: def/vehicle/truck/<name> accessory units name the
        // .pmd files (ext_model / model attributes) and wheel placements
        if (spec.DefName.Length > 0)
        {
            var defModels = ResolveVehicleDef(spec.DefName);
            GameLog.Info($"[scs] vehicle def '{spec.DefName}': {defModels.models.Count} models, " +
                $"{defModels.wheels.Count} wheels from the def chain");
            models.InsertRange(0, defModels.models);
            if (defModels.wheels.Count > 0)
                _busWheels = defModels.wheels;
        }
        if (spec.Wheels.Count > 0)
            _busWheels = ConvertSidecarWheels(spec.Wheels);

        foreach (string basePath in models)
        {
            var size = _models.ModelSize(basePath);
            if (size != Vector3.Zero)
            {
                _busLength = Mathf.Max(size.Z, 4f);
                _busWidth = Mathf.Max(size.X, 1.5f);
                _busHeight = Mathf.Max(size.Y, 1.5f);
            }
            _busParts.Add((basePath, Transform3D.Identity));
        }

        if (_busParts.Count > 0)
        {
            _hasBus = true;
            _busName = spec.DefName.Length > 0 ? spec.DefName : Path.GetFileName(models[0]);
            _busMaxSpeedKmh = spec.MaxSpeedKmh;
        }
        else
        {
            // the required bus model(s) are missing: ONE clear, actionable
            // error (AGENTS.md: the player must know what to install)
            var wanted = models.Count > 0
                ? string.Join(", ", models)
                : $"def/vehicle/truck/{spec.DefName}";
            GameLog.Error(
                $"[scs] the player bus could not be loaded — none of its models ({wanted}) " +
                "are in the loaded archives. Install the complete mod set (the ASSETS " +
                "archives that contain vehicle/truck/...) and try again. The engine will " +
                "still drive with the fallback bus body.");
            _busName = "fallback body";
            _hasBus = true; // the fallback box body IS drivable
        }
    }

    private (List<string> models, List<(Vector3, float, bool)> wheels) ResolveVehicleDef(
        string defName)
    {
        var models = new List<string>();
        var wheels = new List<(Vector3, float, bool)>();
        string dir = $"def/vehicle/truck/{defName}";
        void Walk(string d)
        {
            foreach (var entry in _archives.ListDirectory(d))
            {
                if (entry.StartsWith('*'))
                    Walk($"{d}/{entry[1..]}");
                else if (entry.EndsWith(".sii", StringComparison.OrdinalIgnoreCase))
                    ParseVehicleSii($"{d}/{entry}", models, wheels);
            }
        }
        Walk(dir);
        return (models, wheels);
    }

    private void ParseVehicleSii(string path, List<string> models,
        List<(Vector3, float, bool)> wheels)
    {
        try
        {
            string text = System.Text.Encoding.UTF8.GetString(_archives.ReadAllBytes(path));
            var sii = TruckLib.Sii.SiiFile.Load(text);
            foreach (var unit in sii.Units)
            {
                // accessory units carry the geometry references
                if (!unit.Class.Contains("accessory", StringComparison.Ordinal))
                    continue;
                foreach (var kv in unit.Attributes)
                {
                    string key = kv.Key;
                    if (key != "ext_model" && key != "model")
                        continue;
                    string modelPath = kv.Value?.ToString() ?? "";
                    if (modelPath.EndsWith(".pmd", StringComparison.OrdinalIgnoreCase)
                        && !models.Contains(modelPath[..^4]))
                        models.Add(modelPath[..^4]);
                }
                // wheels: vehicle_wheel_accessory units carry "offset" — the
                // game's own defs use the axle INDEX (an int), other defs a
                // float3 position tuple (the SII parser types tuples as
                // arrays). Only a 3-number offset places a wheel, and no
                // offset form may throw: an escaping exception would take
                // the whole content load down with it.
                if (unit.Class.Contains("wheel", StringComparison.Ordinal)
                    && unit.Attributes.TryGetValue("offset", out dynamic? offset))
                {
                    object? boxed = offset;
                    if (boxed is System.Collections.IEnumerable seq and not string)
                    {
                        var xyz = new float[3];
                        int n = 0;
                        foreach (var item in seq)
                        {
                            if (n == 3)
                                break;
                            xyz[n++] = Convert.ToSingle(item,
                                System.Globalization.CultureInfo.InvariantCulture);
                        }
                        if (n == 3)
                        {
                            bool front = wheels.Count is 0 or 1;
                            wheels.Add((new Vector3(-xyz[0], xyz[1], xyz[2]), 0.55f, front));
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is FormatException or FileNotFoundException)
        {
            GameLog.Warn($"[scs] vehicle def '{path}' unreadable: {ex.Message}");
        }
    }

    private List<(Vector3, float, bool)> ConvertSidecarWheels(
        List<GameplaySidecar.WheelSpec> specs)
    {
        var wheels = new List<(Vector3, float, bool)>();
        foreach (var w in specs)
            wheels.Add((Mirror(w.Pos), Mathf.Max(w.Radius, 0.1f), w.Steered));
        return wheels;
    }

    private void ResolveAudio()
    {
        _horn = null;
        _engineSound = null;
        // sounds ship as .ogg inside the archives; Godot loads OGG streams
        // directly. Well-known truck sound locations, then any horn/engine hit.
        string[] candidates =
        {
            "sound/truck/horn.ogg",
            "sound/horn.ogg",
            "sound/truck/engine.ogg",
        };
        foreach (string path in candidates)
        {
            if (!_archives.FileExists(path))
                continue;
            try
            {
                var stream = AudioStreamOggVorbis.LoadFromFile(
                    ProjectSettings.GlobalizePath(CacheSound(path)));
                if (path.Contains("horn"))
                    _horn = stream;
                else
                    _engineSound = stream;
            }
            catch (Exception)
            {
                // an unreadable sound file is not a crash
            }
        }
    }

    private string CacheSound(string path)
    {
        // AudioStreamOggVorbis.LoadFromFile takes a FILE path; stage the
        // archive entry in the cache dir (tiny)
        string target = Path.Combine(_cache is not null && _cache.Enabled
            ? ProjectSettings.GlobalizePath("user://cache/sounds")
            : System.IO.Path.GetTempPath(), path.Replace('/', '_'));
        if (!File.Exists(target))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.WriteAllBytes(target, _archives.ReadAllBytes(path));
        }
        return target;
    }

    // ------------------------------------------------------ ContentSource impl

    public string LastError() => _lastError;
    public string SourcePath() => _sourcePath;
    public bool HasScene() => _hasScene;
    public bool HasBus() => _hasBus;
    public bool CanDrive() => _hasScene && _hasBus;
    public string MapName() => _map != null && _hasScene ? _map.MapName : "no map";
    public string BusName() => _busName;

    public Godot.Collections.Array GetSkyColor()
    {
        var arr = new Godot.Collections.Array();
        if (_sidecar.SkyColor.Length == 3)
        {
            arr.Add(_sidecar.SkyColor[0]);
            arr.Add(_sidecar.SkyColor[1]);
            arr.Add(_sidecar.SkyColor[2]);
        }
        return arr;
    }

    public Godot.Collections.Array GetAmbientColor()
    {
        var arr = new Godot.Collections.Array();
        if (_sidecar.AmbientColor.Length == 3)
        {
            arr.Add(_sidecar.AmbientColor[0]);
            arr.Add(_sidecar.AmbientColor[1]);
            arr.Add(_sidecar.AmbientColor[2]);
        }
        return arr;
    }

    public Godot.Collections.Array GetStaticInstances()
    {
        var arr = new Godot.Collections.Array();
        foreach (var inst in _instances)
        {
            var d = new Godot.Collections.Dictionary
            {
                ["mesh"] = inst.Model,
                ["material"] = "",
                ["transform"] = inst.Transform,
                ["solid"] = inst.Solid,
                ["name"] = inst.Name,
                ["region"] = inst.Region,
            };
            var circles = new Godot.Collections.Array();
            foreach (var (center, radius) in inst.Colliders)
            {
                circles.Add(center);
                circles.Add(new Vector2(radius, 0f));
            }
            d["colliders"] = circles;
            arr.Add(d);
        }
        // road ribbons: the map loader's segments become flat quads the
        // traffic/stop logic can rely on; generated meshes keyed per segment
        int roadIndex = 0;
        foreach (var (a, b, width) in _map.RoadSegments)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["mesh"] = $"road://{roadIndex++}",
                ["material"] = "engine:asphalt",
                ["transform"] = Transform3D.Identity,
                ["solid"] = false,
                ["name"] = "road",
                ["region"] = new Vector2I(
                    (int)Mathf.Floor(a.X / ScsMapLoader.RegionSize),
                    (int)Mathf.Floor(a.Z / ScsMapLoader.RegionSize)),
                ["road_a"] = a,
                ["road_b"] = b,
                ["road_width"] = width,
                ["colliders"] = new Godot.Collections.Array(),
            });
        }
        return arr;
    }

    public Godot.Collections.Array GetRoadNetwork()
    {
        var arr = new Godot.Collections.Array();
        foreach (var (x, z, yaw) in _map.RoadSamples)
            arr.Add(new Vector3(x, z, yaw));
        return arr;
    }

    public Godot.Collections.Array GetStops()
    {
        var arr = new Godot.Collections.Array();
        foreach (var (name, pos, radius) in _stops)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["name"] = name,
                ["pos"] = pos,
                ["radius"] = radius,
            });
        }
        return arr;
    }

    public Godot.Collections.Array GetFuelStations()
    {
        var arr = new Godot.Collections.Array();
        foreach (var p in _fuelStations)
            arr.Add(p);
        return arr;
    }

    public Godot.Collections.Array GetTrafficVehicles()
    {
        var arr = new Godot.Collections.Array();
        foreach (var (mesh, material) in _trafficVehicles)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["mesh"] = mesh,
                ["material"] = material,
            });
        }
        return arr;
    }

    public Godot.Collections.Dictionary GetSpawn()
    {
        return new Godot.Collections.Dictionary
        {
            ["pos"] = _spawnPos,
            ["yaw"] = _spawnYaw,
        };
    }

    public float GroundHeight(float x, float z)
    {
        if (_heightGrid.Count == 0)
            return 0f;
        float cx = Mathf.Floor(x / _heightCell);
        float cz = Mathf.Floor(z / _heightCell);
        float best = float.NaN;
        float bestDist = float.MaxValue;
        for (int dx = -1; dx <= 1; dx++)
        {
            for (int dz = -1; dz <= 1; dz++)
            {
                if (!_heightGrid.TryGetValue((cx + dx) * 100003f + (cz + dz), out var list))
                    continue;
                foreach (var (sx, sy, sz) in list)
                {
                    float dist = (sx - x) * (sx - x) + (sz - z) * (sz - z);
                    if (dist < bestDist)
                    {
                        bestDist = dist;
                        best = sy;
                    }
                }
            }
        }
        return float.IsNaN(best) ? 0f : best;
    }

    public Godot.Collections.Dictionary GetBusDef()
    {
        return new Godot.Collections.Dictionary
        {
            ["length"] = _busLength,
            ["width"] = _busWidth,
            ["height"] = _busHeight,
            ["max_speed_kmh"] = _busMaxSpeedKmh,
        };
    }

    public Godot.Collections.Array GetBusParts()
    {
        var arr = new Godot.Collections.Array();
        foreach (var (mesh, transform) in _busParts)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["mesh"] = mesh,
                ["material"] = "",
                ["transform"] = transform,
            });
        }
        return arr;
    }

    public Godot.Collections.Array GetBusWheels()
    {
        var arr = new Godot.Collections.Array();
        foreach (var (pos, radius, steered) in _busWheels)
        {
            arr.Add(new Godot.Collections.Dictionary
            {
                ["pos"] = pos,
                ["radius"] = radius,
                ["steered"] = steered,
            });
        }
        return arr;
    }

    public ArrayMesh? GetMesh(string key)
    {
        if (key.StartsWith("road://"))
            return RoadMesh(key);
        return _models.GetMesh(key);
    }

    public Material? GetMaterial(string key)
    {
        if (key == "engine:asphalt")
            return AsphaltMaterial();
        return _materials.GetMaterial(key);
    }

    private readonly Dictionary<string, ArrayMesh> _roadMeshes = new();
    private StandardMaterial3D? _asphalt;

    private ArrayMesh RoadMesh(string key)
    {
        if (_roadMeshes.TryGetValue(key, out var cached))
            return cached;
        int index = int.Parse(key["road://".Length..]);
        var (a, b, width) = _map.RoadSegments[index];
        var mesh = new ArrayMesh();
        var dir = (b - a).Normalized();
        var side = new Vector3(-dir.Z, 0f, dir.X) * (width * 0.5f);
        var up = new Vector3(0f, 0.04f, 0f);
        var verts = new[]
        {
            a - side + up, a + side + up, b + side + up, b - side + up,
        };
        var indices = new[] { 0, 2, 1, 0, 3, 2 };
        var arrays = new Godot.Collections.Array();
        arrays.Resize((int)Mesh.ArrayType.Max);
        arrays[(int)Mesh.ArrayType.Vertex] = verts;
        arrays[(int)Mesh.ArrayType.Index] = indices;
        mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);
        _roadMeshes[key] = mesh;
        return mesh;
    }

    private StandardMaterial3D AsphaltMaterial()
    {
        if (_asphalt != null)
            return _asphalt;
        _asphalt = new StandardMaterial3D
        {
            AlbedoColor = new Color(0.16f, 0.16f, 0.17f),
            Roughness = 0.95f,
        };
        return _asphalt;
    }

    public AudioStream? GetHorn() => _horn;
    public AudioStream? GetEngineSound() => _engineSound;

    public Godot.Collections.Dictionary GetStats()
    {
        return new Godot.Collections.Dictionary
        {
            ["objects"] = _instances.Count,
            ["roads"] = _map.RoadSamples.Count,
            ["stops"] = _stops.Count,
            ["fuel"] = _fuelStations.Count,
        };
    }

    public Godot.Collections.Dictionary GetGameplay()
    {
        var dict = new Godot.Collections.Dictionary();
        foreach (var (key, value) in _sidecar.Economy)
            dict[key] = value;
        if (_sidecar.CurrencySymbol.Length > 0)
            dict["currency_symbol"] = _sidecar.CurrencySymbol;
        return dict;
    }
}
