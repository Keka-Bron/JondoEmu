using System.Linq;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;
using Xunit.Abstractions;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// «Woodcutters in Distress» (2000): Artand (5272) fights beside the character against the
    /// Bear-Man (5270), who holds an invulnerability (state 56), and its summon (5271). His
    /// «The Dice Are Cast» (10287, one cell, aimed at the summon) takes the invulnerability off
    /// through its child. A monster ally decides step by step (MonsterTactics.Next): from a few cells away he has to walk beside the summon and cast it first,
    /// instead of spending his points on blows that hurt nobody.
    /// </summary>
    [Collection("MapManager")]
    public class ArtandPlanTests
    {
        private const long Room = 239608836;
        private readonly ITestOutputHelper _out;
        public ArtandPlanTests(ITestOutputHelper output) => _out = output;

        [Fact]
        public void An_ally_walks_beside_the_summon_and_strips_the_invulnerability_through_its_throw()
        {
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(Room)) { _out.WriteLine("no world data"); return; }

            var fightCells = MapManager.GetFightWalkable(Room);
            bool Free(int c) => MapGeometry.IsValid(c) && (fightCells?.Contains(c) ?? MapManager.IsCellWalkable(Room, c));
            int bearCell = Enumerable.Range(0, MapGeometry.MaxCells)
                .First(c => Free(c) && MapGeometry.GetNeighbors(c).Count(Free) >= 4
                            && Enumerable.Range(0, MapGeometry.MaxCells).Any(b => Free(b) && MapGeometry.Distance(b, c) == 6));
            int summonCell = MapGeometry.GetNeighbors(bearCell).First(Free);
            int artandCell = Enumerable.Range(0, MapGeometry.MaxCells)
                .First(b => Free(b) && MapGeometry.Distance(b, summonCell) == 4 && MapGeometry.Distance(b, bearCell) >= 4);
            int playerCell = Enumerable.Range(0, MapGeometry.MaxCells)
                .First(b => Free(b) && b != artandCell && MapGeometry.Distance(b, artandCell) <= 2);

            var fight = new FightInstance(9_999_151, Room, Room);
            var artand = new Fighter
            {
                Id = -1, TeamId = 0, CellId = artandCell, IsMonster = true, MonsterId = 5272, Level = 200,
                MaxHP = 19000, CurrentHP = 19000, MaxAP = 7, CurrentAP = 7, MaxMP = 6, CurrentMP = 6,
            };
            foreach (int spell in new[] { 10287, 10290, 10293 })
            {
                artand.SpellIds.Add(spell);
                artand.SpellGrades[spell] = 1;
            }
            artand.Strength = artand.Intelligence = artand.Chance = artand.Agility = 600;
            var bear = new Fighter
            {
                Id = -2, TeamId = 1, CellId = bearCell, IsMonster = true, MonsterId = 5270, Level = 200,
                MaxHP = 500, CurrentHP = 500, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
            };
            var summon = new Fighter
            {
                Id = -3, TeamId = 1, CellId = summonCell, IsMonster = true, MonsterId = 5271, Level = 200,
                MaxHP = 2000, CurrentHP = 2000, MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3, Invocador = -2,
            };
            var player = new Fighter
            {
                Id = 10, TeamId = 0, CellId = playerCell, MaxHP = 300, CurrentHP = 300, Level = 30,
                MaxAP = 6, CurrentAP = 6, MaxMP = 3, CurrentMP = 3,
            };
            fight.AddPlayer(player); fight.AddPlayer(artand); fight.AddOpponent(bear); fight.AddOpponent(summon);
            bear.Buffs.PonerEstado(56);

            var usable = FightHandler.TacticsOf(artand).Where(s => SpellCriteria.Allows(artand, s.Id, s.Grade)).ToList();
            if (usable.All(s => s.Id != 10287)) { _out.WriteLine("no spell data " + string.Join(",", usable.Select(s => s.Id))); return; }

            var plan = MonsterTactics.PlanTurn(FightHandler.BoardOf(fight), artand, usable, trace: _out.WriteLine);
            foreach (var step in plan) _out.WriteLine($"plan: {step.Spell.Id} at {step.TargetCell} score {step.Score}");

            foreach (var o in MonsterTactics.Options(FightHandler.BoardOf(fight), artand, usable).OrderByDescending(o => o.Score).Take(8))
                _out.WriteLine($"option: {o.Spell.Id} at {o.TargetCell} score {o.Score} path {o.Path.Count}");
            var first = MonsterTactics.Next(FightHandler.BoardOf(fight), artand, usable);
            _out.WriteLine($"next: {first?.Spell.Id} at {first?.TargetCell}");
            Assert.NotNull(first);
            Assert.Equal(10287, first!.Spell.Id);
            Assert.Equal(summonCell, first.TargetCell);
        }
    }
}
