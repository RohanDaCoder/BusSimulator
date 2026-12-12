using Ionic.Zlib;
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace TruckLib.HashFs
{
    /// <summary>
    /// Simple HashFS reader for extracting data from HashFS containers.
    /// </summary>
    public class HashFsReader : IDisposable
    {
        public string Path { get; private set; }
        public int EntryCount => Entries.Count;
        public ushort Salt { get; set; }


        private const uint Magic = 0x23534353; // as ascii: "SCS#"
        private const ushort SupportedVersion = 1;
        private const string SupportedHashMethod = "CITY";
        private const string RootPath = "/";

        private BinaryReader reader;

        private string HashMethod;
        private uint EntriesCount;
        private uint StartOffset;

        // BSN patch: every directory-listing fragment that shares a hash.
        // Real-world mod archives (e.g. the BSN split ASSETS packs) split one
        // directory listing across several entries with the same hash; the
        // fragments must be concatenated, not picked from.
        private readonly Dictionary<ulong, List<Entry>> directoryFragments = new();

        public Dictionary<ulong, Entry> Entries { get; private set; } = new();

        /// <summary>
        /// Opens a HashFS file.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public static HashFsReader Open(string path, bool forceEntryHeadersAtEnd = false)
        {
            var hfr = new HashFsReader
            {
                Path = path,
                // BSN patch: read-only + shared. The plain FileStream(path,
                // FileMode.Open) ctor requests ReadWrite access, so any second
                // open of the same archive (a reload while the previous set is
                // still open, ETS2 itself, an antivirus scan) failed on Windows
                // with a sharing violation ("being used by another process").
                // The reader never writes.
                reader = new BinaryReader(
                    new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            };
            hfr.ParseHeader();
            hfr.CacheEntryHeaders(forceEntryHeadersAtEnd);
            return hfr;
        }

        /// <summary>
        /// Checks if an entry exists and returns its type if it does.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public EntryType EntryExists(string path)
        {
            path = RemoveTrailingSlash(path);
            var hash = HashPath(path);
            if (Entries.TryGetValue(hash, out var entry))
            {
                return entry.IsDirectory
                    ? EntryType.Directory
                    : EntryType.File;
            }
            return EntryType.NotFound;
        }

        /// <summary>
        /// Extracts and decompresses an entry to memory.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public byte[] Extract(string path)
        {
            if (EntryExists(path) == EntryType.NotFound)
                throw new FileNotFoundException();

            var entry = GetEntryHeader(path);
            return GetEntryContent(entry);
        }

        /// <summary>
        /// Extracts and decompresses an entry to memory.
        /// </summary>
        /// <param name="entry">The entry header of the file to extract.</param>
        /// <returns></returns>
        public byte[] Extract(Entry entry)
        {
            if (!Entries.ContainsValue(entry))
                throw new FileNotFoundException();

            return GetEntryContent(entry);
        }

        /// <summary>
        /// Extracts and decompresses an entry to a file.
        /// </summary>
        /// <param name="path">The path of the file in the archive.</param>
        /// <param name="outputPath">The output path.</param>
        public void ExtractToFile(string path, string outputPath)
        {
            if (EntryExists(path) == EntryType.NotFound)
                throw new FileNotFoundException();

            var entry = GetEntryHeader(path);
            ExtractToFile(entry, outputPath);
        }

        /// <summary>
        /// Extracts and decompresses an entry to a file.
        /// </summary>
        /// <param name="entry">The entry header of the file to extract.</param>
        /// <param name="outputPath">The output path.</param>
        public void ExtractToFile(Entry entry, string outputPath)
        {
            if (entry.IsDirectory)
            {
                throw new ArgumentException("This is a directory.", nameof(entry));
            }

            if (entry.Size == 0)
            {
                // create an empty file
                File.Create(outputPath).Dispose();
                return;
            }

            reader.BaseStream.Position = (long)entry.Offset;
            using var fileStream = new FileStream(outputPath, FileMode.Create);
            if (entry.IsCompressed)
            {
                var zlibStream = new ZlibStream(reader.BaseStream, CompressionMode.Decompress);
                try
                {
                    zlibStream.CopyTo(fileStream, (int)entry.CompressedSize);
                }
                catch (ZlibException)
                {
                    throw;
                }
            }
            else
            {
                var buffer = new byte[(int)entry.Size];
                reader.BaseStream.Read(buffer, 0, (int)entry.Size);
                fileStream.Write(buffer, 0, (int)entry.Size);
            }
        }

        /// <summary>
        /// Returns a list of subdirectories and files in the given directory.
        /// </summary>
        /// <param name="path"></param>
        /// <param name="returnAbsolute"></param>
        /// <returns></returns>
        public (List<string> Subdirs, List<string> Files) GetDirectoryListing(
            string path, bool filesOnly = false, bool returnAbsolute = true)
        {
            path = RemoveTrailingSlash(path);

            var entryType = EntryExists(path);
            if (entryType == EntryType.NotFound)
            {
                // BSN patch: many mod archives ship bare file entries without
                // the directory entry (the parent's listing still names them).
                // Return an empty listing instead of throwing — path lookups
                // keep working, which is all the game itself ever needs.
                return (new List<string>(), new List<string>());
            }
            else if (entryType != EntryType.Directory)
                throw new ArgumentException($"\"{path}\" is not a directory.");

            var entry = GetEntryHeader(path);

            var (subdirs, files) = GetDirectoryListing(entry, filesOnly);

            if (returnAbsolute)
            {
                MakePathsAbsolute(path, subdirs);
                MakePathsAbsolute(path, files);
            }

            return (subdirs, files);

            static void MakePathsAbsolute(string parent, List<string> subdirs)
            {
                for (int i = 0; i < subdirs.Count; i++)
                {
                    if (parent == RootPath)
                        subdirs[i] = RootPath + subdirs[i];
                    else
                        subdirs[i] = $"{parent}/{subdirs[i]}";
                }
            }
        }

        /// <summary>
        /// Returns a list of subdirectories and files in the given directory.
        /// </summary>
        /// <param name="entry"></param>
        /// <param name="filesOnly"></param>
        /// <returns></returns>
        public (List<string> Subdirs, List<string> Files) GetDirectoryListing(
            Entry entry, bool filesOnly = false)
        {
            // BSN patch: merge EVERY directory-listing fragment that shares
            // this entry's hash — split listings are how the BSN archives
            // store them, and reading only one fragment would hide files.
            var content = new StringBuilder();
            if (directoryFragments.TryGetValue(entry.Hash, out var fragments))
            {
                foreach (var fragment in fragments)
                    content.Append(Encoding.ASCII.GetString(GetEntryContent(fragment)));
            }
            else
            {
                content.Append(Encoding.ASCII.GetString(GetEntryContent(entry)));
            }
            var dirEntries = content.ToString().Split(new[] { '\r', '\n' });

            const string dirMarker = "*";
            var subdirs = new List<string>();
            var files = new List<string>();
            for (int i = 0; i < dirEntries.Length; i++)
            {
                // is directory
                if (dirEntries[i].StartsWith(dirMarker))
                {
                    if (filesOnly)
                        continue;
                    var subPath = dirEntries[i][1..] + "/";
                    subdirs.Add(subPath);
                }
                // is file
                else
                {
                    files.Add(dirEntries[i]);
                }
            }

            return (subdirs, files);
        }

        private byte[] GetEntryContent(Entry entry)
        {
            reader.BaseStream.Position = (long)entry.Offset;
            byte[] file;
            if (entry.IsCompressed)
            {
                file = reader.ReadBytes((int)entry.CompressedSize);
                file = ZlibStream.UncompressBuffer(file);
            }
            else
            {
                // I hope this is correct
                file = reader.ReadBytes((int)entry.Size);
            }
            return file;
        }

        private Entry GetEntryHeader(string path)
        {
            ulong hash = HashPath(path);
            var entry = Entries[hash];
            return entry;
        }

        /// <summary>
        /// Hashes a file path.
        /// </summary>
        /// <param name="path"></param>
        /// <returns></returns>
        public ulong HashPath(string path, uint? salt = null)
        {
            if (path != "" && path.StartsWith("/"))
                path = path[1..];

            salt ??= Salt;
            if (salt != 0)
                path = salt + path;

            var bytes = Encoding.UTF8.GetBytes(path);
            var hash = CityHash.CityHash64(bytes, (ulong)bytes.Length);
            return hash;
        }

        private void ParseHeader()
        {
            uint magic = reader.ReadUInt32();
            if (magic != Magic)
                throw new InvalidDataException("Probably not a HashFS file.");

            ushort version = reader.ReadUInt16();
            if (version != SupportedVersion)
                throw new NotSupportedException($"Version {version} is not supported.");

            Salt = reader.ReadUInt16();

            HashMethod = new string(reader.ReadChars(4));
            if (HashMethod != SupportedHashMethod)
                throw new NotSupportedException($"Hash method \"{HashMethod}\" is not supported.");

            EntriesCount = reader.ReadUInt32();
            StartOffset = reader.ReadUInt32();
        }

        private void CacheEntryHeaders(bool forceEntryHeadersAtEnd)
        {
            if (forceEntryHeadersAtEnd)
            {
                reader.BaseStream.Position = reader.BaseStream.Length - (EntriesCount * 32);
            } 
            else
            {
                reader.BaseStream.Position = StartOffset;
            }

            for (int i = 0; i < EntriesCount; i++)
            {
                var entry = new Entry
                {
                    Hash = reader.ReadUInt64(),
                    Offset = reader.ReadUInt64(),
                    Flags = new FlagField(reader.ReadUInt32()),
                    Crc = reader.ReadUInt32(),
                    Size = reader.ReadUInt32(),
                    CompressedSize = reader.ReadUInt32()
                };
                // BSN patch: duplicate hashes must not crash the open
                // (upstream Dictionary.Add throws). Directory-listing
                // fragments are collected for merging in GetDirectoryListing;
                // for a duplicated FILE entry the last occurrence wins.
                if (entry.IsDirectory)
                {
                    if (!directoryFragments.TryGetValue(entry.Hash, out var list))
                    {
                        list = new List<Entry>();
                        directoryFragments[entry.Hash] = list;
                    }
                    list.Add(entry);
                }
                Entries[entry.Hash] = entry;
            }
        }

        private string RemoveTrailingSlash(string path)
        {
            if (path.EndsWith("/") && path != RootPath)
                path = path[0..^1];
            return path;
        }

        public void Dispose()
        {
            reader.BaseStream.Dispose();
            reader.Dispose();
        }
    }

    /// <summary>
    /// Return type for HashFsReader.EntryExists().
    /// </summary>
    public enum EntryType
    {
        NotFound = -1,
        File = 0,
        Directory = 1
    }
}
