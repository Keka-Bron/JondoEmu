using System.Buffers.Binary;
using Microsoft.Win32.SafeHandles;

namespace Jondo.Dofus2.Data;

/// <summary>
/// A d2p package (version 2.1): a data block, an index of named entries and a list of string
/// properties, located by a 24-byte trailer. A <c>link</c> property names the next file of the
/// same package, which is opened too; an entry found in a later file replaces an earlier one.
/// Reads are positional, so one archive can be shared between threads.
/// </summary>
public sealed class D2pArchive : IDisposable
{
    private const int TrailerSize = 24;

    private readonly record struct EntryLocation(SafeFileHandle File, long Offset, int Length);

    private readonly List<SafeFileHandle> _handles = [];
    private readonly Dictionary<string, EntryLocation> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, string> _properties = new(StringComparer.Ordinal);
    private readonly List<string> _files = [];

    private D2pArchive() { }

    /// <summary>Paths of every file read for this package, the opened one first, then its links.</summary>
    public IReadOnlyList<string> Files => _files;

    /// <summary>Properties of every file of the package (the last value wins).</summary>
    public IReadOnlyDictionary<string, string> Properties => _properties;

    public IReadOnlyCollection<string> EntryNames => _entries.Keys;

    public int Count => _entries.Count;

    public static D2pArchive Open(string path)
    {
        var archive = new D2pArchive();
        try
        {
            string? next = Path.GetFullPath(path);
            while (next is not null && File.Exists(next))
            {
                if (archive._files.Contains(next, StringComparer.OrdinalIgnoreCase))
                    throw new InvalidDataException($"d2p link cycle at '{next}'.");
                next = archive.ReadPart(next);
            }
            if (archive._files.Count == 0)
                throw new FileNotFoundException("d2p file not found.", path);
        }
        catch
        {
            archive.Dispose();
            throw;
        }
        return archive;
    }

    /// <summary>
    /// Returns the <c>link</c> property of a d2p file without indexing it, or null when it has none.
    /// </summary>
    public static string? ReadLink(string path)
    {
        using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        var (_, _, _, _, propertiesOffset, propertiesCount) = ReadTrailer(handle);
        var reader = ReadBlock(handle, propertiesOffset, RandomAccess.GetLength(handle) - TrailerSize - propertiesOffset);
        for (var i = 0; i < propertiesCount; i++)
        {
            var key = reader.ReadUTF();
            var value = reader.ReadUTF();
            if (key == "link")
                return value;
        }
        return null;
    }

    public bool Contains(string name) => _entries.ContainsKey(name);

    /// <summary>Stored bytes of an entry (map entries are zlib-compressed .dlm files).</summary>
    public byte[] ReadEntry(string name) =>
        TryReadEntry(name) ?? throw new KeyNotFoundException($"Entry '{name}' is not in the d2p package.");

    public byte[]? TryReadEntry(string name)
    {
        if (!_entries.TryGetValue(name, out var location))
            return null;
        var buffer = new byte[location.Length];
        ReadExactly(location.File, location.Offset, buffer);
        return buffer;
    }

    /// <summary>Entry bytes, inflated when they are zlib-compressed.</summary>
    public byte[] ReadEntryDecompressed(string name) => Zlib.DecompressIfNeeded(ReadEntry(name));

    public void Dispose()
    {
        foreach (var handle in _handles)
            handle.Dispose();
        _handles.Clear();
    }

    /// <summary>Indexes one file of the package and returns the path of the linked file, if any.</summary>
    private string? ReadPart(string path)
    {
        var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
        _handles.Add(handle);
        _files.Add(path);

        Span<byte> magic = stackalloc byte[2];
        ReadExactly(handle, 0, magic);
        if (magic[0] != 2 || magic[1] != 1)
            throw new InvalidDataException($"'{path}' is not a d2p 2.1 file.");

        var (dataOffset, _, indexOffset, indexCount, propertiesOffset, propertiesCount) = ReadTrailer(handle);
        var fileLength = RandomAccess.GetLength(handle);

        string? link = null;
        var properties = ReadBlock(handle, propertiesOffset, fileLength - TrailerSize - propertiesOffset);
        for (var i = 0; i < propertiesCount; i++)
        {
            var key = properties.ReadUTF();
            var value = properties.ReadUTF();
            _properties[key] = value;
            if (key == "link")
                link = Path.Combine(Path.GetDirectoryName(path) ?? "", value);
        }

        var index = ReadBlock(handle, indexOffset, fileLength - TrailerSize - indexOffset);
        for (var i = 0; i < indexCount; i++)
        {
            var name = index.ReadUTF();
            var offset = index.ReadInt();
            var length = index.ReadInt();
            _entries[name] = new EntryLocation(handle, (long)dataOffset + offset, length);
        }
        return link;
    }

    private static (uint DataOffset, uint DataCount, uint IndexOffset, uint IndexCount, uint PropertiesOffset, uint PropertiesCount)
        ReadTrailer(SafeFileHandle handle)
    {
        var trailer = new byte[TrailerSize];
        ReadExactly(handle, RandomAccess.GetLength(handle) - TrailerSize, trailer);
        uint At(int i) => BinaryPrimitives.ReadUInt32BigEndian(trailer.AsSpan(i * 4, 4));
        return (At(0), At(1), At(2), At(3), At(4), At(5));
    }

    private static DataReader ReadBlock(SafeFileHandle handle, long offset, long length)
    {
        if (offset < 0 || length < 0)
            throw new InvalidDataException("d2p trailer points outside the file.");
        var buffer = new byte[length];
        ReadExactly(handle, offset, buffer);
        return new DataReader(buffer);
    }

    private static void ReadExactly(SafeFileHandle handle, long offset, Span<byte> buffer)
    {
        var done = 0;
        while (done < buffer.Length)
        {
            var read = RandomAccess.Read(handle, buffer[done..], offset + done);
            if (read <= 0)
                throw new EndOfStreamException("Unexpected end of d2p file.");
            done += read;
        }
    }
}
