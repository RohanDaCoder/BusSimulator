using System;
using System.IO;
using Godot;
using BusSimulator.Core;

namespace BusSimulator.Content;

/// <summary>
/// The converted-asset cache under user://cache/&lt;mod-hash&gt;-v&lt;game&gt;/.
/// Keyed by the mod-set hash (every archive's index identity) plus the game
/// version, so a changed mod set or engine invalidates nothing silently.
/// Meshes are stored as .res (binary ArrayMesh), textures as .png; both are
/// loaded back through ResourceLoader on the next run so a map rebuild does
/// not re-decode a single DDS.
/// </summary>
public sealed class ScsCache
{
    private readonly string _root;

    public ScsCache(string modHash)
    {
        string version = ProjectSettings.GetSetting("application/config/version", "0.0.0").AsString();
        _root = ProjectSettings.GlobalizePath($"user://cache/{modHash}-v{version}");
        try
        {
            Directory.CreateDirectory(_root);
        }
        catch (Exception ex)
        {
            GameLog.Error($"[scs/cache] cannot create cache directory '{_root}': {ex.Message}");
            _root = "";
        }
    }

    public bool Enabled => _root.Length > 0;

    private static string SafeName(string key)
    {
        // content-addressed file name: the key's SHA-1, plus a prefix so the
        // cache can be inspected by hand
        string flat = key.Replace('/', '_').Trim('_');
        if (flat.Length > 48) flat = flat[^48..];
        using var sha1 = System.Security.Cryptography.SHA1.Create();
        string hash = Convert.ToHexString(
            sha1.ComputeHash(System.Text.Encoding.UTF8.GetBytes(key)))[..16].ToLowerInvariant();
        return $"{flat}-{hash}";
    }

    // ------------------------------------------------------------------ meshes

    public bool TryLoadMesh(string key, out ArrayMesh? mesh)
    {
        mesh = null;
        if (!Enabled) return false;
        string path = $"{_root}/{SafeName(key)}.res";
        if (!File.Exists(path)) return false;
        try
        {
            mesh = ResourceLoader.Load<ArrayMesh>(path);
            return mesh != null && mesh.GetSurfaceCount() > 0;
        }
        catch (Exception)
        {
            return false; // a corrupt cache entry is not a crash — rebuild it
        }
    }

    public void StoreMesh(string key, ArrayMesh mesh)
    {
        if (!Enabled) return;
        try
        {
            string path = $"{_root}/{SafeName(key)}.res";
            ResourceSaver.Save(mesh, path);
        }
        catch (Exception ex)
        {
            GameLog.Warn($"[scs/cache] could not cache mesh '{key}': {ex.Message}");
        }
    }

    // ---------------------------------------------------------------- textures

    public bool TryLoadTexture(string key, out ImageTexture? texture)
    {
        texture = null;
        if (!Enabled) return false;
        string path = $"{_root}/{SafeName(key)}.png";
        if (!File.Exists(path)) return false;
        try
        {
            var image = new Image();
            if (image.Load(path) != Error.Ok)
                return false;
            texture = ImageTexture.CreateFromImage(image);
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void StoreTexture(string key, Image image)
    {
        if (!Enabled) return;
        try
        {
            image.SavePng($"{_root}/{SafeName(key)}.png");
        }
        catch (Exception ex)
        {
            GameLog.Warn($"[scs/cache] could not cache texture '{key}': {ex.Message}");
        }
    }

    /// <summary>Cache entry count, for the debug overlay.</summary>
    public int EntryCount()
    {
        if (!Enabled) return 0;
        try
        {
            return Directory.GetFiles(_root).Length;
        }
        catch (Exception)
        {
            return 0;
        }
    }
}
