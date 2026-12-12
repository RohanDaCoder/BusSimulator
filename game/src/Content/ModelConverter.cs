using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TruckLib.Model;
using BusSimulator.Core;

namespace BusSimulator.Content;

/// <summary>
/// Converts SCS model pairs (.pmd descriptor + .pmg geometry, optionally a
/// .pmc collision proxy) into Godot <see cref="ArrayMesh"/>es.
///
/// Coordinates: SCS is left-handed like Unity, the engine right-handed — the
/// same convention the old .bspk pipeline established: positions mirror X
/// (x' = -x), triangle winding flips (b/c swap) and texture V flips
/// (v' = 1 - v), so pack world and engine world stay in exact 1:1
/// correspondence. The transform half of that convention lives in
/// ScsContent.ToEngineTransform; gameplay code never mirrors by hand.
/// </summary>
public sealed class ModelConverter
{
    private readonly ScsArchiveSet _archives;
    private readonly MaterialConverter _materials;
    private readonly ScsCache _cache;
    private readonly Dictionary<string, ArrayMesh?> _meshes = new();
    private readonly List<string> _problems = new();

    public ModelConverter(ScsArchiveSet archives, MaterialConverter materials, ScsCache cache)
    {
        _archives = archives;
        _materials = materials;
        _cache = cache;
    }

    public IReadOnlyList<string> Problems => _problems;

    private void Log(string message)
    {
        _problems.Add(message);
        GameLog.Info($"[scs/model] {message}");
    }

    /// <summary>
    /// The converted mesh for a model base path (no extension, e.g.
    /// "/vehicle/truck/laksanasr2ep4_uni/upgrade/spion_1_ex"). Cached; a
    /// model that fails to load caches as null and is never retried.
    /// </summary>
    public ArrayMesh? GetMesh(string basePath)
    {
        if (string.IsNullOrEmpty(basePath))
            return null;
        if (_meshes.TryGetValue(basePath, out var cached))
            return cached;

        string pmd = basePath + ".pmd";
        string pmg = basePath + ".pmg";
        try
        {
            if (!_archives.FileExists(pmd) || !_archives.FileExists(pmg))
            {
                Log($"model '{basePath}' is missing from the mod set " +
                    "(no .pmd/.pmg pair) — skipped");
                _meshes[basePath] = null;
                return null;
            }
            string cacheKey = "mesh/" + basePath;
            if (_cache.TryLoadMesh(cacheKey, out ArrayMesh? cachedMesh) && cachedMesh != null)
            {
                _meshes[basePath] = cachedMesh;
                return cachedMesh;
            }

            Model model;
            using (var pmdStream = _archives.OpenRead(pmd))
            using (var pmgStream = _archives.OpenRead(pmg))
            {
                model = Model.Open(pmdStream, pmgStream, Path.GetFileName(basePath));
            }
            var mesh = Convert(model, basePath);
            _cache.StoreMesh(cacheKey, mesh);
            _meshes[basePath] = mesh;
            return mesh;
        }
        catch (Exception ex) when (ex is FileNotFoundException or NotSupportedException
            or FormatException or InvalidDataException)
        {
            Log($"model '{basePath}' could not be converted ({ex.Message}) — skipped");
            _meshes[basePath] = null;
            return null;
        }
    }

    /// <summary>Bounding-box size of a model in ENGINE meters (X mirrored).</summary>
    public Vector3 ModelSize(string basePath)
    {
        try
        {
            using var pmdStream = _archives.OpenRead(basePath + ".pmd");
            using var pmgStream = _archives.OpenRead(basePath + ".pmg");
            var model = Model.Open(pmdStream, pmgStream, Path.GetFileName(basePath));
            var bb = model.BoundingBox;
            return new Vector3(
                bb.End.X - bb.Start.X,
                bb.End.Y - bb.Start.Y,
                bb.End.Z - bb.Start.Z);
        }
        catch (Exception ex) when (ex is FileNotFoundException or NotSupportedException
            or FormatException or InvalidDataException)
        {
            return Vector3.Zero;
        }
    }

    /// <summary>
    /// The .pmc collision proxy of a model as XZ circles in LOCAL model space
    /// (mirrored to engine handedness). Empty when the model has no .pmc.
    /// Layout per ConverterPIX (pmc_header_t/pmc_locator_*): a 40-byte header,
    /// then per variant a stream of locator records ended by data_size == -1;
    /// a record's data_size tells its shape (40 sphere, 56 convex, 60 cylinder,
    /// 64 box). Boxes become circles from their XZ half-diagonal, cylinders and
    /// spheres keep their radius; convex hulls are approximated by nothing
    /// (their hull geometry is not a circle).
    /// </summary>
    public List<(Vector2 Center, float Radius)> CollisionCircles(string basePath)
    {
        var circles = new List<(Vector2, float)>();
        string pmc = basePath + ".pmc";
        if (!_archives.FileExists(pmc))
            return circles;
        try
        {
            byte[] data = _archives.ReadAllBytes(pmc);
            uint version = BitConverter.ToUInt32(data, 0);
            if (version != 6)
            {
                Log($"collision proxy '{pmc}' has unsupported version {version} — no circles from it");
                return circles;
            }
            uint variantCount = BitConverter.ToUInt32(data, 8);
            uint variantDefOffset = BitConverter.ToUInt32(data, 36);
            if (variantCount == 0 || variantDefOffset == 0 || variantDefOffset >= data.Length)
                return circles;

            // variant 0 is the one the game actually instanced for map items
            long recordStart = variantDefOffset;
            while (recordStart + 36 <= data.Length)
            {
                int dataSize = BitConverter.ToInt32(data, (int)recordStart + 4);
                if (dataSize == -1)
                    break;
                if (dataSize is < 36 or > 64 || recordStart + dataSize > data.Length)
                    break; // corrupt — keep whatever parsed so far

                int fixedFields = (int)recordStart + 8 + 4 + 4 + 8; // alias, weight, token
                float px = BitConverter.ToSingle(data, fixedFields + 0);
                float pz = BitConverter.ToSingle(data, fixedFields + 8);
                float radius = 0f;
                switch (dataSize)
                {
                    case 40: // sphere: radius at +36
                        radius = BitConverter.ToSingle(data, (int)recordStart + 36);
                        break;
                    case 60: // cylinder: quat(16) then radius at +52
                        radius = BitConverter.ToSingle(data, (int)recordStart + 52);
                        break;
                    case 64: // box: quat(16) then scale float3 at +52
                    {
                        float sx = BitConverter.ToSingle(data, (int)recordStart + 52);
                        float sz = BitConverter.ToSingle(data, (int)recordStart + 60);
                        radius = MathF.Sqrt(sx * sx + sz * sz) * 0.5f;
                        break;
                    }
                }
                if (radius > 0.05f)
                    circles.Add((new Vector2(-px, pz), radius));
                recordStart += dataSize;
            }
        }
        catch (Exception ex) when (ex is FormatException or EndOfStreamException or OverflowException)
        {
            Log($"collision proxy '{pmc}' is malformed ({ex.Message}) — no circles from it");
        }
        return circles;
    }

    // ---------------------------------------------------------------- conversion

    /// <summary>Model -> one ArrayMesh; one surface per piece, materials embedded.</summary>
    public ArrayMesh Convert(Model model, string basePath)
    {
        var mesh = new ArrayMesh();
        var lookMaterials = model.Looks.Count > 0
            ? model.Looks[0].Materials
            : new List<string>();

        foreach (var part in model.Parts)
        {
            for (int pieceIndex = 0; pieceIndex < part.Pieces.Count; pieceIndex++)
            {
                var piece = part.Pieces[pieceIndex];
                if (piece.Triangles.Count == 0 || piece.Vertices.Count == 0)
                    continue;

                var positions = new Vector3[piece.Vertices.Count];
                var normals = new Vector3[piece.Vertices.Count];
                var uvs = new Vector2[piece.Vertices.Count];
                bool hasNormals = false;
                bool hasUvs = piece.UseTextureCoordinates;

                for (int i = 0; i < piece.Vertices.Count; i++)
                {
                    var v = piece.Vertices[i];
                    // SCS LH -> engine RH: mirror X
                    positions[i] = new Vector3(-v.Position.X, v.Position.Y, v.Position.Z);
                    var n = v.Normal;
                    if (n.LengthSquared() > 1e-8f)
                    {
                        hasNormals = true;
                        normals[i] = new Vector3(-n.X, n.Y, n.Z).Normalized();
                    }
                    if (hasUvs)
                    {
                        var uv = v.TextureCoordinates.Count > 0 ? v.TextureCoordinates[0]
                            : System.Numerics.Vector2.Zero;
                        // SCS V points up like Unity; the engine's UV origin is
                        // top-left with V down — flip V once, here, for everyone
                        uvs[i] = new Vector2(uv.X, 1f - uv.Y);
                    }
                }

                var indices = new int[piece.Triangles.Count * 3];
                for (int t = 0; t < piece.Triangles.Count; t++)
                {
                    var tri = piece.Triangles[t];
                    // winding flip completes the handedness mirror
                    indices[t * 3 + 0] = tri.A;
                    indices[t * 3 + 1] = tri.C;
                    indices[t * 3 + 2] = tri.B;
                }

                var arrays = new Godot.Collections.Array();
                arrays.Resize((int)Mesh.ArrayType.Max);
                arrays[(int)Mesh.ArrayType.Vertex] = positions;
                if (hasNormals)
                    arrays[(int)Mesh.ArrayType.Normal] = normals;
                if (hasUvs)
                    arrays[(int)Mesh.ArrayType.TexUV] = uvs;
                arrays[(int)Mesh.ArrayType.Index] = indices;

                mesh.AddSurfaceFromArrays(Mesh.PrimitiveType.Triangles, arrays);

                string materialPath = piece.Material < lookMaterials.Count
                    ? lookMaterials[(int)piece.Material]
                    : "";
                var material = _materials.GetMaterial(materialPath);
                if (material != null)
                    mesh.SurfaceSetMaterial(mesh.GetSurfaceCount() - 1, material);
                else if (piece.Material >= lookMaterials.Count)
                    Log($"model '{basePath}' piece {pieceIndex} has no material entry");
            }
        }

        if (mesh.GetSurfaceCount() == 0)
            throw new FormatException("model contains no convertible pieces");
        return mesh;
    }
}
