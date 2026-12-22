using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Whom each row of a 2.07 spell takes in, against the client's own spell data. Without the client it checks nothing.</summary>
public sealed class Dofus2SpellEffectTests
{
    private const int DivineSword = 145;

    private static Dofus2Fighter Fighter(int id, int team, int cell) =>
        new() { Id = id, Team = team, Look = new Jondo.Dofus2.Protocol.EntityLook(), Level = 1, Cell = cell };

    [Fact]
    public void Divine_sword_hurts_only_its_enemies_and_raises_only_its_own_sides_damage()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Spells.Open(client);
        Dofus2Fighter caster = Fighter(1, 0, 300), ally = Fighter(2, 0, 301), enemy = Fighter(3, 1, 315);
        for (int level = 1; level <= Dofus2Spells.LevelCount(DivineSword); level++)
            foreach (bool critical in new[] { false, true })
            {
                var rows = Dofus2Effects.RowsOf(Dofus2Spells.Level(DivineSword, level)!, critical);
                var damage = rows.Where(r => Dofus2Effects.DamageElement(r.EffectId) != 0).ToList();
                var boosts = rows.Where(r => r.EffectId == 112).ToList();
                Assert.NotEmpty(damage);
                Assert.NotEmpty(boosts);
                Assert.All(damage, r =>
                {
                    Assert.True(Dofus2Effects.Takes(r.Mask, caster, enemy));
                    Assert.False(Dofus2Effects.Takes(r.Mask, caster, caster));
                    Assert.False(Dofus2Effects.Takes(r.Mask, caster, ally));
                    Assert.Contains(enemy.Cell, Dofus2Effects.Cells(r, caster.Cell, caster.Cell));
                });
                Assert.All(boosts, r =>
                {
                    Assert.True(Dofus2Effects.Takes(r.Mask, caster, caster));
                    Assert.True(Dofus2Effects.Takes(r.Mask, caster, ally));
                    Assert.False(Dofus2Effects.Takes(r.Mask, caster, enemy));
                    Assert.True(r.Duration > 0);
                    Assert.Contains(caster.Cell, Dofus2Effects.Cells(r, caster.Cell, caster.Cell));
                });
            }
    }

    [Theory]
    [InlineData(0, true, true, true)]
    [InlineData(1, true, false, false)]
    [InlineData(32768, true, false, false)]
    [InlineData(2, false, true, false)]
    [InlineData(512, false, false, true)]
    public void The_targets_of_a_row_are_one_bit_each(int mask, bool self, bool friend, bool foe)
    {
        Dofus2Fighter caster = Fighter(1, 0, 300);
        Assert.Equal(self, Dofus2Effects.Takes(mask, caster, caster));
        Assert.Equal(friend, Dofus2Effects.Takes(mask, caster, Fighter(2, 0, 301)));
        Assert.Equal(foe, Dofus2Effects.Takes(mask, caster, Fighter(3, 1, 299)));
    }

    [Fact]
    public void Of_the_rows_with_a_chance_only_one_is_played()
    {
        static Dofus2EffectRow Row(int effect, int random) => new(effect, 1, 0, 0, 0, random, 'P', 0, 0, 0);
        var rows = new List<Dofus2EffectRow> { Row(100, 0), Row(97, 30), Row(98, 70) };
        Assert.Equal([100, 97], Dofus2Effects.Draw(rows, _ => 29).Select(r => r.EffectId));
        Assert.Equal([100, 98], Dofus2Effects.Draw(rows, _ => 30).Select(r => r.EffectId));
        Assert.Equal([100, 98], Dofus2Effects.Draw(rows, _ => 99).Select(r => r.EffectId));
    }
}
