using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Monsters in the world and on their way to a fight.</summary>
public sealed class MonsterTests
{
    private const int Iop = 8, Gobball = 1, Jabs = 4785, Shaker = 4780;

    private static string Content => new WakfuSettings().ContentFolder;

    [Theory]
    [InlineData("", true)]
    [InlineData("False", false)]
    [InlineData("not HasState(3467, \"target\")\r\nand not (IsSpellInDeck(8420, \"caster\") and GetDistance() == 3)", true)]
    [InlineData("HasState(3445, 3, \"caster\")", false)]
    [InlineData("GetLevel() >= 10", true)]
    [InlineData("GetLevel() > 10 || !(1 + 2 * 3 == 7)", false)]
    [InlineData("#HasFightProperty(\"caster\", 11)# and", false)]
    public void A_condition_is_answered_for_somebody_at_rest(string criterion, bool holds) =>
        Assert.Equal(holds, Criterion.Holds(criterion, 10));

    [Fact]
    public void A_monster_sheet_is_as_long_as_the_client_reads()
    {
        var sheet = new MonsterSheet(-5, Gobball, 8, -6) { World = 1, Group = [(Gobball, 8), (2, 5)] };
        // What the client's own parts of a monster add up to, plus the form and the two of the group.
        Assert.Equal(1 + 113 + 2 * 4, sheet.Pack().Length);

        // Number zero is a fight too: who says it is in one cannot be attacked.
        const int UpToTheFight = 1 + 8 + 9 + 2 + 2 + 38 + 1 + 4 + 1;
        Assert.Equal(-1, BitConverter.ToInt32(sheet.Pack(), UpToTheFight));
    }

    [Fact]
    public void Every_area_has_ground_and_monsters_that_fit_it()
    {
        IReadOnlyList<MonsterArea> areas = MonsterArea.Load(Content);
        Assert.NotEmpty(areas);
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        var spells = new FightSpells(new SpellBook(client));
        string told = string.Concat(NpcContent.Stories(Content).Select(File.ReadAllText));
        Assert.All(areas, area =>
        {
            Assert.True(maps.Nearest(area.World, area.X, area.Y, area.Radius) is not null, $"{area.Name} has no ground");
            Assert.All(area.Monsters, id =>
            {
                Monster kind = kinds[id];
                // In a story room some are fought by an action of theirs, and not by a click.
                bool fought = kind.CanBeAttacked || area is { Staged: true, World: 889 } && kind.Actions.Any(action => action.Kind == 1);
                Assert.True(fought && kind.MinLevel <= area.MaxLevel, $"{area.Name}: {kind.Id}");
            });
            Assert.True(area.Name.Contains(": ") || told.Contains(area.Name) // what a quest asks for may be harmless
                || area.Monsters.All(id => spells.OfMonster(kinds[id], kinds[id].MinLevel).Any(spell => spell is { Hurts: true } and ({ Cost: > 0 } or { PerTurn: > 0 }))), $"{area.Name} has somebody who cannot hurt");
        });
    }

    [Fact]
    public void Every_dungeon_has_its_boss_at_its_far_end()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        var dungeons = new Dungeons(client, maps, kinds);
        Assert.True(dungeons.All.Count > 120);
        List<(int Dungeon, IReadOnlyList<MonsterArea> Areas)> rooms = [.. dungeons.All.AsParallel().Select(each => (each.Id, dungeons.AreasOf(each.World)))];
        Assert.True(rooms.Count(each => dungeons.All.First(dungeon => dungeon.Id == each.Dungeon) is var dungeon && dungeon.Rooms is >= 1 and <= 4 && each.Areas.Count == dungeon.Rooms) > 90);
        Assert.All(rooms, each =>
        {
            Assert.Single(each.Areas, area => area.Boss != 0);
            Assert.True(each.Areas[^1].Boss != 0 && kinds[each.Areas[^1].Boss].MinLevel >= each.Areas[0].Monsters
                .Where(kind => kinds[kind].Rank != MonsterRank.Intervention).Max(kind => kinds[kind].MinLevel), $"{each.Dungeon}"); // who only comes to meddle can be stronger than it
            Assert.All(each.Areas, area => Assert.NotNull(maps.Nearest(area.World, area.X, area.Y, 2)));
        });
        Assert.True(rooms.Average(each => each.Areas.Count) is > 2 and < 4, $"{rooms.Average(each => each.Areas.Count)}: {string.Join(" ", rooms.Select(each => $"{each.Dungeon}:{each.Areas.Count}"))}");
    }

    [Fact]
    public void Every_territory_has_the_families_its_protector_wants()
    {
        if (MapTests.Client is not { } client)
            return;
        var maps = new WorldMaps(client);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(client);
        var territories = new Territories(client, maps, kinds, new Dungeons(client, maps, kinds));
        List<MonsterArea> areas = [.. territories.Worlds.AsParallel().SelectMany(territories.AreasOf)];
        Assert.True(areas.Count > 90 && territories.Worlds.Count() > 40, $"{areas.Count} areas");
        Assert.All(areas, area =>
        {
            Assert.True(area.Groups > 0 && area.Ground!.Count > 500, area.Name);
            Assert.All(area.Monsters, kind => Assert.True(kinds[kind].CanBeAttacked));
        });

        // Astrub: tofus in the fields, treechnids in the forest, piwis up in the mountains.
        foreach (var (kind, x, y) in new[] { (6, -128, -34), (3212, 40, 86), (90, -1, -161), (1, -245, -87) })
            Assert.Contains(areas, area => area.World == 527 && area.Monsters.Contains(kind) && area.Ground!.Any(cell => cell.X / 18 == x / 18 && cell.Y / 18 == y / 18));
    }

    [Fact]
    public void Every_stasis_level_matches_the_dungeons_own_client_tooltip()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var jar = System.IO.Compression.ZipFile.OpenRead(Path.Combine(folder, "contents", "i18n", "i18n_fr.jar"));
        using var reader = new StreamReader(jar.GetEntry("texts_fr.properties")!.Open());
        var tables = new Dictionary<string, int[]>();
        while (reader.ReadLine() is { } line)
            if (line.StartsWith("stasis.dungeon.tooltip.bonus.type.", StringComparison.Ordinal))
                tables[line[..line.IndexOf('=')]] = System.Text.RegularExpressions.Regex.Matches(line, @">(\d+):")
                    .Select(match => int.Parse(match.Groups[1].Value)).ToArray();

        var dungeons = Dungeon.All(folder);
        Assert.Equal((0, 1), (dungeons[203].Rooms, dungeons[203].StasisProfile));
        foreach (var dungeon in dungeons.Values.Where(d => d.HasStasis))
        {
            var values = tables[dungeon.StasisTooltip];
            Assert.Equal(40, values.Length);
            for (int i = 0; i < Stasis.Highest; i++)
            {
                Assert.Equal(values[i], Stasis.Health(dungeon.StasisProfile, i + 1));
                Assert.Equal(values[i + 10], Stasis.Damage(dungeon.StasisProfile, i + 1));
                Assert.Equal(values[i + 20], Stasis.Gain(i + 1, competitive: true));
                Assert.Equal(values[i + 30], Stasis.Gain(i + 1, competitive: false));
            }
        }
    }

    [Fact]
    public void A_harder_dungeon_has_stronger_monsters_and_leaves_more()
    {
        Dungeon three = new(1, 36, 0, 5, 3, []) { HasStasis = true }, alone = three with { Rooms = 0 };
        Assert.Equal((310, 200), (Stasis.Health(three.Rooms, 5), Stasis.Damage(three.Rooms, 5)));
        Assert.Equal((1300, 280), (Stasis.Health(alone.Rooms, 10), Stasis.Damage(alone.Rooms, 10)));
        Assert.Equal((188, 400), (Stasis.Gain(5, competitive: false), Stasis.Gain(5, competitive: true)));

        DungeonRun run = DungeonRun.Into(three, stasis: 25, competitive: true)!;
        Assert.Equal((10, true), (run.Level, run.Competitive));
        Assert.Equal((50, 49), (run.LevelOf(200), run.LevelOf(49)));                               // whoever is above it is lowered
        Assert.Equal(200, (run with { Competitive = false }).LevelOf(200));
        run = run.Changed(4) with { Begun = true };
        Assert.Equal((4, 3), (run.Changed(6).Level, run.Changed(3).Level));
        Assert.Equal(2, DungeonRun.Into(three with { HasStasis = false }, 7, true)!.Changed(5).Level);
        Assert.Null(DungeonRun.Into(null, 2, false));
    }

    [Theory]
    [InlineData(0, 90000)]
    [InlineData(10000, 892)]
    public async Task Living_harvest_returns_with_the_growth_setting(int bonus, int milliseconds)
    {
        if (MapTests.Client is not { } client) return;
        var clock = new HandClock();
        var kinds = Monster.All(client);
        var area = new MonsterArea(1076, 28, -8, 10, 1, [1790]) { Smallest = 1, Biggest = 1 };
        await using var groups = new MonsterGroups(new WorldMaps(client), kinds, [area], clock, new Random(7));
        var pack = groups.In(1076)[0];
        var monster = Assert.Single(pack.Monsters);
        int seed = monster.Kind.Collects.First(c => c.IsOf(false)).Id;
        Assert.True(await groups.HarvestAsync(pack, monster, seed, bonus));
        Assert.False(await groups.HarvestAsync(pack, monster, seed, bonus));
        clock.Advance(TimeSpan.FromMilliseconds(milliseconds - 2));
        Assert.True(groups.IsSpent(monster, seed));
        clock.Advance(TimeSpan.FromMilliseconds(2));
        for (int i = 0; i < 100 && groups.IsSpent(monster, seed); i++)
            await Task.Delay(5);
        Assert.False(groups.IsSpent(monster, seed));
        Assert.True(await groups.HarvestAsync(pack, monster, seed, bonus));
    }

    [Fact]
    public async Task Dungeon_bodies_last_and_are_claimed_individually()
    {
        if (MapTests.Client is not { } client) return;
        var clock = new HandClock();
        var kinds = Monster.All(client);
        var area = new MonsterArea(1076, 28, -8, 10, 1, [1790]) { Dungeon = 90, Smallest = 2, Biggest = 2 };
        await using var groups = new MonsterGroups(new WorldMaps(client), kinds, [], clock, new Random(7));
        var group = Assert.Single(await groups.BringAsync(area, copy: 12));
        Assert.True(groups.Take(group));
        await groups.BeatenAsync(group);
        long first = groups.NextId();
        await groups.LeaveBodiesAsync(group);
        long last = groups.NextId();
        var bodies = Enumerable.Range(1, (int)(first - last - 1)).Select(i => groups.OfActor(first - i, true)).OfType<MonsterGroup>().ToArray();
        Assert.Equal(2, bodies.Length);
        clock.Advance(MonsterGroups.Lying + TimeSpan.FromMinutes(1));
        await Task.Delay(30);
        Assert.All(bodies, body => Assert.True(groups.IsAbout(body)));
        var one = Assert.Single(bodies[0].Monsters);
        var two = Assert.Single(bodies[1].Monsters);
        int harvest = one.Kind.Collects.First(c => c.Dead).Id;
        int seed = one.Kind.Collects.First(c => c.IsOf(true) && !c.Dead).Id;
        var claims = await Task.WhenAll(Task.Run(() => groups.HarvestAsync(bodies[0], one, harvest, 0)),
            Task.Run(() => groups.HarvestAsync(bodies[0], one, seed, 0)));
        Assert.Single(claims, won => won);
        Assert.Null(groups.OfActor(one.Id, true));
        Assert.Same(bodies[1], groups.OfActor(two.Id, true));
        Assert.True(await groups.HarvestAsync(bodies[1], two, seed, 0));
        Assert.Null(groups.OfActor(two.Id, true));
    }

    /// <summary>The bodies of those beaten stay for a while where they were, for trappers: nobody can fight them, and they are not of the living.</summary>
    [Fact]
    public async Task Bodies_stay_on_the_ground_for_a_while()
    {
        if (MapTests.Client is not { } client)
            return;
        var clock = new HandClock();
        const int larva = 1790;
        var kinds = Monster.All(client);
        Assert.True(kinds[larva].LeavesBody && kinds[larva].Collects.Any(each => each.Dead));
        MonsterArea area = new(1076, 28, -8, 10, 1, [larva]) { Smallest = 1, Biggest = 1 };
        await using var groups = new MonsterGroups(new WorldMaps(client), kinds, [area], clock, new Random(7));
        MonsterGroup group = groups.In(1076)[0];
        Place where = group.Monsters[0].Place;
        Assert.True(groups.Take(group));
        await groups.BeatenAsync(group);
        await groups.LeaveBodiesAsync(group);
        long body = group.Monsters[0].Id - 1;
        MonsterGroup? bodies = null;
        for (int tries = 0; bodies is null && tries < 5; tries++, body--)
            bodies = groups.OfActor(body, fallen: true);
        Assert.Same(group, bodies!.BodiesOf);
        WorldMonster fallen = Assert.Single(bodies.Monsters);
        Assert.Equal((true, larva, where), (fallen.Fallen, fallen.Kind.Id, fallen.Place));
        Assert.Null(groups.OfActor(fallen.Id));
        Assert.False(groups.Take(bodies));
        Assert.Empty(groups.In(1076));
        Assert.Equal(0, groups.Count(1076, [larva]));
        clock.Advance(MonsterGroups.Lying);
        for (int patience = 0; patience < 100 && groups.IsAbout(bodies); patience++)
            await Task.Delay(20);
        Assert.False(groups.IsAbout(bodies));
    }

    /// <summary>What is planted for monsters brings some, whatever their family.</summary>
    [Fact]
    public void Every_sprout_of_a_family_with_monsters_to_fight_hatches()
    {
        if (MapTests.Client is not { } client)
            return;
        var kinds = Monster.All(client);
        var maps = new WorldMaps(client);
        var lands = new Territories(client, maps, kinds, new Dungeons(client, maps, kinds));
        Assert.All(Resource.All(client).Values.Where(each => each.Family != 0 && kinds.Values.Any(kind => kind.Family == each.Family)), each => Assert.NotEmpty(lands.KindsOf(each.Family)));
    }

    [Fact]
    public async Task A_group_is_taken_once_freed_and_comes_back_after_being_beaten()
    {
        if (MapTests.Client is not { } client)
            return;
        var clock = new HandClock();
        MonsterArea area = new(1076, 28, -8, 10, 2, [4015]) { Smallest = 2, Biggest = 2, MaxLevel = 2 };
        await using var groups = new MonsterGroups(new WorldMaps(client), Monster.All(client), [area], clock, new Random(7));
        Assert.Equal(2, groups.In(1076).Count);
        MonsterGroup group = groups.In(1076)[0];
        long actor = group.Monsters[1].Id;
        Assert.True(actor < 0);
        Assert.Same(group, groups.OfActor(actor));
        Assert.All(group.Monsters, monster => Assert.True(new WorldMaps(client).CanStand(monster.Place)));

        Assert.True(groups.Take(group));
        Assert.False(groups.Take(group));
        Assert.Null(groups.OfActor(actor));
        await groups.FreeAsync(group);
        Assert.Same(group, groups.OfActor(actor));

        Assert.True(groups.Take(group));
        await groups.BeatenAsync(group);
        Assert.Single(groups.In(1076));
        clock.Advance(MonsterGroups.Away);
        for (int patience = 0; patience < 100 && groups.In(1076).Count < 2; patience++)
            await Task.Delay(20);
        Assert.Equal(2, groups.In(1076).Count);
        Assert.Null(groups.OfActor(actor));
    }

    [Fact]
    public void Those_who_fight_have_the_numbers_of_the_tables()
    {
        if (MapTests.Client is not { } client)
            return;
        Challengers makes = Challengers.From(client);
        Monster gobball = Monster.All(client)[Gobball];
        Challenger monster = makes.Of(new WorldMonster(-9, gobball, 8, new Place(1, 0, 0, 0)));
        Assert.Equal((ActorKind.Monster, 54, 6, 3, 8), (monster.Kind, monster.Health, monster.ActionPoints, monster.MovementPoints, monster.Initiative));
        FightSpell bite = Assert.Single(monster.Spells);
        Assert.True(bite is { Hurts: true, Cost: > 0, Power: > 0 });

        var iop = new WakfuCharacter(3, 1, "Belnador", Iop, [], new Place(1, 0, 0, 0));
        Challenger player = makes.Of(iop, null!);
        Assert.Equal((60, 6, 4, 6), (player.Health, player.ActionPoints, player.MovementPoints, player.WakfuPoints));
        FightSpell shaker = player.Spells.Single(spell => spell.Id == Shaker);
        Assert.Equal((2, 1, 3), (shaker.Cost, shaker.MinRange, shaker.MaxRange));
        Assert.Equal((Element.Earth, 2), (shaker.Effects.First(effect => effect.DamageElement is not null).DamageElement!.Value, shaker.Power));
        Assert.True(player.Spells.Single(spell => spell.Id == Jabs).Hurts);
    }

    [Fact]
    public void Every_breed_can_hurt_from_the_first_level()
    {
        if (MapTests.Client is not { } client)
            return;
        var spells = new FightSpells(new SpellBook(client));
        Assert.All(Breed.All(client).Values, breed =>
            Assert.True(spells.OfBreed(breed.Id, 1).Any(spell => spell.Hurts), breed.Name));
    }
}
