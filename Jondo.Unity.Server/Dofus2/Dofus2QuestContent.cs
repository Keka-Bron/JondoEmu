using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.World.Quests;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The quests' content of content/dofus2/quests: what a quest asks before it starts, what closes an objective without
/// a reply (coming to an NPC, a fight, a map, an element, a harvest), what the monsters give for it and its fights.
/// The conditions are the client's criteria, with five terms more: Xc=Q (the quest may start now), Xs=S (its quest is
/// on that step), Xd=O (that objective is behind the character) Ue=K (that mark was left, that
/// element used) and Xf (how many friends it has). Qt is the seconds since a quest under way began.
/// </summary>
internal static class Dofus2QuestContent
{
    private const string Tag = "quests";

    /// <summary>One way of closing an objective: Need is what the bag must hold, After the objectives that come first.</summary>
    internal sealed record Closer(int Quest, int Objective, string Kind, string Criterion)
    {
        public int Npc { get; init; }
        public int Item { get; init; }
        public int Area { get; init; }
        public int Count { get; init; } = 1;
        /// <summary>The monsters all fall in the same fight.</summary>
        public bool Together { get; init; }
        /// <summary>It gives what it has and closes nothing: another way closes the objective.</summary>
        public bool Only { get; init; }
        /// <summary>Every one of its elements has to be used.</summary>
        public bool All { get; init; }
        /// <summary>Its count is of different monsters: one of each kind.</summary>
        public bool Every { get; init; }
        /// <summary>Losing the fight does as well.</summary>
        public bool OrDefeat { get; init; }
        /// <summary>The fight that using it starts.</summary>
        public IReadOnlyList<(int Monster, int Grade)> Fight { get; init; } = [];
        /// <summary>The quest it begins; without an objective, that is all it does.</summary>
        public int Starts { get; init; }
        /// <summary>The soul an item must hold: the monster and how many stones with it.</summary>
        public (int Monster, int Count)? Soul { get; init; }
        public IReadOnlyList<(int Item, int Count)> Need { get; init; } = [];
        public IReadOnlyList<(int Item, int Count)> Take { get; init; } = [];
        public IReadOnlyList<(int Item, int Count)> Give { get; init; } = [];
        /// <summary>What the NPC says when talking to it closes the objective; 0: its greeting.</summary>
        public int Says { get; init; }
        /// <summary>Items of which it gives one, at random.</summary>
        public IReadOnlyList<int> OneOf { get; init; } = [];
        public IReadOnlyList<int> After { get; init; } = [];
        public IReadOnlyList<int> Quests { get; init; } = [];
        public IReadOnlyList<(long Map, int Element)> Elements { get; init; } = [];
        public IReadOnlySet<int> Monsters { get; init; } = new HashSet<int>();
        public IReadOnlySet<long> Maps { get; init; } = new HashSet<long>();
    }

    /// <summary>What a beaten monster (Percent) or a harvested resource gives while a quest asks for it.</summary>
    internal sealed record Loot(int Item, int Count, double Percent, IReadOnlySet<int> Monsters, int Resource, string Criterion);

    /// <summary>The group that waits on a map for whoever has the objective.</summary>
    internal sealed record Lurk(long Map, int Objective, IReadOnlyList<(int Monster, int Grade)> Monsters);

    /// <summary>
    /// A fight a reply starts. ByLevel: the monsters come in the grade of the character's level. Allies: those who fight
    /// beside the character, by themselves; with AlliesMustLive it is lost once one of them falls.
    /// </summary>
    internal sealed record Fight(string Criterion, IReadOnlyList<(int Monster, int Grade)> Monsters, bool ByLevel,
        IReadOnlyList<long> Marks, IReadOnlyList<(int Item, int Count)> Give, IReadOnlyList<(int Monster, int Grade)> Allies, bool AlliesMustLive);

    private static Dictionary<int, string> _starts = [];

    public static IReadOnlyList<Closer> Closers { get; internal set; } = [];
    public static IReadOnlyList<Loot> Loots { get; private set; } = [];
    public static IReadOnlyList<Lurk> Lurks { get; private set; } = [];
    public static IReadOnlyDictionary<string, Fight> Fights { get; private set; } = new Dictionary<string, Fight>();

    /// <summary>The quests the content knows how to start and finish.</summary>
    public static IReadOnlyCollection<int> Quests => _starts.Keys;

    public static void Open()
    {
        try
        {
            var root = Read("objectives.json");
            _starts = root.GetProperty("starts").EnumerateObject().ToDictionary(s => int.Parse(s.Name), s => s.Value.GetString() ?? "");
            Closers = root.GetProperty("closers").EnumerateArray().Select(c => new Closer(Int(c, "quest"), Int(c, "objective"), Text(c, "kind"), Text(c, "criterion"))
            {
                Npc = Int(c, "npc"), Item = Int(c, "item"), Area = Int(c, "area"), Together = Yes(c, "together"), Only = Yes(c, "only"),
                All = Yes(c, "all"), Every = Yes(c, "every"), OrDefeat = Yes(c, "orDefeat"), Fight = Pairs(c, "fight"), Starts = Int(c, "starts"), Says = Int(c, "says"),
                Soul = c.TryGetProperty("souls", out var soul) ? (soul[0].GetInt32(), soul[1].GetInt32()) : null,
                Need = Pairs(c, "need"), Take = Pairs(c, "take"), Give = Pairs(c, "give"), OneOf = Ints(c, "oneOf"),
                // One of each, unless it says how many of them.
                Count = Math.Max(1, Int(c, "count") is > 0 and var count ? count : Yes(c, "every") ? Ints(c, "monsters").Distinct().Count() : 1),
                After = Ints(c, "after"), Quests = Ints(c, "quests"),
                Elements = List(c, "elements").Select(e => (e[0].GetInt64(), e[1].GetInt32())).ToList(),
                Monsters = Ints(c, "monsters").ToHashSet(), Maps = Longs(c, "maps").ToHashSet(),
            }).ToList();
            Loots = root.GetProperty("loot").EnumerateArray().Select(l => new Loot(Int(l, "item"), Math.Max(1, Int(l, "count")),
                l.TryGetProperty("percent", out var percent) ? percent.GetDouble() : 100, Ints(l, "monsters").ToHashSet(), Int(l, "resource"), Text(l, "criterion"))).ToList();
            Lurks = root.GetProperty("lurks").EnumerateArray().Select(l => new Lurk(l.GetProperty("map").GetInt64(), Int(l, "objective"), Pairs(l, "monsters"))).ToList();
            Fights = Read("fights.json").GetProperty("fights").EnumerateObject().ToDictionary(f => f.Name, f => new Fight(
                Text(f.Value, "criterion"), Pairs(f.Value, "monsters"), Yes(f.Value, "byLevel"), Longs(f.Value, "marks"), Pairs(f.Value, "give"),
                Pairs(f.Value, "allies"), Yes(f.Value, "alliesMustLive")));
            Dofus2Log.Info(Tag, $"{_starts.Count} quests with their way, {Closers.Count} objectives closed without a reply");
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the quests' content could not be read: {ex.Message}");
        }
    }

    internal static JsonElement Read(string file) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Paths.ContentFile("dofus2/quests"), file))).RootElement;

    internal static string Text(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetString() ?? "" : "";
    private static int Int(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.GetInt32() : 0;
    private static bool Yes(JsonElement e, string name) => e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.True;
    private static IEnumerable<JsonElement> List(JsonElement e, string name) => e.TryGetProperty(name, out var v) ? v.EnumerateArray() : [];
    private static List<int> Ints(JsonElement e, string name) => List(e, name).Select(v => v.GetInt32()).ToList();
    private static List<long> Longs(JsonElement e, string name) => List(e, name).Select(v => v.GetInt64()).ToList();
    private static List<(int, int)> Pairs(JsonElement e, string name) => List(e, name).Select(v => (v[0].GetInt32(), v[1].GetInt32())).ToList();

    // ----- conditions -----------------------------------------------------------------------------------------

    /// <summary>The condition a quest starts on, empty when it has none.</summary>
    internal static string StartOf(int quest) => _starts.GetValueOrDefault(quest) ?? "";

    /// <summary>Whether the quest's own condition lets the character start it; a quest the content does not know asks nothing.</summary>
    public static bool MayStart(Dofus2Player player, int quest) => Holds(player, _starts.GetValueOrDefault(quest));

    public static bool Holds(Dofus2Player player, string? criterion) =>
        string.IsNullOrEmpty(criterion) || QuestCriterion.Judge(criterion, new Facts(player)).Met;

    /// <summary>A character's facts, with the terms of this content.</summary>
    private sealed class Facts(Dofus2Player player) : IQuestFacts
    {
        private readonly IQuestFacts _own = Dofus2ItemCriteria.FactsOf(player);

        public int Level => _own.Level;
        public long MapId => _own.MapId;
        public bool Finished(int questId) => _own.Finished(questId);
        public bool Active(int questId) => _own.Active(questId);
        public bool ObjectiveDone(int objectiveId) => _own.ObjectiveDone(objectiveId);
        public bool ObjectivePending(int objectiveId) => _own.ObjectivePending(objectiveId);
        // Xf: how many friends its list has.
        public long? Scalar(string op) => op == "Xf" ? Dofus2Social.Friends.ContactsOf(player.Connection.AccountId).Count : _own.Scalar(op);
        public bool? Text(string op, char comparison, string value) => _own.Text(op, comparison, value);

        public long? Count(string op, long key, string flag) => op switch
        {
            "Xc" => Dofus2Quests.CanStart(player, (int)key) ? 1 : 0,
            "Xs" => Dofus2Quests.IsOn(player, (int)key) ? 1 : 0,
            "Xd" => Dofus2Quests.Behind(player, (int)key) ? 1 : 0,
            "PO" => Dofus2QuestWatch.Held(player, (int)key),
            "POE" => player.Inventory.Count(i => i.Gid == key && i.Position < 63), // worn
            "Ue" => Dofus2QuestMemory.Has(player, key) ? 1 : 0,
            // The seconds a quest under way has taken; one that is not, or began before that was noted, is out of time.
            "Qt" => Dofus2Quests.IsActive(player, (int)key) ? Dofus2QuestMemory.SecondsSince(player, (int)key) ?? long.MaxValue : long.MaxValue,
            _ => _own.Count(op, key, flag),
        };
    }
}
