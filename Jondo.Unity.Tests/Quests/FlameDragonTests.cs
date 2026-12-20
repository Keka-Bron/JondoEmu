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

/// <summary>«Le dragon des flammes» (1789): the three scales, the guardian of the flames and the seven adepts.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class FlameDragonTests
{
    const long Character = 8_900_178_902;
    const int Quest = 1789, Step = 2426;
    const long Yova = 139992583, Volcano = 57148161, Threshold = 171180034, Cavern = 171180036, Forge = 217055236, Maze = 34473220;
    const int Scale = 18282, StoneKey = 18292, ForgeKey = 18293, Blood = 18265, Dofus = 694;
    const string ToTheVolcano = "11619,11620,11621,11622";
    const string ToTheGuardian = ToTheVolcano + ",11623,11625,11626";
    const string ToIgnemikhal = ToTheGuardian + ",11627,11628,11629,11630";
    const string ToTheAdepts = ToIgnemikhal + ",11631";

    [Fact]
    public Task Yova_wants_the_three_scales_whichever_is_found_first() => With(Yova, "", async (p, log) =>
    {
        await Open(p, 393);
        Assert.DoesNotContain(25558L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        foreach (var (map, element) in new[] { (84411396L, 509476), (206046725L, 519734), (172228614L, 510181) })
        {
            At(p, map);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
            await QuestEngine.OnInteractiveUsedAsync(p.Session, map, element);
        }
        Assert.All(new[] { 11619, 11620, 11621 }, o => Assert.True(log.ObjectiveDone(o)));
        Assert.Equal(3, Equipment.HowMany(p.Session, Scale));
    });

    [Fact]
    public Task The_burning_current_only_blows_once_Yova_has_spoken() => With(Volcano, "11619,11620,11621", async (p, log) =>
    {
        Assert.DoesNotContain(Seen(Volcano), n => n.NpcId == 3488);
        log.Restore(Quest, Step, ToTheVolcano, finished: false);
        await QuestEngine.OnMapEnteredAsync(p.Session, Volcano, 416);
        Assert.True(log.ObjectiveDone(11623));
        await Talk(p, 3488, 31210);
        Assert.Equal((Threshold, 186), (p.Session.MapId, p.Session.State.CellId));
    });

    [Fact]
    public Task The_guardian_of_the_flames_wants_both_keys_and_a_fight() => With(Maze, ToTheGuardian, async (p, log) =>
    {
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Maze, 509483);
        At(p, Forge);
        await QuestEngine.OnInteractiveUsedAsync(p.Session, Forge, 522298);
        Assert.Equal((1, 1), (Equipment.HowMany(p.Session, StoneKey), Equipment.HowMany(p.Session, ForgeKey)));
        Assert.False(log.ObjectiveDone(11627));                // handed over, not only found
        Assert.Null(NpcFights.For(3489, Threshold, 31216));

        At(p, Threshold);
        await Open(p, 3489);
        Assert.DoesNotContain(31219L, p.Session.State.LastNpcReplies);
        Assert.DoesNotContain(31220L, p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(31217));
        Assert.True(log.ObjectiveDone(11627) && log.ObjectiveDone(11628));
        Assert.Equal((0, 0), (Equipment.HowMany(p.Session, StoneKey), Equipment.HowMany(p.Session, ForgeKey)));
        var fight = NpcFights.For(3489, Threshold, 31216);
        Assert.NotNull(fight);
        Assert.Equal((4650, true), (fight!.Monsters.Single().Monster, fight.Solo));
    });

    /// <summary>Whoever has not got the Dofus Pourpre with him is sent back for it.</summary>
    [Theory]
    [InlineData(true, 31228, 82816)]
    [InlineData(false, 82816, 31228)]
    public Task Ignemikhal_asks_to_see_his_egg(bool carried, long offered, long hidden) => With(Cavern, ToIgnemikhal, async (p, log) =>
    {
        if (carried) Add(Dofus);
        await Open(p, 3490);
        Assert.Contains(offered, p.Session.State.LastNpcReplies);
        Assert.DoesNotContain(hidden, p.Session.State.LastNpcReplies);
        Assert.DoesNotContain(31231L, p.Session.State.LastNpcReplies);
    });

    [Theory]
    [InlineData(3491, 212600841, 11632, new[] { 4653, 4651 })]
    [InlineData(3492, 212861697, 11633, new[] { 4657, 4655 })]
    [InlineData(3493, 191102978, 11634, new[] { 4656, 4652 })]
    [InlineData(3494, 90833408, 11635, new[] { 4654, 4653 })]
    [InlineData(3495, 54173995, 11636, new[] { 4656, 4651 })]
    [InlineData(3496, 206309380, 11637, new[] { 4657, 4655 })]
    [InlineData(3497, 88082196, 11638, new[] { 4654, 4652 })]
    public Task Each_city_has_its_adept_until_he_is_beaten(int npc, long map, int objective, int[] foes) => With(map, ToIgnemikhal, async (p, log) =>
    {
        Assert.DoesNotContain(Seen(map), n => n.NpcId == npc);
        log.Restore(Quest, Step, ToTheAdepts, finished: false);

        // Whatever the greeting, its one reply is the same attack.
        var attacks = new HashSet<long>();
        for (int i = 0; i < 200 && attacks.Count < 4; i++)
        {
            await Open(p, npc);
            long reply = Assert.Single(p.Session.State.LastNpcReplies);
            attacks.Add(reply);
            await NpcHandler.CloseAsync(p.Session);
        }
        Assert.Equal(4, attacks.Count);
        Assert.All(attacks, reply =>
        {
            var row = NpcFights.For(npc, map, (int)reply);
            Assert.NotNull(row);
            Assert.True(row!.Solo);
            Assert.Equal(foes, row.Monsters.Select(m => m.Monster));
        });

        var fight = new FightInstance(9_178_901, map);
        fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 500, CurrentHP = 500 });
        foreach (int foe in foes) fight.AddMonster(new Fighter { Id = -foe, TeamId = 1, IsMonster = true, MonsterId = foe, MaxHP = 1, CurrentHP = 0 });
        await QuestWatcher.FightEndedAsync(p.Session, fight, won: true);
        Assert.True(log.ObjectiveDone(objective));
        Assert.Equal(6, Enumerable.Range(11632, 7).Count(o => !log.ObjectiveDone(o)));   // any order, one city each
        Assert.DoesNotContain(Seen(map), n => n.NpcId == npc);
    });

    [Fact]
    public Task Ignemikhal_gives_his_blood_for_the_seven_cities() => With(Cavern, ToTheAdepts + ",11632,11633,11634,11635,11636,11637", async (p, log) =>
    {
        await Open(p, 3490);
        Assert.DoesNotContain(31231L, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);
        log.Restore(Quest, Step, ToTheAdepts + ",11632,11633,11634,11635,11636,11637,11638", finished: false);
        await Talk(p, 3490, 31231, 31230, 31229);
        Assert.True(log.Run(Quest)!.Finished);
        Assert.Equal(1, Equipment.HowMany(p.Session, Blood));
        Assert.Contains(Seen(Volcano), n => n.NpcId == 3488);  // the way stays open afterwards
    });

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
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

    static async Task Open(ClientPipe p, int npc)
    {
        var spawn = Assert.Single(Seen(p.Session.MapId), x => x.NpcId == npc);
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

    static void Add(int template)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, 1, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, 1, Equipment.Bag, "");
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
