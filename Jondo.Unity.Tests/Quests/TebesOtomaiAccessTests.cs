using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

// Isolated server fixture, never the live QA character or a real player's data.
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TebesOtomaiAccessTests
{
    private const long Character = 8_900_102_624;
    private const long Port = 95420420, Wreck = 153090, Island = 153621;
    private const int Captain = 925;

    [Fact]
    public async Task Pirate_encounter_requires_completed_supply_quest()
    {
        Prepare();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Port);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.False(log.CanStart(232, out _));
            Assert.Null(NpcFights.For(Captain, Port, 3625));
            log.Restore(231, 422, null, true); // Only this isolated test fixture.
            var encounter = Assert.IsType<NpcFights.Fight>(NpcFights.For(Captain, Port, 3625));
            Assert.Equal(new[] { 3552, 3553, 3554 }, encounter.Monsters.Select(x => x.Monster));
            Assert.Equal(Wreck, encounter.WinMapId);
            Assert.Equal(275, encounter.WinCellId);
            Assert.Null(NpcFights.For(Captain, Wreck, 3625));
            Assert.True(log.CanStart(232, out _));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Both_supply_quests_require_all_materials_and_persist_their_completion()
    {
        Prepare();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Port);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            Assert.False(log.CanStart(232, out _));
            await Talk(pipe, Port, 4123);
            await NpcHandler.ReplyAsync(pipe.Session, new(3618));
            Assert.Equal(4124L, pipe.Session.State.OpenDialogueMessage);
            await NpcHandler.ReplyAsync(pipe.Session, new(3624));
            Assert.Equal(4125L, pipe.Session.State.OpenDialogueMessage);
            await NpcHandler.ReplyAsync(pipe.Session, new(3626));
            Assert.True(log.Active(231));
            Add(429, 2); Add(2553, 1); Add(2551, 1);
            await Talk(pipe, Port, 4158);
            Assert.DoesNotContain(3627L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(3627));
            Assert.False(log.Finished(231));
            Assert.False(log.ObjectiveDone(941));
            Assert.Equal(2, Equipment.HowMany(pipe.Session, 429));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 2553));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 2551));
            Add(399, 1);
            await Talk(pipe, Port, 4158);
            Assert.Contains(3627L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(3627));
            Assert.True(log.Finished(231));
            foreach (int item in new[] { 429, 2553, 2551, 399 }) Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            await Talk(pipe, Port, 4127);
            await NpcHandler.ReplyAsync(pipe.Session, new(3622));
            Assert.Equal(4128L, pipe.Session.State.OpenDialogueMessage);
            // The pirate fight's encounter and victory destination are checked separately.
            // Here the isolated fixture starts the second dialogue on its native island map.
            await Talk(pipe, Wreck, 4130);
            await NpcHandler.ReplyAsync(pipe.Session, new(3624));
            Assert.Equal(4131L, pipe.Session.State.OpenDialogueMessage);
            await NpcHandler.ReplyAsync(pipe.Session, new(3625));
            Assert.Equal(4132L, pipe.Session.State.OpenDialogueMessage);
            await NpcHandler.ReplyAsync(pipe.Session, new(3620));
            Assert.True(log.Active(232));
            Add(1002, 1); Add(8759, 1); Add(2618, 1);
            await Talk(pipe, Wreck, 4158);
            Assert.DoesNotContain(3645L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(3645));
            Assert.False(log.Finished(232));
            Assert.False(log.ObjectiveDone(945));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, 1002));
            Add(2617, 1);
            await Talk(pipe, Wreck, 4158);
            Assert.Contains(3645L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(3645));
            Assert.True(log.Finished(232));
            foreach (int item in new[] { 1002, 8759, 2618, 2617 }) Assert.Equal(0, Equipment.HowMany(pipe.Session, item));
            await Talk(pipe, Wreck, 4134);
            Assert.Contains(3628L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(3628));
            Assert.Equal(Island, pipe.Session.State.MapId);
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.Finished(231));
            Assert.True(QuestEngine.Log!.Finished(232));
        }
        finally { Clean(); }
    }

    private static async Task Talk(ClientPipe pipe, long map, long opening)
    {
        pipe.Session.State.MapId = map;
        var spawn = Assert.Single(Npcs.OnMap(map), n => n.NpcId == Captain);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)spawn.ContextualId));
        Assert.Equal(opening, pipe.Session.State.OpenDialogueMessage);
    }

    private static void Add(int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, Equipment.Bag, "");
    }

    private static void Prepare()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); NpcFights.Forget(); MapManager.Initialize();
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
