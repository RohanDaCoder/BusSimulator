using System;
using System.Collections.Generic;
using System.IO;
using Godot;
using TruckLib.Sii;
using BusSimulator.Core;

namespace BusSimulator.Content;

/// <summary>
/// Converts SCS materials (.mat, a small SII unit naming a shader and its
/// textures) into Godot materials. Texture chain: .mat -> texture[N] is a
/// .tobj (binary texture object) -> names the .dds to decode. Everything the
/// chain cannot resolve degrades visibly but safely: a missing texture
/// becomes the material's diffuse tint, a missing material a neutral gray.
/// </summary>
public sealed class MaterialConverter
{
    private readonly ScsArchiveSet _archives;
    private readonly ScsCache _cache;
    private readonly Dictionary<string, StandardMaterial3D> _materials = new();
    private readonly List<string> _problems = new();

    public MaterialConverter(ScsArchiveSet archives, ScsCache cache)
    {
        _archives = archives;
        _cache = cache;
    }

    /// <summary>Problems logged during conversion, for the debug overlay.</summary>
    public IReadOnlyList<string> Problems => _problems;

    private void Log(string message)
    {
        _problems.Add(message);
        GameLog.Info($"[scs/material] {message}");
    }

    /// <summary>
    /// Material for a .mat path (cached; null only for a null/empty path so
    /// callers can use the mesh's own surfaces instead).
    /// </summary>
    public StandardMaterial3D? GetMaterial(string? matPath)
    {
        if (string.IsNullOrEmpty(matPath))
            return null;
        if (_materials.TryGetValue(matPath, out var cached))
            return cached;

        StandardMaterial3D mat = new();
        try
        {
            string text = System.Text.Encoding.UTF8.GetString(
                _archives.ReadAllBytes(matPath));
            var parsed = MatFile.Load(text);
            Apply(mat, parsed, matPath);
        }
        catch (FileNotFoundException)
        {
            Log($"material '{matPath}' is not in the mod set — " +
                "the model that references it will render untextured (plain gray)");
            mat.AlbedoColor = new Color(0.55f, 0.55f, 0.55f);
        }
        catch (Exception ex) when (ex is FormatException or SiiParserException)
        {
            Log($"material '{matPath}' could not be parsed ({ex.Message}) — rendering plain gray");
            mat.AlbedoColor = new Color(0.55f, 0.55f, 0.55f);
        }
        _materials[matPath] = mat;
        return mat;
    }

    private void Apply(StandardMaterial3D mat, MatFile mf, string matPath)
    {
        mat.Roughness = 0.8f;

        // base color texture: texture[0] is "texture_base" on every eut2.*
        // shader (the SII parser folds texture[N] entries into a "texture"
        // array attribute)
        string? tobjPath = FirstTexturePath(mf);
        if (tobjPath != null)
        {
            ImageTexture? texture = LoadTexture(tobjPath);
            if (texture != null)
            {
                mat.AlbedoTexture = texture;
            }
            else
            {
                Log($"texture '{tobjPath}' (referenced by '{matPath}') is missing from " +
                    "the mod set — falling back to the material's diffuse tint");
            }
        }

        if (mf.Attributes.TryGetValue("diffuse", out dynamic? diffuse))
        {
            var rgb = AsFloatList(diffuse);
            if (rgb.Count >= 3)
            {
                float r = Convert.ToSingle(rgb[0]);
                float g = Convert.ToSingle(rgb[1]);
                float b = Convert.ToSingle(rgb[2]);
                if (mat.AlbedoTexture == null)
                    mat.AlbedoColor = new Color(
                        Math.Clamp(r, 0f, 4f), Math.Clamp(g, 0f, 4f), Math.Clamp(b, 0f, 4f));
                else
                    // SCS "diffuse" on a textured shader is a multiplier; Godot
                    // would multiply it into the albedo — keep whites neutral
                    mat.AlbedoColor = Colors.White;
            }
        }

        ApplyEffect(mat, mf.Effect);
        ApplySpecular(mat, mf);
    }

    /// <summary>The first entry of the shader's texture array ("texture_base"),
    /// wherever the parser folded it (array, list, or a bare string).</summary>
    private static string? FirstTexturePath(MatFile mf)
    {
        if (!mf.Attributes.TryGetValue("texture", out dynamic? textures))
        {
            // a parser that kept the raw indexed key
            if (mf.Attributes.TryGetValue("texture[0]", out dynamic? raw))
                return raw?.ToString();
            return null;
        }
        if (textures is string single)
            return single;
        foreach (object? item in (System.Collections.IEnumerable)textures)
        {
            if (item is null) continue;
            string path = item.ToString() ?? "";
            return path;
        }
        return null;
    }

    /// <summary>SII parsers hand tuples over as lists or raw strings; both
    /// carry three floats for a color attribute.</summary>
    private static List<float> AsFloatList(dynamic value)
    {
        var result = new List<float>();
        if (value is string text)
        {
            foreach (string part in text.Split(',', StringSplitOptions.TrimEntries))
                if (float.TryParse(part, System.Globalization.CultureInfo.InvariantCulture, out float f))
                    result.Add(f);
        }
        else
        {
            foreach (object? item in (System.Collections.IEnumerable)value)
            {
                if (item is null) continue;
                if (item is float f)
                    result.Add(f);
                else if (float.TryParse(item.ToString(),
                        System.Globalization.CultureInfo.InvariantCulture, out float parsed))
                    result.Add(parsed);
            }
        }
        return result;
    }

    private static void ApplyEffect(StandardMaterial3D mat, string effect)
    {
        // A coarse but honest mapping of the eut2.* family onto Godot's
        // StandardMaterial3D — enough for a content-agnostic arcade bus game.
        if (effect.Contains("glass") || effect.Contains(".over"))
        {
            mat.Transparency = BaseMaterial3D.TransparencyEnum.Alpha;
            mat.RenderPriority = 1;
        }
        else if (effect.Contains("add"))
        {
            mat.BlendMode = BaseMaterial3D.BlendModeEnum.Add;
            mat.RenderPriority = 2;
        }
        if (effect.Contains("spec"))
            mat.Roughness = 0.55f;
        if (effect.Contains("env") || effect.Contains("paint"))
        {
            mat.Metallic = 0.25f;
            mat.Roughness = 0.45f;
        }
        if (effect.Contains("tobj") || effect.Contains("shadowpln"))
            mat.ShadingMode = BaseMaterial3D.ShadingModeEnum.Unshaded;
    }

    private void ApplySpecular(StandardMaterial3D mat, MatFile mf)
    {
        if (mf.Attributes.TryGetValue("shininess", out dynamic? shininess))
        {
            float s = Convert.ToSingle(shininess);
            // SCS shininess is the old fixed-function exponent: 1..~100
            mat.Roughness = Math.Clamp(1f - s / 100f, 0.05f, 1f);
        }
    }

    /// <summary>Loads a .tobj and decodes the .dds it points at (cached as PNG).</summary>
    public ImageTexture? LoadTexture(string tobjPath)
    {
        try
        {
            if (!_archives.FileExists(tobjPath))
            {
                Log($"texture '{tobjPath}' is missing from the mod set");
                return null;
            }
            var tobjBytes = _archives.ReadAllBytes(tobjPath);
            TruckLib.Model.Tobj tobj;
            using (var ms = new System.IO.MemoryStream(tobjBytes))
            {
                tobj = TruckLib.Model.Tobj.Open(ms);
            }
            if (tobj.TexturePaths.Count == 0)
            {
                Log($"tobj '{tobjPath}' names no texture file");
                return null;
            }
            string ddsPath = tobj.TexturePaths[0];
            byte[] dds;
            try
            {
                dds = _archives.ReadAllBytes(ddsPath);
            }
            catch (FileNotFoundException)
            {
                Log($"texture '{ddsPath}' (for '{tobjPath}') is missing from the mod set");
                return null;
            }

            string cacheKey = "tex/" + ddsPath;
            if (_cache.TryLoadTexture(cacheKey, out ImageTexture? cached) && cached != null)
                return cached;

            var image = DdsDecoder.Decode(dds);
            var texture = ImageTexture.CreateFromImage(image);
            _cache.StoreTexture(cacheKey, image);
            return texture;
        }
        catch (Exception ex) when (ex is not FileNotFoundException)
        {
            Log($"texture '{tobjPath}' failed to load ({ex.Message})");
            return null;
        }
    }
}
