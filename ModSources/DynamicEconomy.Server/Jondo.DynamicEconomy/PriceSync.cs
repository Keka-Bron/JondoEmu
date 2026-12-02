using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.DynamicEconomy;

public sealed class PriceSync
{
	public sealed class Settings
	{
		public bool Enabled { get; set; }

		public string ApiBase { get; set; } = "https://hdv.mizanbot.net/api/v1";

		public string[] Servers { get; set; } = Array.Empty<string>();

		public string[] Groups { get; set; } = Array.Empty<string>();

		public int UpdateEvery { get; set; } = 1;

		public string UpdateUnit { get; set; } = "day";

		public decimal OutlierRatio { get; set; } = 2m;

		public int PageDelayMilliseconds { get; set; } = 1000;

		public int PageSize { get; set; } = 100;

		public decimal RecencyHalfLifeDays { get; set; } = 7m;

		public int TimeoutSeconds { get; set; } = 30;

		public long IntervalSeconds => UpdateUnit switch
		{
			"hour" => 3600L, 
			"day" => 86400L, 
			"month" => 2592000L, 
			_ => 86400L, 
		} * UpdateEvery;

		public void Validate()
		{
			Uri result;
			bool flag = string.IsNullOrWhiteSpace(ApiBase) || !Uri.TryCreate(ApiBase, UriKind.Absolute, out result) || result.Scheme != Uri.UriSchemeHttps || Servers == null || Groups == null;
			if (!flag)
			{
				int updateEvery = UpdateEvery;
				bool flag2 = ((updateEvery < 1 || updateEvery > 1000) ? true : false);
				flag = flag2;
			}
			bool flag3 = flag;
			if (!flag3)
			{
				bool flag2;
				switch (UpdateUnit)
				{
				case "hour":
				case "day":
				case "month":
					flag2 = true;
					break;
				default:
					flag2 = false;
					break;
				}
				flag3 = !flag2;
			}
			bool flag4 = flag3;
			if (!flag4)
			{
				decimal outlierRatio = OutlierRatio;
				bool flag2 = ((outlierRatio < 1.1m || outlierRatio > 100m) ? true : false);
				flag4 = flag2;
			}
			bool flag5 = flag4;
			if (!flag5)
			{
				int updateEvery = PageDelayMilliseconds;
				bool flag2 = ((updateEvery < 200 || updateEvery > 60000) ? true : false);
				flag5 = flag2;
			}
			bool flag6 = flag5;
			if (!flag6)
			{
				int updateEvery = TimeoutSeconds;
				bool flag2 = ((updateEvery < 5 || updateEvery > 300) ? true : false);
				flag6 = flag2;
			}
			bool flag7 = flag6;
			if (!flag7)
			{
				int updateEvery = PageSize;
				bool flag2 = ((updateEvery < 10 || updateEvery > 100) ? true : false);
				flag7 = flag2;
			}
			bool flag8 = flag7;
			if (!flag8)
			{
				decimal outlierRatio = RecencyHalfLifeDays;
				bool flag2 = ((outlierRatio < 0m || outlierRatio > 3650m) ? true : false);
				flag8 = flag2;
			}
			if (flag8)
			{
				throw new InvalidDataException("Invalid price sync settings: https API, updateEvery 1-1000, updateUnit hour|day|month, outlierRatio 1.1-100, pageDelayMilliseconds 200-60000, timeoutSeconds 5-300, pageSize 10-100, recencyHalfLifeDays 0-3650.");
			}
		}
	}

	public sealed record Entry(decimal Price, int Sources, int Kept, long UpdatedUnix);

	public sealed class Store
	{
		public int Version { get; set; } = 1;

		public long UpdatedUnix { get; set; }

		public List<string> Servers { get; set; } = new List<string>();

		public Dictionary<int, Entry> Prices { get; set; } = new Dictionary<int, Entry>();
	}

	private sealed class SyncState
	{
		public long LastSuccessUnix { get; set; }

		public long LastAttemptUnix { get; set; }

		public long LastFailureUnix { get; set; }

		public string LastResult { get; set; } = "";
	}

	public readonly record struct Vote(decimal Price, long At);

	private readonly Settings settings;

	private readonly string folder;

	private readonly string storePath;

	private readonly string statePath;

	private readonly Action<string> log;

	private readonly Func<HttpClient> client;

	private SyncState state;

	private int running;

	private readonly CancellationTokenSource stop = new CancellationTokenSource();

	private Task? task;

	public string StorePath => storePath;

	public bool HasReference => File.Exists(storePath);

	public bool Running => Volatile.Read(in running) == 1;

	public string Status => $"Prix : {(settings.Enabled ? $"mise à jour tous les {settings.UpdateEvery} {Unit()}" : "mise à jour automatique désactivée")}, {(Running ? "relevé en cours" : ((state.LastSuccessUnix > 0) ? ("dernière réussie le " + DateTimeOffset.FromUnixTimeSeconds(state.LastSuccessUnix).ToLocalTime().ToString("dd/MM HH:mm")) : "jamais mise à jour"))}{((state.LastResult.Length > 0) ? (" (" + state.LastResult + ")") : "")}.";

	public PriceSync(string pluginDirectory, Settings settings, Action<string> log, Func<HttpClient>? client = null)
	{
		settings.Validate();
		this.settings = settings;
		this.log = log;
		folder = Path.Combine(pluginDirectory, "prices");
		Directory.CreateDirectory(Path.Combine(folder, "extracts"));
		storePath = Path.Combine(folder, "reference.json");
		statePath = Path.Combine(folder, "sync-state.json");
		state = (File.Exists(statePath) ? (JsonSerializer.Deserialize<SyncState>(File.ReadAllText(statePath)) ?? new SyncState()) : new SyncState());
		this.client = client ?? ((Func<HttpClient>)(() => new HttpClient
		{
			Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds)
		}));
	}

	public bool Due(long now)
	{
		if (settings.Enabled && !Running && now >= state.LastSuccessUnix + settings.IntervalSeconds)
		{
			return now >= state.LastFailureUnix + 600;
		}
		return false;
	}

	private string Unit()
	{
		string updateUnit = settings.UpdateUnit;
		if (!(updateUnit == "hour"))
		{
			if (updateUnit == "month")
			{
				return "mois";
			}
			return "jour(s)";
		}
		return "heure(s)";
	}

	public IReadOnlyList<(string Label, string Value)> Lines(string language)
	{
		List<(string, string)> list = new List<(string, string)>
		{
			(L("Dernier relevé", "Last fetch", "Última consulta"), Running ? L("en cours", "running", "en curso") : ((state.LastSuccessUnix > 0) ? When(state.LastSuccessUnix) : L("jamais", "never", "nunca"))),
			(L("Prochain relevé", "Next fetch", "Próxima consulta"), (!settings.Enabled) ? L("automatique désactivé", "automatic fetch off", "consulta automática desactivada") : When(Math.Max(state.LastSuccessUnix + settings.IntervalSeconds, state.LastFailureUnix + 600)))
		};
		if (state.LastResult.Length > 0)
		{
			list.Add((L("Résultat", "Result", "Resultado"), state.LastResult));
		}
		return list;
		string L(string fr, string en, string es)
		{
			if (!(language == "fr"))
			{
				if (!(language == "es"))
				{
					return en;
				}
				return es;
			}
			return fr;
		}
		static string When(long unix)
		{
			return DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("dd/MM HH:mm");
		}
	}

	public bool Start(Action<bool> onDone)
	{
		if (stop.IsCancellationRequested || Interlocked.Exchange(ref running, 1) == 1)
		{
			return false;
		}
		state.LastAttemptUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
		SaveState();
		task = Task.Run(async delegate
		{
			bool ok = false;
			try
			{
				ok = await RunAsync();
			}
			catch (OperationCanceledException) when (stop.IsCancellationRequested)
			{
				log("Price sync interrupted by the mod's stop; it resumes at the next start.");
				return;
			}
			catch (Exception ex2)
			{
				state.LastFailureUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
				state.LastResult = "échec : " + ex2.GetBaseException().Message;
				log("Price sync failed (next try in 10 min): " + ex2.GetBaseException().Message);
			}
			finally
			{
				SaveState();
				Volatile.Write(ref running, 0);
			}
			try
			{
				onDone(ok);
			}
			catch (Exception ex3)
			{
				log("Price sync follow-up failed: " + ex3.GetBaseException().Message);
			}
		});
		return true;
	}

	public bool Stop(TimeSpan timeout)
	{
		stop.Cancel();
		try
		{
			return task?.Wait(timeout) ?? true;
		}
		catch (AggregateException)
		{
			return true;
		}
	}

	private async Task<bool> RunAsync()
	{
		using HttpClient http = client();
		http.DefaultRequestHeaders.UserAgent.ParseAdd("JondoDynamicEconomy/1.0");
		List<string> servers = await ServersAsync(http);
		log($"Price sync started: {servers.Count} servers ({string.Join(',', servers)}).");
		List<string> fetched = new List<string>();
		long since = Math.Max(state.LastSuccessUnix, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - settings.IntervalSeconds);
		foreach (string slug in servers)
		{
			long num = ExtractTime(Path.Combine(folder, "extracts", "mizanbot-" + slug + ".json"));
			if (num > since)
			{
				fetched.Add(slug);
				log($"Price sync: {slug} already fetched at {DateTimeOffset.FromUnixTimeSeconds(num).ToLocalTime():HH:mm}, resumed.");
				continue;
			}
			try
			{
				await FetchServerAsync(http, slug);
				fetched.Add(slug);
			}
			catch (Exception ex) when (!stop.IsCancellationRequested)
			{
				log($"Price sync: server {slug} skipped ({ex.GetBaseException().Message}); its previous extract is used if any.");
			}
		}
		string[] array = servers.Select((string s) => Path.Combine(folder, "extracts", "mizanbot-" + s + ".json")).Where(File.Exists).ToArray();
		if (array.Length == 0)
		{
			state.LastFailureUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
			state.LastResult = "aucun relevé disponible";
			log("Price sync failed: no server could be fetched (next try in 10 min).");
			return false;
		}
		Dictionary<int, List<Vote>> dictionary = ReadVotes(array);
		Store store = Merge(LoadStore(storePath), dictionary, settings.OutlierRatio, settings.RecencyHalfLifeDays, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
		store.Servers = servers.ToList();
		string text = storePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(store));
		File.Move(text, storePath, overwrite: true);
		state.LastSuccessUnix = store.UpdatedUnix;
		state.LastResult = $"{fetched.Count}/{servers.Count} serveurs relevés, {store.Prices.Count} prix";
		log($"Price sync finished: {fetched.Count}/{servers.Count} servers fetched, {dictionary.Count} items voted, {store.Prices.Count} prices in the reference.");
		return true;
	}

	private async Task<List<string>> ServersAsync(HttpClient http)
	{
		if (settings.Servers.Length != 0)
		{
			return settings.Servers.ToList();
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(await http.GetStringAsync(settings.ApiBase + "/market/servers", stop.Token));
		List<string> list = new List<string>();
		foreach (JsonElement item in jsonDocument.RootElement.GetProperty("data").GetProperty("servers").EnumerateArray())
		{
			string text = item.GetProperty("slug").GetString() ?? "";
			JsonElement value2;
			string value = (item.TryGetProperty("group", out value2) ? (value2.GetString() ?? "") : "");
			if (text.Length > 0 && text.All((char c) => char.IsAsciiLetterOrDigit(c) || c == '-') && (settings.Groups.Length == 0 || settings.Groups.Contains(value)))
			{
				list.Add(text);
			}
		}
		if (list.Count == 0)
		{
			throw new InvalidDataException("The API lists no server.");
		}
		return list;
	}

	private async Task FetchServerAsync(HttpClient http, string slug)
	{
		Dictionary<int, JsonElement> rows = new Dictionary<int, JsonElement>();
		int pages = 1;
		int total = 0;
		for (int page = 1; page <= pages; page++)
		{
			if (page > 1)
			{
				await Task.Delay(settings.PageDelayMilliseconds, stop.Token);
			}
			JsonDocument doc = null;
			int attempt = 1;
			while (doc == null)
			{
				try
				{
					JsonDocument jsonDocument = JsonDocument.Parse(await http.GetStringAsync(url(page), stop.Token));
					JsonElement property = jsonDocument.RootElement.GetProperty("data");
					if (property.GetProperty("slug").GetString() != slug || property.GetProperty("page").GetInt32() != page || (property.GetProperty("rows").GetArrayLength() == 0 && page > 1))
					{
						throw new InvalidDataException($"invalid page {page}");
					}
					doc = jsonDocument;
				}
				catch (Exception) when (attempt < 3 && !stop.IsCancellationRequested)
				{
					await Task.Delay(5000 * attempt, stop.Token);
				}
				attempt++;
			}
			JsonElement property2 = doc.RootElement.GetProperty("data");
			if (page == 1)
			{
				total = property2.GetProperty("total").GetInt32();
				int @int = property2.GetProperty("limit").GetInt32();
				if (total <= 0 || @int <= 0)
				{
					throw new InvalidDataException("empty server");
				}
				pages = (total + @int - 1) / @int;
			}
			foreach (JsonElement item in property2.GetProperty("rows").EnumerateArray())
			{
				if (item.TryGetProperty("gid", out var value) && value.TryGetInt32(out var value2) && value2 > 0)
				{
					rows.TryAdd(value2, item.Clone());
				}
			}
		}
		var value3 = new
		{
			slug = slug,
			generated_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
			total = rows.Count,
			rows = rows.Values
		};
		string text = Path.Combine(folder, "extracts", "mizanbot-" + slug + ".json");
		string text2 = text + ".tmp";
		File.WriteAllText(text2, JsonSerializer.Serialize(value3));
		File.Move(text2, text, overwrite: true);
		log($"Price sync: {slug} {rows.Count}/{total} items over {pages} pages.");
		string url(int value4)
		{
			return $"{settings.ApiBase}/market/prices?server={slug}&lang=fr&sort=seen&dir=desc&limit={settings.PageSize}&page={value4}";
		}
	}

	private static long ExtractTime(string path)
	{
		try
		{
			if (!File.Exists(path))
			{
				return 0L;
			}
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(path));
			JsonElement value;
			long value2;
			return (jsonDocument.RootElement.TryGetProperty("generated_at", out value) && value.TryGetInt64(out value2)) ? value2 : 0;
		}
		catch (Exception ex) when (((ex is JsonException || ex is IOException || ex is UnauthorizedAccessException) ? 1 : 0) != 0)
		{
			return 0L;
		}
	}

	public static Dictionary<int, List<Vote>> ReadVotes(IEnumerable<string> extracts)
	{
		Dictionary<int, List<Vote>> dictionary = new Dictionary<int, List<Vote>>();
		foreach (string extract in extracts)
		{
			using JsonDocument jsonDocument = JsonDocument.Parse(File.ReadAllBytes(extract));
			foreach (JsonElement item in jsonDocument.RootElement.GetProperty("rows").EnumerateArray())
			{
				if (item.TryGetProperty("gid", out var value) && value.TryGetInt32(out var value2) && value2 > 0 && item.TryGetProperty("game", out var value3) && value3.ValueKind == JsonValueKind.Object && value3.TryGetProperty("avg", out var value4) && value4.ValueKind == JsonValueKind.Number && value4.TryGetDecimal(out var value5) && !(value5 <= 0m))
				{
					JsonElement value6;
					long value7;
					JsonElement value8;
					long value9;
					long at = ((value3.TryGetProperty("at", out value6) && value6.TryGetInt64(out value7)) ? value7 : ((item.TryGetProperty("price_at", out value8) && value8.TryGetInt64(out value9)) ? value9 : 0));
					if (!dictionary.TryGetValue(value2, out var value10))
					{
						value10 = (dictionary[value2] = new List<Vote>());
					}
					value10.Add(new Vote(value5, at));
				}
			}
		}
		return dictionary;
	}

	public static (decimal Price, int Kept) Normalize(IReadOnlyList<Vote> votes, decimal ratio, decimal halfLifeDays = 0m, long now = 0L)
	{
		Vote[] array = (from v in votes
			where v.Price > 0m
			orderby v.Price
			select v).ToArray();
		if (array.Length == 0)
		{
			throw new ArgumentException("No price.");
		}
		if (array.Length == 1)
		{
			return (Price: array[0].Price, Kept: 1);
		}
		Vote[] array2;
		if (array.Length == 2)
		{
			array2 = ((array[1].Price <= array[0].Price * ratio) ? array : new Vote[1] { array[0] });
		}
		else
		{
			int num = array.Length / 2;
			decimal median = ((array.Length % 2 == 1) ? array[num].Price : ((array[num - 1].Price + array[num].Price) / 2m));
			array2 = array.Where((Vote v) => v.Price <= median * ratio && v.Price * ratio >= median).ToArray();
		}
		if (halfLifeDays <= 0m || now <= 0)
		{
			return (Price: array2.Average((Vote v) => v.Price), Kept: array2.Length);
		}
		double num2 = ((IEnumerable<Vote>)array2).Sum((Func<Vote, double>)Weight);
		if (num2 <= 0.0)
		{
			return (Price: array2.Average((Vote v) => v.Price), Kept: array2.Length);
		}
		return (Price: (decimal)(array2.Sum((Vote v) => (double)v.Price * Weight(v)) / num2), Kept: array2.Length);
		double Weight(Vote v)
		{
			if (v.At > 0)
			{
				return Math.Pow(0.5, (double)Math.Max(0L, now - v.At) / (double)(halfLifeDays * 86400m));
			}
			return 0.5;
		}
	}

	public static Store Merge(Store previous, Dictionary<int, List<Vote>> votes, decimal ratio, decimal halfLifeDays, long now)
	{
		Store store = new Store
		{
			UpdatedUnix = now,
			Servers = previous.Servers,
			Prices = new Dictionary<int, Entry>(previous.Prices)
		};
		foreach (var (key, list2) in votes)
		{
			var (d, kept) = Normalize(list2, ratio, halfLifeDays, now);
			store.Prices[key] = new Entry(decimal.Round(d, 2), list2.Count, kept, now);
		}
		return store;
	}

	public static Store LoadStore(string path)
	{
		if (!File.Exists(path))
		{
			return new Store();
		}
		return JsonSerializer.Deserialize<Store>(File.ReadAllText(path)) ?? new Store();
	}

	private void SaveState()
	{
		string text = statePath + ".tmp";
		File.WriteAllText(text, JsonSerializer.Serialize(state));
		File.Move(text, statePath, overwrite: true);
	}
}
