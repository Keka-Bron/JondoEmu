using System.Collections.Generic;
using System.Linq;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// The order a fight starts with is the one played, whatever the initiatives do after. It was
    /// rebuilt by the initiatives of the moment on every summon or death: in a dream, where the
    /// dreamer's sheet is brought to his level, the first monster slid from place 0 to 3 keeping
    /// its turn and the three before it -- the Osamodas among them -- lost theirs in round one.
    /// </summary>
    public class FrozenTurnOrderTests
    {
        private static FightInstance Fight(out Fighter player, out Fighter first)
        {
            var fight = new FightInstance(1, 1);
            player = new Fighter { Id = 100, MaxHP = 500, CurrentHP = 500, Initiative = 500 };
            fight.AddPlayer(player);
            first = new Fighter { Id = -1, IsMonster = true, MaxHP = 100, CurrentHP = 100, Initiative = 900 };
            fight.AddMonster(first);
            fight.AddMonster(new Fighter { Id = -2, IsMonster = true, MaxHP = 100, CurrentHP = 100, Initiative = 300 });
            fight.StartFight();
            return fight;
        }

        [Fact]
        public void An_initiative_raised_after_the_start_moves_nobody()
        {
            var fight = Fight(out var player, out var first);
            Assert.Same(first, fight.CurrentFighter);
            var before = fight.TurnOrder.ConvertAll(f => f.Id);

            // The player's initiative grows past the first monster's, then a summon comes in.
            player.Initiative = 2000;
            fight.Invocar(new Fighter { Id = -9, MaxHP = 50, CurrentHP = 50, JuegaTurno = true }, first);

            Assert.Same(first, fight.CurrentFighter);
            Assert.Equal(0, fight.CurrentTurnIndex);
            Assert.Equal(before[0], fight.TurnOrder[0].Id);
            Assert.True(fight.TurnOrder.IndexOf(player) > 0, "the player kept his place behind the first monster");
        }

        [Fact]
        public void Before_the_start_the_initiatives_still_decide()
        {
            var fight = new FightInstance(1, 1);
            var player = new Fighter { Id = 100, MaxHP = 500, CurrentHP = 500, Initiative = 500 };
            fight.AddPlayer(player);
            fight.AddMonster(new Fighter { Id = -1, IsMonster = true, MaxHP = 100, CurrentHP = 100, Initiative = 900 });
            player.Initiative = 2000;
            fight.UpdateTurnOrder();
            Assert.Same(player, fight.TurnOrder[0]);
        }

        // ─── A death moves nobody ───

        /// <summary>Sides of so many, all of them with turns; the players open when <paramref name="playersFirst"/>.</summary>
        private static FightInstance Sides(int players, int monsters, bool playersFirst)
        {
            var fight = new FightInstance(1, 1);
            for (int i = 1; i <= players; i++)
                fight.AddPlayer(new Fighter { Id = i, MaxHP = 500, CurrentHP = 500, Initiative = (playersFirst ? 2000 : 1000) - i });
            for (int i = 1; i <= monsters; i++)
                fight.AddMonster(new Fighter { Id = -i, IsMonster = true, MaxHP = 100, CurrentHP = 100, Initiative = 1500 - i });
            fight.StartFight();
            return fight;
        }

        private static void Falls(FightInstance fight, params Fighter[] dead)
        {
            foreach (var one in dead) one.CurrentHP = 0;
            fight.RebuildTurnOrderOnFighterDeath();
        }

        /// <summary>Whoever plays from here to the end of the next round.</summary>
        private static List<long> Plays(FightInstance fight)
        {
            var played = new List<long>();
            int last = fight.RoundNumber + 1;
            for (int turns = 0; turns < 40; turns++)
            {
                if (fight.NextTurn() is not { } next || fight.RoundNumber > last) break;
                played.Add(next.Id);
            }
            return played;
        }

        /// <summary>
        /// Whoever falls, and in whoever's turn, the others keep their places: nobody plays twice in a round or
        /// loses his turn. The sides were interleaved again with the ones left, so with a1 b1 a2 b2 b3 on the
        /// order, b1 falling in b2's turn made a2 play again, and a1 falling in b1's cost a2 his.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void A_death_moves_nobody(bool playersFirst)
        {
            for (int players = 1; players <= 4; players++)
            for (int monsters = 1; monsters <= 4; monsters++)
            {
                int all = players + monsters;
                for (int playing = 0; playing < all; playing++)
                for (int one = 0; one < all; one++)
                for (int other = one; other < all; other++)
                {
                    var fight = Sides(players, monsters, playersFirst);
                    var order = fight.TurnOrder.ToList();
                    for (int i = 0; i < playing; i++) fight.NextTurn();
                    Assert.Same(order[playing], fight.CurrentFighter);
                    var fall = new[] { order[one], order[other] }.Distinct().ToArray();
                    var left = order.Except(fall).ToList();
                    if (!left.Any(f => f.TeamId == 0) || !left.Any(f => f.TeamId == 1)) continue;

                    Falls(fight, fall);
                    var wanted = order.Skip(playing + 1).Concat(order).Where(left.Contains).Select(f => f.Id).ToList();
                    Assert.True(wanted.SequenceEqual(Plays(fight)),
                        $"{players}v{monsters}: {string.Join(",", fall.Select(f => f.Id))} falls in the turn of {order[playing].Id}; the order was {string.Join(" ", order.Select(f => f.Id))}");
                }
            }
        }

        /// <summary>One who summons falls with his summon: both leave the round, and the rest play on as they were.</summary>
        [Fact]
        public void A_summoner_falls_with_his_summon_and_the_rest_play_on()
        {
            var fight = Sides(3, 3, playersFirst: true);
            var summoner = fight.TurnOrder[0];
            var summon = new Fighter { Id = -9, MaxHP = 50, CurrentHP = 50, JuegaTurno = true };
            fight.Invocar(summon, summoner);
            Assert.Equal(new long[] { 1, -9, -1, 2, -2, 3, -3 }, fight.TurnOrder.Select(f => f.Id));

            while (fight.CurrentFighter!.Id != -1) fight.NextTurn();
            Falls(fight, summoner, summon);
            Assert.Equal(new long[] { 2, -2, 3, -3, -1, 2, -2, 3, -3 }, Plays(fight));
        }

        /// <summary>
        /// The turn list names a fallen monster in its place, marked, and not a fallen summon; the one sent for the
        /// death itself leaves him out, as the real server's does.
        /// </summary>
        [Fact]
        public void The_list_marks_the_fallen_in_their_place()
        {
            var fight = Sides(2, 3, playersFirst: true);
            var summon = new Fighter { Id = -9, MaxHP = 50, CurrentHP = 50, JuegaTurno = true };
            fight.Invocar(summon, fight.TurnOrder[0]);
            string Told(bool justFallen) => string.Join(" ", FightHandler.FightTimeline(fight, justFallen).Turns
                .Select(turn => ((FightTurnEntityCaseWithFlag)turn).Value).Select(one => one.EntityId + (one.UndefinedFlags ? "*" : "")));
            Falls(fight, summon, fight.TurnOrder.First(f => f.Id == -1));
            Assert.Equal("1 2 -2 -3", Told(justFallen: true));
            Assert.Equal("1 -1* 2 -2 -3", Told(justFallen: false));
            fight.FallenTold.Add(-1);
            Falls(fight, fight.TurnOrder.First(f => f.Id == -3));
            Assert.Equal("1 -1* 2 -2", Told(justFallen: true));
        }

        /// <summary>A summon that falls in its own turn leaves the turn to the one behind it.</summary>
        [Fact]
        public void A_summon_that_falls_in_its_own_turn_costs_nobody_his()
        {
            var fight = Sides(2, 2, playersFirst: true);
            var summon = new Fighter { Id = -9, MaxHP = 50, CurrentHP = 50, JuegaTurno = true };
            fight.Invocar(summon, fight.TurnOrder[0]);
            fight.NextTurn();
            Assert.Same(summon, fight.CurrentFighter);
            Falls(fight, summon);
            Assert.Equal(new long[] { -1, 2, -2, 1, -1, 2, -2 }, Plays(fight));
        }

        /// <summary>Somebody summoned after a death goes in behind his summoner and moves nobody else either.</summary>
        [Fact]
        public void A_summon_after_a_death_moves_nobody()
        {
            var fight = Sides(2, 3, playersFirst: true);
            while (fight.CurrentFighter!.Id != -2) fight.NextTurn();
            Falls(fight, fight.TurnOrder.First(f => f.Id == -1));
            fight.Invocar(new Fighter { Id = -9, MaxHP = 50, CurrentHP = 50, JuegaTurno = true }, fight.TurnOrder.First(f => f.Id == -2));
            Assert.Equal(new long[] { -9, -3, 1, 2, -2, -9, -3 }, Plays(fight));
        }
    }
}
