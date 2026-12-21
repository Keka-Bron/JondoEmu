using System;
using System.Linq;
using System.Threading.Tasks;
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

/// <summary>
/// Quest and NPC reports from the bug channel: «Shushu et Lulu» (1201), «Pinta Gone veut se remplir
/// de bière Bwork» (161), «Le Guide du Roublard» (208), «Manque de moule» (166) and the Trool fair's tents.
/// </summary>
[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class DiscordD19QuestTests
{
    const long Character = 8_900_019_001, Other = 8_900_019_002;
    const long Tavern = 192413696, MarpHouse = 192675842;
    const string GilouDelivered = "6762,6763,6764,6765,6766,6767,6768";

    [Fact]
    public Task Marp_house_is_only_discovered_after_telling_Gralahad_in_the_tavern() => With(1201, 1818, MarpHouse, GilouDelivered, async (p, log) =>
    {
        await QuestEngine.OnMapEnteredAsync(p.Session, MarpHouse, 0);
        Assert.False(log.ObjectiveDone(6770));
        Assert.False(Here(MarpHouse, 1904));

        p.Session.State.MapId = Tavern;
        Assert.True(Here(Tavern, 1904));
        await Talk(p, 1904, 15591);
        Assert.True(log.ObjectiveDone(6769));
        Assert.False(Here(Tavern, 1904));

        p.Session.State.MapId = MarpHouse;
        await QuestEngine.OnMapEnteredAsync(p.Session, MarpHouse, 0);
        Assert.True(log.ObjectiveDone(6770));
        Assert.True(Here(MarpHouse, 1904));
        await Open(p, 1904);
        Assert.Contains(15592L, p.Session.State.LastNpcReplies);
    });

    /// <summary>A log from before the fix, the house ticked first: the tavern still offers the news, never the fight.</summary>
    [Fact]
    public Task A_house_discovered_too_early_still_lets_Gralahad_hear_the_news() => With(1201, 1818, Tavern, GilouDelivered + ",6770", async (p, log) =>
    {
        await Open(p, 1904);
        Assert.Contains(15591L, p.Session.State.LastNpcReplies);
        Assert.DoesNotContain(15592L, p.Session.State.LastNpcReplies);
    });

    [Fact]
    public Task Bworknroll_is_only_asked_for_the_recipe_once_both_places_are_found() => With(161, 319, 104858117, "665", async (p, log) =>
    {
        await Open(p, 6711);
        Assert.DoesNotContain(67699L, p.Session.State.LastNpcReplies);
    });

    [Fact]
    public Task Bworknroll_hands_over_the_recipe_at_the_end_of_his_lines() => With(161, 319, 104858117, "665,666", async (p, log) =>
    {
        await Talk(p, 6711, 67699, 67698);
        Assert.Equal(1, Equipment.HowMany(p.Session, 8509));
        Assert.NotEqual(319, log.Run(161)!.StepId);
    });

    [Fact]
    public Task Seth_waits_before_the_Rogue_temple_once_Yse_has_sent_him() => With(208, 385, 82314240, "828", async (p, log) =>
    {
        Assert.False(Here(82314240, 894));
        log.Restore(208, 385, "828,829", finished: false);
        Assert.True(Here(82314240, 894));

        log.Restore(208, 385, "828,829,5460", finished: true);
        await Open(p, 894);
        Assert.Equal(new[] { 3419L, 3421L }, p.Session.State.LastNpcReplies);
    });

    /// <summary>«Manque de moule»: the iron scissors cut a Touffe de Sadida off another character who is a Sadida, on the same map.</summary>
    [Fact]
    public Task The_iron_scissors_cut_a_Sadida_lock_off_a_Sadida_beside_you() => With(166, 0, Tavern, "", async (p, log) =>
    {
        await using var sadida = await ClientPipe.OpenAsync(Other, Other, Tavern);
        sadida.Session.State.Breed = 10;
        long uid = Add(p.Session, 19740, 1);

        await ItemOnCharacterHandler.UseAsync(p.Session, new Game.ObjectUseOnCharacterRequest(Character, (int)uid));
        Assert.Equal(0, Equipment.HowMany(p.Session, 6688));
        await ItemOnCharacterHandler.UseAsync(p.Session, new Game.ObjectUseOnCharacterRequest(Other, (int)uid));
        Assert.Equal(1, Equipment.HowMany(p.Session, 6688));
    });

    [Fact]
    public Task Leonzi_shows_his_tent_and_its_flap_leads_back_out() => With(72, 0, 139724293, "", async (p, log) =>
    {
        Assert.Equal(456, Assert.Single(Npcs.OnMap(139724293), n => n.NpcId == 197).Cell);
        await Talk(p, 197, 75200);
        Assert.Equal(139990533, p.Session.MapId);
        Assert.Equal(491, p.Session.State.CellId);

        Assert.True(TeleportManager.TryGet(139990533, 535739, out var flap));
        Assert.Equal((184, 139724293L, 483), (flap.SkillId, flap.DestinationMapId, flap.DestinationCellId));
        Assert.True(TeleportManager.TryGet(139723267, 537151, out var blops));
        Assert.Equal((184, 139994635L, 464), (blops.SkillId, blops.DestinationMapId, blops.DestinationCellId));
        Assert.True(TeleportManager.TryGet(139994635, 537149, out var back));
        Assert.Equal(139723267, back.DestinationMapId);
    });

    /// <summary>With step 0 nothing is restored: the character does not have the quest.</summary>
    static async Task With(int quest, int step, long map, string done, Func<ClientPipe, QuestLog, Task> play)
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
            if (step != 0) log.Restore(quest, step, done, finished: false);
            await play(p, log);
        }
        finally { Clean(); }
    }

    /// <summary>Whether the NPC stands on that map for this character: OnMap only lists the spawns whose criterion holds.</summary>
    static bool Here(long map, int npc) => Npcs.OnMap(map).Any(n => n.NpcId == npc);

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

    static long Add(GameSession session, int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, session.CharacterId, template, quantity, Equipment.Bag, ""));
        Equipment.Add(session, uid, template, quantity, Equipment.Bag, "");
        return uid;
    }

    static void Clean()
    {
        NpcSulks.Forget();
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId IN ($c,$o); DELETE FROM CharacterItems WHERE CharacterId IN ($c,$o); DELETE FROM CharacterElements WHERE CharacterId IN ($c,$o);";
        cmd.Parameters.AddWithValue("$c", Character); cmd.Parameters.AddWithValue("$o", Other); cmd.ExecuteNonQuery();
    }
}
