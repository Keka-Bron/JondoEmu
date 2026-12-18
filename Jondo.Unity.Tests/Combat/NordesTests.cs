using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server;
using Jondo.Unity.World.Combat;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The three Nordes and their wrath, the last fight of «La fin... ou le commencement» (2050), as Dofus
    /// pour les noobs tells it: the spinning wheel (5405) comes to the player's corner at its turn, pulls
    /// the Nordes it sees along its lines and takes their invulnerability off within two cells.
    /// </summary>
    public class NordesTests
    {
        private const int Arena = 195301391, Wheel = 5405, Clothurde = 5402, Invulnerable = 56, Thread = 738, Behaviour = 10919;

        private static async Task<(FightInstance Fight, Fighter Player, Fighter Wheel, Fighter Norde)?> FightAsync(int player, int norde)
        {
            if (!SpellEffects.De(Behaviour, 1).Any()) return null;   // no spell data
            if (MapManager.Maps.Count == 0) MapManager.Initialize();
            if (!MapManager.WalkableCells.ContainsKey(Arena)) return null;   // no world data
            MobSpawnManager.EnsureMonsterData();
            Fighter Monster(int id, int template, int hp) => new()
            {
                Id = id, Name = "M", IsMonster = true, MonsterId = template, TeamId = 1, Level = 200,
                MaxHP = hp, CurrentHP = hp, MaxAP = 12, CurrentAP = 12,
            };
            var who = new Fighter
            {
                Id = 9_205_101, Name = "P", Level = 200, MaxHP = 4000, CurrentHP = 4000, MaxAP = 11, CurrentAP = 11, MaxMP = 6, CurrentMP = 6,
            };
            var sister = Monster(-1, Clothurde, 8000);
            var wheel = Monster(-2, Wheel, 5);
            wheel.Conducta = (Behaviour, 1);
            var fight = new FightInstance(2050, Arena);
            fight.AddPlayer(who);
            fight.AddMonster(sister);
            fight.AddMonster(wheel);
            (who.CellId, sister.CellId, wheel.CellId) = (player, norde, 185);
            fight.StartFight();
            sister.Buffs.PonerEstado(Invulnerable);
            await FightHandler.LanzarLaConductaAsync(null, fight, wheel);
            return (fight, who, wheel, sister);
        }

        private static Task TurnAsync(FightInstance fight, Fighter wheel, string trigger)
            => FightHandler.DispararAsync(null, fight, wheel, trigger);

        /// <summary>«À 1 case en diagonale de votre personnage en respectant la priorité horaire» (picture 76).</summary>
        [Theory]
        [InlineData(new int[0], 292)]
        [InlineData(new[] { 292 }, 319)]
        [InlineData(new[] { 292, 319 }, 290)]
        [InlineData(new[] { 292, 319, 290 }, 263)]
        public async Task The_wheel_comes_to_the_players_corner_clockwise_from_the_right(int[] taken, int expected)
        {
            if (await FightAsync(player: 291, norde: 144) is not var (fight, _, wheel, _)) return;
            int id = -10;
            foreach (int cell in taken)
                fight.AddMonster(new Fighter { Id = id--, Name = "X", IsMonster = true, TeamId = 1, MaxHP = 10, CurrentHP = 10, CellId = cell });
            await TurnAsync(fight, wheel, "TB");
            Assert.Equal(expected, wheel.CellId);
        }

        [Fact]
        public async Task The_wheel_pulls_a_Norde_on_its_lines_and_bares_her_when_its_turn_ends()
        {
            // From 292 the line up and to the left runs over 180: she slides down to the wheel.
            if (await FightAsync(player: 291, norde: 144) is not var (fight, player, wheel, sister)) return;
            var (x, y) = MapGeometry.CellToPoint(292);
            sister.CellId = MapGeometry.PointToCell(x - 4, y);
            Assert.True(MapManager.IsCellWalkable(Arena, sister.CellId));
            await TurnAsync(fight, wheel, "TB");
            Assert.Equal(292, wheel.CellId);
            Assert.Equal(1, MapGeometry.Distance(wheel.CellId, sister.CellId));
            Assert.True(SpellStates.IsInvulnerable(sister));
            await TurnAsync(fight, wheel, "TE");
            Assert.False(SpellStates.IsInvulnerable(sister));
            Assert.True(player.Buffs.TieneEstado(Thread));
        }
    }
}
