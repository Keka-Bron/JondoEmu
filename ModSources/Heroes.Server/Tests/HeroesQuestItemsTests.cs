using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.Tests.Economy;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A step of a quest at which the NPC gives or takes items, with two heroes following: each is given
    /// his own and hands over his own, and nothing that is not a step of their quest is done for them.
    /// </summary>
    [Collection("Heroes gameplay")]
    public sealed class HeroesQuestItemsTests : IDisposable
    {
        private const int Ramane = 4414, Aisling = 4310, Primir = 1574;
        private const long RatHall = 101717512, Library = 192415748, PrimirRoom = 192414724;
        /// <summary>«De vrais rats de bibliothèque»: the case is given two lines after the visit, shown to Aisling, then kept by her.</summary>
        private const int TrueRats = 1990, TrueRatsStep = 2640, RatChief = 14007, ShowCase = 14008, Case = 19690;
        /// <summary>«Ça sent le gaz»: Ramane takes Fallanster's crate with the reply that does the visit.</summary>
        private const int Gas = 1960, GasStep = 2632, Crate = 19670, GiveCrate = 13935, TakesCrate = 37405;
        private const string BeforeCrate = "13898,13901,13932,13933,13934";

        private readonly HeroesTestPackage _package = new();
        private readonly long _account = 8_962_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;

        public void Dispose() => _package.Dispose();

        [Fact]
        public Task Each_hero_is_given_his_own_item_shows_it_and_hands_it_over() => With(RatHall, TrueRats, TrueRatsStep,
            new[] { "14006", "14006", "14006" }, async team =>
        {
            await TalkAsync(team, Ramane);
            await SayAsync(team, 37731);
            Assert.All(team, one => Assert.True(Done(one, RatChief)));
            await SayAsync(team, 37730);
            Assert.All(team, one => Assert.Equal(0, Count(one, Case)));
            await SayAsync(team, 37729);
            Assert.All(team, one => Assert.Equal(1, Count(one, Case)));
            // The same reply sent again by hand gives nobody a second one.
            await NpcHandler.ReplyAsync(team[0], new NpcDialogReplyRequest(37729));
            await NpcHandler.CloseAsync(team[0]);
            Assert.All(team, one => Assert.Equal(1, Count(one, Case)));

            foreach (var one in team) one.State.MapId = Library;
            await TalkAsync(team, Aisling);
            await SayAsync(team, 37756);
            Assert.All(team, one => Assert.True(Done(one, ShowCase)));
            Assert.All(team.Skip(1), hero => Assert.Empty(_package.Groups.LagsOf(team[0], hero.CharacterId)));
            await SayAsync(team, 37755);
            Assert.All(team, one => Assert.Equal(0, Count(one, Case)));
        });

        /// <summary>A hero left without the case before this: he is told what he lacks, and played, Ramane hands it to him.</summary>
        [Fact]
        public Task A_hero_who_lacks_the_item_is_told_so_and_can_still_get_it() => With(RatHall, TrueRats, TrueRatsStep,
            new[] { "14006,14007", "14006,14007", "14006,14007" }, async team =>
        {
            Assert.True(await Equipment.GiveAsync(team[0], Case, 1));
            Assert.True(await Equipment.GiveAsync(team[1], Case, 1));
            foreach (var one in team) one.State.MapId = Library;
            await TalkAsync(team, Aisling);
            await SayAsync(team, 37756);
            await NpcHandler.CloseAsync(team[0]);
            Assert.True(Done(team[1], ShowCase));
            Assert.False(Done(team[2], ShowCase));
            var lag = Assert.Single(_package.Groups.LagsOf(team[0], team[2].CharacterId));
            Assert.Equal((QuestLagReason.MissingItems, Case, 1), (lag.Reason, lag.ItemId, lag.ItemCount));

            team[2].State.MapId = RatHall;
            using (SessionContext.Push(team[2]))
            {
                await TalkAsync(new[] { team[2] }, Ramane);
                await NpcHandler.ReplyAsync(team[2], new NpcDialogReplyRequest(37729));
                await NpcHandler.CloseAsync(team[2]);
            }
            Assert.Equal(1, Count(team[2], Case));
        });

        [Theory]
        [InlineData(3, 0, 0, true)]     // all in the leader's bag: each is handed his
        [InlineData(1, 1, 1, true)]     // each his own
        [InlineData(2, 0, 0, false)]    // one short: nobody gives anything and nobody goes on
        public Task A_reply_that_takes_an_item_takes_one_from_each_or_from_nobody(int leader, int first, int second, bool enough)
            => With(RatHall, Gas, GasStep, new[] { BeforeCrate, BeforeCrate, BeforeCrate }, async team =>
        {
            int[] carried = { leader, first, second };
            for (int i = 0; i < team.Length; i++)
                if (carried[i] > 0) Assert.True(await Equipment.GiveAsync(team[i], Crate, carried[i]));
            await TalkAsync(team, Ramane);
            await SayAsync(team, TakesCrate);
            Assert.All(team, one => Assert.Equal(enough, Done(one, GiveCrate)));
            Assert.Equal(enough ? 0 : leader + first + second, team.Sum(one => Count(one, Crate)));
            Assert.All(team.Skip(1), hero => Assert.Empty(_package.Groups.LagsOf(team[0], hero.CharacterId)));
        });

        [Fact]
        public Task A_hero_at_another_step_neither_pays_nor_goes_on_nor_holds_the_others_back()
            => With(RatHall, Gas, GasStep, new[] { BeforeCrate, "13898", BeforeCrate }, async team =>
        {
            foreach (var one in team) Assert.True(await Equipment.GiveAsync(one, Crate, 1));
            await TalkAsync(team, Ramane);
            await SayAsync(team, TakesCrate);
            Assert.Equal(new[] { true, false, true }, team.Select(one => Done(one, GiveCrate)));
            Assert.Equal(new[] { 0, 1, 0 }, team.Select(one => Count(one, Crate)));
            Assert.Equal(QuestLagReason.Behind, Assert.Single(_package.Groups.LagsOf(team[0], team[1].CharacterId)).Reason);
        });

        /// <summary>Flado's exchange, which anybody can repeat, is nobody's quest: the heroes' things stay where they are.</summary>
        [Fact]
        public Task A_trade_outside_quests_is_the_leaders_alone() => With(134403, Gas, GasStep,
            new[] { "13898", "13898", "13898" }, async team =>
        {
            const int flado = 2240, asked = 14993, traded = 14996;
            foreach (var one in team) Assert.True(await Equipment.GiveAsync(one, asked, 2));
            for (int time = 1; time <= 2; time++)
            {
                OnLine(team[0], flado, 16992, 20269);
                await NpcHandler.ReplyAsync(team[0], new NpcDialogReplyRequest(20269));
                await NpcHandler.CloseAsync(team[0]);
                Assert.Equal((2 - time, 3 * time), (Count(team[0], asked), Count(team[0], traded)));
            }
            Assert.All(team.Skip(1), hero => Assert.Equal((2, 0), (Count(hero, asked), Count(hero, traded))));
        });

        /// <summary>The reply that costs a thousand kamas («920»): paid by who says it, and the others are told to do it themselves.</summary>
        [Fact]
        public Task A_reply_paid_in_kamas_is_for_each_to_say() => With(PrimirRoom, 920, 1536,
            Enumerable.Repeat("5598,5599,5600,5601,5602,5603,5604,5605,5606,5607", 3).ToArray(), async team =>
        {
            const int bought = 5608, parchment = 13203;
            foreach (var one in team) one.State.Kamas = 5000;
            OnLine(team[0], Primir, 11610, 12931);
            await NpcHandler.ReplyAsync(team[0], new NpcDialogReplyRequest(12931));
            await NpcHandler.CloseAsync(team[0]);
            Assert.Equal(new[] { true, false, false }, team.Select(one => Done(one, bought)));
            Assert.Equal(new[] { 4000L, 5000L, 5000L }, team.Select(one => one.State.Kamas));
            Assert.Equal(new[] { 1, 0, 0 }, team.Select(one => Count(one, parchment)));
            Assert.All(team.Skip(1), hero => Assert.Equal(QuestLagReason.NotShared,
                Assert.Single(_package.Groups.LagsOf(team[0], hero.CharacterId)).Reason));
        });

        private static bool Done(GameSession session, int objective) => session.State.Quests!.ObjectiveDone(objective);
        private static int Count(GameSession session, int item) => Equipment.HowMany(session, item);

        private static async Task TalkAsync(GameSession[] team, int npc)
        {
            long map = team[0].State.MapId;
            var spawn = Npcs.OnMap(map).First(one => one.NpcId == npc);
            await NpcHandler.InteractAsync(team[0], new NpcGenericActionRequest(Npcs.Talk, map, checked((int)spawn.ContextualId)));
        }

        private static async Task SayAsync(GameSession[] team, int reply)
        {
            Assert.Contains((long)reply, team[0].State.LastNpcReplies);
            await NpcHandler.ReplyAsync(team[0], new NpcDialogReplyRequest(reply));
        }

        /// <summary>The talk already on one of its lines, as the client left it.</summary>
        private static void OnLine(GameSession session, int npc, long line, long reply)
        {
            Assert.Contains(Npcs.OnMap(session.State.MapId), one => one.NpcId == npc);
            (session.State.OpenDialogueNpcId, session.State.OpenDialogueMapId, session.State.OpenDialogueMessage) = (npc, session.State.MapId, line);
            session.State.LastNpcReplies = new[] { reply };
        }

        private async Task With(long map, int quest, int step, string[] done, Func<GameSession[], Task> play)
        {
            if (MapManager.GetMapInfo(map) == null) MapManager.Initialize();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Npcs.Initialize();
            string tag = Guid.NewGuid().ToString("N")[..6];
            var ids = done.Select((_, i) => DatabaseManager.CreateCharacter(_account, 1, "Case" + i + "-" + tag, 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, map, 50, 0, 0, Array.Empty<(int, int)>())).ToArray();
            for (int i = 0; i < ids.Length; i++) DatabaseManager.SaveQuestProgress(ids[i], new DatabaseManager.QuestRow(quest, step, done[i], false));
            await using var pipe = await ClientPipe.OpenAsync(_account, ids[0], map, "Case0-" + tag);
            using var reading = new CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch (OperationCanceledException) { }
            });
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                DatabaseManager.LoadCharacter(ids[0]);
                QuestEngine.LoadFrom(ids[0]);
                pipe.Session.State.MapId = map;
                foreach (long hero in ids.Skip(1)) Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var team = ids.Skip(1).Select(id => CompanionSessions.SessionOf(id)!).Prepend(pipe.Session).ToArray();
                foreach (var one in team) (one.State.MapId, one.State.CharacterLevel) = (map, 100);
                await play(team);
            }
            finally
            {
                reading.Cancel();
                try { await drain; } catch (Exception) { }
                _package.Groups.DisconnectAll(ids[0]);
                SessionRegistry.Unregister(pipe.Session);
                foreach (long id in ids) DatabaseManager.DeleteCharacter(id, _account);
            }
        }
    }
}
