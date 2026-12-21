using System.Collections;
using System.Collections.Concurrent;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>One kind of monster of the 2.07 client's Monsters.d2o and the grades it comes in.</summary>
internal sealed record Dofus2MonsterKind(int Id, EntityLook Look, IReadOnlyList<Dofus2MonsterGrade> Grades, bool CanTackle);

internal sealed record Dofus2MonsterGrade(int Grade, int Level, int Life, int ActionPoints, int MovementPoints,
                                          int Earth, int Air, int Fire, int Water, int Neutral, long Experience);

/// <summary>A group of monsters standing on a role-play map.</summary>
internal sealed class Dofus2MonsterGroup
{
    public required int Id { get; init; }
    public required long MapId { get; init; }
    public required int CellId { get; set; }
    public required List<(Dofus2MonsterKind Kind, int Grade)> Monsters { get; init; }
}

/// <summary>
/// The monsters of the 2.x world. The 2012 client's data says what a monster is (looks, grades, life) but not where it
/// lives -- that was Ankama's server's --, so the groups of each area are chosen here: Incarnam's own race of young
/// monsters on Incarnam's maps.
/// </summary>
internal static class Dofus2Monsters
{
    private const string Tag = "monsters";

    /// <summary>Incarnam's area in Areas.d2o.</summary>
    public const int IncarnamArea = 45;

    /// <summary>The race of Incarnam's young monsters (MonsterRaces.d2o).</summary>
    private const int IncarnamRace = 70;

    /// <summary>Not wandering monsters: the training scarecrows, Piwi chicks of an event, a quest boss.</summary>
    private static readonly HashSet<int> NotWandering = [999, 1001, 1003, 2781, 2785, 3270, 3271, 3272, 3273, 3274, 3275];

    private static Dictionary<int, Dofus2MonsterKind> _kinds = [];
    private static Dictionary<int, int> _areaOfSubArea = [];
    private static List<Dofus2MonsterKind> _incarnam = [];
    private static readonly ConcurrentDictionary<long, List<Dofus2MonsterGroup>> Groups = new();
    private static int _nextId = 1000;

    public static void Open(string clientFolder)
    {
        var common = Path.Combine(clientFolder, "data", "common");
        var kinds = new Dictionary<int, Dofus2MonsterKind>();
        var incarnam = new List<Dofus2MonsterKind>();
        foreach (var monster in D2oFile.Open(Path.Combine(common, "Monsters.d2o")).ReadAll())
        {
            int id = Convert.ToInt32(monster["id"]);
            var grades = ((IList)monster["grades"]!).Cast<Dictionary<string, object?>>().Select(g => new Dofus2MonsterGrade(
                Convert.ToInt32(g["grade"]), Convert.ToInt32(g["level"]), Convert.ToInt32(g["lifePoints"]),
                Convert.ToInt32(g["actionPoints"]), Convert.ToInt32(g["movementPoints"]),
                Convert.ToInt32(g["earthResistance"]), Convert.ToInt32(g["airResistance"]), Convert.ToInt32(g["fireResistance"]),
                Convert.ToInt32(g["waterResistance"]), Convert.ToInt32(g["neutralResistance"]), Convert.ToInt64(g["gradeXp"]))).ToList();
            if (grades.Count == 0) continue;
            var kind = new Dofus2MonsterKind(id, Dofus2Looks.Parse(monster["look"] as string ?? ""), grades,
                                             monster.TryGetValue("canTackle", out var tackle) && tackle is true);
            kinds[id] = kind;
            if (Convert.ToInt32(monster["race"]) == IncarnamRace && !NotWandering.Contains(id) && kind.Look.BonesId > 0)
                incarnam.Add(kind);
        }
        _kinds = kinds;
        _incarnam = incarnam;
        _areaOfSubArea = D2oFile.Open(Path.Combine(common, "SubAreas.d2o")).ReadAll()
            .ToDictionary(s => Convert.ToInt32(s["id"]), s => Convert.ToInt32(s["areaId"]));
        Dofus2Log.Info(Tag, $"{kinds.Count} monsters, {incarnam.Count} of them wander Incarnam");
    }

    public static Dofus2MonsterKind? Kind(int id) => _kinds.GetValueOrDefault(id);

    /// <summary>The groups on a map, made the first time someone looks at it.</summary>
    public static List<Dofus2MonsterGroup> On(long mapId) => Groups.GetOrAdd(mapId, Spawn);

    public static Dofus2MonsterGroup? At(long mapId, int cellId)
    {
        var groups = On(mapId);
        lock (groups) return groups.FirstOrDefault(g => g.CellId == cellId);
    }

    /// <summary>Takes a group off its map (into a fight); a new one takes its place later.</summary>
    public static bool Take(Dofus2MonsterGroup group)
    {
        var groups = On(group.MapId);
        lock (groups)
        {
            if (!groups.Remove(group)) return false;
        }
        _ = Task.Delay(TimeSpan.FromMinutes(2)).ContinueWith(_ =>
        {
            var again = Make(group.MapId, Random.Shared);
            if (again is null) return;
            lock (groups) groups.Add(again);
        });
        return true;
    }

    private static List<Dofus2MonsterGroup> Spawn(long mapId)
    {
        var groups = new List<Dofus2MonsterGroup>();
        if (!_areaOfSubArea.TryGetValue(Dofus2Maps.SubAreaOf(mapId), out int area) || area != IncarnamArea || _incarnam.Count == 0)
            return groups;
        // The start map and the temple stay quiet.
        if (mapId == Dofus2Maps.Start.MapId) return groups;
        var random = new Random(unchecked((int)mapId));
        int count = 1 + random.Next(2);
        for (int i = 0; i < count; i++)
        {
            if (Make(mapId, random) is { } group) groups.Add(group);
        }
        return groups;
    }

    private static Dofus2MonsterGroup? Make(long mapId, Random random)
    {
        var cells = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(mapId, c) && Dofus2Maps.IsWalkableInFight(mapId, c)
                                                         && !Dofus2Maps.IsMapChange(mapId, c)).ToList();
        if (cells.Count < 40) return null;
        int size = 1 + random.Next(3);
        var monsters = new List<(Dofus2MonsterKind, int)>();
        for (int i = 0; i < size; i++)
        {
            var kind = _incarnam[random.Next(_incarnam.Count)];
            monsters.Add((kind, kind.Grades[random.Next(kind.Grades.Count)].Grade));
        }
        return new Dofus2MonsterGroup
        {
            Id = -Interlocked.Increment(ref _nextId),
            MapId = mapId,
            CellId = cells[random.Next(cells.Count)],
            Monsters = monsters,
        };
    }

    public static Dofus2MonsterGrade GradeOf(Dofus2MonsterKind kind, int grade) =>
        kind.Grades.FirstOrDefault(g => g.Grade == grade) ?? kind.Grades[0];

    /// <summary>The group as the role-play map shows it: the leader's look, the others behind it.</summary>
    public static GameRolePlayGroupMonsterInformations Actor(Dofus2MonsterGroup group) => new()
    {
        ContextualId = group.Id,
        Look = group.Monsters[0].Kind.Look,
        Disposition = new EntityDispositionInformations { CellId = group.CellId, Direction = 1 },
        StaticInfos = new GroupMonsterStaticInformations
        {
            MainCreatureLightInfos = new MonsterInGroupLightInformations
            {
                CreatureGenericId = group.Monsters[0].Kind.Id, Grade = (uint)group.Monsters[0].Grade,
            },
            Underlings = group.Monsters.Skip(1).Select(m => new MonsterInGroupInformations
            {
                CreatureGenericId = m.Kind.Id, Grade = (uint)m.Grade, Look = m.Kind.Look,
            }).ToList(),
        },
        AgeBonus = 0,
        LootShare = 0,
        AlignmentSide = -1,
        KeyRingBonus = false,
    };
}
