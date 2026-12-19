using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class LostDreamTests
{
    private const long Character = 8_900_172_409;
    private const long Cave = 207623176, Ruins = 215222272, Summit = 209453064;
    private static readonly int[] Six = { 737, 694, 739, 7754, 7114, 7115 };

    [Theory]
    [InlineData(-2050011, 61134, 61132, 4443, 192414726, 61634, 61633, 61632, 61631, 61630)]
    [InlineData(-2050012, 61123, 61121, 2205, 122421248, 61639, 61638, 61637, 61636, 61635)]
    [InlineData(-2050013, 61123, 61122, 3428, 163054594, 61644, 61643, 61642, 61641)]
    [InlineData(-2050014, 61129, 61127, 3229, 215744780, 61596, 61595, 61594, 61603, 61602, 61601, 61600, 61599, 61598)]
    [InlineData(-2050015, 61134, 61133, 2802, 88081174, 61619, 61618, 61617)]
    [InlineData(-2050016, 61129, 61128, 2019, 111673344, 61620, 61621, 61625, 61624, 61623, 61622)]
    public async Task The_previous_path_selects_one_wish_and_one_guide(
        int mark, int wish, int leave, int npc, long map, params int[] replies)
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Achievements.Load();
        Npcs.Initialize();
        NpcFights.Forget();
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveMessages.Load();
        InteractiveRegistry.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Cave);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            pipe.Session.State.Achievements = new(new Jondo.Unity.World.Achievements.AchievementCatalogue(), new Achievements.CharacterFacts());
            pipe.Session.State.Achievements.Restore(1705, true);
            log.Restore(2406, 0, "", true);
            log.Restore(2202, 0, "", true);
            log.Restore(2135, 0, "", true);
            log.Restore(2050, 0, "", true);
            pipe.Session.State.ElementsUsed.Add(mark);
            foreach (int item in Six)
            {
                long uid = DatabaseManager.NextItemUid();
                Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, 1, Equipment.Bag, ""));
                Equipment.Add(pipe.Session, uid, item, 1, Equipment.Bag, "");
            }
            await Talk(Cave, 6167, 61124);
            Assert.Equal(new long[] { wish }, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(wish));
            Assert.Equal(new long[] { leave }, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(leave));
            await Talk(map, npc, replies);
            Assert.True(log.ObjectiveDone(18081));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 25276));
            pipe.Session.State.MapId = Ruins;
            Assert.DoesNotContain(Npcs.OnMap(Ruins), n => n.NpcId == 6204);
            Assert.Null(NpcFights.For(6204, Ruins, 61646));
            log.Restore(2409, 3065, "18081,18082", false);
            await InteractiveActionHandler.UseAsync(pipe.Session, new Game.InteractiveUseRequest(
                Interactives.SkillInstanceOf(521342), 521342, null));
            Assert.True(log.ObjectiveDone(18083));
            // 61651 goes straight to the fight, only for who has already been through the talk.
            Assert.Null(NpcFights.For(6204, Ruins, 61651));
            await Talk(Ruins, 6204, 61650, 61648, 61647);
            Assert.NotNull(NpcFights.For(6204, Ruins, 61651));
            var battle = Assert.IsType<NpcFights.Fight>(NpcFights.For(6204, Ruins, 61646));
            Assert.True(battle.Solo);
            Assert.Equal(new[] { 6668, 6668 }, battle.Allies.Select(x => x.Monster));
            await Victory(Ruins, 6669);
            await Talk(Ruins, 6196, 61654, 61653, 61652);
            Assert.True(log.ObjectiveDone(18086));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 25276));
            await Talk(Cave, 6167, 61657, 61656, 61655, 61661, 61660, 61659, 61658);
            Assert.True(log.ObjectiveDone(18087));
            if (npc != 2205) return;
            await Talk(183767052, 384, 61680, 61679, 61677);
            const long temple = 183767048;
            pipe.Session.State.MapId = temple;
            var statue = Assert.Single(InteractiveRegistry.OnMap(temple), x => x.Element.Id == 515179);
            var prayer = Assert.Single(statue.Actions, a => a.SkillNameId == 104);
            Task Pray() => InteractiveActionHandler.UseAsync(pipe.Session, new Game.InteractiveUseRequest(
                prayer.SkillInstanceId, 515179, null));
            await Pray();
            Assert.False(log.ObjectiveDone(18088));
            Assert.DoesNotContain(Npcs.OnMap(temple), n => n.NpcId == 6207);
            for (int i = 0; i < Six.Length; i++)
                Equipment.Add(pipe.Session, DatabaseManager.NextItemUid(), Six[i], 1, 9 + i, "");
            await Pray();
            Assert.True(log.ObjectiveDone(18088));
            await Talk(temple, 6207, 61687, 61686, 61685, 61684, 61683, 61681);
            Assert.Null(NpcFights.For(6205, Summit, 61699));
            await Talk(209453058, 5841, 56008, 56007);
            pipe.Session.State.MapId = Summit;
            var waves = Assert.IsType<NpcFights.Fight>(NpcFights.For(6205, Summit, 61699));
            Assert.False(waves.Solo);
            Assert.Equal(new[] { 2, 4, 4 }, waves.Waves.Select(w => w.Turns));
            Assert.Equal(12, waves.Monsters.Count + waves.Waves.Sum(w => w.Monsters.Count));
            Assert.DoesNotContain(Npcs.OnMap(Summit), n => n.NpcId == 6206);
            await Victory(Summit, 6671, 6670, 6670);
            Assert.True(log.ObjectiveDone(18089));
            await Talk(Summit, 6205, 61703, 61702);
            await Talk(Summit, 6206, 61709, 61708, 61707, 61706, 61705, 61704);
            var kamas = pipe.Session.State.Kamas;
            await Talk(Cave, 6167, 61667, 61666, 61664, 61665, 61671);
            Assert.True(log.Finished(2409));
            Assert.Equal(kamas + 52776, pipe.Session.State.Kamas);

            async Task Talk(long map, int npc, params int[] replies)
            {
                pipe.Session.State.MapId = map;
                var spawn = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
                foreach (int reply in replies)
                {
                    Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                    await NpcHandler.ReplyAsync(pipe.Session, new(reply));
                }
            }

            async Task Victory(long map, params int[] monsters)
            {
                pipe.Session.State.MapId = map;
                var fight = new FightInstance(Character, map, 0);
                fight.AddPlayer(new Fighter { Id = Character, Level = 200, MaxHP = 1000, CurrentHP = 1000 });
                long id = -1;
                foreach (int monster in monsters)
                    fight.AddMonster(new Fighter { Id = id--, MonsterId = monster, GradeIndex = 0,
                        IsMonster = true, MaxHP = 100, CurrentHP = 0, Level = 200 });
                Assert.True(await FightHandler.CheckFightOverAsync(pipe.ToClient, fight));
            }
        }
        finally { Clean(); }
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = """
            DELETE FROM CharacterQuests WHERE CharacterId=$c;
            DELETE FROM CharacterItems WHERE CharacterId=$c;
            DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;
            DELETE FROM CharacterElements WHERE CharacterId=$c;
            """;
        cmd.Parameters.AddWithValue("$c", Character);
        cmd.ExecuteNonQuery();
    }
}
