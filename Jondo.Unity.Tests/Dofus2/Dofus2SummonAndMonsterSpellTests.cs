using System.Collections.Generic;
using System.Linq;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Who a row takes in once there are summons about, when a spell is ready again, and the monsters' own spells.</summary>
public sealed class Dofus2SummonAndMonsterSpellTests
{
    private static Dofus2Fighter Fighter(int id, int team, Dofus2Fighter? summoner = null, bool still = false) =>
        new() { Id = id, Team = team, Look = new EntityLook(), Level = 1, Cell = 300 + id, Summoner = summoner, Still = still, Ap = 6 };

    [Theory]
    [InlineData(0x300, true, false, false)]
    [InlineData(0x400, false, true, false)]
    [InlineData(0x800, false, false, true)]
    [InlineData(0xC18, false, true, true)]
    [InlineData(0, true, true, true)]
    public void Foes_their_summons_and_what_stands_still_have_a_bit_each(int mask, bool foe, bool summon, bool still)
    {
        Dofus2Fighter caster = Fighter(1, 0), enemy = Fighter(2, 1);
        Assert.Equal(foe, Dofus2Effects.Takes(mask, caster, enemy));
        Assert.Equal(summon, Dofus2Effects.Takes(mask, caster, Fighter(3, 1, enemy)));
        Assert.Equal(still, Dofus2Effects.Takes(mask, caster, Fighter(4, 1, enemy, still: true)));
    }

    [Theory]
    [InlineData(6, true, false, false)]
    [InlineData(8, false, true, false)]
    [InlineData(0x10, false, false, true)]
    [InlineData(0xC18, false, true, true)]
    public void So_do_allies(int mask, bool ally, bool summon, bool still)
    {
        var caster = Fighter(1, 0);
        Assert.Equal(ally, Dofus2Effects.Takes(mask, caster, Fighter(2, 0)));
        Assert.Equal(summon, Dofus2Effects.Takes(mask, caster, Fighter(3, 0, caster)));
        Assert.Equal(still, Dofus2Effects.Takes(mask, caster, Fighter(4, 0, caster, still: true)));
    }

    [Fact]
    public void A_double_has_nothing_to_attack_with() =>
        Assert.Empty(new Dofus2Fighter { Id = -1, Team = 0, Look = new EntityLook(), Level = 1, Double = true }.Arsenal);

    [Fact]
    public void Every_monster_spell_is_one_the_client_knows_at_that_level_and_waits_its_interval()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Spells.Open(client);
        Dofus2Monsters.Open(client);
        const int jalato = 36;
        var spells = Dofus2Monsters.Kind(jalato)!.Spells;
        Assert.NotEmpty(spells);
        int checkedPairs = 0;
        foreach (int id in Dofus2Monsters.WithSpells)
            foreach (var (spell, levels) in Dofus2Monsters.Kind(id)!.Spells)
                foreach (int level in levels.Where(l => l > 0))
                {
                    Assert.True(Dofus2Spells.Level(spell, level) is not null, $"monster {id}: spell {spell} level {level}");
                    checkedPairs++;
                }
        Assert.True(checkedPairs > 5000, $"{checkedPairs}");

        var slow = Dofus2Monsters.WithSpells.SelectMany(id => Dofus2Monsters.Kind(id)!.SpellsAt(1))
            .First(s => s.CastInterval > 1 && s.InitialCooldown == 0 && s.ApCost <= 6);
        var fighter = Fighter(1, 0);
        fighter.StartTurn();
        Assert.True(fighter.Ready(slow));
        fighter.Note(slow, null);
        fighter.StartTurn();
        Assert.False(fighter.Ready(slow));
        for (int i = 1; i < slow.CastInterval; i++) fighter.StartTurn();
        Assert.True(fighter.Ready(slow));
    }
}
