using System.Collections.Concurrent;
using System.Globalization;

namespace Jondo.Dofus2.Data;

/// <summary>
/// Every map of a Flash client: opens the maps*.d2p packages of <c>content/maps</c> (each
/// package once, following its links) and parses a map the first time it is asked for.
/// </summary>
public sealed class MapStore : IDisposable
{
    private readonly List<D2pArchive> _archives = [];
    private readonly Dictionary<uint, (D2pArchive Archive, string Entry)> _locations = [];
    private readonly ConcurrentDictionary<uint, DlmMap> _cache = new();
    private readonly byte[] _decryptionKey;

    /// <param name="folder">The client folder or its <c>content/maps</c> folder.</param>
    /// <param name="decryptionKey">Key of the encrypted maps; the 2.x client key by default.</param>
    public MapStore(string folder, byte[]? decryptionKey = null)
    {
        _decryptionKey = decryptionKey ?? DlmMap.DefaultDecryptionKey;
        var mapsFolder = Directory.Exists(Path.Combine(folder, "content", "maps"))
            ? Path.Combine(folder, "content", "maps")
            : folder;
        MapsFolder = Path.GetFullPath(mapsFolder);

        var files = Directory.GetFiles(MapsFolder, "maps*.d2p").Select(Path.GetFullPath).ToList();
        // Files named by another file's link belong to that package and are read through it.
        var linked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var link = D2pArchive.ReadLink(file);
            if (link is not null)
                linked.Add(Path.GetFullPath(Path.Combine(MapsFolder, link)));
        }

        try
        {
            foreach (var file in files.Where(f => !linked.Contains(f)).Order(StringComparer.OrdinalIgnoreCase))
            {
                var archive = D2pArchive.Open(file);
                _archives.Add(archive);
                foreach (var entry in archive.EntryNames)
                {
                    if (TryParseMapId(entry, out var id))
                        _locations[id] = (archive, entry);
                }
            }
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public string MapsFolder { get; }

    public IReadOnlyList<D2pArchive> Archives => _archives;

    public IReadOnlyCollection<uint> MapIds => _locations.Keys;

    public int Count => _locations.Count;

    public bool Contains(long mapId) => mapId is >= 0 and <= uint.MaxValue && _locations.ContainsKey((uint)mapId);

    /// <summary>The parsed map, or null when no package holds it.</summary>
    public DlmMap? GetMap(long mapId)
    {
        if (!Contains(mapId))
            return null;
        var id = (uint)mapId;
        return _cache.GetOrAdd(id, Parse);
    }

    private DlmMap Parse(uint id)
    {
        var (archive, entry) = _locations[id];
        return DlmMap.Parse(archive.ReadEntry(entry), _decryptionKey);
    }

    private readonly ConcurrentDictionary<uint, int> _subAreas = new();

    /// <summary>The subarea of a map, 0 when no package holds it. Asking it of every map keeps none of them in memory.</summary>
    public int SubAreaOf(long mapId) =>
        Contains(mapId) ? _subAreas.GetOrAdd((uint)mapId, id => (_cache.GetValueOrDefault(id) ?? Parse(id)).SubAreaId) : 0;

    /// <summary>Stored (compressed) bytes of a map entry, or null when no package holds it.</summary>
    public byte[]? GetRawMap(long mapId) =>
        Contains(mapId) && _locations[(uint)mapId] is var (archive, entry) ? archive.ReadEntry(entry) : null;

    public void Dispose()
    {
        foreach (var archive in _archives)
            archive.Dispose();
        _archives.Clear();
        _locations.Clear();
        _cache.Clear();
    }

    /// <summary>Entries are named "&lt;folder&gt;/&lt;mapId&gt;.dlm".</summary>
    internal static bool TryParseMapId(string entry, out uint id)
    {
        id = 0;
        if (!entry.EndsWith(".dlm", StringComparison.OrdinalIgnoreCase))
            return false;
        var name = entry[(entry.LastIndexOf('/') + 1)..^4];
        return uint.TryParse(name, NumberStyles.None, CultureInfo.InvariantCulture, out id);
    }
}
