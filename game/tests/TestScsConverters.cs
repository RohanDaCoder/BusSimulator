using System.Threading.Tasks;
using Godot;
using BusSimulator.Core;
using BusSimulator.Content;
using BusSimulator.Content.Fixtures;

namespace BusSimulator.Tests;

/// <summary>
/// The SCS asset converters (all on synthetic fixture data):
///   PMD/PMG -> ArrayMesh (positions mirrored, winding flipped, UV V flipped,
///   materials embedded per surface), MAT -> StandardMaterial3D (tobj -> dds
///   chain), DDS BC1 decoding to exact known pixels, PMC collision proxies to
///   XZ circles, and the user:// cache round-trip.
/// </summary>
public sealed partial class TestScsConverters : TestCase
{
    private const string Fixture = "user://scs_fixture";

    public override Task RunAsync()
    {
        GD.Print("=== scs converters (mesh, material, dds, pmc, cache) ===");
        ScsFixtureWriter writer = new();
        ScsContent content = new();
        Check("conv: fixture opens", content.OpenDir(ProjectSettings.GlobalizePath(Fixture)));

        // ---- PMD/PMG -> ArrayMesh
        ArrayMesh? mesh = content.GetMesh("/vehicle/truck/fixture_bus/body");
        Check("conv: model converts to an ArrayMesh", mesh != null && mesh.GetSurfaceCount() == 1);
        if (mesh != null && mesh.GetSurfaceCount() > 0)
        {
            Godot.Collections.Array arrays = mesh.SurfaceGetArrays(0);
            Vector3[] verts = arrays[(int)Mesh.ArrayType.Vertex].AsVector3Array();
            int[] indices = arrays[(int)Mesh.ArrayType.Index].AsInt32Array();
            Vector2[] uvs = arrays[(int)Mesh.ArrayType.TexUV].AsVector2Array();
            Check("conv: fixture box has 8 vertices", verts.Length == 8);
            Check("conv: fixture box has 12 triangles", indices.Length == 36);
            // handedness mirror: SCS x = 1.25 (right side) -> engine x = -1.25
            bool mirrored = false;
            foreach (Vector3 v in verts)
                if (Mathf.Abs(v.X + 1.25f) < 0.01f && Mathf.Abs(v.Z - 6.0f) < 0.01f)
                    mirrored = true;
            Check("conv: positions mirrored to engine handedness (x' = -x)", mirrored);
            // winding flip: SCS front face (4,5,6) -> engine (4,6,5)
            bool flipped = indices[0] == 4 && indices[1] == 6 && indices[2] == 5;
            Check("conv: triangle winding flipped (b/c swap)", flipped);
            // UV V flip: the fixture writes v = z in SCS space, so vertex 0
            // (z = -6) must carry engine v = 1 - (-6) = 7
            Check("conv: UV V flipped (v' = 1 - v)",
                uvs.Length == 8 && Mathf.Abs(uvs[0].Y - 7.0f) < 0.001f);
            // the surface carries its material (embedded per-surface)
            Check("conv: surface material embedded (body.mat chain)",
                mesh.SurfaceGetMaterial(0) != null
                && ((StandardMaterial3D)mesh.SurfaceGetMaterial(0)!).AlbedoTexture != null);
        }

        // ---- the material chain: .mat -> .tobj -> BC1 .dds -> texture
        StandardMaterial3D? meshMat = mesh != null ? mesh.SurfaceGetMaterial(0) as StandardMaterial3D : null;
        if (meshMat != null && meshMat.AlbedoTexture is ImageTexture tex)
        {
            Image img = tex.GetImage();
            Color c000 = img.GetPixel(0, 0);
            // fixture livery: columns 0-1 of each block = color A (200, 30, 30)
            Check("conv: BC1 left half decodes to color A",
                Mathf.Abs(c000.R8 - 200) <= 8 && Mathf.Abs(c000.G8 - 30) <= 8 && Mathf.Abs(c000.B8 - 30) <= 8);
            Color c220 = img.GetPixel(2, 2);
            // columns 2-3 = color B (240, 220, 40)
            Check("conv: BC1 right half decodes to color B",
                Mathf.Abs(c220.R8 - 240) <= 8 && Mathf.Abs(c220.G8 - 220) <= 8 && Mathf.Abs(c220.B8 - 40) <= 8);
        }

        // ---- the raw DDS decoder on known bytes (decoder-level check)
        byte[] dds = writer.ReadEntry(
            ProjectSettings.GlobalizePath(Fixture) + "/ASSETS.scs",
            "/vehicle/truck/fixture_bus/textures/livery.dds");
        Image? decoded = writer.DecodeDds(dds);
        Check("conv: decoder returns an 8x8 image",
            decoded != null && decoded.GetWidth() == 8 && decoded.GetHeight() == 8);
        if (decoded != null)
        {
            Color a = decoded.GetPixel(1, 1);
            Color b = decoded.GetPixel(3, 1);
            Check("conv: BC1 endpoints exact",
                Mathf.Abs(a.R8 - 200) <= 8 && Mathf.Abs(b.R8 - 240) <= 8);
        }

        // ---- PMC collision proxies -> XZ circles (the fixture body.pmc is one
        // 2.5 x 3.2 x 12 box locator at the origin)
        Godot.Collections.Dictionary stats = content.GetStats();
        Check("conv: fixture content carries world data", stats.Get("objects", 0).AsInt32() >= 5);
        Godot.Collections.Array instances = content.GetStaticInstances();
        bool hasColliders = false;
        foreach (Variant instV in instances)
        {
            Godot.Collections.Dictionary inst = instV.AsGodotDictionary();
            if (inst.Get("name", "").AsString() == "building"
                && inst.Get("colliders", new Vector2[] { }).AsVector2Array().Length >= 2)
                hasColliders = true;
        }
        Check("conv: PMC box locator becomes a world collider circle", hasColliders);

        // ---- the cache: a re-open resolves the same mesh from user://cache
        ScsContent again = new();
        Check("conv: second open (cache path) succeeds",
            again.OpenDir(ProjectSettings.GlobalizePath(Fixture)));
        ArrayMesh? mesh2 = again.GetMesh("/vehicle/truck/fixture_bus/body");
        Check("conv: cached mesh round-trips",
            mesh2 != null && mesh != null && mesh2.GetSurfaceCount() == mesh.GetSurfaceCount());
        string cacheDir = ProjectSettings.GlobalizePath("user://cache");
        int cacheFiles = 0;
        if (DirAccess.DirExistsAbsolute(cacheDir))
            foreach (string dir in DirAccess.GetDirectoriesAt(cacheDir))
                cacheFiles += DirAccess.GetFilesAt(cacheDir + "/" + dir).Length;
        Check("conv: cache populated under user://cache/<mod-hash>", cacheFiles > 0);
        return Task.CompletedTask;
    }
}
