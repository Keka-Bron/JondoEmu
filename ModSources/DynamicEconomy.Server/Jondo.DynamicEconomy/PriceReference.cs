using System.Security.Cryptography;
using System.Text.Json;

namespace Jondo.DynamicEconomy;

/// <summary>Un vote par export et par GID ; mediane pour limiter les valeurs extremes.</summary>
public sealed class PriceReference
{
    private readonly Dictionary<int, decimal> prices;
    private PriceReference(Dictionary<int, decimal> prices, IReadOnlyList<string> sources, bool cacheHit = false)
        => (this.prices, Sources, CacheHit) = (prices, sources, cacheHit);
    public IReadOnlyList<string> Sources { get; }
    public bool CacheHit { get; }
    public int Count => prices.Count;
    public IReadOnlyCollection<int> Ids => prices.Keys;
    public bool TryGet(int gid, out decimal price) => prices.TryGetValue(gid, out price);

    /// <summary>Référence tenue à jour par <see cref="PriceSync"/> (prix normalisés, objets disparus gardés).</summary>
    public static PriceReference FromStore(string path)
    {
        var store = PriceSync.LoadStore(path);
        if (store.Prices.Count == 0) throw new InvalidDataException("The price reference is empty.");
        var prices = store.Prices.Where(p => p.Key > 0 && p.Value.Price > 0).ToDictionary(p => p.Key, p => p.Value.Price);
        return new PriceReference(prices, new[] { $"{Path.GetFileName(path)} servers={string.Join(',', store.Servers)} updated={DateTimeOffset.FromUnixTimeSeconds(store.UpdatedUnix).ToLocalTime():yyyy-MM-dd HH:mm}" });
    }

    private sealed class Cache { public int Version { get; set; } public string[] Sources { get; set; } = Array.Empty<string>(); public Dictionary<int, decimal> Prices { get; set; } = new(); }
    public static PriceReference Load(IReadOnlyList<string> paths, string? cachePath = null)
    {
        if (paths.Count == 0) throw new InvalidDataException("At least one price export is required.");
        var unique = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var byId = new Dictionary<int, List<decimal>>();
        var provenance = new List<string>();
        var fullPaths = new List<string>();
        foreach (string path in paths)
        {
            string full = Path.GetFullPath(path);
            if (!unique.Add(full)) throw new InvalidDataException("Duplicate price export path.");
            using var stream = File.OpenRead(full);
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            fullPaths.Add(full);
            provenance.Add($"{Path.GetFileName(full)} SHA256={hash}");
        }
        if (cachePath != null && File.Exists(cachePath))
        {
            try
            {
                var cached = JsonSerializer.Deserialize<Cache>(File.ReadAllText(cachePath));
                if (cached is { Version: 1, Prices: not null, Sources: not null } &&
                    cached.Sources.SequenceEqual(provenance) && cached.Prices.All(x => x.Key > 0 && x.Value > 0))
                    return new PriceReference(cached.Prices, provenance, true);
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        }
        for (int index = 0; index < fullPaths.Count; index++)
        {
            using var stream = File.OpenRead(fullPaths[index]);
            string hash = Convert.ToHexString(SHA256.HashData(stream));
            if (!provenance[index].EndsWith("SHA256=" + hash, StringComparison.Ordinal))
                throw new IOException("Price export changed during loading.");
            stream.Position = 0;
            using var doc = JsonDocument.Parse(stream);
            var rows = doc.RootElement.GetProperty("rows");
            if (rows.ValueKind != JsonValueKind.Array) throw new InvalidDataException("Invalid export rows.");
            var seen = new HashSet<int>();
            foreach (var row in rows.EnumerateArray())
            {
                if (!row.TryGetProperty("gid", out var id) || !id.TryGetInt32(out int gid) || gid <= 0)
                    throw new InvalidDataException("Invalid GID in export.");
                if (!seen.Add(gid)) throw new InvalidDataException($"Duplicate GID {gid} in export.");
                if (!row.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object ||
                    !game.TryGetProperty("avg", out var average) || average.ValueKind != JsonValueKind.Number ||
                    !average.TryGetDecimal(out decimal price) || price <= 0) continue;
                if (!byId.TryGetValue(gid, out var values)) byId.Add(gid, values = new());
                values.Add(price);
            }
        }
        var result = new Dictionary<int, decimal>();
        foreach (var (gid, values) in byId)
        {
            values.Sort(); int middle = values.Count / 2;
            result[gid] = values.Count % 2 == 1 ? values[middle] : values[middle - 1] / 2m + values[middle] / 2m;
        }
        if (cachePath != null)
        {
            try {
                string temp = cachePath + ".tmp";
                File.WriteAllText(temp, JsonSerializer.Serialize(new Cache { Version = 1, Sources = provenance.ToArray(), Prices = result }));
                File.Move(temp, cachePath, true);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
        return new PriceReference(result, provenance);
    }
}
