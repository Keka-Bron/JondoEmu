using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.World;
using static Jondo.Wakfu.Tests.SpellRunTests;
using static Jondo.Wakfu.Tests.TacticsTests;

using static Jondo.Wakfu.Tests.RoundEncounterTests;

namespace Jondo.Wakfu.Tests;

public sealed class ActionContextTests
{
    private static readonly SpellEffect Mark = Does(EffectKind.FireDamage, EffectTargets.Caster, 3);

    [Theory]
    [InlineData(FightEvent.BeforeCast)]
    [InlineData(FightEvent.AfterCast)]
    public void Listeners_see_the_original_target_and_its_breed(int when)
    {
        var (fight, me, ally, _) = Party();
        var wait = Listen(when) with
        {
            Criterion = $"GetTriggeringEffectTargetBreedId() == {ally.Who.Breed} and GetTriggeringEffectTarget() == GetFighterId(\"triggeringTarget\")",
            CastsWhenSetOff = TriggerRole.OutsideTarget,
            HitsWhenSetOff = TriggerRole.OutsideTarget,
        };
        new SpellRun(fight, Watch(wait, Mark)).Stand(me);
        Assert.True(fight.Cast(me, Spell(), ally.Cell));
        Assert.Equal((100, 97), (me.Health, ally.Health));
    }

    [Fact]
    public void Empty_ground_does_not_identify_the_caster_as_the_target()
    {
        var (fight, me, _, _) = Party();
        var wait = Listen(FightEvent.AfterCast) with
            { Criterion = "GetTriggeringEffectTarget() == -1 and GetTriggeringEffectTargetBreedId() == -1" };
        new SpellRun(fight, Watch(wait, Mark)).Stand(me);
        Assert.True(fight.Cast(me, Spell(), new Cell(1, 0, 0)));
        Assert.Equal(97, me.Health);
    }

    [Theory]
    [InlineData(0, 100)]
    [InlineData(100, 97)]
    public void The_cast_itself_reports_a_critical_even_before_its_first_hit(int critical, int expected)
    {
        var (fight, me, rival, _) = Met(Spell(), (1, 0), (2, 0), s => s == FighterStat.CriticalHit ? critical : 0);
        var wait = Listen(FightEvent.BeforeCast) with { Criterion = "IsTriggeringEffectCritical() and IsActivatedBySpell(42)" };
        new SpellRun(fight, Watch(wait, Mark)).Stand(me);
        var spell = Spell() with { Id = 42, CriticalEffects = [Does(EffectKind.FireDamage, Enemy, 4)] };
        Assert.True(fight.Cast(me, spell, rival.Cell));
        Assert.Equal(expected, me.Health);
    }

    [Theory]
    [InlineData(1, 3, 95)]
    [InlineData(5, 4, 100)]
    public void A_nested_cast_resolves_its_own_cost_and_restores_the_parent(int cost, int points, int health)
    {
        var (fight, me, _, rival) = Party();
        var hit = Does(EffectKind.FireDamage, Enemy, 5) with { Criterion = "GetActiveSpellId() == 22" };
        var variant = Spell(hit) with { Id = 22, Cost = cost };
        var child = variant with { Cost = 6, Others = [("GetLevel() > 0", variant)] };
        var after = Mark with { Criterion = "GetActiveSpellId() == 11" };
        var parent = Spell(Does(EffectAction.CastSpell, Enemy, 22, 0, 1), after) with { Id = 11, SpellOf = (_, _) => child };
        Assert.True(fight.Cast(me, parent, rival.Cell));
        Assert.Equal((points, 97, health), (me.ActionPoints, me.Health, rival.Health));
        Assert.Null(fight.Casting);
    }
}
