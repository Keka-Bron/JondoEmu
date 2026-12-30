using System;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.World
{
    /// <summary>
    /// A talk and the fight behind it, with a hero following («Treading on Eggshells», 1959): the talk
    /// is his as it is his master's, so the fight credits both, and a hero who has not come as far, or
    /// was elsewhere while his master talked, is credited with neither, never with the fight alone.
    /// </summary>
    [Collection("Heroes gameplay")]
    public sealed class HeroesQuestFightTests : IDisposable
    {
        private const long NowaMap = 188744199;
        private const int Quest = 1959, Step = 2629, Visit = 13853, Beaten = 13854, Nowa = 4379, Monster = 5240, Password = 37056;

        private readonly HeroesTestPackage _package = new();
        private readonly long _account = 8_961_000_000_000L + Random.Shared.NextInt64(1_000_000_000L) * 64;

        public void Dispose() => _package.Dispose();

        [Theory]
        [InlineData("13851,13852", true, true)]
        [InlineData("13851,13852", false, false)]
        [InlineData("13851", true, false)]
        public async Task A_hero_is_credited_with_the_talk_and_the_fight_or_with_neither(string heroHasDone, bool hears, bool follows)
        {
            if (MapManager.GetMapInfo(NowaMap) == null) MapManager.Initialize();
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Npcs.Initialize();
            string tag = Guid.NewGuid().ToString("N")[..6];
            long master = Character("Nowa-" + tag), hero = Character("Huevo-" + tag);
            DatabaseManager.SaveQuestProgress(master, new DatabaseManager.QuestRow(Quest, Step, "13851,13852", false));
            DatabaseManager.SaveQuestProgress(hero, new DatabaseManager.QuestRow(Quest, Step, heroHasDone, false));
            await using var pipe = await ClientPipe.OpenAsync(_account, master, NowaMap, "Nowa-" + tag);
            try
            {
                using var context = SessionContext.Push(pipe.Session);
                DatabaseManager.LoadCharacter(master);
                QuestEngine.LoadFrom(master);
                pipe.Session.State.MapId = NowaMap;
                Assert.Equal("ok", _package.Groups.Connect(pipe.Session, hero));
                var companion = CompanionSessions.SessionOf(hero)!;
                companion.State.MapId = hears ? NowaMap : NowaMap + 1;
                var his = companion.State.Quests!;

                var spawn = Assert.Single(Npcs.Of(NowaMap), n => n.NpcId == Nowa);
                await NpcHandler.InteractAsync(pipe.Session, new NpcGenericActionRequest(Npcs.Talk, NowaMap, checked((int)spawn.ContextualId)));
                Assert.Contains((long)Password, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(Password));
                await NpcHandler.CloseAsync(pipe.Session);
                Assert.True(pipe.Session.State.Quests!.ObjectiveDone(Visit));
                Assert.Equal(follows, his.ObjectiveDone(Visit));

                companion.State.MapId = NowaMap;
                var fight = new FightInstance(master, NowaMap);
                foreach (var session in new[] { pipe.Session, companion })
                {
                    fight.AddPlayer(new Fighter { Id = session.CharacterId, Level = 50, MaxHP = 100, CurrentHP = 100 });
                    session.State.FightId = fight.FightId;
                }
                fight.AddMonster(new Fighter { Id = -1, MonsterId = Monster, IsMonster = true, MaxHP = 30, CurrentHP = 0, Level = 15 });
                await QuestWatcher.FightEndedAsync(pipe.Session, fight, won: true);
                Assert.True(pipe.Session.State.Quests.ObjectiveDone(Beaten));
                Assert.Equal(follows, his.ObjectiveDone(Beaten));
                pipe.Session.State.FightId = companion.State.FightId = 0;
            }
            finally
            {
                _package.Groups.DisconnectAll(master);
                SessionRegistry.Unregister(pipe.Session);
                DatabaseManager.DeleteCharacter(hero, _account);
                DatabaseManager.DeleteCharacter(master, _account);
            }
        }

        private long Character(string name) => DatabaseManager.CreateCharacter(_account, 1, name, 8, 0, 1,
            new long[] { -1, -1, -1, -1, -1 }, NowaMap, 50, 0, 0, Array.Empty<(int, int)>());
    }
}
