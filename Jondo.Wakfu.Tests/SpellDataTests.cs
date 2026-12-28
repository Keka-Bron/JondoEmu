using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Tests;

/// <summary>The tables a fight needs, against what the client shows in its texts.</summary>
public sealed class SpellDataTests
{
    private const int Iop = 8, Shaker = 4780, Rocknoceros = 4781, Focus = 4790, IopsWrath = 4779, Gobball = 1;

    [Fact]
    public void Every_row_of_every_table_is_read_whole()
    {
        if (MapTests.Client is not { } client)
            return;
        Assert.Equal(4_203, GameTable.Open(client, TableId.Spell).Rows(Spell.Read, whole: true).Count());
        Assert.Equal(6_225, GameTable.Open(client, TableId.State).Rows(SpellState.Read, whole: true).Count());
        Assert.Equal(180_774, GameTable.Open(client, TableId.StaticEffect).Rows(SpellEffect.Read, whole: true).Count());
        Assert.Equal(19, Breed.All(client).Count);
        Assert.Equal(558, MonsterFamily.All(client).Count);
    }

    [Fact]
    public void A_spell_costs_and_reaches_what_its_tooltip_says()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        Spell shaker = book.Spell(Shaker)!, rock = book.Spell(Rocknoceros)!;
        Assert.Equal((Iop, Element.Earth, 1), (shaker.Breed, shaker.Element, shaker.FromLevel));
        Assert.Equal((2, 0), (shaker.Cast.Cost(FighterStat.ActionPoints, 1), shaker.Cast.Cost(FighterStat.WakfuPoints, 1)));
        Assert.Equal((1, 3), (shaker.Cast.MinRange.Whole(1), shaker.Cast.MaxRange.Whole(1)));
        Assert.Equal((4, 2, 3), (rock.Cast.Cost(FighterStat.ActionPoints, 5), rock.Cast.PerTarget, rock.Cast.PerTurn.Whole(5)));
        Assert.Equal(3, book.Spell(Focus)!.Cast.Cooldown);
        Assert.Equal(1, book.Spell(IopsWrath)!.Cast.Cost(FighterStat.WakfuPoints, 21));
    }

    [Fact]
    public void Damage_grows_with_the_level()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        Spell shaker = book.Spell(Shaker)!;
        SpellEffect blow = book.EffectsOf(shaker, 1, critical: false).First(effect => effect.DamageElement is not null);
        Assert.Equal(Element.Earth, blow.DamageElement);
        Assert.Equal((2, 30), (blow.Values[0].Rounded(1), blow.Values[0].Rounded(100)));
        SpellEffect critical = book.EffectsOf(shaker, 1, critical: true).First(effect => effect.DamageElement is not null);
        Assert.Equal(2, critical.Values[0].Rounded(1));  // rounded down, as the client does
        SpellEffect gathers = book.EffectsOf(book.Spell(Rocknoceros)!, 5, critical: false).First();
        Assert.NotEmpty(book.Within(gathers));
    }

    [Fact]
    public void Every_breed_has_spells_from_the_first_level_and_more_later()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new SpellBook(client);
        Assert.All(Breed.All(client).Values, breed =>
        {
            Assert.Contains(book.Of(breed.Id, 1), spell => !spell.IsPassive);
            Assert.True(book.Of(breed.Id, 100, _ => 3).Count() > 30, breed.Name);        // with all that a Bellaphone earns by quests
            Assert.Equal(60, breed.At(FighterStat.Health, 1));
            Assert.Equal(6, breed.At(FighterStat.ActionPoints, 200));
        });
    }

    [Fact]
    public void Experience_and_levels_go_both_ways()
    {
        Assert.Equal((0, 1), (Experience.Of(1), Experience.LevelAt(0)));
        for (int level = 2; level <= Experience.MaxLevel; level++)
        {
            long needed = Experience.Of(level);
            Assert.True(needed > Experience.Of(level - 1));
            Assert.Equal((level, level - 1), (Experience.LevelAt(needed), Experience.LevelAt(needed - 1)));
        }

        Assert.Equal(Experience.MaxLevel, Experience.LevelAt(long.MaxValue));
    }

    [Fact]
    public void A_monster_grows_from_its_lowest_level()
    {
        if (MapTests.Client is not { } client)
            return;
        Monster gobball = Monster.All(client)[Gobball];
        Assert.Equal((8, 12, 54), (gobball.MinLevel, gobball.MaxLevel, gobball.At(FighterStat.Health, 8)));
        Assert.Equal((78, 145), (gobball.At(FighterStat.Health, 12), gobball.At(FighterStat.EarthMastery, 12)));
        Assert.True(gobball.CanBeAttacked);
        Assert.Equal(Experience.OfMonster(10), gobball.ExperienceAt(10));
        var book = new SpellBook(client);
        Assert.All(gobball.Spells, spell => Assert.NotEmpty(book.Spell(spell.Spell)!.Effects));
    }
}
