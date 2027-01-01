using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// How a fight ends: asked for with a jxh and shown once the client has answered it, as every
    /// fight end of the captures does.
    /// </summary>
    public class FightEndTests
    {
        private const long Player = 8_950_000_101;

        [Fact]
        public void Exact_totals_and_personal_spoils_only_appear_on_the_recipients_own_row()
        {
            var fight = new FightInstance(8_950_118, 1);
            fight.AddPlayer(new Fighter { Id = Player, Level = 18, CurrentHP = 10, MaxHP = 10 });
            fight.AddPlayer(new Fighter { Id = Player + 1, Level = 24, CurrentHP = 10, MaxHP = 10 });
            var spoils = new FightProtocol.Spoils { Kamas = 333 };
            long xp = ExperienceTable.LevelFloor(19) + 77;
            var other = GameSession.SinSocket();
            other.State.CharacterId = Player + 1;
            other.State.Experience = 987654;
            using var context = SessionContext.Push(other);
            var personal = FightHandler.EndScreenOf(fight, true, new(Player, 19, xp, 100, spoils, null));
            var mine = Assert.Single(personal, row => row.Fighter == Player);
            Assert.Equal((19, xp, 100L), (mine.Level, mine.Xp, mine.XpGained));
            Assert.Same(spoils, mine.Spoils);
            Assert.Null(Assert.Single(personal, row => row.Fighter == Player + 1).Spoils);

            var spectator = FightHandler.EndScreenOf(fight, true);
            Assert.All(spectator, row =>
            {
                Assert.Equal(ExperienceTable.LevelFloor(row.Fighter == Player ? 18 : 24), row.Xp);
                Assert.Null(row.Spoils);
                Assert.Equal(0, row.XpGained);
            });
        }

        [Fact]
        public void A_survival_fight_waits_for_the_protected_ally_at_the_required_round()
        {
            var fight = new FightInstance(8_950_102, 1, 1)
            {
                ProtectedAlly = 6308,
                SurviveUntilRound = 10,
            };
            var player = new Fighter { Id = Player, MaxHP = 1000, CurrentHP = 1000, Initiative = 30 };
            var protectedAlly = new Fighter
            {
                Id = -1, MonsterId = 6308, IsMonster = true, MaxHP = 500, CurrentHP = 500, Initiative = 20,
            };
            var opponent = new Fighter
            {
                Id = -2, MonsterId = 6503, IsMonster = true, MaxHP = 500, CurrentHP = 500, Initiative = 10,
            };
            fight.AddPlayer(player);
            fight.AddPlayer(protectedAlly);
            fight.AddOpponent(opponent);
            fight.StartFight();

            for (int turn = 0; turn < 30 && fight.RoundNumber < 10; turn++)
            {
                Assert.False(fight.ProtectedAllyReachedSurvivalTurn());
                fight.NextTurn();
            }

            Assert.Equal(10, fight.RoundNumber);
            Assert.Same(player, fight.CurrentFighter);
            Assert.False(fight.ProtectedAllyReachedSurvivalTurn());
            fight.NextTurn();
            if (ReferenceEquals(opponent, fight.CurrentFighter))
            {
                Assert.False(fight.ProtectedAllyReachedSurvivalTurn());
                fight.NextTurn();
            }
            Assert.Equal(10, fight.RoundNumber);
            Assert.Same(protectedAlly, fight.CurrentFighter);
            Assert.True(fight.ProtectedAllyReachedSurvivalTurn());

            protectedAlly.CurrentHP = 0;
            Assert.False(fight.ProtectedAllyReachedSurvivalTurn());
        }

        /// <summary>A player against a JondoBot, in the JondoBot's turn.</summary>
        private static FightInstance AgainstABot(out Fighter human, out Fighter bot)
        {
            var fight = new FightInstance(8_950_101, 1, 1);
            human = new Fighter { Id = Player, MaxHP = 1000, CurrentHP = 1000, Level = 200, Initiative = 1 };
            bot = new Fighter
            {
                Id = KoliseoBots.FirstId, IsBot = true, MaxHP = KoliseoBots.Life, CurrentHP = KoliseoBots.Life,
                Level = KoliseoBots.Level, Initiative = 5000,
            };
            fight.AddPlayer(human);
            fight.AddOpponent(bot);
            fight.StartFight();
            return fight;
        }

        /// <summary>
        /// The Dopeul's defeat (Movimiento/submarino steamer-...-perder, frames 2474-2491): the
        /// monster's killing sequence, a jxh naming it, the client's jwz 6.5 s later -- the time
        /// its blows take to show -- and only then the kuf and the jyg. The end does not go out
        /// behind the blow: it waits for the jwz.
        /// </summary>
        [Fact]
        public async Task A_fight_lost_in_the_bots_turn_waits_for_the_client_to_play_it()
        {
            using var client = new Client();
            var fight = AgainstABot(out var human, out var bot);
            Assert.Same(bot, fight.CurrentFighter);
            human.CurrentHP = 0;

            Assert.True(await FightHandler.CheckFightOverAsync(null!, fight));

            client.AssertSinglePrompt();
            Assert.Equal(FightInstance.WaitsForTheJwz, fight.FinPendiente);
            Assert.Equal(FightState.Ongoing, fight.State);
        }

        /// <summary>
        /// The player had died and the ally who had to live kept the side standing; when the ally
        /// fell too, the side that "falls at once" had nobody left in it, and the fight waited
        /// for an end that never came. It ends the usual way: a jxh, then the client's jwz.
        /// </summary>
        [Fact]
        public async Task The_ally_who_had_to_live_falling_last_still_ends_the_fight()
        {
            using var client = new Client();
            var fight = AgainstABot(out var human, out _);
            var ally = new Fighter { Id = -1, IsMonster = true, MaxHP = 500, CurrentHP = 500, Level = 50 };
            fight.AddPlayer(ally);
            fight.AlliesMustLive = true;
            human.CurrentHP = 0;
            ally.CurrentHP = 0;
            fight.WonByEffect = FightInstance.Rojos;

            Assert.True(await FightHandler.EffectEndedTheFightAsync(null!, fight));

            client.AssertSinglePrompt();
            Assert.Equal(FightInstance.WaitsForTheJwz, fight.FinPendiente);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Defeat_sequence_sends_just_one_prompt_and_retains_the_closing_action(bool surrender)
        {
            using var client = new Client();
            var fight = AgainstABot(out var human, out _);
            int priorAction = fight.SiguienteAccion();
            if (surrender)
            {
                var active = (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                    .GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
                Assert.True(active.TryAdd(fight.FightId, fight));
                try
                {
                    client.Session.State.FightId = fight.FightId;
                    client.Session.State.IsInFight = true;
                    using var turn = await client.Session.EnterTurnAsync();
                    using var context = SessionContext.Push(client.Session);
                    await FightHandler.QuitAsync(client.Session);
                }
                finally { active.TryRemove(fight.FightId, out _); }
            }
            else
            {
                fight.WonByEffect = FightInstance.Rojos;
                Assert.True(await FightHandler.EffectEndedTheFightAsync(null!, fight));
            }

            Assert.False(human.IsAlive);
            Assert.Collection(client.Frames,
                f => Assert.Equal(new SequenceStartEvent(SequenceType.CharacterDeath), f.Content),
                f => Assert.Equal(new GameActionFightEvent(human.Id, FightProtocol.Died, new FightActionCaseDeath(new(human.Id))), f.Content),
                f => Assert.IsType<FightTurnListEvent>(f.Content),
                f => Assert.Equal(priorAction + 1, Assert.IsType<SequenceEndEvent>(f.Content).ActionId),
                f => Assert.IsType<FightIsTurnReadyEvent>(f.Content));
            Assert.All(client.Frames, f => Assert.Null(f.Uid));
            Assert.Equal(priorAction + 1, fight.FinPendiente);
            Assert.Equal(FightState.Ongoing, fight.State);
        }

        [Fact]
        public async Task A_fight_with_both_sides_standing_asks_nothing()
        {
            using var client = new Client();
            var fight = AgainstABot(out _, out _);

            Assert.False(await FightHandler.CheckFightOverAsync(null!, fight));

            Assert.Empty(client.Frames);
            Assert.Equal(0, fight.FinPendiente);
        }

        /// <summary>
        /// The harness's "kill" of a side's last fighter asks for the end like any other death: a
        /// rehearsal whose foes were all struck down stayed "Ongoing", and its characters could
        /// not leave it.
        /// </summary>
        [Fact]
        public async Task A_harness_kill_of_a_sides_last_fighter_ends_the_fight()
        {
            using var client = new Client();
            var fight = AgainstABot(out var human, out var bot);

            await FightHandler.TestKillAsync(null!, fight, bot, human);

            Assert.False(bot.IsAlive);
            Assert.True(await FightHandler.TestSettleAfterAKillAsync(GameSession.SinSocket(), fight));
            Assert.NotEqual(0, fight.FinPendiente);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Forced_win_finishes_the_requesting_side_including_remaining_waves(bool playerOnRed)
        {
            using var client = new Client();
            var fight = new FightInstance(8_950_102, 1, 1);
            var human = new Fighter { Id = Player, MaxHP = 100, CurrentHP = 100, Initiative = 100 };
            var foe = new Fighter { Id = -10, IsMonster = true, MaxHP = 100, CurrentHP = 100, Initiative = 1 };
            var summon = new Fighter { Id = -11, IsMonster = true, Invocador = -99, MaxHP = 100, CurrentHP = 100 };
            if (playerOnRed)
            {
                fight.AddPlayer(foe);
                fight.AddPlayer(summon);
                fight.AddOpponent(human);
            }
            else
            {
                fight.AddPlayer(human);
                fight.AddOpponent(foe);
                fight.AddOpponent(summon);
            }
            fight.TimedWaves.Add(new FightInstance.TimedWave(1, [(31, 1)]));
            fight.StartFight();
            fight.TurnTimerCts = new CancellationTokenSource();
            var turnTimer = fight.TurnTimerCts.Token;
            var active = ActiveFights();
            Assert.True(active.TryAdd(fight.FightId, fight));
            try
            {
                client.Session.State.FightId = fight.FightId;
                client.Session.State.IsInFight = true;
                var result = await FightHandler.ForceWinAsync(client.Session, null!);

                Assert.Equal(FightHandler.ForceWinResult.Started, result);
                Assert.True(human.IsAlive);
                Assert.False(foe.IsAlive);
                Assert.False(summon.IsAlive);
                Assert.True(fight.HaGanado(human.Id));
                Assert.True(turnTimer.IsCancellationRequested);
                Assert.Single(fight.TimedWaves);
                Assert.Equal(FightInstance.WaitsForTheJwz, fight.FinPendiente);
                Assert.Contains(client.Frames, f => f.Content is SequenceStartEvent);
                Assert.Contains(client.Frames, f => f.Content is FightIsTurnReadyEvent);
            }
            finally { active.TryRemove(fight.FightId, out _); }
        }

        [Fact]
        public async Task Forced_win_rejects_missing_placement_and_already_ending_fights()
        {
            using var client = new Client();
            Assert.Equal(FightHandler.ForceWinResult.NoFight, await FightHandler.ForceWinAsync(client.Session, null!));

            var fight = new FightInstance(8_950_103, 1, 1);
            var human = new Fighter { Id = Player, MaxHP = 100, CurrentHP = 100 };
            var foe = new Fighter { Id = -10, IsMonster = true, MaxHP = 100, CurrentHP = 100 };
            fight.AddPlayer(human);
            fight.AddOpponent(foe);
            var active = ActiveFights();
            Assert.True(active.TryAdd(fight.FightId, fight));
            try
            {
                client.Session.State.FightId = fight.FightId;
                client.Session.State.IsInFight = true;
                Assert.Equal(FightHandler.ForceWinResult.NotOngoing, await FightHandler.ForceWinAsync(client.Session, null!));
                fight.StartFight();
                fight.FinPendiente = FightInstance.WaitsForTheJwz;
                Assert.Equal(FightHandler.ForceWinResult.AlreadyEnding, await FightHandler.ForceWinAsync(client.Session, null!));
                fight.FinPendiente = 0;
                human.CurrentHP = 0;
                Assert.Equal(FightHandler.ForceWinResult.NoLivingAlly, await FightHandler.ForceWinAsync(client.Session, null!));
                Assert.True(foe.IsAlive);
                Assert.Empty(client.Frames);
            }
            finally { active.TryRemove(fight.FightId, out _); }
        }

        [Fact]
        public async Task Forced_win_rechecks_the_fight_after_waiting_for_its_lock()
        {
            using var client = new Client();
            var fight = AgainstABot(out _, out var foe);
            var active = ActiveFights();
            Assert.True(active.TryAdd(fight.FightId, fight));
            client.Session.State.FightId = fight.FightId;
            client.Session.State.IsInFight = true;
            await fight.Turno.WaitAsync();
            try
            {
                var pending = FightHandler.ForceWinAsync(client.Session, null!);
                Assert.False(pending.IsCompleted);
                Assert.True(active.TryRemove(fight.FightId, out _));
                fight.Turno.Release();
                Assert.Equal(FightHandler.ForceWinResult.NoFight, await pending);
                Assert.True(foe.IsAlive);
            }
            finally
            {
                if (fight.Turno.CurrentCount == 0) fight.Turno.Release();
                active.TryRemove(fight.FightId, out _);
            }
        }

        private static ConcurrentDictionary<long, FightInstance> ActiveFights()
            => (ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;

        /// <summary>
        /// A bot that lands the last blow goes on with its turn a second later, and nothing it sends
        /// shows the ending while a person's client is still playing that blow.
        /// </summary>
        [Fact]
        public async Task A_bots_next_requests_leave_the_ending_to_the_persons_client()
        {
            using var person = new Client();
            using var bot = new Client(Player + 10);
            var simulated = (ConcurrentDictionary<long, int>)typeof(Jondo.Unity.Server.Bots.SimulatedPlayers)
                .GetField("_accounts", BindingFlags.Static | BindingFlags.NonPublic)!.GetValue(null)!;
            var fight = new FightInstance(8_950_104, 1, 1);
            var foe = new Fighter { Id = -10, IsMonster = true, MaxHP = 100, CurrentHP = 0 };
            fight.AddPlayer(new Fighter { Id = Player, MaxHP = 100, CurrentHP = 100 });
            fight.AddPlayer(new Fighter { Id = Player + 10, MaxHP = 100, CurrentHP = 100 });
            fight.AddOpponent(foe);
            fight.StartFight();
            fight.FinPendiente = 7;
            var active = ActiveFights();
            Assert.True(simulated.TryAdd(bot.Session.AccountId, 1));
            Assert.True(active.TryAdd(fight.FightId, fight));
            try
            {
                foreach (var session in new[] { person.Session, bot.Session })
                {
                    session.State.FightId = fight.FightId;
                    session.State.IsInFight = true;
                }

                await FightHandler.HandleCombatConfirmationAsync(bot.Session, new GameActionAcknowledgementRequest(true, 7));
                await FightHandler.HandleCombatConfirmationAsync(bot.Session, new FightTurnReadyRequest(true));
                await FightHandler.HandleLiveRequestAsync(bot.Session, new FightTurnFinishRequest(false), -1);
                // A Playerbot goes on casting or walking (its AI turn, or its summon's) right after
                // its killing blow: neither ends the fight under the person's animation.
                Assert.True(GameEntryDispatch.IsAllowed(bot.Session, new GameActionFightCastRequest(300, 161)));
                await FightHandler.HandleLiveRequestAsync(bot.Session, new GameActionFightCastRequest(300, 161), -1);
                await FightHandler.HandleLiveRequestAsync(bot.Session, new GameActionFightCastOnTargetRequest(Player, 161), -1);
                await FightHandler.HandleMovementAsync(bot.Session, new MapMovementRequest(1, [300, 301], false));
                Assert.Equal(7, fight.FinPendiente);
                Assert.DoesNotContain(person.Frames, frame => frame.Content is FightEndEvent);
                Assert.Equal(FightState.Ongoing, fight.State);

                // With nobody on a real client left in it, the bot's own answer shows it.
                person.Session.State.FightId = 0;
                Assert.False(FightHandler.HasRealClientIn(fight));
                person.Session.State.FightId = fight.FightId;
                Assert.True(FightHandler.HasRealClientIn(fight));
            }
            finally
            {
                active.TryRemove(fight.FightId, out _);
                simulated.TryRemove(bot.Session.AccountId, out _);
            }
        }

        private sealed class Client : IDisposable
        {
            internal List<GameFrame> Frames { get; } = [];
            internal GameSession Session { get; }

            internal Client(long character = Player)
            {
                Session = new(new CombatRecordingCodec(Frames.Add), CombatRecordingCodec.RequireTypedPacketAsync);
                Session.BindAccount(character + 1, 1);
                Session.State.CharacterId = character;
                Session.State.MapId = 1;
                Session.EnterWorld();
                Assert.True(SessionRegistry.Register(Session));
            }

            internal void AssertSinglePrompt()
            {
                var frame = Assert.Single(Frames);
                Assert.IsType<FightIsTurnReadyEvent>(frame.Content);
                Assert.Null(frame.Uid);
            }

            public void Dispose() => SessionRegistry.Unregister(Session);
        }
    }
}
