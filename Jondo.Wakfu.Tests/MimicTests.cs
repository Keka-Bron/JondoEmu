using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The mimics that come out of some of the enemies of the dungeons, with the client's own effects.</summary>
public sealed class MimicTests
{
    private const int Runic = 4189, Fragmented = 4194, Nation = 5034, Slobber = 12325, GoesAway = 186983;
    private static readonly int[] Tofus = [4, 5, 6];
    private static readonly Place Here = new(1, 0, 0, 0);

    /// <summary>Three against a player in a dungeon, with one of them that has a mimic inside.</summary>
    private static (Fight Fight, Fighter Player, Fighter[] Enemies, IReadOnlyDictionary<int, Monster> Kinds) Met(string folder, int level, int seed)
    {
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var challengers = Challengers.From(folder);
        var area = new MonsterArea(1, 0, 0, 1, 1, Tofus) { Dungeon = 7 };
        var group = new MonsterGroup(-9, area, [.. Tofus.Select((kind, at) => new WorldMonster(-1 - at, kinds[kind], level, Here))]);
        var run = new DungeonRun(new Dungeon(7, level, 0, 1, 3, Tofus), Stasis.Easy);
        var fight = new Fight(1, new Arena(Here, null), [new Challenger(1, ActorKind.Player, 8, level, Here) { Health = 5000, ActionPoints = 6 }], challengers.Of(group, run),
            new HandClock(), _ => Task.CompletedTask) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Lots = new Random(seed) };
        Fighter[] enemies = [.. fight.Fighters.Where(each => each.Team == 1)];
        fight.Fighters[0].Cell = new Cell(0, 8, 0);
        for (int at = 0; at < enemies.Length; at++)
            enemies[at].Cell = new Cell(4 * at, 0, 0);
        new SpellRun(fight, challengers.BeingIn(Fight.HasMimic, 1)).Stand(enemies[0]);
        return (fight, fight.Fighters[0], enemies, kinds);
    }

    private static Fighter[] MimicsOf(Fight fight, IReadOnlyDictionary<int, Monster> kinds) =>
        [.. fight.Fighters.Where(each => each.Team == 1 && kinds[each.Who.Breed].Family == Fight.MimicFamily)];

    private static readonly SpellEffect Death = new(-1, EffectAction.Kill, 0);

    private static IReadOnlyList<(Monster Kind, int Level)> Beaten(Fight fight, IReadOnlyDictionary<int, Monster> kinds) =>
        [.. new FightRewards(new FightResult(fight, [], []) { Fallen = [.. fight.Fighters.Where(each => !each.Alive)] }).Beaten(kinds.GetValueOrDefault).Where(each => each.Kind.Family == Fight.MimicFamily)];

    [Theory]
    [InlineData(1, 10)]
    [InlineData(2, 11)]
    [InlineData(10, 20)]
    public void There_is_one_in_more_fights_the_higher_the_stasis(int stasis, int percent) => Assert.Equal(percent, Fight.MimicsIn(stasis));

    /// <summary>It is the client that says which: the fragmented one from level 100 on, and that of the nations only in some dungeons of theirs.</summary>
    [Theory]
    [InlineData(30, false)]
    [InlineData(120, true)]
    public void It_comes_out_of_whoever_had_it_with_health_of_its_own_and_outlives_it(int level, bool fragments)
    {
        if (MapTests.Client is not { } folder)
            return;
        HashSet<int> seen = [];
        List<int> sizes = [];
        for (int seed = 0; seed < 80; seed++)
        {
            var (fight, player, enemies, kinds) = Met(folder, level, seed);
            fight.Kill(player, enemies[0], Death);
            Fighter[] mimics = MimicsOf(fight, kinds);
            Assert.NotEmpty(mimics);
            Assert.All(mimics, each => Assert.True(each is { Alive: true, Health: > 50 } && each.Who.Level == level && each.InState(Fight.IsMimic) is not null));
            sizes.Add(mimics.Length);
            seen.UnionWith(mimics.Select(each => each.Who.Breed));
        }

        Assert.Equal(fragments, seen.Contains(Fragmented));
        Assert.Contains(Runic, seen);
        Assert.DoesNotContain(Nation, seen);
        Assert.True(sizes.Count(size => size == 1) > 60 && sizes.Max() is > 1 and <= 6, string.Join(",", sizes));
    }

    [Fact]
    public void It_leaves_its_slobber_when_it_is_beaten_and_nothing_when_it_gets_away()
    {
        if (MapTests.Client is not { } folder)
            return;
        foreach (bool away in new[] { false, true })
        {
            var (fight, player, enemies, kinds) = Met(folder, 30, 1);
            fight.Kill(player, enemies[0], Death);
            Fighter mimic = MimicsOf(fight, kinds)[0];
            fight.Kill(mimic, mimic, away ? new SpellEffect(GoesAway, EffectAction.SendAway, 0) : Death);
            Assert.False(mimic.Alive);
            Assert.Equal(away ? 0 : 1, Beaten(fight, kinds).Count);
            if (!away)
                Assert.Equal(3, Loot.Of(Beaten(fight, kinds).Select(each => each.Kind), 0, new Random(1), run: fight.DungeonRun).Where(each => each.Item == Slobber).Sum(each => each.Quantity));
        }
    }

    /// <summary>
    /// What is told of a runic mimic in the game, by level; and in the server itself, which for a while gave all sixteen amounts at once: 2,436, whatever the level.
    /// </summary>
    [Fact]
    public async Task The_server_gives_one_amount_of_shards_by_the_level()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, new HandClock());
        server.UseClient(folder);
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        MimicLoot loot = Assert.IsType<MimicLoot>(server.Parts.Fights.MimicLoot);
        foreach (var (level, shards) in new[] { (20, 6), (35, 7), (50, 9), (95, 24), (155, 88), (170, 124) })
            Assert.Equal([(27083, shards)], Loot.Of([loot.Of(kinds[Runic], level, null)], 0, new Random(1), gain: 1000).Where(each => each.Item == 27083));
    }

    /// <summary>The dungeons where that of the nations comes are each in the land of one, and only the blueprint of its sword is to be had there.</summary>
    [Fact]
    public void Each_has_what_goes_with_its_level_and_its_land()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int shards = 27083, amakna = 26718, brakmar = 26721, sufokia = 26719, bonta = 26720;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var items = new ItemBook(folder).Items;
        MimicLoot loot = MimicLoot.From(folder, items);
        int ShardsAt(int level) => Assert.Single(loot.Of(kinds[Runic], level, null).Drops, drop => drop.Item == shards).Fewest;
        Assert.Equal([6, 6, 7, 9, 500, 750, 750], new[] { 4, 20, 21, 50, 230, 231, 245 }.Select(ShardsAt));
        Assert.Equal(kinds[Runic].Drops.Count - 15, loot.Of(kinds[Runic], 100, null).Drops.Count);       // only the other amounts are left out

        int[] RelicsAt(int level) => [.. loot.Of(kinds[Fragmented], level, null).Drops.Where(drop => drop.Conditional)
            .Select(drop => (int)items[int.Parse(items[drop.Item].Actions.First(action => action.Values.Count > 1).Values[1])].Level)];
        Assert.Equal((110, 245), (RelicsAt(100).Max(), RelicsAt(245).Max()));
        Assert.Equal(kinds[Fragmented].Drops.Count, loot.Of(kinds[Fragmented], 245, null).Drops.Count);

        IReadOnlyDictionary<int, Dungeon> dungeons = Dungeon.All(folder);
        foreach (var (dungeon, sword) in new[] { (137, amakna), (148, bonta), (150, brakmar), (142, sufokia) })
            Assert.Equal([sword], loot.Of(kinds[Nation], 150, new DungeonRun(dungeons[dungeon], 3)).Drops.Where(drop => drop.Conditional).Select(drop => drop.Item));
    }

    /// <summary>It is not over while there is one, and it goes as its turn ends when nobody else is left.</summary>
    [Fact]
    public async Task A_lone_one_keeps_the_fight_going_until_it_goes()
    {
        if (MapTests.Client is not { } folder)
            return;
        IReadOnlyDictionary<int, Monster> kinds = Monster.All(folder);
        var challengers = Challengers.From(folder);
        var group = new MonsterGroup(-9, new MonsterArea(1, 0, 0, 1, 1, Tofus) { Dungeon = 7 }, [.. Tofus.Select((kind, at) => new WorldMonster(-1 - at, kinds[kind], 30, Here))]);
        var run = new DungeonRun(new Dungeon(7, 30, 0, 1, 3, Tofus), Stasis.Easy);
        var ends = new TaskCompletionSource<FightResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var clock = new HandClock();
        Fight fight = null!;
        Fighter? mimic = null;
        bool alone = false;
        void Hear(Jondo.Wakfu.Protocol.IToClient what)
        {
            if (what is not FightRound { Round: 1 } || mimic is not null)
                return;
            Fighter[] enemies = [.. fight.Fighters.Where(each => each.Team == 1)];
            if (enemies.All(each => each.InState(Fight.HasMimic) is null))
                new SpellRun(fight, challengers.BeingIn(Fight.HasMimic, 1)).Stand(enemies[0]);
            foreach (Fighter enemy in enemies.OrderByDescending(each => each.InState(Fight.HasMimic) is not null))
                fight.Kill(fight.Fighters[0], enemy, Death);
            mimic = MimicsOf(fight, kinds)[0];
            alone = mimic.Alive && !fight.Over;
        }
        fight = new Fight(1, new Arena(Here, null), [new Challenger(1, ActorKind.Player, 8, 30, Here) { Health = 5000, ActionPoints = 6 }], challengers.Of(group, run),
            clock, result => { ends.TrySetResult(result); return Task.CompletedTask; }) { Against = group, DungeonRun = run, Being = challengers.BeingIn, Burying = TimeSpan.Zero, Overheard = Hear, Lots = new Random(5) };
        await fight.StartAsync();
        clock.Advance(Fight.PlacementTime);
        FightResult result = await clock.UntilAsync(ends.Task, TimeSpan.FromSeconds(1)).WaitAsync(TimeSpan.FromSeconds(60));
        Assert.True(alone, "the fight was over, or the mimic gone, as soon as the others were");
        Assert.True(mimic is { Alive: false } && fight.GotAway(mimic));
        Assert.Equal(1, Assert.Single(result.Winners).Id);
        Assert.Empty(new FightRewards(result).Beaten(kinds.GetValueOrDefault).Where(each => each.Kind.Family == Fight.MimicFamily));
    }

    /// <summary>The last of a side has nobody left to come out for, by the client's condition.</summary>
    [Fact]
    public void None_comes_out_of_the_last_one()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (fight, player, enemies, kinds) = Met(folder, 30, 1);
        fight.Kill(player, enemies[1], Death);
        fight.Kill(player, enemies[2], Death);
        fight.Kill(player, enemies[0], Death);
        Assert.Empty(MimicsOf(fight, kinds));
    }

    /// <summary>Each list has the material whose level is that of the rift; those of the hard rifts have the two that their keys are made of.</summary>
    [Fact]
    public void Each_rift_gives_the_material_of_its_region()
    {
        if (MapTests.Client is not { } folder)
            return;
        var (lists, items, recipes) = (LootList.All(folder), new ItemBook(folder).Items, Recipe.All(folder).Values);
        const int frigostKey = 28789, zinitKey = 28790;
        Rift[] giving = [.. Rift.All(folder).Values.Where(rift => rift.Materials != 0)];
        Assert.Equal(8, giving.Length);
        Assert.All(giving, rift =>
        {
            int[] gives = [.. lists[rift.Materials].Entries.Select(entry => entry.Item).Distinct().Order()];
            if (!rift.Ultimate)
                Assert.Equal(rift.Level, Assert.Single(gives.Select(item => (int)items[item].Level)));
            else
                Assert.Equal(gives, recipes.Where(recipe => recipe.Products.Any(made => made.Item == (rift.Level < 200 ? frigostKey : zinitKey)))
                    .SelectMany(recipe => recipe.Ingredients).Where(part => part.Quantity == 30).Select(part => part.Item).Distinct().Order());
        });
    }
}
