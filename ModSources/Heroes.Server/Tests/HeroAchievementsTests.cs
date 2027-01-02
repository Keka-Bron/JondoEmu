using System;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>The achievements of an account with several characters: whose is each, and who is paid.</summary>
    [Collection("Heroes gameplay")]
    public sealed class HeroAchievementsTests : IDisposable
    {
        private const long CouncilRoom = 192414726;
        private const int Rathrosk = 4443, Egg = 99001679, Silver = 1679, SilverDofus = 19629;
        private static readonly int[] OfAstrub = { 1378, 644, 1678, 1677 };
        private static readonly int[] ToTheEgg = { 38417, 38425, 38424, 38423, 38422, 38421, 38419 };

        private readonly HeroesTestPackage _package = new();
        private readonly long _account = 8_970_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;
        private readonly string _tag = Guid.NewGuid().ToString("N")[..6];

        public HeroAchievementsTests()
        {
            QuestEngine.Load();
            Achievements.Load();
            Npcs.Initialize();
            MapManager.Initialize();
        }

        public void Dispose() => _package.Dispose();

        private long Character(string name, params int[] achievements)
        {
            long id = DatabaseManager.CreateCharacter(_account, 1, name + "-" + _tag, 8, 0, 1,
                new long[] { -1, -1, -1, -1, -1 }, CouncilRoom, 50, 0, 0, Array.Empty<(int, int)>());
            foreach (int one in achievements) DatabaseManager.SaveAchievement(id, one, claimed: true, level: 50);
            return id;
        }

        /// <summary>A player on his map, his pipe read as he goes, and let go of with his heroes at the end.</summary>
        private async Task Playing(long master, Func<ClientPipe, Task> play, params long[] heroes)
        {
            await using var pipe = await ClientPipe.OpenAsync(_account, master, CouncilRoom, "Maestro-" + _tag);
            using var reading = new CancellationTokenSource();
            var drain = Task.Run(async () =>
            {
                var buffer = new byte[65536];
                try { while (!reading.IsCancellationRequested && await pipe.FromServer.ReadAsync(buffer, reading.Token) > 0) { } }
                catch { }
            });
            try
            {
                using (SessionContext.Push(pipe.Session))
                {
                    DatabaseManager.LoadCharacter(master);
                    Achievements.LoadFrom(master);
                    QuestEngine.LoadFrom(master);
                }
                pipe.Session.State.MapId = CouncilRoom;
                foreach (long hero in heroes) Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                await play(pipe);
            }
            finally
            {
                reading.Cancel();
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
            }
        }

        private static async Task Greet(ClientPipe pipe)
        {
            long actor = Npcs.Of(CouncilRoom).First(one => one.NpcId == Rathrosk).ContextualId;
            await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, CouncilRoom, checked((int)actor)));
        }

        private static async Task TakeTheEgg(ClientPipe pipe)
        {
            await Greet(pipe);
            foreach (int reply in ToTheEgg)
            {
                Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(reply));
            }
            await NpcHandler.CloseAsync(pipe.Session);
        }

        private static bool Earned(GameSession session, int achievement) => session.State.Achievements!.HasHimself(achievement);

        [Fact]
        public async Task The_silver_egg_is_taken_by_every_hero_who_has_earned_the_four_of_Astrub()
        {
            if (!File.Exists(Paths.AchievementsJson)) return;
            // Another of the account has it already: that makes none of its objectives theirs.
            Character("Primero", OfAstrub.Append(Silver).ToArray());
            long master = Character("Maestro", OfAstrub), ready = Character("Listo", OfAstrub), behind = Character("Detras", OfAstrub[..3]);
            await Playing(master, async pipe =>
            {
                using var context = SessionContext.Push(pipe.Session);
                await TakeTheEgg(pipe);
                GameSession his = CompanionSessions.SessionOf(ready)!, late = CompanionSessions.SessionOf(behind)!;
                Assert.True(Earned(pipe.Session, Silver));
                Assert.True(Earned(his, Silver));
                Assert.Contains(DatabaseManager.LoadAchievements(ready), one => one.Achievement == Silver);
                // The one who lacks an achievement of his own gets neither it nor the mark: his words are still to be said.
                Assert.False(Earned(late, Silver));
                Assert.DoesNotContain(Egg, late.State.ElementsUsed);

                // Each his own Dofus.
                await Achievements.ClaimAsync(pipe.Session, Silver);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, SilverDofus));
                Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, ready));
                await Achievements.ClaimAsync(pipe.Session, Silver);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, SilverDofus));
            }, ready, behind);
        }

        [Fact]
        public async Task Whoever_was_left_without_it_by_another_of_his_account_can_still_take_the_egg()
        {
            if (!File.Exists(Paths.AchievementsJson)) return;
            Character("Primero", OfAstrub.Append(Silver).ToArray());
            long second = Character("Segundo", OfAstrub);
            await Playing(second, async pipe =>
            {
                using var context = SessionContext.Push(pipe.Session);
                Assert.False(Earned(pipe.Session, Silver));
                await TakeTheEgg(pipe);
                Assert.True(Earned(pipe.Session, Silver));
                await Achievements.ClaimAsync(pipe.Session, Silver);
                Assert.Equal(1, Equipment.HowMany(pipe.Session, SilverDofus));
                await Greet(pipe);
                Assert.DoesNotContain(38417L, pipe.Session.State.LastNpcReplies);
            });
        }

        [Fact]
        public async Task The_four_of_another_character_are_not_his()
        {
            if (!File.Exists(Paths.AchievementsJson)) return;
            Character("Primero", OfAstrub);
            long second = Character("Segundo");
            await Playing(second, pipe =>
            {
                using var context = SessionContext.Push(pipe.Session);
                Assert.True(pipe.Session.State.Achievements!.Has(OfAstrub[0]));
                var facts = new PlayerCriteria.Facts(pipe.Session.State, null, null, CouncilRoom, _ => 0);
                Assert.Equal(Answer.False, Criterion.Evaluate("OA=" + OfAstrub[0], one => PlayerCriteria.Resolve(one, facts)));
                // Nor for the quests that ask for one («Loud Aure Quiet», 2051, for the silver Dofus's).
                Assert.False(Jondo.Unity.World.Quests.QuestCriterion.Judge("OA=" + OfAstrub[0], QuestEngine.Log!).Met);
                return Task.CompletedTask;
            });
        }

        /// <summary>1045 pays its item once per account (Ob!1045), its experience and kamas to everybody.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task The_items_once_per_account_go_to_the_hero_too_when_the_server_says_so(bool oncePerAccount)
        {
            if (!File.Exists(Paths.AchievementsJson)) return;
            const int achievement = 1045, item = 14927;
            Assert.True(new ServerSettings().AchievementRewardsOncePerAccount);
            long master = Character("Maestro"), hero = Character("Heroe");
            DatabaseManager.SaveAchievement(master, achievement, claimed: false, level: 190);
            DatabaseManager.SaveAchievement(hero, achievement, claimed: false, level: 190);
            var before = ServerSettings.Current;
            var settings = before.Copy();
            settings.AchievementRewardsOncePerAccount = oncePerAccount;
            ServerSettings.UseForTests(settings);
            try
            {
                await Playing(master, async pipe =>
                {
                    using var context = SessionContext.Push(pipe.Session);
                    // The hero first: he was the second to earn it, whoever takes his reward before.
                    Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, hero));
                    // What the client is told: with the entry of whoever was first, it does not show the item as his.
                    var told = Achievements.ListOf(pipe.Session.State.Achievements!, hero, 190).Where(one => one.Achievement == achievement).Select(one => one.AchievedBy);
                    Assert.Equal(oncePerAccount ? new[] { hero, master } : new[] { hero }, told);
                    long kamas = pipe.Session.State.Kamas;
                    await Achievements.ClaimAsync(pipe.Session, achievement);
                    Assert.Equal(oncePerAccount ? 0 : 1, Equipment.HowMany(pipe.Session, item));
                    Assert.True(pipe.Session.State.Kamas > kamas);
                    Assert.Equal("ok", await _package.Groups.SwitchAsync(pipe.Session, master));
                    Assert.Single(Achievements.ListOf(pipe.Session.State.Achievements!, master, 190), one => one.Achievement == achievement);
                    await Achievements.ClaimAsync(pipe.Session, achievement);
                    Assert.Equal(1, Equipment.HowMany(pipe.Session, item));
                }, hero);
            }
            finally { ServerSettings.UseForTests(before); }
        }
    }
}
