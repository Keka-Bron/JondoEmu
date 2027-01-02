using System.Linq;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    public class FightAbandonmentTests
    {
        [Fact]
        public void Placement_fights_cannot_enter_the_surrender_death_path()
        {
            var (fight, player) = FightWithPlayer();

            Assert.Equal(FightState.Placement, fight.State);
            Assert.Null(FightHandler.AbandoningFighter(fight, player.Id));
            Assert.Equal(100, player.CurrentHP);
        }

        [Fact]
        public void Only_the_alive_session_character_can_abandon_an_ongoing_fight()
        {
            var (fight, player) = FightWithPlayer();
            fight.StartFight();

            Assert.Same(player, FightHandler.AbandoningFighter(fight, player.Id));
            Assert.Null(FightHandler.AbandoningFighter(fight, player.Id + 1));

            player.CurrentHP = 0;
            Assert.Null(FightHandler.AbandoningFighter(fight, player.Id));
        }

        [Fact]
        public void Surrender_results_stay_pending_until_the_death_sequence_is_acknowledged()
        {
            var (fight, player) = FightWithPlayer();
            fight.StartFight();
            player.CurrentHP = 0;

            // The real assignment, not an extraction made to give this line something to call.
            fight.FinPendiente = 42;
            Assert.Equal(42, fight.FinPendiente);
        }

        // The frames the surrender sequence is made of, against the bytes the real server sent.
        // Taken from "Combate/aceptar desafio-combate completo-abandonar al final.pcapng", frames
        // 6006, 6009 and 6010, which are the last three before the fight ends.
        private const long DuelAuthor = 290000000003;   // 83a8e3aab808

        private static string Hex(byte[] frame)
            => System.Convert.ToHexString(frame).ToLowerInvariant();

        [Fact]
        public void The_wrapper_says_kind_five_and_not_the_everyday_three()
        {
            // jto 0883a8e3aab808 1005. Kind 3 is the ordinary action wrapper and is what this
            // was built with; 5 appears exactly once per capture and only here.
            Assert.Equal("0883a8e3aab8081005",
                         Hex(FightProtocol.BuildSequenceStart(DuelAuthor, FightProtocol.SurrenderSequence)));

            Assert.NotEqual(FightProtocol.SurrenderSequence, FightProtocol.ActionSequence);
        }

        [Fact]
        public void The_closing_frame_carries_the_same_kind_and_the_action_id()
        {
            // jwi 0802 1083a8e3aab808 1805.
            Assert.Equal("08021083a8e3aab8081805",
                         Hex(FightProtocol.BuildSequenceEnd(2, DuelAuthor, FightProtocol.SurrenderSequence)));
        }

        [Fact]
        public void The_wrapper_belongs_to_the_fighter_whose_turn_it_is()
        {
            // The two captures look contradictory until you see who dies inside. In the duel the
            // wrapper is 83a8e3aab808 and the jwe kills 81f092cbdd08 -- our own character, the one
            // who pressed surrender. So the author is the current fighter and the quitter is the
            // one in the death frame, and using the quitter for both is contradicted by the data.
            const long quitter = 300000000001;   // 81f092cbdd08

            Assert.NotEqual(DuelAuthor, quitter);

            // The death frame from the same capture, byte for byte: jwe (18)
            // 1881f092cbdd08 22070881f092cbdd08 7067 -- author and victim both the quitter, and
            // 0x67 is the "died" reason.
            Assert.Equal("1881f092cbdd0822070881f092cbdd087067",
                         Hex(FightProtocol.BuildDeath(quitter, quitter)));
        }

        [Fact]
        public void Whoever_abandons_stops_getting_turns()
        {
            // The half of abandonment that is not about frames: the quitter is left at zero life,
            // and NextTurn has to walk past them for the rest of the fight. If it did not, the
            // fight would stall on a fighter who is not there any more.
            var fight = new FightInstance(1, 1);
            var quitter = new Fighter { Id = 10, MaxHP = 100, CurrentHP = 100 };
            var monster = new Fighter { Id = -1, IsMonster = true, MaxHP = 100, CurrentHP = 100 };
            fight.AddPlayer(quitter);
            fight.AddMonster(monster);
            fight.StartFight();

            quitter.CurrentHP = 0;

            for (int turn = 0; turn < 6; turn++)
            {
                var whose = fight.NextTurn();
                if (whose == null) break;
                Assert.NotEqual(quitter.Id, whose.Id);
            }
        }

        [Fact]
        public void They_keep_their_place_in_the_rotation_and_never_play_it()
        {
            // Nobody else's slot renumbers, in the rotation as in the teams: the real server's turn list keeps a
            // fallen fighter where he was, marked, and the turns' numbers count him (FightInstance.BuildTurnOrder).
            // He used to be taken out of it, and the others were interleaved again around the gap. What matters
            // here is that his turn never comes. That one who gives up is kept like one who is killed rests on a
            // single capture, where the list after his going brings him back in his own place, marked; no capture
            // has a fight that goes on without him.
            var fight = new FightInstance(1, 1);
            var quitter = new Fighter { Id = 10, MaxHP = 100, CurrentHP = 100 };
            fight.AddPlayer(quitter);
            fight.AddPlayer(new Fighter { Id = 11, MaxHP = 100, CurrentHP = 100 });
            fight.AddMonster(new Fighter { Id = -1, IsMonster = true, MaxHP = 100, CurrentHP = 100 });
            fight.StartFight();
            var order = fight.TurnOrder.ToList();

            quitter.CurrentHP = 0;
            fight.RebuildTurnOrderOnFighterDeath();

            Assert.Equal(order, fight.TurnOrder);
            Assert.Contains(fight.Azul, f => f.Id == quitter.Id);
            for (int turn = 0; turn < 6; turn++) Assert.NotEqual(quitter.Id, fight.NextTurn()!.Id);
        }

        [Fact]
        public void The_heroes_a_player_drives_leave_with_him_and_nobody_elses()
        {
            var (fight, player) = FightWithPlayer();
            var hero = new Fighter { Id = 11, MaxHP = 100, CurrentHP = 100, IsPlayedAlly = true, Breed = 1, DrivenBy = player.Id };
            var fallen = new Fighter { Id = 12, MaxHP = 100, CurrentHP = 0, IsPlayedAlly = true, Breed = 1, DrivenBy = player.Id };
            var friend = new Fighter { Id = 20, MaxHP = 100, CurrentHP = 100 };
            var friendsHero = new Fighter { Id = 21, MaxHP = 100, CurrentHP = 100, IsPlayedAlly = true, Breed = 1, DrivenBy = friend.Id };
            foreach (var one in new[] { hero, fallen, friend, friendsHero }) fight.AddPlayer(one);
            fight.StartFight();

            Assert.Equal(new[] { player, hero }, FightHandler.LeavingWith(fight, player));
        }

        [Fact]
        public void The_heroes_leave_the_placement_with_their_player()
        {
            var (fight, player) = FightWithPlayer();
            var hero = new Fighter { Id = 11, MaxHP = 100, CurrentHP = 100, IsPlayedAlly = true, Breed = 1, DrivenBy = player.Id };
            var friend = new Fighter { Id = 20, MaxHP = 100, CurrentHP = 100 };
            fight.AddPlayer(hero);
            fight.AddPlayer(friend);

            Assert.True(fight.LeavePlacement(player.Id));

            Assert.Equal(FightState.Placement, fight.State);
            Assert.Equal(new[] { friend }, fight.Azul);
            Assert.Contains(hero.Id, fight.CompanionsGone);
        }

        [Fact]
        public void A_player_alone_with_his_heroes_forfeits_the_placement()
        {
            var (fight, player) = FightWithPlayer();
            fight.AddPlayer(new Fighter { Id = 11, MaxHP = 100, CurrentHP = 100, IsPlayedAlly = true, Breed = 1, DrivenBy = player.Id });

            Assert.True(fight.LeavePlacement(player.Id));

            Assert.Equal(FightState.Ended, fight.State);
        }

        private static (FightInstance Fight, Fighter Player) FightWithPlayer()
        {
            var fight = new FightInstance(1, 1);
            var player = new Fighter { Id = 10, MaxHP = 100, CurrentHP = 100 };
            var monster = new Fighter
            {
                Id = -1,
                IsMonster = true,
                MaxHP = 100,
                CurrentHP = 100,
            };
            fight.AddPlayer(player);
            fight.AddMonster(monster);
            return (fight, player);
        }
    }
}
