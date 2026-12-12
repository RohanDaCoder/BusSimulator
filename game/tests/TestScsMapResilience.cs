using System;
using System.IO;
using System.Threading.Tasks;
using Godot;
using SVector3 = System.Numerics.Vector3;
using TruckLib.ScsMap;

namespace BusSimulator.Tests;

/// <summary>
/// Map-loading resilience: a sector whose items include a type TruckLib
/// has no serializer for (real BSN mod content carries 0xA3000001) must
/// drop that one sector and still load the rest of the map — never abort
/// the whole load with NotImplementedException (the boot error from the
/// player log this change fixes).
/// </summary>
public sealed partial class TestScsMapResilience : TestCase
{
    /// <summary>The unknown item type value from the player's game log.</summary>
    private const uint UnknownItemType = 0xA3000001;

    public override Task RunAsync()
    {
        string root = Path.Combine(Path.GetTempPath(), "bsn-map-resilience",
            Guid.NewGuid().ToString("N"));
        string mapDir = Path.Combine(root, "map");
        Directory.CreateDirectory(mapDir);
        try
        {
            var map = new Map("resil");
            Road.Add(map, new SVector3(0, 0, 0), new SVector3(0, 0, 150), "twoway");
            // a road one sector over (sectors are 4000 m): its sector
            // survives the drop
            Road.Add(map, new SVector3(5000, 0, 5000), new SVector3(5000, 0, 5150),
                "twoway");
            map.Save(mapDir);
            string mbd = Path.Combine(mapDir, "resil.mbd");

            string[] sectors = Directory.GetFiles(mapDir, "*.base",
                SearchOption.AllDirectories);
            Check("fixture map spans 2+ sectors", sectors.Length >= 2);
            CorruptFirstItem(sectors[0]);

            var loaded = Map.Open(mbd);
            Check("map loads with the unreadable sector dropped",
                loaded.DroppedSectors.Count == 1);
            Check("the clean sector still loads its items",
                loaded.Sectors.Count == sectors.Length - 1
                && loaded.GetAllItems().Count > 0);
        }
        finally
        {
            Directory.Delete(root, recursive: true);
        }
        return Task.CompletedTask;
    }

    /// <summary>Overwrite the first item's type with an unsupported value.</summary>
    private static void CorruptFirstItem(string basePath)
    {
        byte[] bytes = File.ReadAllBytes(basePath);
        using var r = new BinaryReader(new MemoryStream(bytes));
        var header = new Header();
        header.Deserialize(r);
        _ = r.ReadUInt32(); // the item count precedes the items
        BitConverter.GetBytes(UnknownItemType).CopyTo(bytes, (int)r.BaseStream.Position);
        File.WriteAllBytes(basePath, bytes);
    }
}
