using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.World.Fights;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Combat
{
    /// <summary>
    /// A player who loses the connection as his fight ends: only whoever was still connected, and his own
    /// heroes, were paid. He finds his share and his quest's progress when he comes back, once.
    /// </summary>
    public sealed class AbsentFighterTests : IDisposable
    {
        private const long Map = 188744199;
        private const int Quest = 1959, Step = 2629, Beaten = 13854, Beast = 5240;

        private readonly long _account = 8_962_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;
        private readonly long _player;
        private readonly long _fight = Random.Shared.Next(1_500_000_000, 1_600_000_000);

        public AbsentFighterTests()
        {
            if (!File.Exists(Paths.WorldDb)) return;
            if (MapManager.GetMapInfo(Map) == null) MapManager.Initialize();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            _player = DatabaseManager.CreateCharacter(_account, 1, "Ausente-" + Guid.NewGuid().ToString("N")[..6], 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, Map, 50, 0, 0, Array.Empty<(int, int)>());
        }

        public void Dispose()
        {
            if (_player == 0) return;
            RestingLife.Clear(_player);
            DatabaseManager.DeleteCharacter(_player, _account);
        }

        /// <summary>Another character of the account, beside him in the fight.</summary>
        private long Friend() => DatabaseManager.CreateCharacter(_account, 1, "Amigo-" + Guid.NewGuid().ToString("N")[..6], 8, 0, 1,
            new long[] { -1, -1, -1, -1, -1 }, Map, 50, 0, 0, Array.Empty<(int, int)>());

        private long ExperienceOf(long character)
        {
            var session = GameSession.SinSocket();
            session.BindAccount(_account, 1);
            using (SessionContext.Push(session)) Assert.True(CharacterSelectionHandler.LoadForCompanion(character));
            return session.State.Experience;
        }

        private FightInstance Won(int life = 60)
        {
            var fight = new FightInstance(_fight, Map) { RoleplayMapId = Map };
            fight.AddPlayer(new Fighter { Id = _player, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = life });
            fight.AddMonster(new Fighter
            {
                Id = -1, MonsterId = Beast, IsMonster = true,
                Level = 15, XpReward = 5_000, MaxHP = 30, CurrentHP = 0,
            });
            return fight;
        }

        /// <summary>His sheet as a new session reads it, once the end of his fight is settled if it is being so.</summary>
        private GameSession Back()
        {
            var session = GameSession.SinSocket();
            session.BindAccount(_account, 1);
            using (SessionContext.Push(session))
                Assert.True(CharacterLoads.Alone(_player, () => CharacterSelectionHandler.LoadWithoutClient(_player)));
            return session;
        }

        private int Items(GameSession session) => session.State.EquipmentItems.Values.Sum(item => item.Quantity);

        [Fact]
        public async Task Whoever_lost_the_connection_finds_his_share_when_he_comes_back_and_only_once()
        {
            if (_player == 0) return;
            DatabaseManager.SaveQuestProgress(_player, new DatabaseManager.QuestRow(Quest, Step, "13851,13852,13853", false));
            var before = Back();
            Assert.Null(SessionRegistry.FindByCharacter(_player));

            var fight = Won();
            await FightHandler.EndFightAsync(fight);

            var after = Back();
            Assert.True(after.State.Experience > before.State.Experience);
            Assert.True(after.State.Kamas > before.State.Kamas);
            Assert.True(Items(after) > Items(before));
            Assert.True(after.State.Quests!.ObjectiveDone(Beaten));
            Assert.Equal(Map, after.State.MapId);
            Assert.False(after.State.IsInFight);

            await FightHandler.EndFightAsync(fight);
            var again = Back();
            Assert.Equal((after.State.Experience, after.State.Kamas, Items(after)), (again.State.Experience, again.State.Kamas, Items(again)));
        }

        [Fact]
        public async Task Whoever_gave_the_fight_up_finds_nothing()
        {
            if (_player == 0) return;
            var before = Back();
            var fight = Won();
            fight.Gone.Add(_player);
            await FightHandler.EndFightAsync(fight);
            var after = Back();
            Assert.Equal((before.State.Experience, before.State.Kamas, Items(before)), (after.State.Experience, after.State.Kamas, Items(after)));
        }

        /// <summary>
        /// One of two cannot be taken: the other is paid, and neither is left held. Held for good, he could not
        /// come in again until the server started anew.
        /// </summary>
        [Fact]
        public async Task One_who_cannot_be_taken_leaves_nobody_held_nor_unpaid()
        {
            if (_player == 0) return;
            long friend = Friend();
            var remove = Server.Mods.ServerModHooks.Register<ICompanionSessionPolicy>(new Unreadable(friend));
            try
            {
                long before = ExperienceOf(_player), his = ExperienceOf(friend);
                var fight = Won();
                fight.AddPlayer(new Fighter { Id = friend, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = 60 });
                await FightHandler.EndFightAsync(fight);

                Assert.True(CharacterLoads.Alone(_player, () => true, wait: false));
                Assert.True(CharacterLoads.Alone(friend, () => true, wait: false));
                Assert.True(ExperienceOf(_player) > before);
                Assert.Equal(his, ExperienceOf(friend));
            }
            finally
            {
                remove();
                RestingLife.Clear(friend);
                DatabaseManager.DeleteCharacter(friend, _account);
            }
        }

        /// <summary>Two players, both gone by the end: side by side each has his share; against each other, in a challenge, neither has any.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Both_players_gone_find_what_they_would_have_had(bool againstEachOther)
        {
            if (_player == 0) return;
            long friend = Friend();
            try
            {
                long before = ExperienceOf(_player), his = ExperienceOf(friend);
                var fight = againstEachOther ? new FightInstance(_fight, Map) { RoleplayMapId = Map, Reglas = FightRules.Desafio } : Won();
                if (againstEachOther) fight.AddPlayer(new Fighter { Id = _player, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = 60 });
                var other = new Fighter { Id = friend, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = againstEachOther ? 0 : 60 };
                if (againstEachOther) fight.AddOpponent(other);
                else fight.AddPlayer(other);

                await FightHandler.EndFightAsync(fight);

                Assert.Equal(!againstEachOther, ExperienceOf(_player) > before);
                Assert.Equal(!againstEachOther, ExperienceOf(friend) > his);
                // A challenge costs nothing either: both are whole.
                if (againstEachOther) Assert.Equal((0, 0), (RestingLife.MissingAt(_player, DateTime.UtcNow), RestingLife.MissingAt(friend, DateTime.UtcNow)));
            }
            finally
            {
                RestingLife.Clear(friend);
                DatabaseManager.DeleteCharacter(friend, _account);
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, FightInstance> Active =
            (System.Collections.Concurrent.ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", BindingFlags.NonPublic | BindingFlags.Static)!.GetValue(null)!;

        /// <summary>A session of his whose client is gone: nobody finds it by his character.</summary>
        private GameSession Gone(long character, FightInstance fight)
        {
            var session = GameSession.SinSocket();
            session.BindAccount(_account, 1);
            using (SessionContext.Push(session)) Assert.True(CharacterSelectionHandler.LoadForCompanion(character));
            session.State.IsInFight = true;
            session.State.FightId = fight.FightId;
            session.State.RoleplayMapId = Map;
            return session;
        }

        private static async Task OverAsync(FightInstance fight)
        {
            for (int i = 0; i < 300 && Active.ContainsKey(fight.FightId); i++) await Task.Delay(100);
            Assert.False(Active.ContainsKey(fight.FightId), $"still open, {fight.State}, round {fight.RoundNumber}");
        }

        private static Fighter Person(long id, int cell) => new() { Id = id, Breed = 8, Level = 50, MaxHP = 100, CurrentHP = 100, CellId = cell };

        /// <summary>
        /// Everybody is gone before the fight begins. With a clock it opens when that runs out, and without one,
        /// a challenge, in a while; their turns run out, and as nobody comes back it ends as lost and is settled.
        /// It had no first turn, and stayed open until somebody came back.
        /// </summary>
        [Theory]
        [InlineData(false, false)]
        [InlineData(true, false)]
        [InlineData(false, true)]
        public async Task A_placement_everybody_is_gone_from_comes_to_its_end(bool challenge, bool tookAnother)
        {
            if (_player == 0) return;
            long friend = Friend();
            var fight = new FightInstance(_fight, Map) { RoleplayMapId = Map };
            if (challenge) fight.Reglas = FightRules.Desafio;
            try
            {
                FightHandler.Hurry.Value = 1000;
                fight.AddPlayer(Person(_player, 200));
                if (challenge)
                {
                    var other = Person(friend, 300);
                    fight.AddOpponent(other);
                }
                else fight.AddMonster(new Fighter { Id = -1, IsMonster = true, Level = 15, MaxHP = 30, CurrentHP = 30, CellId = 300 });
                Assert.True(Active.TryAdd(fight.FightId, fight));
                var session = Gone(_player, fight);

                if (challenge) await FightHandler.HisClientLeftAsync(session);
                else
                {
                    typeof(FightHandler).GetMethod("StartPlacementCountdown", BindingFlags.NonPublic | BindingFlags.Static)!
                        .Invoke(null, [session, fight, 45_000, false]);
                    // He went back to the list and took another: his session is no longer the one that drives it.
                    if (tookAnother) using (SessionContext.Push(session)) Assert.True(CharacterSelectionHandler.LoadForCompanion(friend));
                }

                await OverAsync(fight);
                Assert.False(Back().State.IsInFight);
                Assert.Equal(FightHandler.TurnsAway, fight.RoundNumber);
                Assert.Equal(!challenge, fight.HaGanado(-1));
                Assert.Equal(challenge, RestingLife.MissingAt(_player, DateTime.UtcNow) == 0);
            }
            finally
            {
                FightHandler.Hurry.Value = 0;
                Active.TryRemove(fight.FightId, out _);
                RestingLife.Clear(friend);
                DatabaseManager.DeleteCharacter(friend, _account);
            }
        }

        /// <summary>One of two lost the connection and the other gives up: the fight goes on with nobody in it, and ends.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task The_last_one_there_giving_up_leaves_no_fight_open(bool inHisTurn)
        {
            if (_player == 0) return;
            long friend = Friend();
            var fight = new FightInstance(_fight, Map) { RoleplayMapId = Map };
            try
            {
                FightHandler.Hurry.Value = 1000;
                fight.AddPlayer(Person(_player, 200));
                var other = Person(friend, 214);
                if (inHisTurn) other.Initiative = 1000;
                fight.AddPlayer(other);
                fight.AddMonster(new Fighter { Id = -1, IsMonster = true, Level = 15, MaxHP = 30, CurrentHP = 30, CellId = 300 });
                Assert.True(Active.TryAdd(fight.FightId, fight));
                var session = Gone(friend, fight);
                fight.StartFight();
                Assert.Equal(inHisTurn, fight.CurrentFighter!.Id == friend);
                if (!inHisTurn)
                {
                    using var context = SessionContext.Push(session);
                    _ = FightHandler.AwaitTheOthersAsync(session, fight, 20_000);
                }

                await FightHandler.InTurnAsync(fight, () => (Task)typeof(FightHandler)
                    .GetMethod("AbandonAsync", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, [session, fight])!);
                Assert.Contains(friend, fight.Gone);

                await OverAsync(fight);
                Assert.True(fight.HaGanado(-1));
            }
            finally
            {
                FightHandler.Hurry.Value = 0;
                Active.TryRemove(fight.FightId, out _);
                RestingLife.Clear(friend);
                DatabaseManager.DeleteCharacter(friend, _account);
            }
        }

        /// <summary>Somebody of the fight who is there, and what he is sent.</summary>
        private GameSession Present(long character, FightInstance fight, List<GameEvent> told)
        {
            var session = new GameSession(new CombatRecordingCodec(frame =>
            {
                if (frame.Content is GameEvent sent) lock (told) told.Add(sent);
            }), CombatRecordingCodec.RequireTypedPacketAsync);
            session.BindAccount(_account, 1);
            using (SessionContext.Push(session)) Assert.True(CharacterSelectionHandler.LoadForCompanion(character));
            session.State.IsInFight = true;
            session.State.FightId = fight.FightId;
            session.State.RoleplayMapId = Map;
            session.EnterWorld();
            Assert.True(SessionRegistry.Register(session));
            return session;
        }

        private static string[] Said(List<GameEvent> told, TextInformationType type, int message)
        {
            lock (told) return told.OfType<TextInformationEvent>().Where(t => t.MessageType == type && t.MessageId == message)
                .Select(t => t.Parameters[1]).ToArray();
        }

        /// <summary>
        /// He turns the fight down from the character screen while the other has only lost the connection: the
        /// fight is the other's still, and he is settled at its end. It was dropped, and nothing came of it for him.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task Turning_it_down_leaves_the_fight_to_whoever_is_only_away(bool challenge)
        {
            if (_player == 0) return;
            long friend = Friend();
            var fight = new FightInstance(_fight, Map) { RoleplayMapId = Map };
            if (challenge) fight.Reglas = FightRules.Desafio;
            try
            {
                FightHandler.Hurry.Value = 1000;
                fight.AddPlayer(Person(_player, 200));
                var other = Person(friend, 214);
                other.Initiative = 1000;
                if (challenge) fight.AddOpponent(other);
                else
                {
                    fight.AddPlayer(other);
                    fight.AddMonster(new Fighter { Id = -1, IsMonster = true, Level = 15, MaxHP = 30, CurrentHP = 30, CellId = 300 });
                }
                Assert.True(Active.TryAdd(fight.FightId, fight));
                fight.StartFight();
                Assert.Equal(friend, fight.CurrentFighter!.Id);
                long energy = Energy.Of(friend), mine = Energy.Of(_player);

                var chooser = Gone(friend, fight);
                chooser.State.IsInFight = false;
                chooser.State.FightId = 0;
                using (SessionContext.Push(chooser)) await FightHandler.AbandonFromOutsideAsync(fight, friend);
                Assert.Null(FightHandler.FightToRejoin(friend));
                Assert.NotNull(FightHandler.FightOf(_player));

                await OverAsync(fight);
                Assert.False(Back().State.IsInFight);
                Assert.Equal(!challenge, Energy.Of(_player) < mine);
                Assert.True(Energy.Of(friend) >= energy);
                Assert.Equal(challenge, fight.HaGanado(_player));
            }
            finally { End(fight, friend); }
        }

        /// <summary>
        /// One lost the connection and the other is there: he is told, and told again at each turn the absent one
        /// misses, and at the twentieth the fight goes on without him, who has given it up. Turned down from the
        /// character screen in his own turn, the turn is passed for whoever is there.
        /// </summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task One_away_among_others_leaves_the_fight_after_twenty_turns(bool turnsItDown)
        {
            if (_player == 0) return;
            long friend = Friend();
            var fight = new FightInstance(_fight, Map) { RoleplayMapId = Map };
            var told = new List<GameEvent>();
            GameSession? present = null;
            try
            {
                FightHandler.Hurry.Value = 1000;
                fight.AddPlayer(Person(_player, 200));
                var other = Person(friend, 214);
                other.Initiative = 1000;
                fight.AddPlayer(other);
                fight.AddMonster(new Fighter { Id = -1, IsMonster = true, Level = 15, MaxHP = 30, CurrentHP = 30, CellId = 300 });
                Assert.True(Active.TryAdd(fight.FightId, fight));
                present = Present(_player, fight, told);
                fight.StartFight();
                Assert.Equal(friend, fight.CurrentFighter!.Id);
                int turn = fight.TurnNumber;
                long energy = Energy.Of(friend), mine = Energy.Of(_player);

                var gone = Gone(friend, fight);
                if (turnsItDown)
                {
                    gone.State.IsInFight = false;
                    gone.State.FightId = 0;
                    using (SessionContext.Push(gone)) await FightHandler.AbandonFromOutsideAsync(fight, friend);
                    for (int i = 0; i < 50 && fight.TurnNumber == turn; i++) await Task.Delay(50);
                    Assert.True(fight.TurnNumber > turn);
                    Assert.Contains(friend, fight.Gone);
                    return;
                }

                await FightHandler.HisClientLeftAsync(gone);
                Assert.Equal(["20"], Said(told, TextInformationType.TextInformationError, 182));
                _ = FightHandler.AwaitTheOthersAsync(gone, fight, 20_000);

                for (int i = 0; i < 300 && !fight.Gone.Contains(friend); i++) await Task.Delay(100);
                Assert.Contains(friend, fight.Gone);
                Assert.Equal(Enumerable.Range(1, 19).Reverse().Select(n => n.ToString()), Said(told, TextInformationType.TextInformationMessage, 162));
                Assert.Null(FightHandler.FightToRejoin(friend));
                Assert.Same(fight, FightHandler.FightOf(_player));
                int round = fight.RoundNumber;
                for (int i = 0; i < 100 && fight.RoundNumber == round; i++) await Task.Delay(50);
                Assert.True(fight.RoundNumber > round);

                // He gave it up: he pays for it, and the end of the others is not his.
                Assert.True(CharacterLoads.Alone(friend, () => Energy.Of(friend) < energy));
                long paid = Energy.Of(friend), experience = ExperienceOf(friend);
                fight.Buscar(-1)!.CurrentHP = 0;
                await FightHandler.EndFightAsync(fight);
                Assert.Equal(experience, ExperienceOf(friend));
                Assert.True(Energy.Of(friend) >= paid);
            }
            finally
            {
                if (present != null) SessionRegistry.Unregister(present);
                End(fight, friend);
            }
        }

        private void End(FightInstance fight, long friend)
        {
            FightHandler.Hurry.Value = 0;
            fight.CancelTurnTimer();
            Active.TryRemove(fight.FightId, out _);
            RestingLife.Clear(friend);
            DatabaseManager.DeleteCharacter(friend, _account);
        }

        /// <summary>Nobody waits at a shut door for good: after a while he is refused, and may try again.</summary>
        [Fact]
        public async Task A_load_that_waits_too_long_is_refused()
        {
            var patience = CharacterLoads.Patience;
            var hold = await CharacterLoads.HoldAsync(_account + 1);
            try
            {
                CharacterLoads.Patience = TimeSpan.FromMilliseconds(200);
                Assert.False(await Task.Run(() => CharacterLoads.Alone(_account + 1, () => true)).WaitAsync(TimeSpan.FromSeconds(10)));
                Assert.Null(await CharacterLoads.HoldAsync(_account + 1).WaitAsync(TimeSpan.FromSeconds(10)));
            }
            finally
            {
                CharacterLoads.Patience = patience;
                hold!.Dispose();
            }
            Assert.True(CharacterLoads.Alone(_account + 1, () => true, wait: false));
        }

        /// <summary>Coming back in the middle of the settlement would read the sheet from before it, and save it later.</summary>
        [Fact]
        public async Task His_character_is_not_loaded_while_his_fight_is_being_settled()
        {
            var hold = await CharacterLoads.HoldAsync(_account);
            Assert.False(CharacterLoads.Alone(_account, () => true, wait: false));
            var coming = Task.Run(() => CharacterLoads.Alone(_account, () => true));
            Assert.NotSame(coming, await Task.WhenAny(coming, Task.Delay(200)));
            hold!.Dispose();
            Assert.True(await coming.WaitAsync(TimeSpan.FromSeconds(10)));
            hold.Dispose();   // once is enough: the door is not opened twice
            Assert.True(CharacterLoads.Alone(_account, () => !CharacterLoads.Alone(_account, () => true, wait: false)));
        }

        /// <summary>No companions at all, but asking for one character fails, as a base that cannot be read would.</summary>
        private sealed class Unreadable(long character) : ICompanionSessionPolicy
        {
            public IReadOnlyList<ICompanion> Of(long controllerId) => [];
            public ICompanion? Find(long characterId)
                => characterId == character ? throw new InvalidOperationException("cannot be read") : null;
            public void MasterLeft(ICharacterSession controller) { }
            public bool SelectCharacter(long characterId, Func<bool> load) => load();
            public bool SwitchPending(long accountId) => false;
            public long TakeSwitch(long accountId) => 0;
            public void Regroup(ICharacterSession controller) { }
        }
    }
}
