using System.Collections;
using System.Collections.Concurrent;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>One kind of monster of the 2.07 client's Monsters.d2o and the grades it comes in.</summary>
internal sealed record Dofus2MonsterKind(int Id, EntityLook Look, IReadOnlyList<Dofus2MonsterGrade> Grades, bool CanTackle)
{
    /// <summary>Summoned, it takes one of its summoner's summon slots; and it plays turns of its own.</summary>
    public bool TakesSlot { get; init; } = true;
    public bool CanPlay { get; init; } = true;

    /// <summary>Its spells and, for each, the spell level of its first grade, its second... (content/dofus2/monster_spells.json).</summary>
    public IReadOnlyList<(int Spell, IReadOnlyList<int> Levels)> Spells { get; init; } = [];

    /// <summary>The spells it casts at a grade.</summary>
    public List<Dofus2SpellLevel> SpellsAt(int grade) =>
        [.. Spells.Where(s => s.Levels.Count > 0)
                  .Select(s => Dofus2Spells.Level(s.Spell, s.Levels[Math.Clamp(grade, 1, s.Levels.Count) - 1]))
                  .OfType<Dofus2SpellLevel>()];
}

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
/// lives -- that was Ankama's server's --, so where each lives comes from content/dofus2/monster_spawns.json: the
/// monsters of each subarea and how often they come. Every outdoor map of a subarea with monsters gets one to three
/// groups of them; Incarnam, without a list, keeps its own race of young monsters.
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
    private static Dictionary<int, Dofus2BombKind> _bombs = [];
    private static Dictionary<int, int> _areaOfSubArea = [];
    private static List<Dofus2MonsterKind> _incarnam = [];
    private static Dictionary<int, List<(Dofus2MonsterKind Kind, double Frequency)>> _roster = [];

    /// <summary>Maps that never get wild monsters: dungeon rooms (they have their own) and the like.</summary>
    private static HashSet<long> _quiet = [];

    /// <summary>
    /// How many monsters a wild group has. Incarnam's, by the official server's (76 groups seen: 43 of one, 23 of two,
    /// 9 of three, 1 of four); elsewhere up to eight, fewer the bigger.
    /// </summary>
    private static readonly int[] IncarnamSizes = [43, 23, 9, 1];
    private static readonly int[] WorldSizes = [30, 25, 18, 11, 7, 5, 3, 1];
    private static readonly ConcurrentDictionary<long, List<Dofus2MonsterGroup>> Groups = new();
    private static int _nextId = 1000;

    public static void Open(string clientFolder)
    {
        var common = Path.Combine(clientFolder, "data", "common");
        var kinds = new Dictionary<int, Dofus2MonsterKind>();
        var incarnam = new List<Dofus2MonsterKind>();
        var spells = ReadSpells();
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
                                             monster.TryGetValue("canTackle", out var tackle) && tackle is true)
            {
                TakesSlot = monster.GetValueOrDefault("useSummonSlot") is not false,
                CanPlay = monster.GetValueOrDefault("canPlay") is not false,
                Spells = spells.GetValueOrDefault(id) ?? [],
            };
            kinds[id] = kind;
            if (Convert.ToInt32(monster["race"]) == IncarnamRace && !NotWandering.Contains(id) && kind.Look.BonesId > 0)
                incarnam.Add(kind);
        }
        _kinds = kinds;
        // The client keeps the spell of each wall in its own code, by the number the bomb gives.
        _bombs = D2oFile.Open(Path.Combine(common, "SpellBombs.d2o")).ReadAll().Select(b => new Dofus2BombKind(
                Convert.ToInt32(b["id"]), Convert.ToInt32(b["explodSpellId"]), Convert.ToInt32(b["instantSpellId"]),
                Convert.ToInt32(b["wallId"]) switch { 2 => 2825, 3 => 2829, 4 => 2833, _ => 0 }))
            .Where(b => b.Wall != 0 && kinds.ContainsKey(b.Monster)).ToDictionary(b => b.Monster);
        _incarnam = incarnam;
        _areaOfSubArea = D2oFile.Open(Path.Combine(common, "SubAreas.d2o")).ReadAll()
            .ToDictionary(s => Convert.ToInt32(s["id"]), s => Convert.ToInt32(s["areaId"]));
        _roster = ReadRoster(kinds);
        Dofus2Log.Info(Tag, $"{kinds.Count} monsters, {incarnam.Count} of them wander Incarnam, " +
                            $"{_roster.Values.Sum(r => r.Count)} live in {_roster.Count} subareas");
    }

    private static Dictionary<int, List<(int, IReadOnlyList<int>)>> ReadSpells()
    {
        var spells = new Dictionary<int, List<(int, IReadOnlyList<int>)>>();
        try
        {
            using var file = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile("dofus2/monster_spells.json")));
            foreach (var monster in file.RootElement.GetProperty("monsters").EnumerateObject())
                spells[int.Parse(monster.Name)] = [.. monster.Value.EnumerateArray().Select(s =>
                    (s[0].GetInt32(), (IReadOnlyList<int>)[.. s[1].EnumerateArray().Select(l => l.GetInt32())]))];
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the monsters' spells could not be read: {ex.Message}");
        }
        return spells;
    }

    private static Dictionary<int, List<(Dofus2MonsterKind, double)>> ReadRoster(Dictionary<int, Dofus2MonsterKind> kinds)
    {
        var roster = new Dictionary<int, List<(Dofus2MonsterKind, double)>>();
        try
        {
            var root = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile("dofus2/monster_spawns.json"))).RootElement;
            foreach (var subArea in root.GetProperty("subareas").EnumerateObject())
            {
                var list = subArea.Value.EnumerateArray()
                    .Where(m => kinds.TryGetValue(m.GetProperty("monster").GetInt32(), out var k) && k.Look.BonesId > 0)
                    .Select(m => (kinds[m.GetProperty("monster").GetInt32()], m.GetProperty("frequency").GetDouble())).ToList();
                if (list.Count > 0) roster[int.Parse(subArea.Name)] = list;
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the monster spawns could not be read: {ex.Message}");
        }
        return roster;
    }

    /// <summary>Maps that keep no wild monsters (the dungeon rooms, which get theirs from their dungeon).</summary>
    public static void KeepQuiet(IEnumerable<long> maps)
    {
        foreach (long map in maps) _quiet.Add(map);
    }

    /// <summary>The monsters whose own spells are known; the others punch.</summary>
    public static IEnumerable<int> WithSpells => _kinds.Values.Where(k => k.Spells.Count > 0).Select(k => k.Id);

    /// <summary>The Rogue's bomb a monster is, if it is one.</summary>
    public static Dofus2BombKind? Bomb(int monster) => _bombs.GetValueOrDefault(monster);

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
        // The tutorial's foes stay for whoever comes next.
        if (Dofus2Tutorial.FoeOn(group.MapId) is not null) return true;
        var groups = On(group.MapId);
        lock (groups)
        {
            if (!groups.Remove(group)) return false;
        }
        _ = Task.Delay(TimeSpan.FromMinutes(2)).ContinueWith(_ =>
        {
            var again = Dofus2Dungeons.RoomOf(group.MapId) is { } room ? Fixed(room) : Make(group.MapId, Random.Shared);
            if (again is null) return;
            lock (groups) groups.Add(again);
        });
        return true;
    }

    private static List<Dofus2MonsterGroup> Spawn(long mapId)
    {
        var groups = new List<Dofus2MonsterGroup>();
        if (Dofus2Dungeons.RoomOf(mapId) is { } room)
        {
            // A dungeon room: its own group, always the same one.
            if (Fixed(room) is { } own) groups.Add(own);
            return groups;
        }
        if (Dofus2Tutorial.FoeOn(mapId) is { } foe && Kind(foe.Monster) is { } dummy)
        {
            groups.Add(new Dofus2MonsterGroup
            {
                Id = -Interlocked.Increment(ref _nextId), MapId = mapId, CellId = foe.Cell, Monsters = [(dummy, dummy.Grades[0].Grade)],
            });
            return groups;
        }
        if (!Wild(mapId)) return groups;
        var random = new Random(unchecked((int)mapId));
        int count = 1 + random.Next(Incarnam(mapId) ? 2 : 3);
        for (int i = 0; i < count; i++)
        {
            if (Make(mapId, random) is { } group) groups.Add(group);
        }
        return groups;
    }

    private static bool Incarnam(long mapId) =>
        _areaOfSubArea.TryGetValue(Dofus2Maps.SubAreaOf(mapId), out int area) && area == IncarnamArea;

    /// <summary>
    /// Whether wild monsters live on the map: an outdoor map of a subarea with monsters (Incarnam's all have them),
    /// that is no dungeon room, has no zaap and is not where characters start or the shops stand.
    /// </summary>
    public static bool Wild(long mapId)
    {
        if (_quiet.Contains(mapId) || Dofus2Tutorial.Is(mapId) || mapId == Dofus2Maps.Start.MapId || Dofus2Shops.HasShops(mapId)) return false;
        if (!Dofus2Interactives.IsOutdoor(mapId) || Dofus2Interactives.HasTeleporter(mapId)) return false;
        return _roster.ContainsKey(Dofus2Maps.SubAreaOf(mapId)) || (Incarnam(mapId) && _incarnam.Count > 0);
    }

    private static Dofus2MonsterGroup? Make(long mapId, Random random)
    {
        bool incarnam = Incarnam(mapId);
        int[] sizes = incarnam ? IncarnamSizes : WorldSizes;
        int roll = random.Next(sizes.Sum()), size = 0;
        while (roll >= sizes[size]) roll -= sizes[size++];
        size++;
        var monsters = new List<(Dofus2MonsterKind, int)>();
        if (_roster.TryGetValue(Dofus2Maps.SubAreaOf(mapId), out var roster))
        {
            double total = roster.Sum(r => r.Frequency);
            for (int i = 0; i < size; i++)
            {
                double pick = random.NextDouble() * total;
                var kind = roster.First(r => (pick -= r.Frequency) < 0 || r == roster[^1]).Kind;
                monsters.Add((kind, kind.Grades[random.Next(Math.Min(5, kind.Grades.Count))].Grade));
            }
        }
        else if (incarnam && _incarnam.Count > 0)
        {
            for (int i = 0; i < size; i++)
            {
                var kind = _incarnam[random.Next(_incarnam.Count)];
                monsters.Add((kind, kind.Grades[random.Next(kind.Grades.Count)].Grade));
            }
        }
        return monsters.Count == 0 ? null : Place(mapId, monsters, random);
    }

    /// <summary>A dungeon room's group, on its own cell when it has one.</summary>
    private static Dofus2MonsterGroup? Fixed(Dofus2Dungeons.Room room)
    {
        if (room.Monsters.Count == 0) return null;
        if (room.Cell < 0 || !Dofus2Maps.IsWalkable(room.Map, room.Cell)) return Place(room.Map, room.Monsters, new Random(unchecked((int)room.Map)));
        return new Dofus2MonsterGroup
        {
            Id = -Interlocked.Increment(ref _nextId), MapId = room.Map, CellId = room.Cell, Monsters = [.. room.Monsters],
        };
    }

    /// <summary>A group of these monsters on a free cell of the map, if it has room for a fight.</summary>
    private static Dofus2MonsterGroup? Place(long mapId, List<(Dofus2MonsterKind Kind, int Grade)> monsters, Random random)
    {
        var cells = Enumerable.Range(0, 560).Where(c => Dofus2Maps.IsWalkable(mapId, c) && Dofus2Maps.IsWalkableInFight(mapId, c)
                                                         && !Dofus2Maps.IsMapChange(mapId, c)).ToList();
        if (cells.Count < 40) return null;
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
        StaticInfos = Dofus2Dungeons.IsRoom(group.MapId)
            ? new GroupMonsterStaticInformationsWithAlternatives
            {
                MainCreatureLightInfos = Light(group.Monsters[0]), Underlings = Underlings(group),
                // The group each party size meets: four monsters for one to four players, then one more for each.
                Alternatives = Enumerable.Range(4, 5).Where(n => n <= Math.Max(4, group.Monsters.Count))
                    .Select(n => new AlternativeMonstersInGroupLightInformations
                    {
                        PlayerCount = n == 4 ? 1 : n,
                        Monsters = group.Monsters.Take(Dofus2Dungeons.GroupSize(n, group.Monsters.Count)).Select(Light).ToList(),
                    }).ToList(),
            }
            : new GroupMonsterStaticInformations { MainCreatureLightInfos = Light(group.Monsters[0]), Underlings = Underlings(group) },
        AgeBonus = 0,
        LootShare = 0,
        AlignmentSide = -1,
        KeyRingBonus = false,
    };

    private static MonsterInGroupLightInformations Light((Dofus2MonsterKind Kind, int Grade) m) =>
        new() { CreatureGenericId = m.Kind.Id, Grade = (uint)m.Grade };

    private static List<MonsterInGroupInformations> Underlings(Dofus2MonsterGroup group) =>
        group.Monsters.Skip(1).Select(m => new MonsterInGroupInformations
        {
            CreatureGenericId = m.Kind.Id, Grade = (uint)m.Grade, Look = m.Kind.Look,
        }).ToList();
}
