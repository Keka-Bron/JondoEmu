using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«Un remède draconien» (1786): Siluate's cousin, Rosal's list and Razarbok.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class DraconicRemedyTests
{
    const long Character = 8_900_178_602;
    const int Quest = 1786, Step = 2423;
    const long Siluate = 164103168, Camp = 164102668, Council = 171180032, Field = 142087181;
    const string ToTheCousin = "11541,11542,11543,11544,11545,11546,11547";
    const string ToRosal = ToTheCousin + ",11548,11549,11550,11551,11552,11553,11554";
    static readonly int[] Dragons = { 1787, 1788, 1789, 1791 };

    [Fact]
    public Task Siluate_is_too_busy_without_the_four_primordial_Dofus() => With(Siluate, "", async (p, log) =>
    {
        Add(737, 1); Add(694, 1); Add(739, 1);
        await Talk(p, 3449, 30658);
        Assert.Equal(new[] { 30657L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        Add(7754, 1);
        await Talk(p, 3449, 30658, 30656, 30655, 30654, 30653, 30652, 30651);
        Assert.True(log.ObjectiveDone(11541));
    });

    [Fact]
    public Task Botefon_walks_to_his_cousin_and_is_fetched_again_when_lost() => With(Camp, ToTheCousin, async (p, log) =>
    {
        await Talk(p, 3450, 30709);
        Assert.True(log.ObjectiveDone(11548));
        Assert.Equal(1, Equipment.HowMany(p.Session, 18260));
        Assert.DoesNotContain(Npcs.OnMap(Camp).Where(n => ItemCriteria.Holds(n.Criterion)), n => n.NpcId == 3450);

        await QuestFollowers.TakeAsync(p.Session.Stream!, 18260, 1);
        await Talk(p, 3450, 30709);
        Assert.Equal(1, Equipment.HowMany(p.Session, 18260));

        p.Session.State.MapId = Siluate;
        await Talk(p, 3449, 30661, 30660, 30659);
        Assert.True(log.ObjectiveDone(11549));
        Assert.Equal(0, Equipment.HowMany(p.Session, 18260));
    });

    /// <summary>The four quests' first steps name the same line of Rosal's, so its one reply starts them all.</summary>
    [Fact]
    public Task Rosal_hands_over_the_four_dragons_at_once() => With(Siluate, ToRosal, async (p, log) =>
    {
        Add(18262, 1);
        await Talk(p, 3456, 30743, 30742, 30741, 30753, 30752, 30751, 30750, 30749, 30748, 30747, 30746, 30745);
        Assert.True(log.ObjectiveDone(11555));
        Assert.Equal(0, Equipment.HowMany(p.Session, 18262));
        Assert.All(Dragons, quest => Assert.Null(log.Run(quest)));
        await NpcHandler.CloseAsync(p.Session);

        // Left before the last word: he still has them in the council room.
        p.Session.State.MapId = Council;
        await Talk(p, 3456, 30744);
        Assert.All(Dragons, quest => Assert.False(log.Run(quest)!.Finished));
        await NpcHandler.CloseAsync(p.Session);
        await Open(p, 3456);
        Assert.Equal(new[] { 30740L }, p.Session.State.LastNpcReplies);
    });

    /// <summary>
    /// His twelfth answer ends the step he stands there for and the thirteenth hands the dragons over:
    /// taken off the map in between, the client shut the window on it.
    /// </summary>
    [Fact]
    public Task Rosal_stays_until_he_has_said_it_all() => With(Siluate, ToRosal, async (p, log) =>
    {
        Add(18262, 1);
        long rosal = Assert.Single(Npcs.OnMap(Siluate), x => x.NpcId == 3456).ContextualId;
        await Talk(p, 3456, 30743, 30742, 30741, 30753, 30752, 30751, 30750, 30749, 30748, 30747, 30746, 30745, 30744, 30785);
        Assert.All(Dragons, quest => Assert.False(log.Run(quest)!.Finished));

        Assert.True(await UntilGone(p, rosal));
    });

    /// <summary>The boar the fight drops comes after the map is drawn, and the one on it leaves then.</summary>
    [Fact]
    public Task Razarbok_is_not_left_on_the_map_once_caught() => With(Field, ToRosal + ",11555,11556,11557,11558,11559,11560,11561,11562,11563", async (p, log) =>
    {
        var boar = Assert.Single(Npcs.OnMap(Field), x => x.NpcId == 3459);
        p.Session.State.PendingSlotItems.Add(18270);
        await BonusItemHandler.PlacePendingAsync(p.Session.Stream!);
        Assert.Equal(1, Equipment.HowMany(p.Session, 18270));
        Assert.False(Npcs.VisibleNow(boar));
        await UntilGone(p, boar.ContextualId);
    });

    [Fact]
    public Task Rosal_takes_the_six_ingredients_together() => With(Council, ToRosal + ",11555,11556,11557,11558,11559,11560,11561,11562,11563,11564", async (p, log) =>
    {
        foreach (int quest in Dragons) log.Restore(quest, 0, "", finished: true);
        foreach (int item in new[] { 18263, 18264, 18265, 18266, 18267 }) Add(item, 1);
        await Talk(p, 3456, 30740);
        Assert.Equal(new[] { 30739L }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        Add(18268, 1);
        await Talk(p, 3456, 30740, 30738, 30737);
        Assert.All(Enumerable.Range(11565, 6), objective => Assert.True(log.ObjectiveDone(objective)));
        Assert.All(Enumerable.Range(18263, 6), item => Assert.Equal(0, Equipment.HowMany(p.Session, item)));
    });

    /// <summary>Kalisto's blind look comes back with every fight, from her arrow until the remedy is drunk.</summary>
    [Fact]
    public Task The_curse_returns_with_each_fight_until_the_remedy() => With(Field, ToRosal, (p, log) =>
    {
        Assert.Equal(new[] { 18257 }, RecurringCurses.Due());
        var fight = new FightInstance(9_100_786, Field);
        using (SessionContext.Push(GameSession.SinSocket()))
            FightHandler.BuildPlayerFighter(p.Session, fight);
        Assert.Equal(1, Equipment.HowMany(p.Session, 18257));
        Assert.Empty(RecurringCurses.Due());                   // one at a time

        Clean(); Equipment.LoadFrom(p.Session);
        log.Restore(Quest, Step, ToRosal + ",11555,11565,11566,11567,11568,11569,11570,11819,11571", finished: false);
        Assert.Empty(RecurringCurses.Due());
        return Task.CompletedTask;
    });

    [Fact]
    public void A_curse_without_an_end_is_not_read()
        => Assert.Equal(new[] { (18257, "Qa=1") }, RecurringCurses.Parse("""{ "curses": [ { "item": 18257, "criterion": "Qa=1" }, { "item": 5 } ] }"""));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(1785, 2422, "", finished: true);
            log.Restore(Quest, Step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    /// <summary>Reads what the client is sent up to the actor leaving its map; whether a window closed before.</summary>
    static async Task<bool> UntilGone(ClientPipe p, long actor)
    {
        var codec = new Jondo.Unity.Protocol.Game.Wire.GameCodec();
        bool closed = false;
        while (true)
        {
            var bytes = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(p.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            object? content;
            try { content = codec.Decode(bytes).Content; } catch (Exception) { continue; }
            if (content is Game.DialogLeaveEvent) closed = true;
            if (content is Game.ContextRemoveElementEvent gone && gone.ElementId == actor) return closed;
        }
    }

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Npcs.OnMap(p.Session.MapId), x => x.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, p.Session.MapId, (int)spawn.ContextualId));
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

    static void Add(int template, int quantity, int position = Equipment.Bag)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, position, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, position, "");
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
