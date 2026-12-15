using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroesAiSummonCapacityTests
{
    private const int GluttonSpirit = 31131;
    private const int GluttonGobgob = 8082;
    private const long Controller = 8_900_430_001;

    private sealed record Scenario(FightInstance Fight, Fighter Pandawa, Fighter Osamodas,
        Fighter[] PandawaSummons, Fighter[] OsamodasSummons, MonsterTactics.Board Board);

    private static int At(int distance) => Enumerable.Range(0, MapGeometry.MaxCells).First(c =>
        MapGeometry.Distance(300, c) == distance &&
        MapGeometry.CellToPoint(c).Item2 == MapGeometry.CellToPoint(300).Item2);

    private static Fighter Hero(long id, int breed) => new()
    {
        Id = id, Breed = breed, Level = 200, IsPlayedAlly = true, DrivenBy = Controller,
        MaxHP = 4000, CurrentHP = 4000, MaxAP = 12, CurrentAP = 12, MaxMP = 0, CurrentMP = 0,
    };

    private static Fighter AddSummon(FightInstance fight, Fighter owner, int template, int grade, int cost)
    {
        var recipe = Summons.De(template, grade);
        Assert.NotNull(recipe);
        Assert.Equal(cost, recipe.SummonCost);
        var summon = new Fighter
        {
            Id = fight.SiguienteIdDeInvocado(), IsMonster = true, MonsterId = template,
            SummonCost = recipe.SummonCost, CellId = 50 + fight.Todos.Count(),
        };
        Summons.Characteristics(summon, recipe, owner);
        Assert.True(summon.IsAlive);
        fight.Invocar(summon, owner);
        Assert.Equal(owner.Id, summon.Invocador);
        Assert.Equal(Controller, summon.DrivenBy);
        return summon;
    }

    private static Scenario ReportedComposition()
    {
        Assert.True(SpellTable.IsLoaded, "The committed spell and monster catalog is required.");
        var fight = new FightInstance(8_900_430, 1, 1);
        var panda = Hero(Controller + 1, 12);
        var osa = Hero(Controller + 2, 2);
        osa.Otras[26] = 5; // The player's innate point makes the observed capacity six.
        var enemy = new Fighter
        {
            Id = -8_900_430, IsMonster = true, Level = 200, MaxHP = 10000, CurrentHP = 10000,
        };
        fight.AddPlayer(panda);
        fight.AddPlayer(osa);
        fight.AddOpponent(enemy);
        panda.CellId = At(7); osa.CellId = 300; enemy.CellId = At(4);
        // The native recipes of the reported fight: a free barrel, one Pandawasta,
        // and three Osamodas creatures that each occupy two summoning points.
        var pandaSummons = new[]
        {
            AddSummon(fight, panda, 5844, 1, 0),
            AddSummon(fight, panda, 5845, 2, 1),
        };
        var osaSummons = new[]
        {
            AddSummon(fight, osa, 8071, 2, 2),
            AddSummon(fight, osa, 8073, 2, 2),
            AddSummon(fight, osa, 8075, 2, 2),
        };
        var board = new MonsterTactics.Board
        {
            Fighters = fight.Todos.ToList(),
            Sees = (_, _) => true,
            Reach = (row, caster, from, aim) => EffectEngine.ReachOf(fight, caster, row, from, aim),
            CanSummon = (caster, template, grade) => FightHandler.FitsTheSummonLimit(fight, caster, template, grade),
        };
        return new(fight, panda, osa, pandaSummons, osaSummons, board);
    }

    private static (MonsterTactics.Spell Tactic, IReadOnlyList<SpellEffect> Effects) NativeGluttonSpirit(Fighter osa)
    {
        var known = Assert.Single(SpellTable.KnownFor(2, 200, learned: []), s => s.SpellId == GluttonSpirit);
        Assert.Equal(2, known.Grade);
        var effects = SpellEffects.De(GluttonSpirit, known.Grade);
        var summon = Assert.Single(effects, row => EffectEngine.EsInvocacion(row.EffectId));
        Assert.Equal(GluttonGobgob, summon.DiceNum);
        Assert.Equal(known.Grade, summon.DiceSide);
        var recipe = Summons.De(GluttonGobgob, known.Grade);
        Assert.NotNull(recipe);
        Assert.Equal(1, recipe.SummonCost);
        var tactic = Assert.Single(FightHandler.TacticsFor(osa, [(GluttonSpirit, known.Grade)]));
        Assert.Equal(3, tactic.Cost);
        return (tactic, effects);
    }

    [Fact]
    public async Task Five_visible_allied_summons_can_fill_six_points_of_one_hero_without_sharing_the_other_heroes_capacity()
    {
        var scenario = ReportedComposition();
        var (fight, panda, osa, _, _, _) = scenario;
        Assert.Equal(panda.DrivenBy, osa.DrivenBy);
        Assert.Equal(5, fight.Todos.Count(f => f.EsInvocado && f.IsAlive));
        Assert.Equal(1, FightHandler.UsedSummonCapacity(fight, panda));
        Assert.Equal(6, FightHandler.UsedSummonCapacity(fight, osa));
        Assert.Equal(6, FightHandler.SummonLimitFor(osa, fight.RoundNumber));
        var (tactic, effects) = NativeGluttonSpirit(osa);
        Assert.False(FightHandler.FitsTheSummonLimit(fight, osa, GluttonGobgob, tactic.Grade));
        var warnings = new List<TextInformationEvent>();
        int before = osa.CurrentAP;

        bool paid = await FightHandler.TryPayCastCostAsync(fight, osa, effects, tactic.Cost,
            packet => { warnings.Add(packet); return Task.CompletedTask; });

        Assert.False(paid);
        Assert.Equal(before, osa.CurrentAP);
        var warning = Assert.Single(warnings);
        Assert.Equal(InfoMessages.SummonLimitReached, warning.MessageId);
        Assert.Equal(TextInformationType.TextInformationError, warning.MessageType);
        Assert.Equal("6", Assert.Single(warning.Parameters));
    }

    [Fact]
    public void Dead_and_replaced_summons_release_only_their_owners_weighted_capacity()
    {
        var (fight, panda, osa, pandaSummons, osaSummons, _) = ReportedComposition();
        var fallen = osaSummons.Single(f => f.MonsterId == 8075);
        fallen.CurrentHP = 0;
        Assert.Contains(fallen, fight.Todos); // A retained corpse must not occupy capacity.
        Assert.Equal(4, FightHandler.UsedSummonCapacity(fight, osa));
        Assert.Equal(1, FightHandler.UsedSummonCapacity(fight, panda));
        Assert.True(FightHandler.FitsTheSummonLimit(fight, osa, 8075, 2));
        Assert.True(FightHandler.FitsTheSummonLimit(fight, osa, GluttonGobgob, 2));

        foreach (var original in pandaSummons)
        {
            original.CurrentHP = 0;
            AddSummon(fight, panda, original.MonsterId, original.GradeIndex, original.SummonCost);
            Assert.Equal(4, FightHandler.UsedSummonCapacity(fight, osa));
            Assert.Equal(1, FightHandler.UsedSummonCapacity(fight, panda));
        }
        var replacement = AddSummon(fight, osa, 8075, 2, 2);
        Assert.NotEqual(fallen.Id, replacement.Id);
        Assert.Equal(osa.Id, replacement.Invocador);
        Assert.Equal(Controller, replacement.DrivenBy);
        Assert.Equal(6, FightHandler.UsedSummonCapacity(fight, osa));
        Assert.Equal(1, FightHandler.UsedSummonCapacity(fight, panda));
        Assert.False(FightHandler.FitsTheSummonLimit(fight, osa, GluttonGobgob, 2));
    }

    [Fact]
    public void Hero_AI_uses_the_same_weighted_limit_and_revalidates_a_plan_after_capacity_changes()
    {
        var (fight, _, osa, _, osaSummons, board) = ReportedComposition();
        var (spell, _) = NativeGluttonSpirit(osa);
        Assert.Empty(MonsterTactics.Options(board, osa, [spell]));

        osaSummons.Single(f => f.MonsterId == 8075).CurrentHP = 0;
        var options = MonsterTactics.Options(board, osa, [spell]);
        Assert.NotEmpty(options);
        var planned = options.OrderByDescending(option => option.Value).First();
        Assert.Equal(GluttonSpirit, planned.Spell.Id);
        Assert.NotNull(MonsterTactics.Revalidate(board, osa, planned));

        AddSummon(fight, osa, 8075, 2, 2);
        Assert.Equal(6, FightHandler.UsedSummonCapacity(fight, osa));
        Assert.Null(MonsterTactics.Revalidate(board, osa, planned));
        Assert.Equal(12, osa.CurrentAP);
        Assert.Empty(osa.LanzadosEsteTurno);
    }
}
