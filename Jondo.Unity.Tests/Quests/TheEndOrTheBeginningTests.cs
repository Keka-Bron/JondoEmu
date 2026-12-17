using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Quests;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Tests.Quests;

/// <summary>«La fin... ou le commencement» (2050): what was, what is, what will be, and the three Nordes.</summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class TheEndOrTheBeginningTests
{
    const long Character = 8_900_205_001;
    const int Quest = 2050, Step = 2703;
    const long Graveyard = 190841858, Past = 190842881, Present = 189661704, Future = 189792259, Destiny = 195301384, Dofusarium = 241443329;
    const int Tomb = 515588, Snuffles = 2974, Seer = 20408, Septange = 2802, Ganymede = 7581;
    const string UpToTheCrossing = "14672,14673,14733,14674,14675,14676,14677,14678,14679,14680,14681,14682,14683,14684,14685,14686";

    /// <summary>Snuffles only comes once the tomb has been pressed, and is there for good afterwards.</summary>
    [Fact]
    public Task The_tomb_calls_Snuffles_out() => With(Graveyard, "14672", async (p, log) =>
    {
        Assert.DoesNotContain(Seen(Graveyard), n => n.NpcId == Snuffles);
        await Press(p, Tomb);
        Assert.Single(Seen(Graveyard), n => n.NpcId == Snuffles);
        log.Restore(Quest, Step, "", finished: true);
        Assert.Single(Seen(Graveyard), n => n.NpcId == Snuffles);
    });

    /// <summary>The Third Eye says what it sees (630: the information message of its value) and stays in the bag.</summary>
    [Fact]
    public Task The_third_eye_tells_its_vision_and_is_kept() => With(Past, "14672", async (p, log) =>
    {
        const string effects = "[[630,1021,0,0]]";
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, Seer, 1, Equipment.Bag, effects));
        Equipment.Add(uid, Seer, 1, Equipment.Bag, effects);
        await ItemUseHandler.UseAsync(p.Session, new Game.ObjectUseRequest(checked((int)uid)));
        Assert.Equal(ConnectionProtocol.BuildSystemMessage(1021), await p.Next(Op.Lqn));
        Assert.Equal(1, Equipment.HowMany(Seer));
    });

    /// <summary>
    /// The way chosen is taken with the fight, and kept: whoever loses goes back to the same fight, and
    /// is not asked to choose again.
    /// </summary>
    [Theory]
    [InlineData(-2050011, 5407)]
    [InlineData(-2050012, 5409)]
    [InlineData(-2050013, 5406)]
    [InlineData(-2050014, 5410)]
    [InlineData(-2050015, 5408)]
    [InlineData(-2050016, 5411)]
    public async Task The_way_chosen_is_kept_after_a_defeat(int mark, int avatar)
    {
        foreach (var (norde, again) in new[] { (4641, 40313), (4642, 40361), (4643, 40391) })
        {
            int reply = (int)NpcDialogues.For(norde, Destiny)!.Lines.SelectMany(l => l.Choices).Single(c => c.Marks == mark).Reply;
            await With(Destiny, UpToTheCrossing, async (p, log) =>
            {
                p.Session.State.OpenDialogueNpcId = norde;
                p.Session.State.OpenDialogueMapId = Destiny;
                p.Session.State.OpenDialogueMessage = (int)NpcDialogues.For(norde, Destiny)!.Lines.Single(l => l.Choices.Any(c => c.Reply == reply)).Message;
                p.Session.State.LastNpcReplies = new[] { (long)reply };
                try { await NpcHandler.ReplyAsync(p.Session, new(reply)); }
                finally { FightHandler.LeaveFight(); }
                Assert.True(log.ObjectiveDone(14687));
                Assert.Contains(mark, DatabaseManager.LoadElementsUsed(Character));
                Assert.Contains(mark, p.Session.State.ElementsUsed);

                At(p, Destiny);
                await Open(p, norde);
                Assert.Equal(new[] { (long)again }, p.Session.State.LastNpcReplies.Select(r => (long)r));
                var fight = NpcFights.For(norde, Destiny, again);
                Assert.Equal(avatar, Assert.Single(fight!.Allies).Monster);
                Assert.True(fight.Solo);
            });
        }
    }

    /// <summary>Each guide, and nobody else, thanks the one who chose the way: the title and the aura of that way.</summary>
    [Theory]
    [InlineData(-2050011, 4639, 259, 204)]
    [InlineData(-2050012, 2205, 260, 203)]
    [InlineData(-2050013, 3428, 261, 207)]
    [InlineData(-2050014, 2052, 262, 205)]
    [InlineData(-2050015, Septange, 263, 206)]
    [InlineData(-2050016, 2019, 264, 202)]
    public Task The_guide_of_the_way_gives_the_title_and_the_aura(int mark, int guide, int title, int aura) =>
        With(Destiny, UpToTheCrossing + ",14687,14688", async (p, log) =>
    {
        Assert.Empty(Seen(Destiny));
        p.Session.State.ElementsUsed.Add(mark);
        Assert.Equal(guide, Assert.Single(Seen(Destiny)).NpcId);
        await Open(p, guide);
        while (p.Session.State.OpenDialogueNpcId != 0)
            await NpcHandler.ReplyAsync(p.Session, new((int)p.Session.State.LastNpcReplies[0]));
        Assert.True(log.ObjectiveDone(14689));
        Assert.True(Titles.Knows(Character, title));
        Assert.Contains(aura, p.Session.State.Emotes);
        Assert.Empty(Seen(Destiny));
    });

    /// <summary>
    /// The cave's stairs lead to one of three copies of the receptacle: the sleeping one, the one «Dans
    /// la gueule du dragon» (2048) lights up, and the lit one, whose dragon leads to the Nordes.
    /// </summary>
    [Theory]
    [InlineData(null, false, 207619080L)]
    [InlineData("14624,14625", false, 207621128L)]
    [InlineData("14624,14625,14626,14627", false, 207623176L)]
    [InlineData("", true, 207623176L)]
    public Task The_stairs_lead_to_the_receptacle_of_his_story(string? dragon, bool over, long room) => With(207618056, "14672", async (p, log) =>
    {
        if (dragon != null) log.Restore(2048, 2701, dragon, over);
        await Press(p, 518611);
        Assert.Equal(room, p.Session.MapId);
        if (room != 207623176) return;
        await Press(p, 519727);
        Assert.Equal(195302408, p.Session.MapId);
    });

    /// <summary>The quest ends with Ganymède, before the six eggs.</summary>
    [Fact]
    public Task Ganymede_closes_the_quest() => With(Dofusarium, UpToTheCrossing + ",14687,14688,14689", async (p, log) =>
    {
        await Open(p, Ganymede);
        foreach (int reply in new[] { 77745, 77744, 77743, 77742, 77741 })
        {
            Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(p.Session, new(reply));
        }
        Assert.True(log.Finished(Quest));
    });

    static IEnumerable<Npcs.Spawn> Seen(long map) => Npcs.OnMap(map).Where(n => ItemCriteria.Holds(n.Criterion));

    static void At(ClientPipe p, long map) => p.Session.State.MapId = map;

    static Task Press(ClientPipe p, int element) =>
        InteractiveActionHandler.UseAsync(p.Session, new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null));

    static async Task With(long map, string done, Func<ClientPipe, QuestLog, Task> play)
    {
        DatabaseManager.EnsureProgressionTables(); Titles.Initialize(); Emotes.Load(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); TeleportManager.Initialize(); Npcs.Initialize(); NpcFights.Forget();
        Interactives.Initialize(); InteractiveMessages.Load(); InteractiveRegistry.Initialize();
        if (MobSpawnManager.GetMonsterData(5401) == null) MobSpawnManager.InitializeAndSpawnAll();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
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

    static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;" +
            "DELETE FROM CharacterTitles WHERE CharacterId=$c; DELETE FROM CharacterEmotes WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
