using System.Runtime.CompilerServices;
using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What the alignment quests find on the maps: reaching one does an objective, hands things over or takes them, or
/// shows the character a group nobody else sees. Read from content/dofus2/align/spots.json.
/// </summary>
internal sealed class Dofus2AlignSpots : IDofus2System
{
    private const string Tag = "alignment quests";

    /// <summary>Only: it leaves the objective to somebody else. Start: the quest it opens.</summary>
    internal sealed record Spot(int Quest, int Objective, long Map, bool Only, bool Seen, string? If, IReadOnlyList<int> Hour,
        IReadOnlyList<(int Item, int Count)> Take, IReadOnlyList<(int Item, int Count)> Give, string? Fight, int Start);

    private static readonly Lazy<ILookup<long, Spot>> _spots = new(Read);

    /// <summary>The groups shown to a character on the map it is on.</summary>
    private sealed class Sight
    {
        public long Map;
        public bool Busy;
        public Dictionary<Spot, Dofus2MonsterGroup> Foes { get; } = [];
    }

    private static readonly ConditionalWeakTable<Dofus2Player, Sight> _sights = [];

    public static IEnumerable<Spot> All => _spots.Value.SelectMany(s => s);

    private static ILookup<long, Spot> Read()
    {
        try
        {
            return JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/align/spots.json"))).RootElement.GetProperty("spots").EnumerateArray()
                .Select(s => new Spot(Dofus2AlignQuests.Number(s, "quest"), Dofus2AlignQuests.Number(s, "awaits"), s.GetProperty("map").GetInt64(),
                    Dofus2AlignQuests.Flag(s, "only"), Dofus2AlignQuests.Flag(s, "seen"), Dofus2AlignQuests.Text(s, "if"),
                    Dofus2AlignQuests.Numbers(s, "hour"), Dofus2AlignQuests.Pairs(s, "take"), Dofus2AlignQuests.Pairs(s, "give"),
                    Dofus2AlignQuests.Text(s, "fight"), Dofus2AlignQuests.Number(s, "start"))).ToLookup(s => s.Map);
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the places of the alignment quests could not be read: {ex.Message}");
            return Array.Empty<Spot>().ToLookup(s => s.Map);
        }
    }

    public bool Handles(Dofus2Player player, NetworkMessage message) => false;
    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => Task.CompletedTask;

    public Task EnterAsync(Dofus2Player player)
    {
        Dofus2AlignQuests.Remember(player);
        return Task.CompletedTask;
    }

    /// <summary>The client has emptied its map, so the groups are put on it anew.</summary>
    public Task MapShownAsync(Dofus2Player player)
    {
        _sights.Remove(player);
        return CheckAsync(player);
    }

    /// <summary>The server's hour, the one the client shows; apart for the tests.</summary>
    internal static Func<int> Hour = () => DateTime.Now.Hour;

    /// <summary>Whether the hour is within [from, to); it may go round midnight.</summary>
    internal static bool Within(int hour, int from, int to) => from <= to ? hour >= from && hour < to : hour >= from || hour < to;

    private static bool Holds(Dofus2Player player, Spot spot) =>
        Dofus2Quests.Awaits(player, spot.Quest, spot.Objective)
        && (spot.Hour is not [var from, var to] || Within(Hour(), from, to))
        && spot.Take.All(t => Dofus2AlignFights.Holds(player, t.Item, t.Count)) && Dofus2Npcs.Meets(player, spot.If);

    /// <summary>A quest has moved, or the character has come to a map: whatever is there for it now.</summary>
    public static async Task CheckAsync(Dofus2Player player)
    {
        if (!player.InWorld || player.Fight is not null) return;
        var sight = _sights.GetOrCreateValue(player);
        // What a spot does moves the quest, which asks again.
        if (sight.Busy) return;
        sight.Busy = true;
        try
        {
            if (sight.Map != player.MapId) (sight.Map, _) = (player.MapId, Clear(sight));
            var done = new HashSet<Spot>();
            while (_spots.Value[player.MapId].FirstOrDefault(s => s.Fight is null && !done.Contains(s) && Holds(player, s)) is { } spot)
            {
                done.Add(spot);
                await ReachAsync(player, spot);
            }
            await ShowFoesAsync(player, sight);
        }
        finally { sight.Busy = false; }

        static bool Clear(Sight sight)
        {
            sight.Foes.Clear();
            return true;
        }
    }

    private static async Task ReachAsync(Dofus2Player player, Spot spot)
    {
        if (spot.Seen) Dofus2AlignFights.See(player, spot.Quest, spot.Objective);
        if (spot.Only) await HandOverAsync();
        else await Dofus2Quests.ValidateObjectiveAsync(player, spot.Quest, spot.Objective, HandOverAsync);
        if (spot.Start > 0) await Dofus2Quests.StartAsync(player, spot.Start);

        async Task HandOverAsync()
        {
            foreach (var (item, count) in spot.Take) await Dofus2Jobs.TakeAsync(player, item, count);
            foreach (var (item, count) in spot.Give) await Dofus2Npcs.RunAsync(player, $"item.give:{item}:{count}");
        }
    }

    private static async Task ShowFoesAsync(Dofus2Player player, Sight sight)
    {
        foreach (var (spot, group) in sight.Foes.ToList())
        {
            if (Holds(player, spot)) continue;
            sight.Foes.Remove(spot);
            await player.Connection.SendAsync(new GameContextRemoveElementMessage { Id = group.Id });
        }
        foreach (var spot in _spots.Value[player.MapId].Where(s => s.Fight is not null && !sight.Foes.ContainsKey(s) && Holds(player, s)).ToList())
        {
            int cell = CellFor(player, sight.Foes.Values);
            if (cell < 0 || Dofus2AlignFights.GroupFor(player, spot.Fight!, cell) is not { } group)
            {
                Dofus2Log.Warn(Tag, $"no room for the fight {spot.Fight} on {player.MapId}");
                continue;
            }
            sight.Foes[spot] = group;
            await player.Connection.SendAsync(new GameRolePlayShowActorMessage { Informations = Dofus2Monsters.Actor(group) });
        }
    }

    /// <summary>A free cell the character can walk to, some steps away and near the middle of the map.</summary>
    private static int CellFor(Dofus2Player player, IEnumerable<Dofus2MonsterGroup> shown)
    {
        long map = player.MapId;
        var taken = Dofus2Npcs.On(map).Select(n => n.Cell).Concat(shown.Select(g => g.CellId)).ToHashSet();
        return Dofus2Maps.Reachable(map, player.CellId)
            .Where(c => Dofus2Maps.IsWalkable(map, c) && Dofus2Maps.IsWalkableInFight(map, c) && !Dofus2Maps.IsMapChange(map, c)
                && !taken.Contains(c) && Dofus2Maps.Distance(c, player.CellId) >= 4 && Dofus2Monsters.At(map, c) is null)
            .OrderBy(c => Dofus2Maps.Distance(c, 272)).FirstOrDefault(-1);
    }

    /// <summary>The group of its own the character has just walked onto.</summary>
    public static Dofus2MonsterGroup? FoeAt(Dofus2Player player) =>
        _sights.TryGetValue(player, out var sight) && sight.Map == player.MapId
            ? sight.Foes.Values.FirstOrDefault(g => g.CellId == player.CellId) : null;
}
