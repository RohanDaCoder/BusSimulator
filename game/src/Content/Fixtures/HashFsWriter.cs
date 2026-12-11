using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using TruckLib.HashFs;

namespace BusSimulator.Content.Fixtures;

/// <summary>
/// Writes HashFS v1 ("SCS#", CityHash64) archives — the test-support twin of
/// the patched reader, able to produce the real-world quirks the loader must
/// survive: duplicate hashes and directory listings split across several
/// entries with the same hash.
/// </summary>
public sealed class HashFsWriter
{
    private sealed record Entry(ulong Hash, byte[] Data, bool IsDir, bool Compressed);

    private readonly List<Entry> _entries = new();

    public void AddFile(string path, byte[] data, bool compress = true)
    {
        _entries.Add(new Entry(HashOf(path), data, false, compress && data.Length > 0));
    }

    /// <summary>A second entry for a path that already exists — the reader
    /// must take the last one instead of crashing.</summary>
    public void AddDuplicateFile(string path, byte[] data) => AddFile(path, data);

    /// <summary>
    /// One fragment of a directory listing: real packers (the BSN split
    /// ASSETS archives) store a listing as several one-line entries that all
    /// hash to the directory's path.
    /// </summary>
    public void AddDirectoryFragment(string path, string line)
    {
        _entries.Add(new Entry(HashOf(path),
            System.Text.Encoding.UTF8.GetBytes(line + "\n"), true, false));
    }

    private static ulong HashOf(string path)
    {
        string p = path.TrimStart('/').ToLowerInvariant();
        byte[] bytes = System.Text.Encoding.UTF8.GetBytes(p);
        return CityHash.CityHash64(bytes, (ulong)bytes.Length);
    }

    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        // header — the entry-table offset is patched after the data is laid out
        w.Write(0x23534353u); // "SCS#"
        w.Write((ushort)1);   // version
        w.Write((ushort)0);   // salt
        w.Write("CITY".ToCharArray());
        w.Write((uint)_entries.Count);
        w.Write(0u); // entry table offset — patched below

        var records = new List<(ulong Hash, ulong Offset, uint Flags, uint Crc, uint Size, uint CSize)>();
        foreach (var e in _entries)
        {
            long offset = ms.Position;
            byte[] stored = e.Data;
            if (e.Compressed)
                stored = ZlibCompress(e.Data);
            w.Write(stored);
            uint flags = (uint)((e.IsDir ? 1 : 0) | (e.Compressed ? 2 : 0));
            records.Add((e.Hash, (ulong)offset, flags, Crc32(e.Data),
                (uint)e.Data.Length, (uint)stored.Length));
        }

        long tableOffset = ms.Position;
        foreach (var r in records)
        {
            w.Write(r.Hash);
            w.Write(r.Offset);
            w.Write(r.Flags);
            w.Write(r.Crc);
            w.Write(r.Size);
            w.Write(r.CSize);
        }

        ms.Position = 16;
        w.Write((uint)tableOffset);
        return ms.ToArray();
    }

    /// <summary>zlib format (deflate + adler32) as Iconic.Zlib produces.</summary>
    private static byte[] ZlibCompress(byte[] data)
    {
        using var output = new MemoryStream();
        output.WriteByte(0x78); // zlib CMF
        output.WriteByte(0x9C); // FLG
        using (var deflate = new DeflateStream(output, CompressionMode.Compress, leaveOpen: true))
            deflate.Write(data, 0, data.Length);
        uint adler = Adler32(data);
        output.WriteByte((byte)((adler >> 24) & 0xFF));
        output.WriteByte((byte)((adler >> 16) & 0xFF));
        output.WriteByte((byte)((adler >> 8) & 0xFF));
        output.WriteByte((byte)(adler & 0xFF));
        return output.ToArray();
    }

    private static uint Adler32(byte[] data)
    {
        uint a = 1, b = 0;
        foreach (byte x in data)
        {
            a = (a + x) % 65521;
            b = (b + a) % 65521;
        }
        return (b << 16) | a;
    }

    private static uint Crc32(byte[] data)
    {
        uint[] table = new uint[256];
        for (uint i = 0; i < 256; i++)
        {
            uint c = i;
            for (int k = 0; k < 8; k++)
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            table[i] = c;
        }
        uint crc = 0xFFFFFFFFu;
        foreach (byte b in data)
            crc = table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        return crc ^ 0xFFFFFFFFu;
    }
}

/// <summary>Minimal BC1 DDS encoder — fixture textures with KNOWN pixels, so
/// the decoder test can assert exact color values.</summary>
public static class DdsFixtureEncoder
{
    /// <summary>An 8x8 BC1 texture: columns 0-1 of every 4x4 block select
    /// color A, columns 2-3 color B (both fully opaque).</summary>
    public static byte[] Encode8x8Bc1((byte R, byte G, byte B) a, (byte R, byte G, byte B) b)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);

        w.Write(0x20534444u);              // "DDS "
        w.Write(124);                      // header size
        w.Write(0x1007u);                  // flags: caps|height|width|pixelformat
        w.Write(8);                        // height
        w.Write(8);                        // width
        w.Write(0);                        // pitch
        w.Write(0);                        // depth
        w.Write(0);                        // mip map count
        w.Write(new byte[44]);             // reserved
        w.Write(32);                       // pixel format size
        w.Write(0x4u);                     // DDPF_FOURCC
        w.Write("DXT1".ToCharArray());     // FourCC
        w.Write(new byte[20]);             // rest of pixel format
        w.Write(0x1000u);                  // caps: texture
        w.Write(new byte[16]);             // caps2-4 + dwReserved2

        ushort Encode565((byte R, byte G, byte B) c) =>
            (ushort)(((c.R >> 3) << 11) | ((c.G >> 2) << 5) | (c.B >> 3));

        ushort ca = Encode565(a);
        ushort cb = Encode565(b);
        for (int block = 0; block < 4; block++) // 2x2 blocks of 4x4
        {
            w.Write(ca);
            w.Write(cb);
            // 4 selector bytes per block: pixels are row-major, two bits each
            // starting at the LSB; columns 0,1 -> selector 0 (color A),
            // columns 2,3 -> selector 1 (color B): bits read 01_01_00_00
            // from the top, i.e. byte 0b0101_0000
            for (int row = 0; row < 4; row++)
                w.Write((byte)0b01010000);
        }
        return ms.ToArray();
    }
}
