using System.Collections.Concurrent;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The quests of the two cities and of their orders: which one comes next for a character, and the alignment value
/// and the order rank the finished ones give. Read from content/dofus2/align/quests.json.
/// </summary>
internal static class Dofus2AlignQuests
{
    private const string Tag = "alignment quests";

    /// <summary>Rank: the order rank it asks for, 0 for a quest of the city. Sequel: only another quest starts it.</summary>
    internal sealed record Entry(int Quest, int Side, int Value, int Rank, int Gives, bool Sequel,
        IReadOnlyList<int> After, IReadOnlyList<int> Any);

    /// <summary>A message that does the objectives by being shown.</summary>
    internal sealed record Heard(int Npc, int Message, int Quest, IReadOnlyList<int> Objectives, string? If,
        IReadOnlyList<(int Item, int Count)> Take, IReadOnlyList<(int Item, int Count)> Give, int Start);

    private static readonly Lazy<(IReadOnlyDictionary<int, Entry> Quests, IReadOnlyList<Heard> Heards)> _table = new(Read);

    public static IReadOnlyDictionary<int, Entry> All => _table.Value.Quests;
    public static IReadOnlyList<Heard> Heards => _table.Value.Heards;

    private static (IReadOnlyDictionary<int, Entry>, IReadOnlyList<Heard>) Read()
    {
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/align/quests.json"))).RootElement;
            return (root.GetProperty("quests").EnumerateArray().Select(q => new Entry(Number(q, "quest"), Number(q, "side"),
                    Number(q, "value"), Number(q, "rank"), Number(q, "gives"), Flag(q, "sequel"), Numbers(q, "after"), Numbers(q, "any")))
                    .ToDictionary(q => q.Quest),
                root.GetProperty("heard").EnumerateArray().Select(h => new Heard(Number(h, "npc"), Number(h, "message"),
                    Number(h, "quest"), Numbers(h, "objectives"), Text(h, "if"), Pairs(h, "take"), Pairs(h, "give"), Number(h, "start"))).ToList());
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the alignment quests could not be read: {ex.Message}");
            return (new Dictionary<int, Entry>(), []);
        }
    }

    internal static int Number(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetInt32() : 0;
    internal static bool Flag(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.GetBoolean();
    internal static string? Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() : null;
    internal static IReadOnlyList<int> Numbers(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.EnumerateArray().Select(n => n.GetInt32()).ToList() : [];
    internal static IReadOnlyList<(int, int)> Pairs(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) ? v.EnumerateArray().Select(p => (p[0].GetInt32(), p[1].GetInt32())).ToList() : [];

    // ----- what the finished ones give ------------------------------------------------------------------------

    /// <summary>The value the city's finished quests leave: one more than the last one asked for.</summary>
    public static int ValueOf(int side, IEnumerable<int> finished) => finished.Select(q => All.GetValueOrDefault(q))
        .Where(q => q is { Rank: 0, Sequel: false } && q.Side == side).Select(q => q!.Value + 1).DefaultIfEmpty(0).Max();

    /// <summary>The AlignmentRank of a side: its order's last apprenticeship's, else the one of those without an order.</summary>
    public static int RankOf(int side, IEnumerable<int> finished) => side is Dofus2Alignment.Bonta or Dofus2Alignment.Brakmar
        ? finished.Select(q => All.GetValueOrDefault(q)).Where(q => q is { Gives: > 0 } && q.Side == side).Select(q => q!.Gives)
            .DefaultIfEmpty(NoviceOf(side)).Max() : 0;

    /// <summary>The rank of the sworn who has no order: what the quests that open the orders ask for.</summary>
    private static int NoviceOf(int side) => side == Dofus2Alignment.Bonta ? 1 : 18;

    // ----- what comes next ------------------------------------------------------------------------------------

    /// <summary>
    /// Whether the city would give it now: its own sworn, with the value and the rank it asks for and the quests
    /// before it done, and no other of the same kind under way.
    /// </summary>
    public static bool Next(Dofus2Player player, int questId)
    {
        if (!All.TryGetValue(questId, out var quest) || quest.Sequel || !Dofus2Quests.CanStart(player, questId)) return false;
        if (Dofus2Alignment.SideOf(player) != quest.Side || Dofus2Alignment.ValueOf(player) < quest.Value) return false;
        if (quest.Rank > 0 && Dofus2Alignment.RankOf(player) != quest.Rank) return false;
        var finished = Dofus2Quests.FinishedOf(player).ToHashSet();
        if (!quest.After.All(finished.Contains) || (quest.Any.Count > 0 && !quest.Any.Any(finished.Contains))) return false;
        return !All.Values.Any(q => q.Side == quest.Side && q.Rank > 0 == quest.Rank > 0 && Dofus2Quests.IsActive(player, q.Quest));
    }

    // ----- how long a quest has been under way ----------------------------------------------------------------

    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<int, DateTime>> _since = new();

    /// <summary>Whether the quest has been under way for more than those minutes.</summary>
    public static bool Late(Dofus2Player player, int quest, int minutes) =>
        ClocksOf(player.Character.Id).TryGetValue(quest, out var since) && DateTime.UtcNow - since > TimeSpan.FromMinutes(minutes);

    /// <summary>When each of the character's quests began, as it was written down.</summary>
    private static ConcurrentDictionary<int, DateTime> ClocksOf(long character) => _since.GetOrAdd(character, id =>
    {
        var clocks = new ConcurrentDictionary<int, DateTime>();
        using var connection = Connect();
        using var read = connection.CreateCommand();
        read.CommandText = "SELECT QuestId, Since FROM Dofus2AlignClocks WHERE CharacterId = $c;";
        read.Parameters.AddWithValue("$c", id);
        using var row = read.ExecuteReader();
        while (row.Read()) clocks[row.GetInt32(0)] = DateTimeOffset.FromUnixTimeSeconds(row.GetInt64(1)).UtcDateTime;
        return clocks;
    });

    /// <summary>Starts a clock at that moment, or takes it away.</summary>
    private static void Clock(long character, int quest, DateTime? since)
    {
        var clocks = ClocksOf(character);
        if (since is { } at) clocks[quest] = at;
        else if (!clocks.TryRemove(quest, out _)) return;
        using var connection = Connect();
        using var write = connection.CreateCommand();
        write.CommandText = since is null ? "DELETE FROM Dofus2AlignClocks WHERE CharacterId = $c AND QuestId = $q;"
            : "INSERT OR REPLACE INTO Dofus2AlignClocks (CharacterId, QuestId, Since) VALUES ($c, $q, $s);";
        write.Parameters.AddWithValue("$c", character);
        write.Parameters.AddWithValue("$q", quest);
        if (since is not null) write.Parameters.AddWithValue("$s", new DateTimeOffset(since.Value).ToUnixTimeSeconds());
        write.ExecuteNonQuery();
    }

    private static SqliteConnection Connect() => Dofus2Ledger.Open("CREATE TABLE IF NOT EXISTS Dofus2AlignClocks " +
        "(CharacterId INTEGER NOT NULL, QuestId INTEGER NOT NULL, Since INTEGER NOT NULL, PRIMARY KEY (CharacterId, QuestId));");

    private static readonly ConcurrentDictionary<long, (int Value, int Rank)> _shown = new();

    /// <summary>A quest has moved: the clocks of those just started, and the sheet and the wings when the value or the rank went up.</summary>
    public static async Task MovedAsync(Dofus2Player player)
    {
        long id = player.Character.Id;
        var clocks = ClocksOf(id);
        foreach (int quest in All.Keys)
        {
            bool active = Dofus2Quests.IsActive(player, quest);
            if (active != clocks.ContainsKey(quest)) Clock(id, quest, active ? DateTime.UtcNow : null);
        }
        var now = (Dofus2Alignment.ValueOf(player), (int)Dofus2Alignment.RankOf(player));
        bool known = _shown.TryGetValue(id, out var before);
        _shown[id] = now;
        if (known && before != now) await Dofus2Alignment.RefreshAsync(player);
    }

    /// <summary>The character has come in: what it has now is what its client is being told.</summary>
    public static void Remember(Dofus2Player player) =>
        _shown[player.Character.Id] = (Dofus2Alignment.ValueOf(player), (int)Dofus2Alignment.RankOf(player));

    /// <summary>For the tests: as if the quest had started that long ago.</summary>
    internal static void Age(Dofus2Player player, int quest, TimeSpan age) => Clock(player.Character.Id, quest, DateTime.UtcNow - age);

    /// <summary>For the tests: what is left after the server starts again.</summary>
    internal static void ForgetClocks(Dofus2Player player) => _since.TryRemove(player.Character.Id, out _);
}
