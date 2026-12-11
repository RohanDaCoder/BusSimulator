using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using TruckLib.HashFs;

namespace BusSimulator.Content;

/// <summary>
/// One open .scs archive: either a ZIP (how SCS map archives ship, e.g.
/// "BSN MAP.scs") or a HashFS container (the "SCS#" format the split ASSETS
/// archives use), behind one path-based interface. Archive load order
/// matters: the LAST archive that contains a path wins, mirroring how SCS
/// mods override the files below them in the mod list.
/// </summary>
public abstract class ScsArchive : IDisposable
{
    public string FilePath { get; }

    protected ScsArchive(string filePath)
    {
        FilePath = filePath;
    }

    /// <summary>The format ("zip" or "hashfs") for diagnostics.</summary>
    public abstract string Format { get; }

    /// <summary>Does the archive contain this file (not directory) path?</summary>
    public abstract bool FileExists(string path);

    /// <summary>Reads a file entry. Throws FileNotFoundException when absent.</summary>
    public abstract byte[] ReadAllBytes(string path);

    /// <summary>Opens a file entry as a stream. Throws when absent.</summary>
    public abstract Stream OpenRead(string path);

    /// <summary>Stable identity of this archive's INDEX (name + size + entry-table digest).</summary>
    public abstract string IndexIdentity();

    /// <summary>Lists a directory (immediate children, "*" prefix marks dirs). Empty when the directory entry is missing.</summary>
    public abstract List<string> ListDirectory(string path);

    public static ScsArchive Open(string filePath)
    {
        using var probe = File.OpenRead(filePath);
        Span<byte> magic = stackalloc byte[4];
        int read = probe.Read(magic);
        if (read >= 4 && magic[0] == 'S' && magic[1] == 'C' && magic[2] == 'S' && magic[3] == '#')
            return new HashFsArchive(filePath);
        if (read >= 2 && magic[0] == 'P' && magic[1] == 'K')
            return new ZipScsArchive(filePath);
        throw new InvalidDataException(
            $"'{Path.GetFileName(filePath)}' is neither a HashFS (SCS#) archive nor a ZIP — " +
            "it is not a loadable .scs file");
    }

    public virtual void Dispose() { }
}

public sealed class ZipScsArchive : ScsArchive
{
    private readonly ZipArchive _zip;

    public ZipScsArchive(string filePath) : base(filePath)
    {
        _zip = ZipFile.OpenRead(filePath);
    }

    public override string Format => "zip";

    private static string Key(string path) =>
        path.TrimStart('/').Replace('\\', '/').ToLowerInvariant();

    private ZipArchiveEntry? Find(string path)
    {
        string key = Key(path);
        // directory entries end with '/'; a plain file lookup must not match them
        return _zip.Entries.FirstOrDefault(e =>
            Key(e.FullName) == key && e.Name.Length > 0);
    }

    public override bool FileExists(string path) => Find(path) != null;

    public override byte[] ReadAllBytes(string path)
    {
        var entry = Find(path) ?? throw NotFound(path);
        using var ms = new MemoryStream();
        entry.Open().CopyTo(ms);
        return ms.ToArray();
    }

    public override Stream OpenRead(string path)
    {
        var entry = Find(path) ?? throw NotFound(path);
        return entry.Open();
    }

    public override string IndexIdentity()
    {
        var names = _zip.Entries
            .OrderBy(e => e.FullName, StringComparer.Ordinal)
            .Select(e => $"{e.FullName}:{e.Length}");
        return ScsArchiveSet.Sha256(string.Join("\n", names) + $"|{FilePath}");
    }

    public override List<string> ListDirectory(string path)
    {
        string prefix = Key(path).TrimEnd('/') + "/";
        if (prefix == "/") prefix = "";
        var outNames = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var e in _zip.Entries)
        {
            string full = Key(e.FullName);
            if (prefix.Length > 0 && !full.StartsWith(prefix, StringComparison.Ordinal))
                continue;
            string rest = full[prefix.Length..];
            if (rest.Length == 0) continue;
            int slash = rest.IndexOf('/');
            if (slash == 0) continue;
            if (slash == -1)
            {
                if (e.Name.Length > 0) outNames.Add(rest);
            }
            else
            {
                string dir = rest[..slash];
                if (dir.Length > 0) outNames.Add("*" + dir);
            }
        }
        return outNames.ToList();
    }

    private FileNotFoundException NotFound(string path) =>
        new($"'{path}' is not in {Path.GetFileName(FilePath)}");

    public override void Dispose() => _zip.Dispose();
}

public sealed class HashFsArchive : ScsArchive
{
    private readonly HashFsReader _reader;
    private readonly string _indexIdentity;

    public HashFsArchive(string filePath) : base(filePath)
    {
        try
        {
            _reader = HashFsReader.Open(filePath);
        }
        catch (NotSupportedException ex)
        {
            throw new InvalidDataException(
                $"'{Path.GetFileName(filePath)}' is a HashFS archive this engine can't read: {ex.Message}");
        }
        _indexIdentity = ComputeIndexIdentity();
    }

    public override string Format => "hashfs";

    public override bool FileExists(string path) =>
        _reader.EntryExists(path) == EntryType.File;

    public override byte[] ReadAllBytes(string path) =>
        FileExists(path) ? _reader.Extract(path) : throw NotFound(path);

    public override Stream OpenRead(string path) =>
        new MemoryStream(ReadAllBytes(path));

    public override string IndexIdentity() => _indexIdentity;

    private string ComputeIndexIdentity()
    {
        // identity of the entry table (not the whole multi-GB payload): any
        // content change that matters for the cache changes offsets/sizes too
        var hashes = _reader.Entries.Keys.OrderBy(h => h);
        var sb = new StringBuilder();
        foreach (var h in hashes)
        {
            var e = _reader.Entries[h];
            sb.Append(h).Append(':').Append(e.Offset).Append(':').Append(e.Size).Append('\n');
        }
        return ScsArchiveSet.Sha256(sb.ToString() + $"|{FilePath}");
    }

    public override List<string> ListDirectory(string path)
    {
        // returnAbsolute: false — bare names, matching the ZIP archive
        var (subdirs, files) = _reader.GetDirectoryListing(path, false, false);
        var merged = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var d in subdirs)
            if (d.TrimEnd('/').Length > 0)
                merged.Add("*" + d.TrimEnd('/'));
        foreach (var f in files)
            if (f.Length > 0)
                merged.Add(f);
        return merged.ToList();
    }

    private FileNotFoundException NotFound(string path) =>
        new($"'{path}' is not in {Path.GetFileName(FilePath)}");

    public override void Dispose() => _reader.Dispose();
}

/// <summary>
/// The union index across every archive of a mod set — the "directory" the
/// loaders resolve paths against. Lookups consult archives from LAST to
/// FIRST (later files override earlier ones, like the game's mod list);
/// directory listings merge every archive that has the directory.
/// </summary>
public sealed class ScsArchiveSet : IDisposable
{
    private readonly List<ScsArchive> _archives = new();

    public IReadOnlyList<ScsArchive> Archives => _archives;

    /// <summary>All .scs files opened, in load order (override order).</summary>
    public void AddDirectory(string dir)
    {
        var files = Directory.GetFiles(dir, "*.scs")
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
        // ETS2 load order: alphabetically-later archives override earlier
        // ones, which matches how the split BSN ASSETS packs stack
        foreach (var f in files)
            AddFile(f);
    }

    public void AddFile(string path)
    {
        _archives.Add(ScsArchive.Open(path));
    }

    public bool FileExists(string path)
    {
        for (int i = _archives.Count - 1; i >= 0; i--)
            if (_archives[i].FileExists(path))
                return true;
        return false;
    }

    /// <summary>The archive that would serve this path, or null.</summary>
    public ScsArchive? Resolve(string path)
    {
        for (int i = _archives.Count - 1; i >= 0; i--)
            if (_archives[i].FileExists(path))
                return _archives[i];
        return null;
    }

    public byte[] ReadAllBytes(string path)
    {
        var arc = Resolve(path) ?? throw new FileNotFoundException(
            $"'{path}' was not found in any of the {_archives.Count} loaded archives. " +
            "Check that every archive of the mod set is in the content directory.");
        return arc.ReadAllBytes(path);
    }

    public Stream OpenRead(string path)
    {
        var arc = Resolve(path) ?? throw new FileNotFoundException(
            $"'{path}' was not found in any of the {_archives.Count} loaded archives. " +
            "Check that every archive of the mod set is in the content directory.");
        return arc.OpenRead(path);
    }

    /// <summary>Merged directory listing across all archives that have the directory.</summary>
    public List<string> ListDirectory(string path)
    {
        var merged = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var arc in _archives)
            foreach (var entry in arc.ListDirectory(path))
                merged.Add(entry);
        return merged.ToList();
    }

    /// <summary>Stable hash over every archive's identity — the cache key.</summary>
    public string ModHash()
    {
        var sb = new StringBuilder();
        foreach (var arc in _archives)
            sb.Append(Path.GetFileName(arc.FilePath)).Append(':').Append(arc.IndexIdentity()).Append('\n');
        return Sha256(sb.ToString())[..16];
    }

    public static string Sha256(string text)
    {
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(text));
        return Convert.ToHexString(hash).ToLowerInvariant();
    }

    public void Dispose()
    {
        foreach (var arc in _archives)
            arc.Dispose();
        _archives.Clear();
    }
}
