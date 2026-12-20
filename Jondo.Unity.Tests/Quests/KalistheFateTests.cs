using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.World.Fights;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«Le destin de Kalisthe» (1793): the crow's shape, the assembly, the crypt and the goddess's court.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class KalistheFateTests
{
    const long Character = 8_900_179_302;
    const int Quest = 1793, Step = 2430;
    const long Assembly = 158335488, Crypt = 163842048, Court = 171183618, Arena = 171185154, Hut = 122421248;
    const int Look = 18316, Curse = 4614, Archer = 4623, AssemblyCrow = 4720;
    static readonly int[] Feathers = { 18312, 18313, 18314 };
    const string ToTheAssembly = "11676,11677,11678,11679,11680,11681,11682,11683";
    const string ToTheCrypt = ToTheAssembly + ",11684,11685,11686";
    const string ToTheCourt = ToTheCrypt + ",11687,11688,11689";

    /// <summary>The crow's shape and the three feathers are gone inside the crypt, which opens without them as well.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task The_shape_is_left_at_the_door_of_the_crypt(bool worn) => With(Crypt, ToTheCrypt, async (p, log) =>
    {
        if (worn)
        {
            Add(Look, SlotLooks.Follower);
            foreach (int feather in Feathers) Add(feather);
        }
        await QuestEngine.OnMapEnteredAsync(p.Session, Crypt, 0);
        Assert.True(log.ObjectiveDone(11687));
        Assert.Equal(0, Equipment.HowMany(p.Session, Look));
        Assert.All(Feathers, feather => Assert.Equal(0, Equipment.HowMany(p.Session, feather)));
    });

    /// <summary>The wrong crows of the assembly fight the one who wears their shape, once the search has begun.</summary>
    [Theory]
    [InlineData(3510, 31430)]
    [InlineData(3649, 31450)]
    [InlineData(3650, 31455)]
    [InlineData(3651, 31458)]
    [InlineData(3652, 31459)]
    public Task A_wrong_crow_calls_the_assembly_s_own(int crow, int reply) => With(Assembly, ToTheAssembly, (p, log) =>
    {
        Assert.Null(NpcFights.For(crow, Assembly, reply));      // without the shape
        Add(Look, SlotLooks.Follower);
        Assert.Equal(AssemblyCrow, NpcFights.For(crow, Assembly, reply)!.Monsters.Single().Monster);
        log.Restore(Quest, Step, ToTheAssembly + ",11684", finished: false);
        Assert.Null(NpcFights.For(crow, Assembly, reply));      // the right one has spoken
        return Task.CompletedTask;
    });

    /// <summary>The curse is fought alone, on its own board and in Kalisthe's place, now or after some thought.</summary>
    [Theory]
    [InlineData(31465)]
    [InlineData(31468)]
    public Task The_curse_is_fought_in_Kalisthe_s_place(int reply) => With(Court, ToTheCourt + ",11690", async (p, log) =>
    {
        var row = NpcFights.For(3507, Court, reply);
        Assert.NotNull(row);
        Assert.Equal((Curse, true, Arena), (row!.Monsters.Single().Monster, row.Solo, row.ArenaMapId));
        Assert.Equal(Archer, row.Incarnates);

        var fight = new FightInstance(9_179_301, Court);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 10, CurrentHP = 10 });
        fight.AddMonster(new Fighter { Id = -1, TeamId = 1, IsMonster = true, MonsterId = Curse, MaxHP = 1, CurrentHP = 0 });
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
        Assert.True(log.ObjectiveDone(11691));
        Assert.Null(NpcFights.For(3507, Court, reply));
    });

    /// <summary>The way between the crypt and the court stays open until Kalisthe is cured.</summary>
    [Fact]
    public Task The_goddess_keeps_her_word_and_Meriana_hears_of_it() => With(Crypt, ToTheCourt + ",11690,11691", async (p, log) =>
    {
        await Talk(p, 3507, 31464);
        Assert.Equal((Court, 342), (p.Session.MapId, p.Session.State.CellId));
        await Talk(p, 3507, 31471, 31470, 31469);
        Assert.True(log.ObjectiveDone(11692));
        await Talk(p, 3638, 31476, 31475, 31474);
        Assert.True(log.ObjectiveDone(11693));
        await Talk(p, 3507, 31473);
        Assert.Equal(Crypt, p.Session.MapId);

        At(p, Hut);
        await Talk(p, 2205, 31329, 31328, 31327);
        Assert.True(log.Run(Quest)!.Finished);
    });

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static Task Press(ClientPipe p, int element) =>
        InteractiveActionHandler.UseAsync(p.Session, new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        Interactives.Initialize(); InteractiveMessages.Load(); InteractiveRegistry.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            foreach (var (other, step) in new[] { (1782, 2419), (1784, 2421), (1785, 2422), (1786, 2423), (1787, 2424), (1788, 2425), (1789, 2426), (1791, 2428), (1792, 2429) })
                log.Restore(other, step, "", finished: true);
            log.Restore(Quest, Step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Seen(p.Session.MapId), x => x.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, p.Session.MapId, (int)spawn.ContextualId));
    }

    static async Task Offers(ClientPipe p, int npc, int reply, int[]? not = null)
    {
        await Open(p, npc);
        Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
        Assert.All(not ?? Array.Empty<int>(), hidden => Assert.DoesNotContain((long)hidden, p.Session.State.LastNpcReplies));
        await NpcHandler.CloseAsync(p.Session);
    }

    static async Task Talk(ClientPipe p, int npc, params int[] replies)
    {
        await Open(p, npc);
        foreach (int reply in replies)
        {
            Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session, new(reply));
        }
    }

    static void Add(int template, int position = Equipment.Bag)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, 1, position, ""));
        Equipment.Add(SessionContext.Current, uid, template, 1, position, "");
    }

    static void Clean()
    {
        NpcSulks.Forget();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
