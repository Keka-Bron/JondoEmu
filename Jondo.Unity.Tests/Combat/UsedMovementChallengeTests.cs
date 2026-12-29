using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The challenges on movement points, by the client's own criteria: Zombi "TM=1", one MP used;
    /// Nómada "TM=m&TT=0", all of them used and none lost to a tackle; Estatua "Tm<1", no cell away
    /// from where the turn began. What is used is what was walked, whatever is left at the end.
    /// </summary>
    [Collection("MapManager")]
    public sealed class UsedMovementChallengeTests
    {
        private const int Vigour = 13340;   // «Force de l'âge»: a blow and +1 MP for the Enutrof

        /// <summary>The challenges' table, read once: without it no challenge is judged and every case would pass.</summary>
        private static void Load()
        {
            if (Challenges.Get(ChallengeWatcher.Zombi)?.Kind != ChallengeWatcher.Zombi)
            {
                Challenges.Initialize();
                Challenges.OnlyOffer(ChallengeWatcher.Watched);
            }
            Assert.Equal(ChallengeWatcher.Zombi, Challenges.Get(ChallengeWatcher.Zombi)?.Kind);
        }

        private static (FightInstance Fight, Fighter Player) Board(int challenge, int movement)
        {
            var fight = new FightInstance(990_019_400 + challenge, 191105026);
            var player = new Fighter
            {
                Id = 990_019_401, Name = "Test", Breed = 3, Level = 200, MaxHP = 4000, CurrentHP = 4000,
                MaxAP = 12, CurrentAP = 12, MaxMP = movement, CurrentMP = movement, Initiative = 900,
            };
            var foe = new Fighter { Id = -1, IsMonster = true, MonsterId = 494, TeamId = 1, Level = 50, MaxHP = 4000, CurrentHP = 4000 };
            fight.AddPlayer(player);
            fight.AddMonster(foe);
            (player.CellId, foe.CellId) = (300, 100);
            fight.ChallengesFixed.Add((challenge, 50));
            fight.StartFight();
            Assert.Same(player, fight.CurrentFighter);
            ChallengeWatcher.TurnStarted(fight, player);
            return (fight, player);
        }

        private static int[] Way(int from, int steps)
        {
            var (x, y) = MapGeometry.CellToPoint(from);
            return Enumerable.Range(0, steps + 1).Select(n => MapGeometry.PointToCell(x + n, y)).ToArray();
        }

        [Theory]
        [InlineData(ChallengeWatcher.Zombi, 3, 1, true, false)]    // the report: walks 1, is given 1, ends with 3
        [InlineData(ChallengeWatcher.Zombi, 3, 1, false, false)]
        [InlineData(ChallengeWatcher.Zombi, 3, 2, true, true)]     // walks 2 and is given 1: two used, not one
        [InlineData(ChallengeWatcher.Zombi, 3, 0, false, true)]
        [InlineData(ChallengeWatcher.Estatua, 3, 0, true, false)]
        [InlineData(ChallengeWatcher.Estatua, 3, 1, true, true)]
        [InlineData(ChallengeWatcher.Nomada, 3, 3, false, false)]
        [InlineData(ChallengeWatcher.Nomada, 3, 3, true, true)]    // the one he was given is his to use as well
        [InlineData(ChallengeWatcher.Nomada, 3, 2, false, true)]
        public async Task What_counts_is_what_was_walked(int challenge, int movement, int steps, bool vigour, bool broken)
        {
            if (!SpellTable.IsLoaded) return;
            Load();
            var (fight, player) = Board(challenge, movement);
            if (steps > 0) await FightHandler.WalkPathAsync(fight, player, Way(player.CellId, steps));
            if (vigour)
            {
                await FightHandler.AplicarEfectosAsync(null, fight, player, Vigour, 3, player, EffectEngine.AlLanzar, player.CellId);
                Assert.Equal(movement - steps + 1, player.CurrentMP);
            }

            await ChallengeWatcher.TurnEndedAsync(fight, player);

            Assert.Equal(broken, fight.ChallengesBroken.Contains(challenge));
        }

        /// <summary>«La huida parcial hace que el reto fracase»: out of MP, but some went to the tackle.</summary>
        [Fact]
        public async Task The_nomad_fails_on_a_tackle()
        {
            if (!SpellTable.IsLoaded) return;
            Load();
            var (fight, player) = Board(ChallengeWatcher.Nomada, 3);
            var foe = fight.Rojo.Single();
            foe.CellId = MapGeometry.GetNeighbors(player.CellId).First(c => c != Way(player.CellId, 1)[1]);
            await FightHandler.WalkPathAsync(fight, player, Way(player.CellId, 3));
            Assert.Equal(0, player.CurrentMP);
            Assert.True(fight.TurnTackles > 0);

            await ChallengeWatcher.TurnEndedAsync(fight, player);

            Assert.Contains(ChallengeWatcher.Nomada, fight.ChallengesBroken);
        }
    }
}
