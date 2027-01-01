using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Maps;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The turn a character is given, as the jzc tells his client: on a server not started for the
    /// test harness it is the character's own allowance, never under the real game's 40 s, and the
    /// turn clock is armed with the same.
    /// </summary>
    public class TurnClockWireTests
    {
        // These characters and their fight must not share another test's registry keys.
        private const long Hero = 54_000_009_301, Foe = 54_000_009_302;

        // Level 200, 7 AP and 3 MP against monsters: 15 + 7 + 3 + 10 + 15 seconds.
        private const int OrdinaryTurn = 500;

        [Fact]
        public async Task A_characters_turn_goes_out_at_the_servers_own_clock()
        {
            var fight = new FightInstance(Hero, 1);
            var hero = new Fighter { Id = Hero, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 7, CurrentAP = 7, MaxMP = 3, CurrentMP = 3 };
            var foe = new Fighter { Id = Foe, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 7, CurrentAP = 7, MaxMP = 3, CurrentMP = 3 };
            fight.AddPlayer(hero); fight.AddOpponent(foe);
            var (x, y) = MapGeometry.CellToPoint(300);
            hero.CellId = 300;
            foe.CellId = MapGeometry.PointToCell(x + 6, y);
            fight.StartFight();
            Assert.Equal(Hero, fight.CurrentFighter?.Id);

            var active = (System.Collections.Concurrent.ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            Assert.True(active.TryAdd(fight.FightId, fight));
            await using var wire = await PortalTests.Wire.Open(Hero);
            try
            {
                wire.Session.State.IsInFight = true;
                wire.Session.State.FightId = fight.FightId;
                await FightHandler.ConfirmAsync(wire.Session, fight);

                // The test run is a server not started for the harness unless JONDO_TEST_KEY is
                // set around it; either way the jzc carries what TurnDeciseconds decides.
                int expected = ControlApi.TestKey.Length > 0 ? FightHandler.HarnessTurnDeciseconds : OrdinaryTurn;
                var jzc = (await wire.Drain()).Where(f => f.Op == Op.Jzc).Select(f => ProtoMessage.Parse(f.Payload)).First();
                Assert.Equal(Hero, jzc.Fields.Single(f => f.FieldNumber == 1).VarIntValue);
                Assert.Equal(expected, jzc.Fields.Single(f => f.FieldNumber == 2).VarIntValue);
                Assert.Equal(expected, fight.LastAnnouncedTurn.Deciseconds);
                Assert.NotNull(fight.TurnTimerCts);
            }
            finally
            {
                active.TryRemove(fight.FightId, out _);
                fight.CancelTurnTimer();
            }
        }

        private const long Leaver = 54_000_009_303, Monster = 54_000_009_304, Stranger = 54_000_009_305;

        /// <summary>
        /// A client closed in the middle of its character's turn: the harness hour that turn was
        /// given no longer waits for it, the turn is cut to an ordinary one, and only his.
        /// </summary>
        /// <remarks>Back in the character list his state no longer says that he is in a fight (PrepareReturnToSelection).</remarks>
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task A_turn_whose_client_left_is_cut_to_an_ordinary_one(bool controlsHero, bool backInTheList)
        {
            var fight = new FightInstance(Leaver, 1);
            var hero = new Fighter { Id = Leaver, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 7, CurrentAP = 7, MaxMP = 3, CurrentMP = 3 };
            var foe = new Fighter { Id = Monster, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200, MaxAP = 7, CurrentAP = 7, MaxMP = 3, CurrentMP = 3 };
            if (controlsHero)
            {
                hero.Id = Leaver + 100;
                hero.IsPlayedAlly = true;
                hero.DrivenBy = Leaver;
                hero.Initiative = 1000;
                fight.AddPlayer(new Fighter { Id = Leaver, Breed = 8, MaxHP = 4000, CurrentHP = 4000, Level = 200 });
            }
            fight.AddPlayer(hero); fight.AddOpponent(foe);
            var (x, y) = MapGeometry.CellToPoint(300);
            hero.CellId = 300;
            foe.CellId = MapGeometry.PointToCell(x + 6, y);
            fight.StartFight();

            var active = (System.Collections.Concurrent.ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            Assert.True(active.TryAdd(fight.FightId, fight));
            await using var wire = await PortalTests.Wire.Open(Leaver);
            await using var other = await PortalTests.Wire.Open(Stranger);
            try
            {
                wire.Session.State.IsInFight = true;
                wire.Session.State.FightId = fight.FightId;
                using var context = SessionContext.Push(other.Session);
                await FightHandler.ConfirmAsync(wire.Session, fight);
                // The turn as a test server gives it.
                fight.LastAnnouncedTurn = fight.LastAnnouncedTurn with { Deciseconds = FightHandler.HarnessTurnDeciseconds };
                var clock = fight.TurnTimerCts;

                // Somebody else's client leaving changes nothing.
                await FightHandler.HisClientLeftAsync(other.Session);
                Assert.Equal(FightHandler.HarnessTurnDeciseconds, fight.LastAnnouncedTurn.Deciseconds);
                Assert.Same(clock, fight.TurnTimerCts);

                if (backInTheList) { wire.Session.State.IsInFight = false; wire.Session.State.FightId = 0; }
                await FightHandler.HisClientLeftAsync(wire.Session);
                Assert.Equal(hero.Id, fight.LastAnnouncedTurn.FighterId);
                Assert.Equal(OrdinaryTurn, fight.LastAnnouncedTurn.Deciseconds);
                Assert.NotNull(fight.TurnTimerCts);
                Assert.NotSame(clock, fight.TurnTimerCts);

                // And the clock passes it, wherever he is by then.
                int turn = fight.TurnNumber;
                await FightHandler.RunTurnClockAsync(wire.Session, fight, hero, 1).WaitAsync(System.TimeSpan.FromSeconds(30));
                Assert.NotEqual((turn, hero.Id), (fight.TurnNumber, fight.CurrentFighter?.Id ?? 0));
            }
            finally
            {
                active.TryRemove(fight.FightId, out _);
                fight.CancelTurnTimer();
            }
        }
    }
}
