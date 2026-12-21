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
public sealed class RebirthTests
{
    private const long Character = 8_900_172_420;
    private const long Chapel = 95687171, Gates = 185074176, Descendre = 219938824, RidersBoard = 219941896;

    /// <summary>
    /// The Riders' fight as its board and its guide have it: each side on the cells 219941896 flags for
    /// it, and an Entropix whose own starting spell brings the relic, nothing given by hand.
    /// </summary>
    [Fact]
    public async Task The_riders_stand_on_their_boards_cells_and_Entropix_brings_the_relic()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        NpcFights.Forget();
        MapManager.Initialize();
        MobSpawnManager.EnsureMonsterData();
        if (MapPlacements.Of(RidersBoard) is not { } board) return;   // no data
        Assert.Equal(new[] { 272, 325, 342, 381, 428, 439, 469, 479 }, board.Blue.Order());
        Assert.Equal(new[] { 92, 148, 180, 216, 237, 248, 289, 292 }, board.Red.Order());
        long fightId = 0;
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Descendre);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            QuestEngine.Log!.Restore(2420, 3077, "18298,18299,18300,18301,18302,18303,18304,18305,18306,18307,18308", false);
            Equipment.Add(pipe.Session, DatabaseManager.NextItemUid(), 26070, 1, Equipment.Bag, "");
            var riders = Assert.IsType<NpcFights.Fight>(NpcFights.For(6512, Descendre, 66183));
            Assert.True(await ScriptedFightHandler.StartAsync(pipe.Session, riders, Descendre));
            fightId = pipe.Session.State.FightId;
            var fight = FightHandler.FightById(fightId)!;
            Assert.Equal(RidersBoard, fight.MapId);
            Assert.Equal(2, fight.Azul.Count);
            Assert.All(fight.Azul, f => Assert.Contains(f.CellId, board.Blue));
            Assert.Equal(4, fight.Rojo.Count);
            Assert.All(fight.Rojo, f => Assert.Contains(f.CellId, board.Red));
            Assert.Equal((21042, 3), fight.Azul.Single(f => f.IsMonster).Conducta);
            Assert.DoesNotContain(21050, fight.Azul.Single(f => !f.IsMonster).Buffs.Actitudes);
        }
        finally
        {
            var active = (System.Collections.Concurrent.ConcurrentDictionary<long, FightInstance>)typeof(FightHandler)
                .GetField("_activeFights", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
            if (active.TryRemove(fightId, out var left)) { left.CancelPlacementTimer(); left.CancelTurnTimer(); }
            Clean();
        }
    }

    /// <summary>The giant of a story is one on its map alone, and never the size written down.</summary>
    [Fact]
    public void A_storys_size_goes_with_its_map()
    {
        const long other = 8_900_172_421;
        CharacterSize.SetOnMap(other, 450, Gates);
        CharacterSize.OnMapLoading(other, Gates);
        Assert.Equal(450, CharacterSize.Of(other));
        CharacterSize.OnMapLoading(other, Chapel);
        Assert.Equal(CharacterSize.Normal, CharacterSize.Of(other));
    }

    [Fact]
    public async Task The_box_is_exchanged_once_and_the_medallion_goes_to_Allisteria()
    {
        DatabaseManager.EnsureProgressionTables();
        Clean();
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        Npcs.Initialize();
        NpcFights.Forget();
        MapManager.Initialize();
        Interactives.Initialize();
        InteractiveMessages.Load();
        InteractiveRegistry.Initialize();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Chapel);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2420, 3077, "18298,18299,18300,18301,18302", false);
            Assert.Null(NpcFights.For(6528, Chapel, 66206));
            await InteractiveActionHandler.UseAsync(pipe.Session, new Game.InteractiveUseRequest(
                Interactives.SkillInstanceOf(523753), 523753, null));
            Assert.True(log.ObjectiveDone(18303));
            Assert.NotNull(NpcFights.For(6528, Chapel, 66206));
            Assert.DoesNotContain(Npcs.OnMap(Chapel), n => n.NpcId == 6531);
            await Victory(Chapel, 6780);
            Assert.True(log.ObjectiveDone(18304));
            await Talk(Chapel, 6531, 66217, 66216, 66215, 66214, 66213, 66212, 66211, 66222, 66221, 66220, 66219);
            Assert.True(log.ObjectiveDone(18305));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 26069));
            pipe.Session.State.MapId = Gates;
            log.Restore(2420, 3077, "18298,18299,18300,18301,18302,18303,18304,18305,18306", false);
            Assert.DoesNotContain(Npcs.OnMap(Gates), n => n.NpcId == 6400);
            long uid = DatabaseManager.NextItemUid();
            Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, 25276, 1, Equipment.Bag, ""));
            Equipment.Add(pipe.Session, uid, 25276, 1, Equipment.Bag, "");
            long medal = Equipment.All(pipe.Session).Single(i => i.Template == 26069).Uid;
            await ItemUseHandler.UseAsync(pipe.Session, new Game.ObjectUseRequest(checked((int)medal)));
            Assert.True(log.ObjectiveDone(18307));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 26069));
            await Talk(Gates, 6400, 66250, 66249, 66248, 66247, 66246, 66245, 66255, 66254, 66253, 66252, 66251);
            Assert.Equal(450, CharacterSize.Of(Character));
            Assert.False(log.ObjectiveDone(18308));
            await Talk(Gates, 6400, 66243, 66242, 66241, 66240, 66239);
            Assert.True(log.ObjectiveDone(18308));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 25276));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 26070));
            pipe.Session.State.MapId = Descendre;
            var encounter = Assert.IsType<NpcFights.Fight>(NpcFights.For(6512, Descendre, 66183));
            Assert.True(encounter.Solo);
            Assert.Equal(new[] { 6783, 6784, 6785, 6786 }, encounter.Monsters.Select(m => m.Monster));
            Assert.Equal(6782, Assert.Single(encounter.Allies).Monster);
            await Victory(Descendre, 6783, 6784, 6785, 6786);
            Assert.True(log.ObjectiveDone(18309));
            await Talk(Descendre, 6400, 66227, 66226, 66225, 66224);
            Assert.True(log.ObjectiveDone(18310));
            var kamas = pipe.Session.State.Kamas;
            await Talk(188745223, 4338, 66259, 66258, 66257, 66256, 66263, 66262, 66261, 66260);
            Assert.True(log.Finished(2420));
            Assert.Equal(kamas + 52776, pipe.Session.State.Kamas);
            Assert.Equal(0, Equipment.HowMany(pipe.Session, 26069));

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
