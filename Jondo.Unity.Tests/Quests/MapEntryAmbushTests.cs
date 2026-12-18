using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests
{
    /// <summary>
    /// Map-entry quest ambushes (content/fights/npc_fights.json «enter»: true) that fire once on
    /// entering a map during a quest step without ticking any objective, using the existing
    /// ScriptedFightHandler / FightHandler.InitiateFightFromMobCollision pipeline:
    /// - 1908 «Casse en Enutrosor» on the Cofredia second room (131859972): 5045, 5046, 5047.
    /// - 1909 «Nordalie» on the Cursed Pyramid [8,-76] (175642626): 5046, 5045.
    /// </summary>
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class MapEntryAmbushTests
    {
        private const int Quest1908 = 1908, Step1908 = 2546, InesObjective = 13059, BarnabarboObjective = 13060;
        private const long CofrediaSecondRoom = 131_859_972;
        private const int Mark1908 = -1_908_001;

        private const int Quest1909 = 1909, Step1909 = 2547, GobledoObjective = 13071, MoumRaObjective = 13072;
        private const long PyramidMap = 175_642_626;
        private const int Mark1909 = -1_909_001;

        private const int ServiteurHyrkul = 5045, SbireHyrkul = 5046, AllieeHyrkul = 5047;

        /// <summary>
        /// A won ambush leaves a mark. The one of 2201 left none: whoever held the objective before its
        /// time fought the two Chtigres de papier again on every return to the map, with no way out.
        /// </summary>
        [Fact]
        public void Every_ambush_on_entering_a_map_leaves_a_mark_when_won()
        {
            string file = Path.Combine(Paths.ContentDir, "fights", "npc_fights.json");
            if (!File.Exists(file)) return;
            using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(file));
            var ambushes = doc.RootElement.GetProperty("fights").EnumerateArray()
                .Where(f => f.TryGetProperty("enter", out var enter) && enter.GetBoolean()).ToList();
            Assert.NotEmpty(ambushes);
            Assert.All(ambushes, f => Assert.True(f.TryGetProperty("marks", out var marks) && marks.GetInt32() != 0,
                                                  $"The ambush on {f.GetProperty("map")} leaves no mark."));
        }

        [Fact]
        public async Task Cofredia_second_room_ambushes_once_during_1908_without_ticking_objectives()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            NpcFights.Forget();

            var session = Session(CofrediaSecondRoom);
            using var scope = SessionContext.Push(session);
            var log = session.State.Quests!;

            // Before starting 1908: no ambush.
            Assert.Null(NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));

            // Quest 1908 active on step 2546, but before Ines Karcela (13059): no ambush.
            var run = log.Restore(Quest1908, Step1908, packed: null, finished: false);
            Assert.Null(NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));

            // After Ines Karcela (13059) and before Barnabarbo (13060): ambush waits on 131859972.
            run.Done.Add(InesObjective);
            var ambush = Assert.IsType<NpcFights.Fight>(
                NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));
            Assert.True(ambush.OnEnter);
            Assert.Equal(CofrediaSecondRoom, ambush.MapId);
            Assert.False(ambush.Solo);
            Assert.Equal(Mark1908, ambush.Marks);
            Assert.Equal(
                new[] { (ServiteurHyrkul, 0), (SbireHyrkul, 0), (AllieeHyrkul, 0) },
                ambush.Monsters);

            // Winning the ambush ticks no objective of 1908 and marks the ambush done so it fires once.
            await QuestWatcher.FightEndedAsync(session, MockFight(CofrediaSecondRoom, ServiteurHyrkul, SbireHyrkul, AllieeHyrkul), won: true);
            Assert.False(log.ObjectiveDone(BarnabarboObjective));
            Assert.Equal(new[] { InesObjective }, run.Done.ToArray());

            session.State.ElementsUsed.Add(ambush.Marks);
            Assert.Null(NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));

            // Even without the mark, once Barnabarbo (13060) is done the step window is over.
            session.State.ElementsUsed.Remove(ambush.Marks);
            run.Done.Add(BarnabarboObjective);
            Assert.Null(NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));
        }

        [Fact]
        public async Task Pyramid_entry_ambushes_once_during_1909_with_hyrkul_minions_without_ticking_objectives()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            NpcFights.Forget();

            var session = Session(PyramidMap);
            using var scope = SessionContext.Push(session);
            var log = session.State.Quests!;

            // Before starting 1909: no ambush.
            Assert.Null(NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));

            // Quest 1909 active on step 2547, before Gobledo (13071): no ambush.
            var run = log.Restore(Quest1909, Step1909, packed: null, finished: false);
            Assert.Null(NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));

            // After Gobledo (13071) and before Moum-Ra (13072): ambush waits on [8,-76] (175642626).
            run.Done.Add(GobledoObjective);
            var ambush = Assert.IsType<NpcFights.Fight>(
                NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));
            Assert.True(ambush.OnEnter);
            Assert.Equal(PyramidMap, ambush.MapId);
            Assert.False(ambush.Solo);
            Assert.Equal(Mark1909, ambush.Marks);
            Assert.Equal(
                new[] { (SbireHyrkul, 0), (ServiteurHyrkul, 0) },
                ambush.Monsters);

            // Winning the ambush ticks no objective of 1909 and marks the ambush done so it fires once.
            await QuestWatcher.FightEndedAsync(session, MockFight(PyramidMap, SbireHyrkul, ServiteurHyrkul), won: true);
            Assert.False(log.ObjectiveDone(MoumRaObjective));
            Assert.Equal(new[] { GobledoObjective }, run.Done.ToArray());

            session.State.ElementsUsed.Add(ambush.Marks);
            Assert.Null(NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));

            // Once Moum-Ra (13072) is done, the ambush window is closed.
            session.State.ElementsUsed.Remove(ambush.Marks);
            run.Done.Add(MoumRaObjective);
            Assert.Null(NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));
        }

        [Fact]
        public void Entry_ambushes_do_not_trigger_on_the_wrong_step()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            NpcFights.Forget();

            var session = Session(CofrediaSecondRoom);
            using var scope = SessionContext.Push(session);
            var log = session.State.Quests!;

            // Wrong step id on 1908 -> Qs=2546 fails even with 13059 done.
            var wrong1908 = log.Restore(Quest1908, Step1908 + 1, packed: null, finished: false);
            wrong1908.Done.Add(InesObjective);
            Assert.Null(NpcFights.ForEntry(CofrediaSecondRoom, session.State.ElementsUsed.Contains));

            // Wrong step id on 1909 -> Qs=2547 fails even with 13071 done.
            session.State.MapId = PyramidMap;
            var wrong1909 = log.Restore(Quest1909, Step1909 + 1, packed: null, finished: false);
            wrong1909.Done.Add(GobledoObjective);
            Assert.Null(NpcFights.ForEntry(PyramidMap, session.State.ElementsUsed.Contains));
        }

        [Fact]
        public void Ambush_marks_fall_inside_their_quests_forget_span_and_not_npc_reply_lookup()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            QuestEngine.Load();
            NpcFights.Forget();

            Assert.InRange(Mark1908, -(Quest1908 * 1000 + 999), -(Quest1908 * 1000));
            Assert.InRange(Mark1909, -(Quest1909 * 1000 + 999), -(Quest1909 * 1000));

            // Enter rows must never be returned by NPC-reply or element lookups.
            Assert.Null(NpcFights.For(0, CofrediaSecondRoom, 0));
            Assert.Null(NpcFights.For(0, PyramidMap, 0));
            Assert.Null(NpcFights.ForElement(CofrediaSecondRoom, 0, _ => false));
            Assert.Null(NpcFights.ForElement(PyramidMap, 0, _ => false));
        }

        private static GameSession Session(long mapId)
        {
            var session = new GameSession(new NoopCodec(), _ => Task.CompletedTask);
            session.State.CharacterLevel = 200;
            session.State.MapId = mapId;
            session.State.Quests = new QuestLog(QuestEngine.Book!, () => session.State.CharacterLevel, () => session.MapId);
            return session;
        }

        private static FightInstance MockFight(long mapId, params int[] monsterIds)
        {
            var fight = new FightInstance(1, mapId, mapId);
            fight.Azul.Add(new Fighter { Id = 1 });
            int id = -1;
            foreach (int monster in monsterIds)
                fight.Rojo.Add(new Fighter { Id = id--, IsMonster = true, MonsterId = monster });
            return fight;
        }

        private sealed class NoopCodec : IGameCodec
        {
            public byte[] Encode(GameFrame frame) => [0x01];
            public GameFrame Decode(ReadOnlySpan<byte> packet) => throw new NotSupportedException();
        }
    }
}
