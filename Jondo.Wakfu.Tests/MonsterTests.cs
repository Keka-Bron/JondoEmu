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
        Assert.All(areas, area =>
        {
            Assert.True(maps.Nearest(area.World, area.X, area.Y, area.Radius) is not null, $"{area.Name} has no ground");
            Assert.All(area.Monsters, id =>
            {
                Monster kind = kinds[id];
                Assert.True(kind.CanBeAttacked && kind.MinLevel <= area.MaxLevel, $"{area.Name}: {kind.Id}");
            });
            Assert.True(area.Name.Contains(": ") // what a quest asks for may be harmless
                || area.Monsters.All(id => spells.OfMonster(kinds[id], kinds[id].MinLevel).Any(spell => spell is { Hurts: true, Cost: > 0 })), $"{area.Name} has somebody who cannot hurt");
        });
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

        Assert.True(await groups.TakeAsync(group));
        Assert.False(await groups.TakeAsync(group));
        Assert.Null(groups.OfActor(actor));
        await groups.FreeAsync(group);
        Assert.Same(group, groups.OfActor(actor));

        Assert.True(await groups.TakeAsync(group));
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
