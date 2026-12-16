using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Jondo.Unity.World.Fights;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>
/// The errands of King Nidas's treasurer in Enutrosor (1492 to 1496) and the Drhossil's gallery (1500):
/// who fights, when, and what is offered meanwhile.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class KingNidasErrandsTests
{
    const long Character = 8_900_149_201;
    const long Mine = 131859969, Bank = 129499136, ThroneRoom = 129502208, GalleryExit = 130549760, Outpost = 131597312;
    const int Djo = 2366, Tox = 2367, Mortimort = 2368, Koffrefor = 2413, Richard = 2364, Dian = 2352;
    const int DjoMonster = 3703, Verifier = 15289;

    /// <summary>Djo Lyndien's fall ends the bandits' fight, his two partners still standing; theirs does not.</summary>
    [Fact]
    public async Task The_fall_of_the_leader_wins_the_bandits_fight()
    {
        static Fighter Bandit(long id, int monster) => new()
        {
            Id = id, TeamId = FightInstance.Rojos, CellId = 300 + (int)-id, IsMonster = true, MonsterId = monster,
            Level = 200, MaxHP = 7000, CurrentHP = 7000,
        };
        var fight = new FightInstance(1, 1);
        var player = new Fighter { Id = 10, TeamId = FightInstance.Azules, CellId = 250, Level = 200, MaxHP = 5000, CurrentHP = 5000 };
        var djo = Bandit(-1, DjoMonster);
        var tox = Bandit(-2, 3675);
        fight.AddPlayer(player); fight.AddMonster(djo); fight.AddMonster(tox); fight.AddMonster(Bandit(-3, 3673));
        FightHandler.ApplyRules(fight, player, FightInstance.QuestRules.None with { WinOnFall = DjoMonster });

        tox.CurrentHP = 0;
        await FightHandler.CaenSusInvocadosAsync(null, fight, tox);
        Assert.Equal(-1, fight.WonByEffect);

        djo.CurrentHP = 0;
        await FightHandler.CaenSusInvocadosAsync(null, fight, djo);
        Assert.Equal(FightInstance.Azules, fight.WonByEffect);
    }

    /// <summary>The same monster met anywhere else, summoned or on the players' side wins nothing by falling.</summary>
    [Fact]
    public void Only_the_named_foe_wins_by_falling()
    {
        var fight = new FightInstance(1, 1);
        var djo = new Fighter { Id = -1, TeamId = FightInstance.Rojos, IsMonster = true, MonsterId = DjoMonster };
        Assert.False(fight.WinsByTheFallOf(djo));
        fight.WinOnFall = DjoMonster;
        Assert.True(fight.WinsByTheFallOf(djo));
        Assert.False(fight.WinsByTheFallOf(null));
        Assert.False(fight.WinsByTheFallOf(new Fighter { Id = -2, TeamId = FightInstance.Azules, IsMonster = true, MonsterId = DjoMonster }));
        Assert.False(fight.WinsByTheFallOf(new Fighter { Id = -3, TeamId = FightInstance.Rojos, IsMonster = true, MonsterId = DjoMonster, Invocador = 10 }));
    }

    /// <summary>The bandits are attacked once the three have been heard, from any of them, and Djo leads each time.</summary>
    [Theory]
    [InlineData(Mortimort, 21384)]
    [InlineData(Mortimort, 21387)]
    [InlineData(Djo, 21390)]
    [InlineData(Tox, 21392)]
    public Task The_bandits_are_attacked_once_heard(int npc, int reply) => With(Mine, 1493, 2113, "8394,8395,8396,8397", (p, log) =>
    {
        Assert.Null(NpcFights.For(npc, Mine, reply));
        log.Restore(1493, 2113, "8394,8395,8396,8397,8398", finished: false);
        var fight = NpcFights.For(npc, Mine, reply);
        Assert.NotNull(fight);
        Assert.Equal(new[] { DjoMonster, 3675, 3673 }, fight!.Monsters.Select(m => m.Item1));
        Assert.Equal(DjoMonster, fight.Rules.WinOnFall);
        return Task.CompletedTask;
    });

    /// <summary>The traumatised Koffrefor lets nobody near its watch while the bandits stand; then it is forced open or calmed.</summary>
    [Fact]
    public Task The_koffrefor_waits_for_the_bandits() => With(Mine, 1493, 2113, "8394,8395,8396,8397,8398", async (p, log) =>
    {
        Assert.Equal(new long[] { 21091 }, await Talk(p, Koffrefor, Mine));
        Assert.Null(NpcFights.For(Koffrefor, Mine, 21085));

        log.Restore(1493, 2113, "8394,8395,8396,8397,8398,8399,8400,8401", finished: false);
        Assert.Equal(new long[] { 21085, 21090, 21091 }, await Talk(p, Koffrefor, Mine));
        Assert.Equal(3709, NpcFights.For(Koffrefor, Mine, 21085)!.Monsters.Single().Item1);
        var watch = QuestEngine.Bindings!.Of(8402);
        Assert.Equal(15288, watch!.ItemId);
    });

    /// <summary>The barrels of [1,-4] and [-6,-2] hide one counterfeiter each, the one of [-10,-6] all three, and the other two none.</summary>
    [Theory]
    [InlineData(129368579, 485015, 8404)]
    [InlineData(130547712, 485017, 8406)]
    [InlineData(128975874, 485018, 8407, 3676)]
    [InlineData(130285568, 485016, 8405, 3678)]
    [InlineData(129761538, 485019, 8408, 3676, 3677, 3678)]
    public Task Some_barrels_are_guarded(long map, int barrel, int objective, params int[] guards) => With(map, 1494, 2114, "", async (p, log) =>
    {
        Assert.Null(NpcFights.ForElement(map, barrel, _ => false));          // without the verifier nothing is checked
        Assert.True(await Equipment.GiveAsync(p.ToClient, Verifier, 1));
        var fight = NpcFights.ForElement(map, barrel, _ => false);
        Assert.Equal(guards, fight?.Monsters.Select(m => m.Item1).ToArray() ?? Array.Empty<int>());

        log.Restore(1494, 2114, objective.ToString(), finished: false);
        Assert.Null(NpcFights.ForElement(map, barrel, _ => false));
    });

    /// <summary>A chief spoken to rudely attacks and one spoken to well does not; either way he has been heard.</summary>
    [Theory]
    [InlineData(2372, 129762306, 8416, 3680, 21457, 21459, 21462, 21461, 21460)]
    [InlineData(2373, 129238530, 8417, 3679, 21464, 21465, 21467, 21466)]
    [InlineData(2370, 128975874, 8414, 3682, 21492, 21494, 21496, 21495)]
    public Task Chiefs_offended_attack(int npc, long map, int objective, int monster, int rude, int polite, params int[] way)
        => With(map, 1496, 2116, "8412,8413", async (p, log) =>
    {
        Assert.Equal(monster, NpcFights.For(npc, map, rude)!.Monsters.Single().Item1);
        Assert.Null(NpcFights.For(npc, map, polite));

        Assert.Contains((long)way[0], await Talk(p, npc, map));
        foreach (int reply in way) await NpcHandler.ReplyAsync(p.Session, new(reply));
        Assert.Contains((long)rude, p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(polite));
        Assert.True(log.ObjectiveDone(objective));
        Assert.Null(NpcFights.For(npc, map, rude));

        var choice = NpcDialogues.For(npc, map)!.Lines.SelectMany(l => l.Choices).Single(c => c.Reply == rude);
        Assert.Equal((objective, 0L), (choice.Completes, choice.Next));
    });

    /// <summary>Whoever leaves the treasurer without taking the next errand finds it again at the bank.</summary>
    [Fact]
    public Task The_treasurer_offers_the_errand_again() => With(Bank, 1493, 2113, "", async (p, log) =>
    {
        log.Restore(1492, 2112, "", finished: true);
        log.Restore(1493, 2113, "", finished: true);
        Assert.Equal(new long[] { 21415 }, await Talk(p, Richard, Bank));
        foreach (int reply in new[] { 21415, 21414, 21413 }) await NpcHandler.ReplyAsync(p.Session, new(reply));
        Assert.True(log.Active(1494));
        Assert.Equal(1, Equipment.HowMany(Verifier));
    });

    /// <summary>
    /// The room after the Drhossil offers one way out: the one of Dian's tree. With the shovel brought
    /// back she gives thanks first, and the way out comes on the next line, not twice.
    /// </summary>
    [Fact]
    public Task The_gallery_is_left_by_one_reply() => With(GalleryExit, 1500, 2120, "8434", async (p, log) =>
    {
        Assert.Equal(new long[] { 21586 }, await Talk(p, Dian, GalleryExit));
        await NpcHandler.ReplyAsync(p.Session, new(21586));
        Assert.Equal(new long[] { 21536 }, p.Session.State.LastNpcReplies);
        await NpcHandler.CloseAsync(p.Session);

        log.Restore(1500, 2120, "", finished: true);
        Assert.Equal(new long[] { 21438 }, await Talk(p, Dian, GalleryExit));
    });

    /// <summary>A way out counts when a reply shown leads to it, however many lines on, and not behind a reply that is hidden.</summary>
    [Fact]
    public void A_way_out_is_followed_through_the_replies_shown()
    {
        NpcDialogues.Reload();
        var tree = NpcDialogues.For(Dian, GalleryExit)!;
        long[] exits = { 21536 };
        Assert.True(NpcHandler.LeadsTo(tree, 17955, new long[] { 21536 }, exits));
        Assert.True(NpcHandler.LeadsTo(tree, 17954, new long[] { 21586 }, exits));
        Assert.False(NpcHandler.LeadsTo(tree, 17954, new long[] { 99 }, exits));
        Assert.False(NpcHandler.LeadsTo(null, 17954, new long[] { 21586 }, exits));
    }

    /// <summary>Everybody of these errands stands where the pictures of the guides show them, once.</summary>
    [Theory]
    [InlineData(Outpost, 2378, 256)]
    [InlineData(Outpost, 2342, 403)]
    [InlineData(Outpost, Mortimort, 474)]
    [InlineData(Mine, Djo, 327)]
    [InlineData(Mine, Tox, 286)]
    [InlineData(Mine, Mortimort, 301)]
    [InlineData(Mine, Koffrefor, 285)]
    [InlineData(Bank, 2363, 325)]
    [InlineData(Bank, Richard, 339)]
    [InlineData(131862017, Richard, 395)]
    [InlineData(ThroneRoom, 2369, 301)]
    [InlineData(128975874, 2370, 198)]
    [InlineData(129368578, 2371, 438)]
    [InlineData(129762306, 2372, 149)]
    [InlineData(129238530, 2373, 328)]
    [InlineData(130547712, Dian, 260)]
    public void Everybody_stands_where_the_pictures_show(long map, int npc, int cell)
    {
        Npcs.Initialize();
        Assert.Equal(cell, Npcs.Of(map).Single(n => n.NpcId == npc).Cell);
    }

    static async Task<long[]> Talk(ClientPipe p, int npc, long map)
    {
        var who = Npcs.OnMap(map).Single(n => n.NpcId == npc);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)who.ContextualId));
        return p.Session.State.LastNpcReplies.ToArray();
    }

    static async Task With(long map, int quest, int step, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); Npcs.Initialize(); NpcFights.Forget(); NpcDialogues.Reload();
        if (MobSpawnManager.GetMonsterData(DjoMonster) == null) MobSpawnManager.InitializeAndSpawnAll();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(quest, step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
