using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Jondo.DynamicEconomy;

/// <summary>
/// Prix de référence tenus à jour depuis l'API publique de MizanBot (hdv.mizanbot.net) : relevé de tous les serveurs listés par
/// l'API, normalisation où la majorité l'emporte (prix aberrants écartés), référence durable (un objet absent de tous les relevés
/// garde son dernier prix). Opération longue (une page par seconde) exécutée en arrière-plan.
/// </summary>
public sealed class PriceSync
{
    public sealed class Settings
    {
        public bool Enabled { get; set; }
        public string ApiBase { get; set; } = "https://hdv.mizanbot.net/api/v1";
        /// <summary>Serveurs à relever (slugs) ; vide = tous ceux que l'API liste.</summary>
        public string[] Servers { get; set; } = Array.Empty<string>();
        /// <summary>Groupes de serveurs retenus quand Servers est vide (classique-multi, pionnier-mono…) ; vide = tous.</summary>
        public string[] Groups { get; set; } = Array.Empty<string>();
        /// <summary>Fréquence de mise à jour : UpdateEvery × UpdateUnit (hour, day, month).</summary>
        public int UpdateEvery { get; set; } = 1;
        public string UpdateUnit { get; set; } = "day";
        /// <summary>Écart toléré autour de la médiane des serveurs : un prix plus de OutlierRatio fois au-dessus ou au-dessous est écarté.</summary>
        public decimal OutlierRatio { get; set; } = 2;
        public int PageDelayMilliseconds { get; set; } = 1000;
        /// <summary>Objets par page demandés à l'API (100 au plus).</summary>
        public int PageSize { get; set; } = 100;
        /// <summary>Poids d'un prix divisé par deux tous les RecencyHalfLifeDays jours depuis son relevé en jeu ; 0 = tous les prix pèsent pareil.</summary>
        public decimal RecencyHalfLifeDays { get; set; } = 7;
        public int TimeoutSeconds { get; set; } = 30;

        public long IntervalSeconds => UpdateUnit switch { "hour" => 3600L, "day" => 86400L, "month" => 30L * 86400L, _ => 86400L } * UpdateEvery;

        public void Validate()
        {
            if (string.IsNullOrWhiteSpace(ApiBase) || !Uri.TryCreate(ApiBase, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps ||
                Servers == null || Groups == null || UpdateEvery is < 1 or > 1000 || UpdateUnit is not ("hour" or "day" or "month") ||
                OutlierRatio is < 1.1m or > 100 || PageDelayMilliseconds is < 200 or > 60000 || TimeoutSeconds is < 5 or > 300 ||
                PageSize is < 10 or > 100 || RecencyHalfLifeDays is < 0 or > 3650)
                throw new InvalidDataException("Invalid price sync settings: https API, updateEvery 1-1000, updateUnit hour|day|month, outlierRatio 1.1-100, pageDelayMilliseconds 200-60000, timeoutSeconds 5-300, pageSize 10-100, recencyHalfLifeDays 0-3650.");
        }
    }

    /// <summary>Prix retenu pour un objet : valeur, serveurs ayant voté, votes retenus, date de calcul.</summary>
    public sealed record Entry(decimal Price, int Sources, int Kept, long UpdatedUnix);
    public sealed class Store
    {
        public int Version { get; set; } = 1;
        public long UpdatedUnix { get; set; }
        public List<string> Servers { get; set; } = new();
        public Dictionary<int, Entry> Prices { get; set; } = new();
    }
    private sealed class SyncState { public long LastSuccessUnix { get; set; } public long LastAttemptUnix { get; set; } public long LastFailureUnix { get; set; } public string LastResult { get; set; } = ""; }

    private readonly Settings settings;
    private readonly string folder, storePath, statePath;
    private readonly Action<string> log;
    private readonly Func<HttpClient> client;
    private SyncState state;
    private int running;

    public PriceSync(string pluginDirectory, Settings settings, Action<string> log, Func<HttpClient>? client = null)
    {
        settings.Validate();
        this.settings = settings; this.log = log;
        folder = Path.Combine(pluginDirectory, "prices");
        Directory.CreateDirectory(Path.Combine(folder, "extracts"));
        storePath = Path.Combine(folder, "reference.json");
        statePath = Path.Combine(folder, "sync-state.json");
        state = File.Exists(statePath) ? JsonSerializer.Deserialize<SyncState>(File.ReadAllText(statePath)) ?? new() : new();
        this.client = client ?? (() => new HttpClient { Timeout = TimeSpan.FromSeconds(settings.TimeoutSeconds) });
    }

    public string StorePath => storePath;
    public bool HasReference => File.Exists(storePath);
    public bool Running => Volatile.Read(ref running) == 1;
    public bool Due(long now) => settings.Enabled && !Running && now >= state.LastSuccessUnix + settings.IntervalSeconds && now >= state.LastFailureUnix + 600;

    public string Status => $"Prix : {(settings.Enabled ? $"mise à jour tous les {settings.UpdateEvery} {Unit()}" : "mise à jour automatique désactivée")}, " +
        $"{(Running ? "relevé en cours" : state.LastSuccessUnix > 0 ? "dernière réussie le " + DateTimeOffset.FromUnixTimeSeconds(state.LastSuccessUnix).ToLocalTime().ToString("dd/MM HH:mm") : "jamais mise à jour")}" +
        $"{(state.LastResult.Length > 0 ? " (" + state.LastResult + ")" : "")}.";
    private string Unit() => settings.UpdateUnit switch { "hour" => "heure(s)", "month" => "mois", _ => "jour(s)" };

    /// <summary>Carte « Dernier relevé » de la fenêtre des réglages.</summary>
    public IReadOnlyList<(string Label, string Value)> Lines(string language)
    {
        string L(string fr, string en, string es, string ru) => language == "fr" ? fr : language == "es" ? es : language == "ru" ? ru : en;
        string When(long unix) => DateTimeOffset.FromUnixTimeSeconds(unix).ToLocalTime().ToString("dd/MM HH:mm");
        var lines = new List<(string, string)>
        {
            (L("Dernier relevé", "Last fetch", "Última consulta", "Последнее обновление"), Running ? L("en cours", "running", "en curso", "идет") : state.LastSuccessUnix > 0 ? When(state.LastSuccessUnix) : L("jamais", "never", "nunca", "никогда")),
            (L("Prochain relevé", "Next fetch", "Próxima consulta", "Следующее обновление"), !settings.Enabled ? L("automatique désactivé", "automatic fetch off", "consulta automática desactivada", "автоматическое обновление выключено")
                : When(Math.Max(state.LastSuccessUnix + settings.IntervalSeconds, state.LastFailureUnix + 600))),
        };
        if (state.LastResult.Length > 0) lines.Add((L("Résultat", "Result", "Resultado", "Результат"), state.LastResult));
        return lines;
    }

    /// <summary>Lance le relevé en arrière-plan ; onDone(true) quand la référence a été réécrite. Faux si un relevé tourne déjà.</summary>
    public bool Start(Action<bool> onDone)
    {
        if (stop.IsCancellationRequested || Interlocked.Exchange(ref running, 1) == 1) return false;
        state.LastAttemptUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); SaveState();
        task = Task.Run(async () =>
        {
            bool ok = false;
            try { ok = await RunAsync(); }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
                // Arrêt du mod : les serveurs déjà relevés sont gardés, le relevé reprend au prochain démarrage.
                log("Price sync interrupted by the mod's stop; it resumes at the next start.");
                return;
            }
            catch (Exception ex) { state.LastFailureUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); state.LastResult = "échec : " + ex.GetBaseException().Message; log("Price sync failed (next try in 10 min): " + ex.GetBaseException().Message); }
            finally { SaveState(); Volatile.Write(ref running, 0); }
            try { onDone(ok); } catch (Exception ex) { log("Price sync follow-up failed: " + ex.GetBaseException().Message); }
        });
        return true;
    }

    private readonly CancellationTokenSource stop = new();
    private Task? task;

    /// <summary>Arrêt du mod : interrompt le relevé en cours et l'attend au plus <paramref name="timeout"/>. Vrai s'il est terminé.</summary>
    public bool Stop(TimeSpan timeout)
    {
        stop.Cancel();
        try { return task?.Wait(timeout) ?? true; }
        catch (AggregateException) { return true; }
    }

    private async Task<bool> RunAsync()
    {
        using var http = client();
        http.DefaultRequestHeaders.UserAgent.ParseAdd("JondoDynamicEconomy/1.0");
        var servers = await ServersAsync(http);
        log($"Price sync started: {servers.Count} servers ({string.Join(',', servers)}).");
        var fetched = new List<string>();
        // Reprise : un serveur déjà relevé depuis la dernière réussite (relevé interrompu par un arrêt) et dans l'intervalle n'est pas relevé de nouveau.
        long since = Math.Max(state.LastSuccessUnix, DateTimeOffset.UtcNow.ToUnixTimeSeconds() - settings.IntervalSeconds);
        foreach (string slug in servers)
        {
            long done = ExtractTime(Path.Combine(folder, "extracts", $"mizanbot-{slug}.json"));
            if (done > since) { fetched.Add(slug); log($"Price sync: {slug} already fetched at {DateTimeOffset.FromUnixTimeSeconds(done).ToLocalTime():HH:mm}, resumed."); continue; }
            try { await FetchServerAsync(http, slug); fetched.Add(slug); }
            catch (Exception ex) when (!stop.IsCancellationRequested) { log($"Price sync: server {slug} skipped ({ex.GetBaseException().Message}); its previous extract is used if any."); }
        }
        var extracts = servers.Select(s => Path.Combine(folder, "extracts", $"mizanbot-{s}.json")).Where(File.Exists).ToArray();
        if (extracts.Length == 0) { state.LastFailureUnix = DateTimeOffset.UtcNow.ToUnixTimeSeconds(); state.LastResult = "aucun relevé disponible"; log("Price sync failed: no server could be fetched (next try in 10 min)."); return false; }
        var votes = ReadVotes(extracts);
        var previous = LoadStore(storePath);
        var merged = Merge(previous, votes, settings.OutlierRatio, settings.RecencyHalfLifeDays, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
        merged.Servers = servers.ToList();
        string temp = storePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(merged));
        File.Move(temp, storePath, true);
        state.LastSuccessUnix = merged.UpdatedUnix;
        state.LastResult = $"{fetched.Count}/{servers.Count} serveurs relevés, {merged.Prices.Count} prix";
        log($"Price sync finished: {fetched.Count}/{servers.Count} servers fetched, {votes.Count} items voted, {merged.Prices.Count} prices in the reference.");
        return true;
    }

    private async Task<List<string>> ServersAsync(HttpClient http)
    {
        if (settings.Servers.Length > 0) return settings.Servers.ToList();
        using var doc = JsonDocument.Parse(await http.GetStringAsync($"{settings.ApiBase}/market/servers", stop.Token));
        var list = new List<string>();
        foreach (var s in doc.RootElement.GetProperty("data").GetProperty("servers").EnumerateArray())
        {
            string slug = s.GetProperty("slug").GetString() ?? "";
            string group = s.TryGetProperty("group", out var g) ? g.GetString() ?? "" : "";
            if (slug.Length > 0 && slug.All(c => char.IsAsciiLetterOrDigit(c) || c == '-') && (settings.Groups.Length == 0 || settings.Groups.Contains(group)))
                list.Add(slug);
        }
        if (list.Count == 0) throw new InvalidDataException("The API lists no server.");
        return list;
    }

    private async Task FetchServerAsync(HttpClient http, string slug)
    {
        string url(int page) => $"{settings.ApiBase}/market/prices?server={slug}&lang=fr&sort=seen&dir=desc&limit={settings.PageSize}&page={page}";
        var rows = new Dictionary<int, JsonElement>();
        int pages = 1, total = 0;
        for (int page = 1; page <= pages; page++)
        {
            if (page > 1) await Task.Delay(settings.PageDelayMilliseconds, stop.Token);
            JsonDocument? doc = null;
            for (int attempt = 1; doc == null; attempt++)
            {
                try
                {
                    var candidate = JsonDocument.Parse(await http.GetStringAsync(url(page), stop.Token));
                    var data = candidate.RootElement.GetProperty("data");
                    if (data.GetProperty("slug").GetString() != slug || data.GetProperty("page").GetInt32() != page || data.GetProperty("rows").GetArrayLength() == 0 && page > 1)
                        throw new InvalidDataException($"invalid page {page}");
                    doc = candidate;
                }
                catch (Exception) when (attempt < 3 && !stop.IsCancellationRequested) { await Task.Delay(5000 * attempt, stop.Token); }
            }
            var d = doc.RootElement.GetProperty("data");
            if (page == 1)
            {
                total = d.GetProperty("total").GetInt32(); int limit = d.GetProperty("limit").GetInt32();
                if (total <= 0 || limit <= 0) throw new InvalidDataException("empty server");
                pages = (total + limit - 1) / limit;
            }
            foreach (var row in d.GetProperty("rows").EnumerateArray())
                if (row.TryGetProperty("gid", out var id) && id.TryGetInt32(out int gid) && gid > 0) rows.TryAdd(gid, row.Clone());
        }
        var extract = new { slug, generated_at = DateTimeOffset.UtcNow.ToUnixTimeSeconds(), total = rows.Count, rows = rows.Values };
        string path = Path.Combine(folder, "extracts", $"mizanbot-{slug}.json"), temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(extract));
        File.Move(temp, path, true);
        log($"Price sync: {slug} {rows.Count}/{total} items over {pages} pages.");
    }

    /// <summary>Date d'écriture d'un relevé (champ generated_at), 0 s'il est absent ou illisible.</summary>
    private static long ExtractTime(string path)
    {
        try
        {
            if (!File.Exists(path)) return 0;
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            return doc.RootElement.TryGetProperty("generated_at", out var g) && g.TryGetInt64(out long t) ? t : 0;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { return 0; }
    }

    /// <summary>Un prix relevé sur un serveur et la date de ce relevé en jeu (secondes Unix, 0 si inconnue).</summary>
    public readonly record struct Vote(decimal Price, long At);

    /// <summary>Votes par objet : le prix moyen en jeu (game.avg) de chaque relevé, daté par game.at (à défaut price_at).</summary>
    public static Dictionary<int, List<Vote>> ReadVotes(IEnumerable<string> extracts)
    {
        var votes = new Dictionary<int, List<Vote>>();
        foreach (string path in extracts)
        {
            using var doc = JsonDocument.Parse(File.ReadAllBytes(path));
            foreach (var row in doc.RootElement.GetProperty("rows").EnumerateArray())
            {
                if (!row.TryGetProperty("gid", out var id) || !id.TryGetInt32(out int gid) || gid <= 0) continue;
                if (!row.TryGetProperty("game", out var game) || game.ValueKind != JsonValueKind.Object || !game.TryGetProperty("avg", out var avg) ||
                    avg.ValueKind != JsonValueKind.Number || !avg.TryGetDecimal(out decimal price) || price <= 0) continue;
                long at = game.TryGetProperty("at", out var a) && a.TryGetInt64(out long t) ? t
                    : row.TryGetProperty("price_at", out var pa) && pa.TryGetInt64(out long t2) ? t2 : 0;
                if (!votes.TryGetValue(gid, out var list)) votes[gid] = list = new();
                list.Add(new Vote(price, at));
            }
        }
        return votes;
    }

    /// <summary>
    /// La majorité l'emporte : médiane des serveurs, prix à plus de <paramref name="ratio"/> fois au-dessus ou au-dessous écartés ;
    /// puis moyenne des prix retenus où les plus récents pèsent plus (poids divisé par deux tous les <paramref name="halfLifeDays"/> jours).
    /// Deux serveurs en désaccord (pas de majorité) : le moins cher. Un seul : sa valeur.
    /// </summary>
    public static (decimal Price, int Kept) Normalize(IReadOnlyList<Vote> votes, decimal ratio, decimal halfLifeDays = 0, long now = 0)
    {
        var sorted = votes.Where(v => v.Price > 0).OrderBy(v => v.Price).ToArray();
        if (sorted.Length == 0) throw new ArgumentException("No price.");
        if (sorted.Length == 1) return (sorted[0].Price, 1);
        Vote[] kept;
        if (sorted.Length == 2) kept = sorted[1].Price <= sorted[0].Price * ratio ? sorted : new[] { sorted[0] };
        else
        {
            int m = sorted.Length / 2;
            decimal median = sorted.Length % 2 == 1 ? sorted[m].Price : (sorted[m - 1].Price + sorted[m].Price) / 2m;
            kept = sorted.Where(v => v.Price <= median * ratio && v.Price * ratio >= median).ToArray();
        }
        if (halfLifeDays <= 0 || now <= 0) return (kept.Average(v => v.Price), kept.Length);
        double Weight(Vote v) => v.At <= 0 ? 0.5 : Math.Pow(0.5, Math.Max(0, now - v.At) / (double)(halfLifeDays * 86400m));
        double total = kept.Sum(Weight);
        if (total <= 0) return (kept.Average(v => v.Price), kept.Length);
        return ((decimal)(kept.Sum(v => (double)v.Price * Weight(v)) / total), kept.Length);
    }

    /// <summary>Nouvelle référence : prix recalculés pour les objets votés, les autres gardent leur dernier prix.</summary>
    public static Store Merge(Store previous, Dictionary<int, List<Vote>> votes, decimal ratio, decimal halfLifeDays, long now)
    {
        var merged = new Store { UpdatedUnix = now, Servers = previous.Servers, Prices = new Dictionary<int, Entry>(previous.Prices) };
        foreach (var (gid, values) in votes)
        {
            var (price, kept) = Normalize(values, ratio, halfLifeDays, now);
            merged.Prices[gid] = new Entry(decimal.Round(price, 2), values.Count, kept, now);
        }
        return merged;
    }

    public static Store LoadStore(string path) =>
        File.Exists(path) ? JsonSerializer.Deserialize<Store>(File.ReadAllText(path)) ?? new Store() : new Store();

    private void SaveState()
    {
        string temp = statePath + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(state));
        File.Move(temp, statePath, true);
    }
}
