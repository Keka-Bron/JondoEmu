using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroesAiNativeTacticsTests
{
    private static int At(int distance) => Enumerable.Range(0, MapGeometry.MaxCells).First(c =>
        MapGeometry.Distance(300, c) == distance &&
        MapGeometry.CellToPoint(c).Item2 == MapGeometry.CellToPoint(300).Item2);

    private static (Fighter Hero, Fighter Enemy, Fighter Ally, MonsterTactics.Board Board, MonsterTactics.Spell Spell)
        Native(int breed, int spell, bool sees = true)
    {
        Assert.True(SpellTable.IsLoaded, "The committed spell catalog is required, never a silent early return.");
        var known = SpellTable.KnownFor(breed, 200, learned: []);
        var selected = Assert.Single(known, s => s.SpellId == spell);
        Assert.True(selected.Grade > 0);
        Assert.NotEmpty(SpellEffects.De(spell, selected.Grade));
        Assert.NotNull(DatabaseManager.GetSpellCombatData(spell, selected.Grade));
        var hero = new Fighter
        {
            Id = 8_900_421_001, Breed = breed, Level = 200, CellId = 300,
            MaxHP = 4000, CurrentHP = 4000, MaxAP = 12, CurrentAP = 12, MaxMP = 3, CurrentMP = 3,
            Strength = 400, Intelligence = 400, Chance = 400, Agility = 400,
            IsPlayedAlly = true, DrivenBy = 8_900_421_003,
            HechizosDeInvocado = [(spell, selected.Grade)],
        };
        var enemy = new Fighter { Id = -8_900_421, Level = 200, MaxHP = 10000, CurrentHP = 10000, CellId = At(4) };
        var ally = new Fighter { Id = hero.DrivenBy, Level = 200, MaxHP = 4000, CurrentHP = 4000, CellId = At(2) };
        var fight = new FightInstance(8_900_421, 1, 1);
        fight.AddPlayer(hero);
        fight.AddPlayer(ally);
        fight.AddOpponent(enemy);
        // AddPlayer can assign placement cells; the scenario fixes them after composition.
        hero.CellId = 300; ally.CellId = At(2); enemy.CellId = At(4);
        if (breed == 12) hero.Buffs.PonerEstado(3531);
        var board = new MonsterTactics.Board
        {
            Fighters = [hero, enemy, ally],
            Sees = (_, _) => sees,
            Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
            CanSummon = (caster, id, grade) => FightHandler.FitsTheSummonLimit(fight, caster, id, grade),
        };
        var tactic = Assert.Single(FightHandler.TacticsFor(hero, hero.HechizosDeInvocado));
        Assert.Equal(spell, tactic.Id);
        return (hero, enemy, ally, board, tactic);
    }

    [Theory]
    [InlineData(12, 12781)]
    [InlineData(2, 31110)]
    [InlineData(8, 13106)]
    [InlineData(7, 25870)]
    public void Real_class_plans_leave_live_state_untouched_and_each_simulated_action_is_affordable(int breed, int spell)
    {
        var (hero, enemy, ally, board, tactic) = Native(breed, spell);
        var before = (hero.CurrentHP, enemy.CurrentHP, ally.CurrentHP, hero.CellId, hero.CurrentAP, hero.CurrentMP);
        var states = hero.Buffs.Estados.ToArray();
        var plan = MonsterTactics.PlanTurn(board, hero, [tactic],
            s => SpellCriteria.Allows(hero, s.Id, s.Grade), width: 4, depth: 6, branch: 4, budgetMs: 300);
        Assert.NotEmpty(plan);
        Assert.Equal(before, (hero.CurrentHP, enemy.CurrentHP, ally.CurrentHP, hero.CellId, hero.CurrentAP, hero.CurrentMP));
        Assert.Equal(states, hero.Buffs.Estados.ToArray());
        Assert.Empty(hero.LanzadosEsteTurno);
        Assert.Empty(hero.LanzadosPorObjetivo);
        Assert.DoesNotContain(hero.Recarga, entry => entry.Value > 0);
        using (var simulation = MonsterTactics.Simulation.Replay(board, hero, []))
        {
            foreach (var action in plan)
            {
                Assert.Equal(spell, action.Spell.Id);
                Assert.True(SpellCriteria.Allows(hero, spell, action.Spell.Grade));
                Assert.InRange(action.ActionPoints, action.Spell.Cost, hero.CurrentAP);
                Assert.InRange(action.MovementPoints, 0, hero.CurrentMP);
                Assert.True(action.Path.Count - 1 <= hero.CurrentMP);
                var legal = MonsterTactics.Revalidate(simulation.Board, hero, action);
                Assert.NotNull(legal);
                simulation.Play(legal!);
                Assert.True(hero.CurrentAP >= 0);
                Assert.True(hero.CurrentMP >= 0);
            }
        }
        Assert.Equal(before, (hero.CurrentHP, enemy.CurrentHP, ally.CurrentHP, hero.CellId, hero.CurrentAP, hero.CurrentMP));
    }

    [Fact]
    public void Native_revalidation_rejects_insufficient_AP_cooldowns_turn_target_caps_and_stale_targets()
    {
        var (hero, enemy, _, board, spell) = Native(2, 31110);
        hero.CurrentMP = 0;
        var action = MonsterTactics.Next(board, hero, [spell]);
        Assert.NotNull(action);
        Assert.Same(enemy, action!.Target);
        Assert.True(spell.PerTurn > 0 && spell.PerTarget > 0);

        hero.CurrentAP = spell.Cost - 1;
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
        hero.CurrentAP = 12;
        hero.Recarga[spell.Id] = 1;
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
        hero.Recarga.Clear();
        hero.LanzadosEsteTurno[spell.Id] = spell.PerTurn;
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
        hero.LanzadosEsteTurno.Clear();
        hero.LanzadosPorObjetivo[(spell.Id, enemy.Id)] = spell.PerTarget;
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
        hero.LanzadosPorObjetivo.Clear();

        int targetCell = enemy.CellId;
        enemy.CellId = At(5);
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
        enemy.CellId = targetCell;
        enemy.CurrentHP = 0;
        Assert.Null(MonsterTactics.Revalidate(board, hero, action));
    }

    [Fact]
    public void Real_range_and_line_of_sight_limits_prevent_unreachable_attacks()
    {
        var (hero, _, _, board, spell) = Native(2, 31110, sees: false);
        Assert.True(spell.NeedsLineOfSight);
        hero.CurrentMP = 0;
        Assert.DoesNotContain(MonsterTactics.Options(board, hero, [spell]), a => a.Target.TeamId != hero.TeamId);

        var open = Native(2, 31110);
        open.Hero.CurrentMP = 0;
        open.Enemy.CellId = At(open.Spell.ReachFor(open.Hero) + 1);
        Assert.DoesNotContain(MonsterTactics.Options(open.Board, open.Hero, [open.Spell]),
            a => a.Target.Id == open.Enemy.Id);
        open.Enemy.CellId = At(4);
        Assert.NotEmpty(MonsterTactics.Options(open.Board, open.Hero, [open.Spell]));
    }

    [Fact]
    public void Native_masks_do_not_value_gratuitous_ally_attacks_or_healing_enemies()
    {
        var attack = Native(2, 31110);
        attack.Hero.CurrentMP = 0;
        var attacks = MonsterTactics.Options(attack.Board, attack.Hero, [attack.Spell]);
        Assert.NotEmpty(attacks);
        // Osa spells can legitimately offer utility to their own side. Their native damage
        // mask still excludes that side; a zero-damage support choice is not friendly fire.
        Assert.Contains(attacks, a => a.Target.Id == attack.Enemy.Id && a.Value > 0);
        Assert.All(SpellEffects.De(31110, attack.Spell.Grade).Where(e => e.EffectId == 93), row =>
        {
            Assert.True(EffectEngine.CumpleLaMascara(attack.Hero, attack.Enemy, row.TargetMask));
            Assert.False(EffectEngine.CumpleLaMascara(attack.Hero, attack.Ally, row.TargetMask));
        });

        var heal = Native(7, 13187);
        heal.Hero.CurrentMP = 0;
        heal.Ally.CurrentHP = 100;
        heal.Enemy.CurrentHP = 100;
        var chosen = MonsterTactics.Next(heal.Board, heal.Hero, [heal.Spell]);
        Assert.NotNull(chosen);
        Assert.Same(heal.Ally, chosen!.Target);
        Assert.True(heal.Spell.Supports(heal.Hero, heal.Ally));
        Assert.False(heal.Spell.Supports(heal.Hero, heal.Enemy));
    }

    [Fact]
    public void Pandawa_carry_and_silence_states_use_the_native_spell_criteria()
    {
        var (hero, _, _, _, spell) = Native(12, 12781);
        int throwGrade = SpellTable.GradeFor(12788, 200);
        Assert.True(throwGrade > 0);
        Assert.NotEmpty(SpellEffects.De(12788, throwGrade));
        Assert.True(SpellCriteria.Allows(hero, spell.Id, spell.Grade));
        Assert.False(SpellCriteria.Allows(hero, 12788, throwGrade));
        hero.Buffs.PonerEstado(EffectSupport.CarryingState);
        Assert.False(SpellCriteria.Allows(hero, spell.Id, spell.Grade));
        Assert.True(SpellCriteria.Allows(hero, 12788, throwGrade));
        var silenced = Native(2, 31110);
        silenced.Hero.Buffs.PonerEstado(41);
        var plan = MonsterTactics.PlanTurn(silenced.Board, silenced.Hero, [silenced.Spell],
            s => SpellCriteria.Allows(silenced.Hero, s.Id, s.Grade), budgetMs: 300);
        Assert.Empty(plan);
    }
}
