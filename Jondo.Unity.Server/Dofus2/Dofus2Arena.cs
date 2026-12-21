using System.Collections;
using System.Collections.Concurrent;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A character the Kolizeum puts in a team when there are not enough players: it fights on its own.</summary>
internal sealed record Dofus2ArenaBot(int Id, string Name, int Breed, int Level, int Power, IReadOnlyList<int> Spells, EntityLook Look);

/// <summary>
/// The 2.07 Kolizeum: three against three, registered alone (the client's pvpArena window, PvpArenaTypeEnum
/// ARENA_TYPE_3VS3). The server makes the teams from the real players queued; only when there are not enough of
/// them after a while do simulated characters of their level fill the empty places. The fights take place in the
/// Kolizeum's arenas, the nameless maps beside the rooms the client names «Kolizeum» (in the Cania mountains), and
/// the players are back where they were afterwards. Ratings, best ratings and the day's fights are kept in their own
/// Dofus2Arena table.
/// </summary>
internal static class Dofus2Arena
{
    private const string Tag = "arena";
    private const int Mode = 3; // PvpArenaTypeEnum.ARENA_TYPE_3VS3
    private const int StepRegistered = 0, StepStartingFight = 2, StepUnregistered = 3;
    private const int KolizetonId = 12736;

    /// <summary>The level from which the client's banner offers the Kolizeum (Banner.checkConquest).</summary>
    public const int MinimumLevel = 50;
    private static readonly TimeSpan AnswerTime = TimeSpan.FromSeconds(30);

    private static readonly string[] Syllables =
        ["ka", "ru", "mi", "tor", "lan", "vek", "sa", "dun", "ri", "bo", "el", "fa", "zo", "nar", "ti", "gor", "lu", "mek"];

    private sealed class Entry
    {
        public required Dofus2Player Player { get; init; }
        public DateTime Since { get; init; } = DateTime.UtcNow;
        public Match? Match { get; set; }
    }

    /// <summary>A fight found: two teams of real players, filled with simulated characters, waiting for answers.</summary>
    private sealed class Match
    {
        public int FightId { get; init; }
        public List<Entry>[] Teams { get; } = [[], []];
        public List<Dofus2ArenaBot>[] Bots { get; } = [[], []];
        public HashSet<long> Accepted { get; } = [];
        public bool Closed { get; set; }
        public IEnumerable<Entry> Everyone => Teams[0].Concat(Teams[1]);
    }

    private static readonly Dictionary<long, Entry> Queue = [];
    private static readonly object QueueGate = new();
    private static Dictionary<int, List<long>> _mapsOfArea = [];
    private static List<long> _kolizeumMaps = [];
    private static List<long> _arenaMaps = [];
    private static Dictionary<int, int> _areaOfSubArea = [];
    private static readonly ConcurrentDictionary<long, int> FightCells = new();
    private static int _fightIds;
    private static int _botIds = 1_000_000_000;
    private static readonly object Gate = new();
    private static bool _tableReady;

    /// <summary>How long a player waits for real players before simulated characters fill the teams.</summary>
    private static readonly TimeSpan RealPlayersWait = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan SearchEvery = TimeSpan.FromSeconds(3);
    private const int TeamSize = 3;

    public static void Open(string clientFolder)
    {
        var mapsOfArea = new Dictionary<int, List<long>>();
        var areaOfSubArea = new Dictionary<int, int>();
        foreach (var subArea in D2oFile.Open(Path.Combine(clientFolder, "data", "common", "SubAreas.d2o")).ReadAll())
        {
            int area = Convert.ToInt32(subArea["areaId"]);
            areaOfSubArea[Convert.ToInt32(subArea["id"])] = area;
            if (!mapsOfArea.TryGetValue(area, out var maps)) mapsOfArea[area] = maps = [];
            foreach (var map in subArea.GetValueOrDefault("mapIds") as IList ?? Array.Empty<object>())
                maps.Add(Convert.ToInt64(map));
        }
        _mapsOfArea = mapsOfArea;
        _areaOfSubArea = areaOfSubArea;

        // The rooms the client itself names «Kolizeum» (MapPositions), the name of its Kolizeum chat channel
        // (ChatChannels 13, CHANNEL_ARENA), in the Cania mountains; the arenas are the nameless maps at the same
        // world position that draw both teams' placement cells.
        var common = Path.Combine(clientFolder, "data", "common");
        var texts = D2iFile.Open(Path.Combine(clientFolder, "data", "i18n", "i18n_fr.d2i"));
        var channel = D2oFile.Open(Path.Combine(common, "ChatChannels.d2o")).ReadAll().FirstOrDefault(c => Convert.ToInt32(c["id"]) == 13);
        string? name = channel is null ? null : texts.GetText(Convert.ToInt32(channel["nameId"]));
        _kolizeumMaps = name is null ? [] : D2oFile.Open(Path.Combine(common, "MapPositions.d2o")).ReadAll()
            .Where(m => m.GetValueOrDefault("nameId") is { } id && Convert.ToInt32(id) > 0 && texts.GetText(Convert.ToInt32(id)) == name)
            .Select(m => Convert.ToInt64(m["id"])).ToList();
        var positions = D2oFile.Open(Path.Combine(common, "MapPositions.d2o")).ReadAll().ToList();
        var roomPlaces = positions.Where(m => _kolizeumMaps.Contains(Convert.ToInt64(m["id"])))
            .Select(m => (Convert.ToInt32(m["posX"]), Convert.ToInt32(m["posY"]))).ToHashSet();
        _arenaMaps = positions
            .Where(m => roomPlaces.Contains((Convert.ToInt32(m["posX"]), Convert.ToInt32(m["posY"]))))
            .Where(m => m.GetValueOrDefault("nameId") is not { } id || Convert.ToInt32(id) <= 0)
            .Select(m => Convert.ToInt64(m["id"]))
            .Where(m => Dofus2Maps.PlacementCells(m) is { Red.Count: >= TeamSize, Blue.Count: >= TeamSize })
            .OrderBy(m => m).ToList();
        Dofus2Log.Info(Tag, $"{_kolizeumMaps.Count} Kolizeum rooms, {_arenaMaps.Count} arenas: {string.Join(", ", _arenaMaps)}");
    }

    // ----- the queue ------------------------------------------------------------------------------------------

    public static async Task RegisterAsync(Dofus2Player player)
    {
        if (player.Fight is not null) return;
        if (player.Level < MinimumLevel)
        {
            await player.Connection.SendAsync(Status(false, StepUnregistered));
            return;
        }
        lock (QueueGate) Queue[player.Character.Id] = new Entry { Player = player };
        await player.Connection.SendAsync(Status(true, StepRegistered));
        Dofus2Log.Info(Tag, $"{player.Character.Name} registers");
        SearchLater();
    }

    public static async Task UnregisterAsync(Dofus2Player player)
    {
        Entry? entry;
        lock (QueueGate)
        {
            Queue.Remove(player.Character.Id, out entry);
        }
        if (entry?.Match is { } match) await RefuseAsync(match, entry);
        await player.Connection.SendAsync(Status(false, StepUnregistered));
    }

    /// <summary>The character left the game: it leaves the queue too, and turns down a fight it was offered.</summary>
    public static void Forget(Dofus2Player player)
    {
        Entry? entry;
        lock (QueueGate) Queue.Remove(player.Character.Id, out entry);
        if (entry?.Match is { } match) _ = RefuseAsync(match, entry);
    }

    private static GameRolePlayArenaRegistrationStatusMessage Status(bool registered, int step) =>
        new() { Registered = registered, Step = (uint)step, BattleMode = Mode };

    private static void SearchLater() => _ = Task.Delay(SearchEvery).ContinueWith(_ => SearchAsync());

    /// <summary>
    /// Makes a fight from the queue: six real players when there are six; otherwise, once the one waiting longest
    /// has waited <see cref="RealPlayersWait"/>, the real players there are, and simulated characters for the rest.
    /// Teams are dealt by rating (1-2-2-1) so they come out even.
    /// </summary>
    private static async Task SearchAsync()
    {
        Match? match = null;
        bool anyoneLeft;
        lock (QueueGate)
        {
            var waiting = Queue.Values.Where(e => e.Match is null).OrderBy(e => e.Since).ToList();
            bool full = waiting.Count >= 2 * TeamSize;
            if (full || (waiting.Count > 0 && DateTime.UtcNow - waiting[0].Since >= RealPlayersWait))
            {
                var chosen = waiting.Take(2 * TeamSize).OrderByDescending(e => RatingOf(e.Player)).ToList();
                match = new Match { FightId = Interlocked.Increment(ref _fightIds) };
                for (int i = 0; i < chosen.Count; i++)
                {
                    int team = (i % 4) is 0 or 3 ? 0 : 1;
                    if (match.Teams[team].Count >= TeamSize) team = 1 - team;
                    match.Teams[team].Add(chosen[i]);
                    chosen[i].Match = match;
                }
                int level = (int)Math.Round(chosen.Average(e => e.Player.Level));
                for (int team = 0; team < 2; team++)
                    while (match.Teams[team].Count + match.Bots[team].Count < TeamSize) match.Bots[team].Add(MakeBot(level));
            }
            anyoneLeft = Queue.Values.Any(e => e.Match is null);
        }
        if (anyoneLeft) SearchLater();
        if (match is null) return;

        Dofus2Log.Info(Tag, $"fight {match.FightId}: {match.Everyone.Count()} real players, " +
                            $"{match.Bots[0].Count + match.Bots[1].Count} simulated");
        for (int team = 0; team < 2; team++)
        {
            var allies = match.Teams[team].Select(e => (uint)e.Player.ActorId).Concat(match.Bots[team].Select(b => (uint)b.Id)).ToList();
            foreach (var entry in match.Teams[team])
            {
                await entry.Player.Connection.SendAsync(new GameRolePlayArenaFightPropositionMessage
                {
                    FightId = (uint)match.FightId, AlliesId = allies, Duration = (uint)AnswerTime.TotalSeconds,
                });
            }
        }
        await Task.Delay(TimeSpan.FromSeconds(1));
        for (int team = 0; team < 2; team++)
            foreach (var bot in match.Bots[team])
                await TellTeamAsync(match, team, bot.Id, true);
        _ = Task.Delay(AnswerTime).ContinueWith(async _ =>
        {
            foreach (var entry in match.Everyone.Where(e => !match.Accepted.Contains(e.Player.Character.Id)).ToList())
                await RefuseAsync(match, entry);
        });
    }

    private static Task TellTeamAsync(Match match, int team, int fighterId, bool accepted) =>
        Task.WhenAll(match.Teams[team].Select(e => e.Player.Connection.SendAsync(new GameRolePlayArenaFighterStatusMessage
        {
            FightId = match.FightId, PlayerId = (uint)fighterId, Accepted = accepted,
        })));

    public static async Task AnswerAsync(Dofus2Player player, int fightId, bool accept)
    {
        Entry? entry;
        lock (QueueGate) Queue.TryGetValue(player.Character.Id, out entry);
        if (entry?.Match is not { } match || match.FightId != fightId || match.Closed) return;
        if (!accept)
        {
            await RefuseAsync(match, entry);
            return;
        }
        bool everyone;
        lock (QueueGate)
        {
            match.Accepted.Add(player.Character.Id);
            everyone = match.Everyone.All(e => match.Accepted.Contains(e.Player.Character.Id)) && !match.Closed;
            if (everyone)
            {
                match.Closed = true;
                foreach (var e in match.Everyone) Queue.Remove(e.Player.Character.Id);
            }
        }
        int team = match.Teams[0].Contains(entry) ? 0 : 1;
        await TellTeamAsync(match, team, player.ActorId, true);
        if (!everyone) return;

        foreach (var e in match.Everyone) await e.Player.Connection.SendAsync(Status(false, StepStartingFight));
        await Task.Delay(TimeSpan.FromSeconds(1));
        var players = match.Teams.Select(t => (IReadOnlyList<Dofus2Player>)t.Select(e => e.Player).Where(p => p.Fight is null).ToList()).ToArray();
        long map = ArenaMapFor(match.Teams[0].Concat(match.Teams[1]).First().Player);
        Dofus2Log.Info(Tag, $"fight {match.FightId} on {map}: {string.Join(", ", players[0].Select(p => p.Character.Name).Concat(match.Bots[0].Select(b => b.Name)))}" +
                            $" against {string.Join(", ", players[1].Select(p => p.Character.Name).Concat(match.Bots[1].Select(b => b.Name)))}");
        await Dofus2Fight.StartArenaAsync(map, players, match.Bots);
    }

    /// <summary>
    /// Somebody turned the fight down (or did not answer): it leaves the Kolizeum, the others go back to waiting,
    /// first in line.
    /// </summary>
    private static async Task RefuseAsync(Match match, Entry refuser)
    {
        lock (QueueGate)
        {
            if (match.Closed) return;
            match.Closed = true;
            Queue.Remove(refuser.Player.Character.Id);
            foreach (var e in match.Everyone) e.Match = null;
        }
        Dofus2Log.Info(Tag, $"{refuser.Player.Character.Name} turns fight {match.FightId} down");
        // The client of whoever refused unregisters on its own status; the others go back to «registered».
        await Task.WhenAll(match.Everyone.Select(e => e.Player.Connection.SendAsync(new GameRolePlayArenaFighterStatusMessage
        {
            FightId = match.FightId, PlayerId = (uint)refuser.Player.ActorId, Accepted = false,
        })));
        SearchLater();
    }

    // ----- the simulated characters ---------------------------------------------------------------------------

    private static Dofus2ArenaBot MakeBot(int level)
    {
        var breeds = Enumerable.Range(1, 15).Where(b => DamageSpells(b, level).Count > 0).ToList();
        int breed = breeds[Random.Shared.Next(breeds.Count)];
        bool female = Random.Shared.Next(2) == 1;
        string name = string.Concat(Enumerable.Range(0, Random.Shared.Next(2, 4)).Select(_ => Syllables[Random.Shared.Next(Syllables.Length)]));
        name = char.ToUpperInvariant(name[0]) + name[1..];
        // Its characteristic points all go to its damage, as a player's would.
        int power = 5 * (level - 1);
        return new Dofus2ArenaBot(Interlocked.Increment(ref _botIds), name, breed, level, power, DamageSpells(breed, level),
            Dofus2Looks.Character(breed, female, default));
    }

    /// <summary>A class's spells that hurt, open at that level.</summary>
    private static List<int> DamageSpells(int breed, int level) =>
        Dofus2Spells.Known(breed, level).Where(id => Dofus2Spells.Level(id, 1) is { Damages.Count: > 0 }).ToList();

    // ----- the arena map --------------------------------------------------------------------------------------

    /// <summary>One of the Kolizeum's arenas; failing those, an open map of the player's area.</summary>
    private static long ArenaMapFor(Dofus2Player player)
    {
        if (_arenaMaps.Count > 0) return _arenaMaps[Random.Shared.Next(_arenaMaps.Count)];
        int area = _areaOfSubArea.GetValueOrDefault(Dofus2Maps.SubAreaOf(player.MapId), -1);
        var candidates = _mapsOfArea.GetValueOrDefault(area, [])
            .Where(m => m != player.MapId && m != Dofus2Maps.Start.MapId && Dofus2Maps.Exists(m))
            .Where(m => FightCells.GetOrAdd(m, id => Enumerable.Range(0, 560).Count(c => Dofus2Maps.IsWalkableInFight(id, c))) >= 200)
            .ToList();
        return candidates.Count > 0 ? candidates[Random.Shared.Next(candidates.Count)] : player.MapId;
    }

    // ----- the ratings ----------------------------------------------------------------------------------------

    private sealed class Rating
    {
        public int Value, Best, BestToday, FightsToday, WinsToday;
        public string Day = "";
    }

    private static string Today => DateTime.Now.ToString("yyyy-MM-dd");

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (!_tableReady)
        {
            using var create = connection.CreateCommand();
            create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Arena (CharacterId INTEGER PRIMARY KEY, Rating INTEGER NOT NULL, " +
                                 "Best INTEGER NOT NULL, BestToday INTEGER NOT NULL, Day TEXT NOT NULL, " +
                                 "FightsToday INTEGER NOT NULL, WinsToday INTEGER NOT NULL);";
            create.ExecuteNonQuery();
            _tableReady = true;
        }
        return connection;
    }

    private static Rating Load(Dofus2Player player)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Rating, Best, BestToday, Day, FightsToday, WinsToday FROM Dofus2Arena WHERE CharacterId = $id;";
            select.Parameters.AddWithValue("$id", player.Character.Id);
            using var reader = select.ExecuteReader();
            // A character starts at the rating its level is worth (the 3.x ladder's starting rating).
            int start = KoliseoLadder.StartingRating(player.Level);
            var rating = reader.Read()
                ? new Rating
                {
                    Value = reader.GetInt32(0), Best = reader.GetInt32(1), BestToday = reader.GetInt32(2), Day = reader.GetString(3),
                    FightsToday = reader.GetInt32(4), WinsToday = reader.GetInt32(5),
                }
                : new Rating { Value = start, Best = start, BestToday = start, Day = Today };
            if (rating.Day != Today)
            {
                rating.Day = Today;
                rating.BestToday = rating.Value;
                rating.FightsToday = rating.WinsToday = 0;
            }
            return rating;
        }
    }

    private static void Save(Dofus2Player player, Rating rating)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var upsert = connection.CreateCommand();
            upsert.CommandText = "INSERT OR REPLACE INTO Dofus2Arena (CharacterId, Rating, Best, BestToday, Day, FightsToday, WinsToday) " +
                                 "VALUES ($id, $r, $b, $bt, $d, $f, $w);";
            upsert.Parameters.AddWithValue("$id", player.Character.Id);
            upsert.Parameters.AddWithValue("$r", rating.Value);
            upsert.Parameters.AddWithValue("$b", rating.Best);
            upsert.Parameters.AddWithValue("$bt", rating.BestToday);
            upsert.Parameters.AddWithValue("$d", rating.Day);
            upsert.Parameters.AddWithValue("$f", rating.FightsToday);
            upsert.Parameters.AddWithValue("$w", rating.WinsToday);
            upsert.ExecuteNonQuery();
        }
    }

    /// <summary>The window's ratings and the day's fights.</summary>
    public static GameRolePlayArenaUpdatePlayerInfosMessage InfosOf(Dofus2Player player)
    {
        var rating = Load(player);
        return new GameRolePlayArenaUpdatePlayerInfosMessage
        {
            Rank = (uint)rating.Value, BestDailyRank = (uint)rating.BestToday, BestRank = (uint)rating.Best,
            VictoryCount = (uint)rating.WinsToday, ArenaFightcount = (uint)rating.FightsToday,
        };
    }

    public static int RatingOf(Dofus2Player player) => Load(player).Value;

    /// <summary>
    /// A Kolizeum fight is over: the rating moves by the 3.x ladder's Elo on the two teams' average ratings (a
    /// simulated character counts at its level's starting rating), and the day's counters go up. Returns the change.
    /// </summary>
    public static int Finish(Dofus2Player player, bool won, double mine, double theirs)
    {
        var rating = Load(player);
        int delta = (int)Math.Round(KoliseoLadder.K * ((won ? 1 : 0) - KoliseoLadder.Expected(mine, theirs)));
        rating.Value = Math.Max(0, rating.Value + delta);
        rating.Best = Math.Max(rating.Best, rating.Value);
        rating.BestToday = Math.Max(rating.BestToday, rating.Value);
        rating.FightsToday++;
        if (won) rating.WinsToday++;
        Save(player, rating);
        Dofus2Log.Info(Tag, $"{player.Character.Name} {(won ? "wins" : "loses")}: rating {rating.Value} ({delta:+#;-#;0})");
        return delta;
    }

    /// <summary>What a won Kolizeum fight gives: a Kolizeton.</summary>
    public static Dictionary<int, int> Loot(bool won) => won && Dofus2Items.Exists(KolizetonId) ? new() { [KolizetonId] = 1 } : [];
}
