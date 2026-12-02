using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text.Json;

namespace Jondo.DynamicEconomy;

public sealed class PriceReference
{
	private sealed class Cache
	{
		public int Version { get; set; }

		public string[] Sources { get; set; } = Array.Empty<string>();

		public Dictionary<int, decimal> Prices { get; set; } = new Dictionary<int, decimal>();
	}

	private readonly Dictionary<int, decimal> prices;

	public IReadOnlyList<string> Sources { get; }

	public bool CacheHit { get; }

	public int Count => prices.Count;

	public IReadOnlyCollection<int> Ids => prices.Keys;

	private PriceReference(Dictionary<int, decimal> prices, IReadOnlyList<string> sources, bool cacheHit = false)
	{
		bool flag = cacheHit;
		this.prices = prices;
		Sources = sources;
		CacheHit = flag;
	}

	public bool TryGet(int gid, out decimal price)
	{
		return prices.TryGetValue(gid, out price);
	}

	public static PriceReference FromStore(string path)
	{
		PriceSync.Store store = PriceSync.LoadStore(path);
		if (store.Prices.Count == 0)
		{
			throw new InvalidDataException("The price reference is empty.");
		}
		return new PriceReference(store.Prices.Where<KeyValuePair<int, PriceSync.Entry>>((KeyValuePair<int, PriceSync.Entry> p) => p.Key > 0 && p.Value.Price > 0m).ToDictionary((KeyValuePair<int, PriceSync.Entry> p) => p.Key, (KeyValuePair<int, PriceSync.Entry> p) => p.Value.Price), new string[1] { $"{Path.GetFileName(path)} servers={string.Join(',', store.Servers)} updated={DateTimeOffset.FromUnixTimeSeconds(store.UpdatedUnix).ToLocalTime():yyyy-MM-dd HH:mm}" });
	}

	public static PriceReference Load(IReadOnlyList<string> paths, string? cachePath = null)
	{
		if (paths.Count == 0)
		{
			throw new InvalidDataException("At least one price export is required.");
		}
		HashSet<string> hashSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
		Dictionary<int, List<decimal>> dictionary = new Dictionary<int, List<decimal>>();
		List<string> list = new List<string>();
		List<string> list2 = new List<string>();
		foreach (string path in paths)
		{
			string fullPath = Path.GetFullPath(path);
			if (!hashSet.Add(fullPath))
			{
				throw new InvalidDataException("Duplicate price export path.");
			}
			using FileStream source = File.OpenRead(fullPath);
			string text = Convert.ToHexString(SHA256.HashData(source));
			list2.Add(fullPath);
			list.Add(Path.GetFileName(fullPath) + " SHA256=" + text);
		}
		if (cachePath != null && File.Exists(cachePath))
		{
			try
			{
				Cache cache = JsonSerializer.Deserialize<Cache>(File.ReadAllText(cachePath));
				if (cache != null && cache.Version == 1 && cache.Prices != null && cache.Sources != null && cache.Sources.SequenceEqual(list) && cache.Prices.All((KeyValuePair<int, decimal> x) => x.Key > 0 && x.Value > 0m))
				{
					return new PriceReference(cache.Prices, list, cacheHit: true);
				}
			}
			catch (Exception ex) when (((ex is JsonException || ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
			}
		}
		for (int num = 0; num < list2.Count; num++)
		{
			using FileStream fileStream = File.OpenRead(list2[num]);
			string text2 = Convert.ToHexString(SHA256.HashData(fileStream));
			if (!list[num].EndsWith("SHA256=" + text2, StringComparison.Ordinal))
			{
				throw new IOException("Price export changed during loading.");
			}
			fileStream.Position = 0L;
			using JsonDocument jsonDocument = JsonDocument.Parse(fileStream);
			JsonElement property = jsonDocument.RootElement.GetProperty("rows");
			if (property.ValueKind != JsonValueKind.Array)
			{
				throw new InvalidDataException("Invalid export rows.");
			}
			HashSet<int> hashSet2 = new HashSet<int>();
			foreach (JsonElement item in property.EnumerateArray())
			{
				if (!item.TryGetProperty("gid", out var value) || !value.TryGetInt32(out var value2) || value2 <= 0)
				{
					throw new InvalidDataException("Invalid GID in export.");
				}
				if (!hashSet2.Add(value2))
				{
					throw new InvalidDataException($"Duplicate GID {value2} in export.");
				}
				if (item.TryGetProperty("game", out var value3) && value3.ValueKind == JsonValueKind.Object && value3.TryGetProperty("avg", out var value4) && value4.ValueKind == JsonValueKind.Number && value4.TryGetDecimal(out var value5) && !(value5 <= 0m))
				{
					if (!dictionary.TryGetValue(value2, out var value6))
					{
						dictionary.Add(value2, value6 = new List<decimal>());
					}
					value6.Add(value5);
				}
			}
		}
		Dictionary<int, decimal> dictionary2 = new Dictionary<int, decimal>();
		foreach (var (key, list4) in dictionary)
		{
			list4.Sort();
			int num3 = list4.Count / 2;
			dictionary2[key] = ((list4.Count % 2 == 1) ? list4[num3] : (list4[num3 - 1] / 2m + list4[num3] / 2m));
		}
		if (cachePath != null)
		{
			try
			{
				string text3 = cachePath + ".tmp";
				File.WriteAllText(text3, JsonSerializer.Serialize(new Cache
				{
					Version = 1,
					Sources = list.ToArray(),
					Prices = dictionary2
				}));
				File.Move(text3, cachePath, overwrite: true);
			}
			catch (Exception ex2) when (((ex2 is IOException || ex2 is UnauthorizedAccessException) ? 1 : 0) != 0)
			{
			}
		}
		return new PriceReference(dictionary2, list);
	}
}
