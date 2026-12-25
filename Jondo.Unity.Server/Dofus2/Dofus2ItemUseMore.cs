using System.Text.RegularExpressions;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The rest of what used items do: souls, mass healing, disguises, journeys to a boss, gems, and the items whose name
/// or description is all the data there is of them (this server's own negative effects).
/// </summary>
internal static class Dofus2ItemUseMore
{
    // Effects.d2o
    public const int Raise = 206, TakeOffLook = 233, RaiseAllies = 645, FreeEnemies = 647, FreeEnemy = 648, Mount = 949, Slope = 999, Label = 1087;

    // This server's own
    public const int Disguise = -4, BossRoom = -5, SoulGem = -6, HealAll = -7, Endless = -8, ArtisanRune = -9, MagicFragment = -10,
        VanishHome = -11, SoulFragment = -13, Mark = -14, Locate = -15;

    private const int ForgetMasteryType = 45, ScrollType = 12, EggType = 72, GemType = 85, RuneType = 88, SoulFragmentType = 115;
    private const int GemGrade = 5, HandymanJob = 65;

    private static readonly HashSet<int> Known =
    [
        Dofus2Remodel.Name, Dofus2Remodel.Colors, Dofus2Remodel.Sex, Raise, TakeOffLook, RaiseAllies, FreeEnemies, FreeEnemy, Mount, Slope, Label, Disguise, BossRoom, SoulGem, HealAll, Endless,
        ArtisanRune, MagicFragment, VanishHome, SoulFragment, Mark, Locate,
    ];

    public static bool Applies(int effect) => Known.Contains(effect);

    /// <summary>What may be done to somebody else.</summary>
    public static bool OnOthers(int effect) => effect is Raise or FreeEnemy or Label or VanishHome or Mark;

    // ----- items that only their texts explain ----------------------------------------------------------------

    /// <summary>The potions that take a level of a weapon mastery, and the masteries (the short names match no spell).</summary>
    internal static readonly Dictionary<int, int[]> Masteries = new()
    {
        [1603] = [395], [1604] = [391], [1605] = [180, 392, 2125], [1606] = [394], [1607] = [393], [1608] = [396], [1609] = [390], [7388] = [397],
    };

    private static readonly Dictionary<int, Dofus2EffectLine> Fixed = new()
    {
        // The eggs, each with its pet.
        [1515] = Gives(2074), [1516] = Gives(2077), [1517] = Gives(2076), [1518] = Gives(2075), [10659] = Gives(10657),
        // «Curación de Masas», small to incredible: no data says how much, so a quarter more of the whole life each.
        [7498] = Own(HealAll, 25), [9898] = Own(HealAll, 50), [9899] = Own(HealAll, 75), [9900] = Own(HealAll, 100),
        [13189] = Own(Endless, 13188), [8377] = Own(ArtisanRune, HandymanJob), [8378] = Own(MagicFragment, 0), [8428] = Own(VanishHome, 0),
        // The bounty scrolls: how many hunts each blank one holds, and the scroll it becomes.
        [7401] = new(Mark, 1, 0, 7400), [7402] = new(Mark, 10, 0, 7400), [7412] = new(Mark, 100, 0, 7400),
        [10002] = new(Mark, 1, 0, 9995), [10001] = new(Mark, 10, 0, 9995), [9996] = new(Mark, 100, 0, 9995),
        [7400] = Own(Locate, 0), [9995] = Own(Locate, 0), [10085] = Own(Locate, 0),
    };

    private static readonly Regex OfBoss = new("^(?:Pocimatajo|Gema espiritual) (?:de los |de las |de la |de el |del |de )(.+)$"), JobAsked = new(@"PJ=(\d+)"),
        FarFrom = new(@"Pm!(\d+)");

    /// <summary>The boss these items call by a name that is none of its four forms'.</summary>
    private static readonly Dictionary<string, int> OtherNames = new() { ["tynril"] = 1072 };

    private static Dofus2EffectLine Gives(int gid) => new(193, gid, 0, 0);
    private static Dofus2EffectLine Own(int effect, int value) => new(effect, 0, 0, value);

    /// <summary>The line of an item without effects, from its name: null when it says nothing this server can do.</summary>
    public static Dofus2EffectLine? Named(Dofus2ItemTemplate item, string name, ILookup<string, int> monsters)
    {
        if (Fixed.TryGetValue(item.Id, out var line)) return line;
        if (Dofus2Transformations.Disguises.TryGetValue(item.Id, out int twin)) return Own(Disguise, twin);
        switch (item.TypeId)
        {
            case ForgetMasteryType when Masteries.ContainsKey(item.Id): return Own(Dofus2ItemUseEffects.ForgetSpell, item.Id);
            case RuneType when JobAsked.Match(item.Criteria) is { Success: true } job: return Own(ArtisanRune, int.Parse(job.Groups[1].Value));
            case SoulFragmentType: return Own(SoulFragment, item.Id);
            case ScrollType or GemType when OfBoss.Match(name) is { Success: true } boss:
                string called = boss.Groups[1].Value.Trim();
                int monster = OtherNames.TryGetValue(called.ToLowerInvariant(), out int other) ? other : monsters[called].Order().FirstOrDefault();
                return monster == 0 ? null : Own(item.TypeId == GemType ? SoulGem : BossRoom, monster);
            default: return null;
        }
    }

    // ----- applying -------------------------------------------------------------------------------------------

    public static void Apply(Dofus2ItemUse.Use use, Dofus2EffectLine line)
    {
        var player = use.Player;
        switch (line.Id)
        {
            case Raise:
                if (use.Target == player || !Dofus2Souls.IsDead(use.Target)) use.Refuse(1, 238);
                else Later(use, () => Dofus2Souls.RiseAsync(use.Target, line.Value));
                break;
            case RaiseAllies:
                var fallen = Around(player).Where(p => Dofus2Souls.IsDead(p) && Dofus2Alignment.SideOf(p) == Dofus2Alignment.SideOf(player)).ToList();
                if (fallen.Count > 0) Later(use, () => Task.WhenAll(fallen.Select(p => Dofus2Souls.RiseAsync(p, line.Value))));
                break;
            case FreeEnemies:
                var tombs = Around(player).Where(p => IsEnemyTomb(player, p)).ToList();
                if (tombs.Count > 0) Later(use, () => Task.WhenAll(tombs.Select(Dofus2Souls.FreeAsync)));
                break;
            case FreeEnemy:
                if (IsEnemyTomb(player, use.Target)) Later(use, () => Dofus2Souls.FreeAsync(use.Target));
                else use.Refuse(1, 238);
                break;
            case HealAll: ApplyHealAll(use, line.Value); break;
            case TakeOffLook:
                var hidden = Around(player).Where(p => p.Inventory.Any(i => i.Gid == line.Value && Dofus2Boosts.IsSlot(i.Position))).ToList();
                // It has shown there was nobody, too.
                Later(use, () => Task.WhenAll(hidden.Select(p => Dofus2Transformations.EndAsync(p, i => i.Gid == line.Value))));
                break;
            // A horn calls the mount or sends it back, and stays; a potion that changes the body only sends it back.
            case Mount when line.Value == 0:
                use.Done = true;
                use.After.Add(() => Dofus2Mounts.ToggleAsync(player));
                break;
            case Mount: use.After.Insert(0, () => Dofus2Mounts.DismountAsync(player)); break;
            case Disguise:
                Later(use, async () =>
                {
                    await Dofus2Mounts.DismountAsync(player);
                    await Dofus2Boosts.GiveAsync(player, line.Value);
                });
                break;
            case Endless:
                use.Done = true;
                use.After.Add(() => Dofus2Boosts.GiveAsync(player, line.Value));
                break;
            case Slope: ApplySlope(use, line); break;
            case VanishHome:
                var home = Dofus2Interactives.SavePointOf(use.Target);
                if (Dofus2Maps.Exists(home)) Later(use, () => Dofus2World.TeleportAsync(use.Target, home, Dofus2Maps.NearestWalkable(home, 280)));
                break;
            case BossRoom:
                if (PlaceOf(line.Value) is { } place) Dofus2ItemUseEffects.Travel(use, place.Map, place.Cell);
                break;
            case SoulGem: ApplyGem(use, line.Value); break;
            case ArtisanRune:
                // Only who works for others is in the directory.
                if (Dofus2JobHooks.LevelOf(player, line.Value) == 0 || !Dofus2Jobs.IsPublic(player)) use.Refuse(1, 1);
                else Later(use, () => Dofus2Jobs.AnnounceAsync(player, line.Value));
                break;
            case MagicFragment:
                foreach (int rune in Dofus2SoulFragments.RunesOf(Random.Shared)) Dofus2ItemUseEffects.Give(use, rune, 1);
                break;
            case SoulFragment: Dofus2SoulFragments.Apply(use); break;
            case Mark: Dofus2Bounties.Mark(use, line); break;
            case Locate: Dofus2Bounties.Locate(use); break;
            case Label: Dofus2Wraps.WriteLabel(use, line.Value); break;
            case Dofus2Remodel.Name or Dofus2Remodel.Colors or Dofus2Remodel.Sex: Dofus2Remodel.Drink(use, line.Id); break;
        }
    }

    private static void Later(Dofus2ItemUse.Use use, Func<Task> does)
    {
        use.Spent = use.Done = true;
        use.After.Add(does);
    }

    private static List<Dofus2Player> Around(Dofus2Player player) =>
        Dofus2World.Online.Where(p => p != player && p.InWorld && p.Fight is null && p.MapId == player.MapId).ToList();

    private static bool IsEnemyTomb(Dofus2Player player, Dofus2Player other)
    {
        int mine = Dofus2Alignment.SideOf(player), theirs = Dofus2Alignment.SideOf(other);
        return other != player && Dofus2Souls.IsTomb(other) && theirs != 0 && theirs != mine;
    }

    private static void ApplyHealAll(Dofus2ItemUse.Use use, int percent)
    {
        int side = Dofus2Alignment.SideOf(use.Player);
        var hurt = Around(use.Player).Where(p => Dofus2Alignment.SideOf(p) == side && !Dofus2Souls.IsDead(p)).Append(use.Player)
            .Where(p => p.Life < p.MaxLife).ToList();
        if (hurt.Count == 0)
        {
            use.Refuse(0, 225);
            return;
        }
        foreach (var one in hurt)
        {
            int healed = Math.Min(one.MaxLife * percent / 100, one.MaxLife - one.Life);
            one.Life += healed;
            if (one == use.Player) use.Gain(1, healed);
            else
                use.After.Add(async () =>
                {
                    await one.Connection.SendAsync(Dofus2Belongings.Line(0, 1, healed), Dofus2World.StatsOf(one, one.Life, one.ActionPoints, one.MovementPoints));
                    await Dofus2Parties.ShowLifeAsync(one);
                });
        }
        use.Spent = use.Done = true;
    }

    // ----- journeys -------------------------------------------------------------------------------------------

    /// <summary>
    /// Where skis and the sled go: the three numbers are the map's id and the cell packed, but for the two low bits of
    /// the map, which the criterion of the skis (not usable there) or the one map that exists give.
    /// </summary>
    internal static (long Map, int Cell) SlopeOf(Dofus2EffectLine line, string criteria)
    {
        long whole = ((long)line.Num << 17) | ((long)line.Side << 2);
        long map = FarFrom.Match(criteria) is { Success: true } named ? long.Parse(named.Groups[1].Value)
            : Enumerable.Range(0, 4).Select(low => whole | (uint)low).FirstOrDefault(Dofus2Maps.Exists);
        return (map, line.Value & 511);
    }

    private static void ApplySlope(Dofus2ItemUse.Use use, Dofus2EffectLine line)
    {
        var (map, cell) = SlopeOf(line, use.Template.Criteria);
        if (map != 0 && Dofus2Maps.Exists(map)) Dofus2ItemUseEffects.Travel(use, map, Dofus2Maps.NearestWalkable(map, cell));
    }

    /// <summary>The room a boss waits in: its own before one it shares with other bosses, then the last of its dungeon.</summary>
    internal static Dofus2Dungeons.Room? RoomWith(int monster) => Dofus2Dungeons.All
        .SelectMany(d => d.Rooms.Concat(d.Branches)).Where(r => r.Monsters.Any(m => m.Kind.Id == monster) && Dofus2Maps.Exists(r.Map))
        .OrderBy(r => r.Monsters.Count(m => m.Kind.Boss && m.Kind.Id != monster)).ThenByDescending(r => r.Map).FirstOrDefault();

    /// <summary>Where a boss is met: its room, or for one that wanders a region the map it is on now.</summary>
    internal static (long Map, int Cell)? PlaceOf(int monster) =>
        RoomWith(monster) is { } room ? (room.Map, Dofus2Dungeons.ArrivalCell(room))
        : Dofus2Monsters.HauntOf(monster) is { } map ? (map, Dofus2Maps.NearestWalkable(map, 280)) : null;

    internal static (long Map, int Cell)? BossPlaceOf(Dofus2ItemTemplate template) =>
        Dofus2ItemUse.LinesOf(template).FirstOrDefault(l => l.Id == BossRoom) is { Value: > 0 } line ? PlaceOf(line.Value) : null;

    // ----- gems -----------------------------------------------------------------------------------------------

    /// <summary>The group a gem holds: the boss's room at the top grade, or the boss alone when it has no room.</summary>
    internal static List<(int Monster, int Grade)> SoulsOf(int boss) => RoomWith(boss) is { } room
        ? room.Monsters.Select(m => (m.Kind.Id, GemGrade)).ToList() : [(boss, GemGrade)];

    private static void ApplyGem(Dofus2ItemUse.Use use, int boss)
    {
        foreach (var (monster, grade) in SoulsOf(boss)) Dofus2ItemUseEffects.Call(use, monster, grade, attack: false);
    }
}
