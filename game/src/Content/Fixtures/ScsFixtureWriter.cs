using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

using SVector3 = System.Numerics.Vector3;
using SVector2 = System.Numerics.Vector2;

using Godot;
using TobjType = TruckLib.Model.TobjType;
using TruckLib.ScsMap;
using TlModel = TruckLib.Model.Model;
using TlVertex = TruckLib.Model.Vertex;
using TlTriangle = TruckLib.Model.Triangle;
using TlPart = TruckLib.Model.Part;
using TlPiece = TruckLib.Model.Piece;
using TlTobj = TruckLib.Model.Tobj;
using TlAxisAlignedBox = TruckLib.Model.AxisAlignedBox;

namespace BusSimulator.Content.Fixtures;

/// <summary>
/// Builds the synthetic SCS content fixtures the test suite runs against —
/// the .scs twin of the old synthetic .bspk: a complete, valid, drivable
/// content set (map v898 with roads, buildings and terrain; a bus with a
/// def chain, wheels and BC1 liveries; a traffic car; a gameplay.json
/// sidecar) written entirely in code. CI needs no copyrighted assets.
///
/// The same writer produces the rejection fixtures: "badversion" (a map
/// saved for another format version) and "missingmodel" (a vehicle model
/// that is not in any archive). The ASSETS archive ALWAYS carries the
/// real-world quirks the loader must survive: duplicate hashes and
/// directory listings split across entries.
/// </summary>
public sealed partial class ScsFixtureWriter : GodotObject
{
    // ------------------------------------------------------------- public API

    /// <summary>Writes a fixture content set into dir; returns "" or an error.</summary>
    public string WriteFixture(string dir, string variant)
    {
        try
        {
            Directory.CreateDirectory(dir);
            string mapDir = Path.Combine(dir, "MAP.scs");
            string assetsPath = Path.Combine(dir, "ASSETS.scs");

            File.WriteAllBytes(assetsPath, BuildAssetsArchive(variant));
            File.WriteAllBytes(mapDir, BuildMapArchive(variant));
            File.WriteAllText(Path.Combine(dir, "gameplay.json"),
                BuildGameplayJson(variant));
            return "";
        }
        catch (Exception ex)
        {
            return ex.Message;
        }
    }

    /// <summary>Decodes a DDS through the engine decoder — used by the loader
    /// tests to assert exact pixel values on fixture textures.</summary>
    public Godot.Image DecodeDds(byte[] dds) => DdsDecoder.Decode(dds);

    /// <summary>Reads one raw byte[] out of an archive (test helper).</summary>
    public byte[] ReadEntry(string archivePath, string entryPath)
    {
        using var arc = ScsArchive.Open(archivePath);
        return arc.ReadAllBytes(entryPath);
    }

    /// <summary>Parses a .mat and reports its attribute keys/values (test helper).</summary>
    public Godot.Collections.Dictionary ParseMat(string text)
    {
        var outDict = new Godot.Collections.Dictionary();
        var mat = TruckLib.Sii.MatFile.Load(text);
        outDict["effect"] = mat.Effect;
        foreach (var kv in mat.Attributes)
            outDict[kv.Key] = kv.Value?.ToString() ?? "<null>";
        return outDict;
    }

    /// <summary>Parses a SII string and reports its units (test helper).</summary>
    public Godot.Collections.Array ParseSii(string text)
    {
        var arr = new Godot.Collections.Array();
        var sii = TruckLib.Sii.SiiFile.Load(text);
        foreach (var unit in sii.Units)
        {
            var d = new Godot.Collections.Dictionary
            {
                ["class"] = unit.Class,
                ["name"] = unit.Name,
                ["attr_count"] = unit.Attributes.Count,
            };
            if (unit.Attributes.ContainsKey("model"))
                d["model"] = unit.Attributes["model"].ToString();
            arr.Add(d);
        }
        return arr;
    }

    /// <summary>Lists a directory of an archive (test helper).</summary>
    public Godot.Collections.Array ListEntry(string archivePath, string path)
    {
        using var arc = ScsArchive.Open(archivePath);
        var arr = new Godot.Collections.Array();
        foreach (var entry in arc.ListDirectory(path))
            arr.Add(entry);
        return arr;
    }

    // ------------------------------------------------------------------ models

    private static void FinishModel(TlModel model)
    {
        var bb = new TlAxisAlignedBox
        {
            Start = new SVector3(float.MaxValue),
            End = new SVector3(float.MinValue),
        };
        foreach (var part in model.Parts)
        {
            foreach (var piece in part.Pieces)
            {
                foreach (var v in piece.Vertices)
                {
                    bb.Start = SVector3.Min(bb.Start, v.Position);
                    bb.End = SVector3.Max(bb.End, v.Position);
                }
            }
        }
        foreach (var part in model.Parts)
        {
            foreach (var piece in part.Pieces)
            {
                piece.BoundingBox.Start = bb.Start;
                piece.BoundingBox.End = bb.End;
                piece.BoundingBoxCenter = (bb.Start + bb.End) / 2;
                piece.BoundingBoxDiagonalSize = (bb.End - bb.Start).Length();
            }
        }
        model.BoundingBox = bb;
        model.BoundingBoxCenter = (bb.Start + bb.End) / 2;
        model.BoundingBoxDiagonalSize = (bb.End - bb.Start).Length();
    }

    /// <summary>A box with UVs — the shared body of every fixture model.</summary>
    private static TlModel BoxModel(string name, string materialPath, float sx, float sy,
        float sz, float yOffset = 0f)
    {
        var model = new TlModel(name);
        var part = new TlPart("part");
        var piece = new TlPiece
        {
            Material = 0,
            UseTextureCoordinates = true,
            TextureCoordinateWidth = 1,
        };
        // 8 corners; SCS space (y up)
        SVector3[] c =
        {
            new(-sx / 2, yOffset, -sz / 2), new(sx / 2, yOffset, -sz / 2),
            new(sx / 2, yOffset + sy, -sz / 2), new(-sx / 2, yOffset + sy, -sz / 2),
            new(-sx / 2, yOffset, sz / 2), new(sx / 2, yOffset, sz / 2),
            new(sx / 2, yOffset + sy, sz / 2), new(-sx / 2, yOffset + sy, sz / 2),
        };
        foreach (var p in c)
        {
            piece.Vertices.Add(new TlVertex(p)
            {
                Normal = SVector3.Normalize(p - new SVector3(0, yOffset + sy / 2, 0)),
                TextureCoordinates = new List<SVector2> { new SVector2(p.X, p.Z) },
            });
        }
        // 12 triangles, counter-clockwise seen from outside (SCS convention)
        int[][] faces =
        {
            new[] { 4, 5, 6 }, new[] { 4, 6, 7 }, // front (+z)
            new[] { 1, 0, 3 }, new[] { 1, 3, 2 }, // back
            new[] { 5, 1, 2 }, new[] { 5, 2, 6 }, // right
            new[] { 0, 4, 7 }, new[] { 0, 7, 3 }, // left
            new[] { 7, 6, 2 }, new[] { 7, 2, 3 }, // top
            new[] { 0, 1, 5 }, new[] { 0, 5, 4 }, // bottom
        };
        foreach (var f in faces)
            piece.Triangles.Add(new TlTriangle((ushort)f[0], (ushort)f[1], (ushort)f[2]));
        part.Pieces.Add(piece);
        model.Parts.Add(part);
        model.Looks[0].Materials.Add(materialPath);
        FinishModel(model);
        return model;
    }

    /// <summary>A .pmc collision file: one box locator covering the body.</summary>
    private static byte[] BuildPmc(float sx, float sy, float sz)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write(6u);          // version
        w.Write(1u);          // look count
        w.Write(1u);          // variant count
        w.Write(0u);          // material count
        w.Write(0u);          // piece count
        w.Write(0u);          // look offset
        w.Write(0u);          // variant offset
        w.Write(0u);          // material offset
        w.Write(0u);          // piece offset
        // the variant_def_offset field is the 10th u32 — the locator records
        // start right AFTER it (40), not at the field's own position
        w.Write(40u);

        w.Write(1);           // locator type: box
        w.Write(64);          // data size (pmc_locator_box_t)
        w.Write(0u);          // alias
        w.Write(1f);          // weight
        w.Write(0uL);         // name token
        w.Write(0f); w.Write(0f); w.Write(0f); // position
        w.Write(0f); w.Write(0f); w.Write(0f); w.Write(1f); // rotation quat
        w.Write(sx); w.Write(sy); w.Write(sz); // scale
        w.Write(-1);          // variant terminator
        return ms.ToArray();
    }

    // ---------------------------------------------------------------- archive

    private byte[] BuildAssetsArchive(string variant)
    {
        var writer = new HashFsWriter();
        string tempDir = Path.Combine(Path.GetTempPath(), "bsn-fixture-models",
            Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            // ---- the bus body + interior + mirrors (three parts of one bus)
            SaveModel(writer, tempDir, BoxModel("body",
                "/vehicle/truck/fixture_bus/materials/body.mat", 2.5f, 3.2f, 12f),
                "/vehicle/truck/fixture_bus/body",
                BuildPmc(2.5f, 3.2f, 12f));
            SaveModel(writer, tempDir, BoxModel("int",
                "/vehicle/truck/fixture_bus/materials/int.mat", 2.2f, 2.2f, 6f),
                "/vehicle/truck/fixture_bus/int");
            SaveModel(writer, tempDir, BoxModel("spion",
                "/automat/ff/ff0000000000000f.mat", 0.9f, 0.5f, 0.3f),
                "/vehicle/truck/fixture_bus/spion");

            // ---- buildings, a tree and a big station for the map
            SaveModel(writer, tempDir, BoxModel("building",
                "/model/fixture/materials/wall.mat", 10f, 8f, 10f),
                "/model/fixture/building",
                BuildPmc(10f, 8f, 10f));
            SaveModel(writer, tempDir, BoxModel("tree",
                "/model/fixture/materials/leaf.mat", 2f, 5f, 2f),
                "/model/fixture/tree",
                BuildPmc(2f, 5f, 2f));
            SaveModel(writer, tempDir, BoxModel("station",
                "/model/fixture/materials/wall.mat", 20f, 10f, 20f),
                "/model/fixture/station",
                BuildPmc(20f, 10f, 20f));

            // ---- the AI traffic car
            SaveModel(writer, tempDir, BoxModel("car",
                "/vehicle/ai/fixture_car/car.mat", 1.8f, 1.6f, 4.2f),
                "/vehicle/ai/fixture_car/car");

            // ---- materials + tobj + dds
            AddMat(writer, "/vehicle/truck/fixture_bus/materials/body.mat",
                "eut2.truckpaint", "/vehicle/truck/fixture_bus/textures/livery.tobj",
                "0.5, 0.1, 0.1");
            AddMat(writer, "/vehicle/truck/fixture_bus/materials/int.mat",
                "eut2.dif.spec", "/vehicle/truck/fixture_bus/textures/int.tobj", "0.9, 0.9, 0.9");
            AddMat(writer, "/model/fixture/materials/wall.mat",
                "eut2.dif.spec", "/model/fixture/materials/wall.tobj", "1.0, 1.0, 1.0");
            AddMat(writer, "/model/fixture/materials/leaf.mat",
                "eut2.dif.spec", "/model/fixture/materials/leaf.tobj", "0.1, 0.6, 0.1");
            AddMat(writer, "/vehicle/ai/fixture_car/car.mat",
                "eut2.dif.spec", "/vehicle/ai/fixture_car/car.tobj", "0.2, 0.2, 0.8");
            AddTobj(writer, "/vehicle/truck/fixture_bus/textures/livery.tobj",
                "/vehicle/truck/fixture_bus/textures/livery.dds");
            AddTobj(writer, "/vehicle/truck/fixture_bus/textures/int.tobj",
                "/vehicle/truck/fixture_bus/textures/int.dds");
            AddTobj(writer, "/model/fixture/materials/wall.tobj",
                "/model/fixture/materials/wall.dds");
            AddTobj(writer, "/model/fixture/materials/leaf.tobj",
                "/model/fixture/materials/leaf.dds");
            AddTobj(writer, "/vehicle/ai/fixture_car/car.tobj",
                "/vehicle/ai/fixture_car/car.dds");
            AddDds(writer, "/vehicle/truck/fixture_bus/textures/livery.dds",
                (200, 30, 30), (240, 220, 40));
            AddDds(writer, "/vehicle/truck/fixture_bus/textures/int.dds",
                (40, 40, 48), (200, 200, 210));
            AddDds(writer, "/model/fixture/materials/wall.dds",
                (220, 210, 190), (180, 170, 150));
            AddDds(writer, "/model/fixture/materials/leaf.dds",
                (30, 120, 40), (90, 160, 60));
            AddDds(writer, "/vehicle/ai/fixture_car/car.dds",
                (40, 60, 200), (200, 200, 220));

            // ---- model definitions (map units -> .pmd)
            writer.AddFile("/model/fixture/props.sii", Encoding.UTF8.GetBytes(
                "SiiNunit\n{\n" +
                "model_data : .fixture.building\n{\n\tmodel: \"/model/fixture/building.pmd\"\n}\n" +
                "model_data : .fixture.tree\n{\n\tmodel: \"/model/fixture/tree.pmd\"\n}\n" +
                "model_data : .fixture.station\n{\n\tmodel: \"/model/fixture/station.pmd\"\n}\n" +
                "}\n"));

            // ---- the vehicle def chain (wheel units in BOTH real-world
            // forms: the game's own axle-INDEX offset and a float3 tuple)
            writer.AddFile("/def/vehicle/truck/fixture_bus/data.sii", Encoding.UTF8.GetBytes(
                "SiiNunit\n{\n" +
                "accessory_cabin_data : .fixture_bus.cabin\n{\n\text_model: \"/vehicle/truck/fixture_bus/body.pmd\"\n}\n" +
                "accessory_interior_data : .fixture_bus.interior\n{\n\text_model: \"/vehicle/truck/fixture_bus/int.pmd\"\n}\n" +
                "accessory_mirror_data : .fixture_bus.mirror\n{\n\text_model: \"/vehicle/truck/fixture_bus/spion.pmd\"\n}\n" +
                "vehicle_wheel_accessory : .fixture_bus.w0\n{\n\toffset: 0\n}\n" +
                "vehicle_wheel_accessory : .fixture_bus.w1\n{\n\toffset: (1.1, 0.55, 4.2)\n}\n" +
                "}\n"));

            // ---- an AI traffic vehicle
            writer.AddFile("/def/vehicle/truck/fixture_traffic.sii", Encoding.UTF8.GetBytes(
                "SiiNunit\n{\n" +
                "traffic_vehicle : .fixture_car\n{\n\tmodel: \"/vehicle/ai/fixture_car/car.pmd\"\n}\n" +
                "}\n"));

            if (variant == "missingmodel")
            {
                // gameplay.json will reference this; the entry is absent on purpose
            }
        }
        finally
        {
            Directory.Delete(tempDir, true);
        }

        // the REAL-WORLD QUIRKS: split directory listing fragments + a
        // duplicated file entry (the BSN ASSETS packs ship both)
        writer.AddDirectoryFragment("/", "*model\n*vehicle\n*def");
        writer.AddDirectoryFragment("/model", "*fixture");
        writer.AddDirectoryFragment("/model/fixture", "props.sii");
        writer.AddDirectoryFragment("/vehicle/truck/fixture_bus",
            "body.pmd\nbody.pmg\nbody.pmc\nint.pmd\nint.pmg\nspion.pmd\nspion.pmg");
        writer.AddDirectoryFragment("/vehicle/truck/fixture_bus", "*materials\n*textures");
        writer.AddDirectoryFragment("/vehicle/truck/fixture_bus/materials",
            "body.mat\nint.mat");
        writer.AddDirectoryFragment("/vehicle/truck/fixture_bus/textures",
            "livery.tobj\nlivery.dds\nint.tobj\nint.dds");
        writer.AddDirectoryFragment("/def/vehicle/truck/fixture_bus", "data.sii");
        writer.AddDirectoryFragment("/vehicle/ai", "*fixture_car");
        writer.AddDirectoryFragment("/vehicle/ai/fixture_car",
            "car.pmd\ncar.pmg\ncar.mat\n*textures");
        writer.AddDirectoryFragment("/vehicle", "*truck\n*ai");
        writer.AddDirectoryFragment("/vehicle", "*upgrade");
        writer.AddDirectoryFragment("/vehicle/truck", "*fixture_bus");
        writer.AddDirectoryFragment("/def", "*vehicle");
        writer.AddDirectoryFragment("/def/vehicle", "*truck");
        writer.AddDirectoryFragment("/def/vehicle/truck", "fixture_traffic.sii");
        writer.AddDirectoryFragment("/def/vehicle/truck", "*fixture_bus");
        // duplicate FILE entry: the reader must take the LAST occurrence
        // (asserted by the loader tests) instead of crashing on the open
        writer.AddFile("/dup/probe.bin", Encoding.UTF8.GetBytes("first"));
        writer.AddDuplicateFile("/dup/probe.bin", Encoding.UTF8.GetBytes("last"));
        writer.AddDirectoryFragment("/dup", "probe.bin");

        return writer.ToBytes();
    }

    private static void SaveModel(HashFsWriter writer, string tempDir, TlModel model,
        string basePath, byte[]? pmc = null)
    {
        model.Save(tempDir);
        writer.AddFile(basePath + ".pmd", File.ReadAllBytes(
            Path.Combine(tempDir, model.Name + ".pmd")));
        writer.AddFile(basePath + ".pmg", File.ReadAllBytes(
            Path.Combine(tempDir, model.Name + ".pmg")));
        if (pmc != null)
            writer.AddFile(basePath + ".pmc", pmc);
        File.Delete(Path.Combine(tempDir, model.Name + ".pmd"));
        File.Delete(Path.Combine(tempDir, model.Name + ".pmg"));
    }

    private static void AddMat(HashFsWriter writer, string path, string effect,
        string texture, string diffuse)
    {
        writer.AddFile(path, Encoding.UTF8.GetBytes(
            $"material : \"{effect}\"\n{{\n\ttexture[0] : \"{texture}\"\n" +
            $"\ttexture_name[0] : \"texture_base\"\n\tdiffuse : {{ {diffuse} }}\n" +
            "\tshininess : 80\n}}\n"));
    }

    private static void AddTobj(HashFsWriter writer, string path, string ddsPath)
    {
        var tobj = new TlTobj
        {
            Type = TobjType.Map2D,
            ColorSpace = 1, // srgb
        };
        tobj.TexturePaths.Add(ddsPath);
        string temp = Path.GetTempFileName();
        tobj.Save(temp);
        writer.AddFile(path, File.ReadAllBytes(temp));
        File.Delete(temp);
    }

    private static void AddDds(HashFsWriter writer, string path,
        (byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        writer.AddFile(path, DdsFixtureEncoder.Encode8x8Bc1(a, b), compress: false);
    }

    // -------------------------------------------------------------------- map

    private byte[] BuildMapArchive(string variant)
    {
        string tempRoot = Path.Combine(Path.GetTempPath(), "bsn-fixture-map",
            Guid.NewGuid().ToString("N"));
        string mapDir = Path.Combine(tempRoot, "map");
        Directory.CreateDirectory(mapDir);
        try
        {
            var map = new Map("fixture");
            // a road ring: 4 segments the traffic can steer along
            Road.Add(map, new SVector3(0, 0, 0), new SVector3(0, 0, 150), "twoway");
            Road.Add(map, new SVector3(0, 0, 150), new SVector3(150, 0, 150), "twoway");
            Road.Add(map, new SVector3(150, 0, 150), new SVector3(150, 0, 0), "twoway");
            Road.Add(map, new SVector3(150, 0, 0), new SVector3(0, 0, 0), "twoway");
            Road.Add(map, new SVector3(0, 0, 0), new SVector3(0, 0, -150), "twoway");
            Road.Add(map, new SVector3(0, 0, -150), new SVector3(-150, 0, -150), "twoway");
            Road.Add(map, new SVector3(-150, 0, -150), new SVector3(-150, 0, 0), "twoway");
            Road.Add(map, new SVector3(-150, 0, 0), new SVector3(0, 0, 0), "twoway");

            // static models: buildings around the road + a tree
            Model.Add(map, new SVector3(20, 0, 30), 0f, "building", "default", "default");
            // the second building is scaled 2x: a scaled map item must scale
            // its collision circle with it (the 10x10 box's 7.07 m
            // half-diagonal doubles to ~14.14 m)
            Model.Add(map, new SVector3(40, 0, 80), 0f, "building", "default", "default")
                .Scale = new SVector3(2f, 2f, 2f);
            Model.Add(map, new SVector3(-30, 0, -60), 0f, "building", "default", "default");
            Model.Add(map, new SVector3(10, 0, 60), 0f, "tree", "default", "default");
            Model.Add(map, new SVector3(60, 0, -20), 0f, "tree", "default", "default");
            // a big station 10 m off the road: its 14 m footprint circle
            // reaches the road corridor and must never block the bus
            Model.Add(map, new SVector3(10, 0, 60), 0f, "station", "default", "default");

            if (variant == "remap")
            {
                // the map-update regression fixture: the SAME mbd path with
                // different sectors — a reload must reflect the new content,
                // never a stale extraction
                Model.Add(map, new SVector3(70, 0, 120), 0f, "building", "default", "default");
                Model.Add(map, new SVector3(-60, 0, -90), 0f, "building", "default", "default");
            }

            // terrain along one road (flat — the height grid samples 0)
            Terrain.Add(map, new SVector3(0, 0, 0), new SVector3(0, 0, 150),
                "grass", 20f, 20f);

            map.Save(mapDir);

            string mbd = Path.Combine(mapDir, "fixture.mbd");
            if (variant == "badversion")
            {
                // a map saved by a NEWER game: the loader must reject it with
                // an actionable version message
                byte[] bytes = File.ReadAllBytes(mbd);
                BitConverter.GetBytes(900u).CopyTo(bytes, 0);
                File.WriteAllBytes(mbd, bytes);
            }

            using var zipMs = new MemoryStream();
            using (var zip = new ZipArchive(zipMs, ZipArchiveMode.Create, leaveOpen: true))
            {
                foreach (string file in Directory.GetFiles(mapDir, "*", SearchOption.AllDirectories))
                {
                    string rel = "map/" + Path.GetRelativePath(mapDir, file).Replace('\\', '/');
                    zip.CreateEntryFromFile(file, rel, CompressionLevel.Optimal);
                }
            }
            return zipMs.ToArray();
        }
        finally
        {
            Directory.Delete(tempRoot, true);
        }
    }

    // ---------------------------------------------------------------- sidecar

    private string BuildGameplayJson(string variant)
    {
        string vehicleModels = variant == "missingmodel"
            ? "\"/vehicle/truck/fixture_bus/NOT_PRESENT\""
            : "\"/vehicle/truck/fixture_bus/body\", \"/vehicle/truck/fixture_bus/int\", \"/vehicle/truck/fixture_bus/spion\"";
        return $$"""
        {
          "format": 1,
          "name": "Synthetic SCS Fixture",
          "map": "fixture",
          "vehicle": {
            "name": "fixture_bus",
            "models": [{{vehicleModels}}],
            "wheels": [
              {"pos": [1.1, 0.55, 4.2], "radius": 0.55, "steered": true},
              {"pos": [-1.1, 0.55, 4.2], "radius": 0.55, "steered": true},
              {"pos": [1.1, 0.55, -3.9], "radius": 0.55, "steered": false},
              {"pos": [-1.1, 0.55, -3.9], "radius": 0.55, "steered": false}
            ]
          },
          "spawn": {"pos": [4.0, 0.0, 20.0], "yaw": 3.14159},
          "stops": [
            {"name": "Depot Stop", "pos": [8.0, 0.0, 40.0], "radius": 10.0},
            {"name": "Market Stop", "pos": [8.0, 0.0, 120.0], "radius": 10.0},
            {"name": "North Stop", "pos": [-8.0, 0.0, -120.0], "radius": 10.0}
          ],
          "fuel_stations": [{"name": "Depot Fuel", "pos": [-8.0, 0.0, 30.0]}],
          "economy": {"fare": 4200, "crash_cost": 9000, "start_money": 60000,
                      "board_batch": 5, "fuel_refill_cost": 2500,
                      "currency_symbol": "$", "traffic_count": 8, "traffic_speed_kmh": 40},
          "sky_color": [0.55, 0.72, 0.94], "ambient_color": [1.0, 0.98, 0.92]
        }
        """;
    }
}
