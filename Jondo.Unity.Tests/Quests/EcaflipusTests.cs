using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Content;
using Microsoft.Data.Sqlite;
using Xunit;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection(AlmanaxTests.AlmanaxClock)]
public sealed class EcaflipusTests
{
    [Theory]
    [InlineData(1689, 161353986, 3128, 10388, 27072, 27073, 4317,
        new[] { 4291, 4292, 4292, 4293, 4293, 4294, 4294, 4352 })]
    [InlineData(1690, 160958466, 3129, 10395, 27083, 27084, 4318,
        new[] { 4296, 4297, 4297, 4298, 4298, 4299, 4299, 4353 })]
    [InlineData(1691, 161485066, 3130, 10403, 27115, 27116, 4319,
        new[] { 4283, 4284, 4284, 4285, 4285, 4286, 4286, 4354 })]
    public async Task Only_accepting_the_fight_starts_the_eight_attackers(
        int quest, long map, int npc, int firstObjective, int accept, int decline, int agent, int[] enemies)
    {
        long character = 8_906_800_000L + firstObjective;
        QuestEngine.Load();
        DatabaseManager.EnsureProgressionTables();
        await using var pipe = await ClientPipe.OpenAsync(character, character, map);
        using var context = SessionContext.Push(pipe.Session);
        QuestEngine.LoadFrom(character);
        var step = QuestEngine.Book!.Objective(firstObjective)!.StepId;
        var run = QuestEngine.Log!.Restore(quest, step, null, false);
        Assert.Null(NpcFights.For(npc, map, accept));
        run.Done.Add(firstObjective);
        Assert.Null(NpcFights.For(npc, map, decline));
        var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(npc, map, accept));
        Assert.Equal(agent, Assert.Single(fight.Allies).Monster);
        if (quest == 1689) Assert.Equal(agent, fight.ProtectedAlly);
        if (quest == 1691) Assert.True(fight.AlliesMustLive);
        Assert.Equal(enemies, fight.Monsters.Select(m => m.Monster).Order());
        run.Done.Add(firstObjective + 1);
        Assert.Null(NpcFights.For(npc, map, accept));
    }

    [Fact]
    public Task Zeurg_offers_the_mouse_clue_in_the_Osamodas_temple()
    {
        const long character = 8_906_810_569, map = 183762946;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1693, 2329, null, false);
            run.Done.Add(10415);
            var zeurg = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 42);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)zeurg.ContextualId));
            foreach (int reply in new[] { 27414, 27413, 27412, 27411, 27410 })
            {
                Assert.False(log.ObjectiveDone(10569));
                Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(reply));
            }
            Assert.True(log.ObjectiveDone(10569));
            Assert.False(log.ObjectiveDone(10570));
        });
    }

    [Fact]
    public Task Tais_excuse_does_not_replace_searching_the_next_map()
    {
        const long character = 8_906_810_399, map = 160957954;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1690, 2326, null, false);
            run.Done.UnionWith([10395, 10396, 10397]);
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3156);
            run.Done.Add(10398);
            var channen = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 3156);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)channen.ContextualId));
            Assert.Contains(27102L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(10399));
            await NpcHandler.ReplyAsync(pipe.Session, new(27102));
            Assert.True(log.ObjectiveDone(10399));
            Assert.False(log.ObjectiveDone(10400));
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3156);
        });
    }

    [Fact]
    public Task Only_searching_the_nest_after_Leon_gives_one_pair_of_sandals()
    {
        const long character = 8_906_810_391, map = 161220618;
        return WithAgent(character, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1689, 2325, null, false);
            run.Done.UnionWith([10388, 10389]);
            int Sandals() => pipe.Session.State.GetInventoryCopy().Where(i => i.ItemId == 17600).Sum(i => i.Quantity);
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            Assert.Equal(0, Sandals());
            run.Done.Add(10390);
            var nest = Assert.Single(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)nest.ContextualId));
            Assert.Contains(27076L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(10391));
            await NpcHandler.ReplyAsync(pipe.Session, new(27076));
            Assert.True(log.ObjectiveDone(10391));
            Assert.DoesNotContain(Npcs.OnMap(map), npc => npc.NpcId == 3159);
            Assert.False(log.ObjectiveDone(10392));
            Assert.Equal(1, Sandals());
            await NpcHandler.ReplyAsync(pipe.Session, new(27076));
            Assert.Equal(1, Sandals());
        });
    }

    [Theory]
    [InlineData(161220614, 10457, 10620, 27629)]
    [InlineData(161222914, 10621, 10622, 27629)]
    [InlineData(161355012, 10623, 10624, 27627)]
    [InlineData(161356038, 10625, 10626, 27628)]
    [InlineData(161484040, 10627, 10628, 27629)]
    [InlineData(160565248, 10629, 10630, 27624)]
    public Task The_fan_stays_until_the_next_site_so_the_client_can_show_his_story(
        long map, int arrival, int conversation, int reply)
    {
        return WithAgent(8_906_830_000L + arrival, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1707, 2342, null, false);
            run.Done.Add(10457);
            for (int id = 10620; id < conversation; id++) run.Done.Add(id);
            Assert.True(log.ObjectiveDone(arrival));
            var fan = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 3121);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)fan.ContextualId));
            Assert.True(log.ObjectiveDone(conversation));
            Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
            Assert.Contains(Npcs.OnMap(map), n => n.NpcId == 3121);
            run.Done.Add(conversation + 1);
            Assert.DoesNotContain(Npcs.OnMap(map), n => n.NpcId == 3121);
        });
    }

    [Fact]
    public Task Martin_Gals_completed_quest_cannot_hide_Ecalice_at_the_end_of_the_dungeon()
    {
        const long room = 160433152;
        return WithAgent(8_906_810_663, room, async pipe =>
        {
            TeleportManager.Initialize();
            Assert.True(TeleportManager.TryGet(160432128, 502641, out var mouth));
            (long, int) Go() => TeleportHandler.ResolveDestination(mouth, c => ItemCriteria.Holds(c));
            var log = QuestEngine.Log!;
            log.Restore(1706, 0, null, true);
            Assert.True(log.ObjectiveDone(10664));
            var run = log.Restore(1702, QuestEngine.Book!.Objective(10663)!.StepId, null, false);
            run.Done.UnionWith([10422, 10659]);
            Assert.Equal((183242244L, 200), Go());
            run.Done.Add(10660);
            Assert.Equal((room, 214), Go());
            run.Done.Add(10661);
            Assert.DoesNotContain(Npcs.OnMap(room), n => n.NpcId == 3183);
            run.Done.Add(10662);
            Assert.Equal((room, 214), Go());
            var ecalice = Assert.Single(Npcs.OnMap(room), n => n.NpcId == 3183);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, room, (int)ecalice.ContextualId));
            Assert.Contains(27702L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(27702));
            Assert.True(log.Finished(1702));
            Assert.Equal((183242244L, 200), Go());
        });
    }

    [Fact]
    public Task The_solo_trap_is_available_on_the_first_map_snapshot_until_victory()
    {
        const long room = 163316740;
        return WithAgent(8_906_810_460, room, pipe =>
        {
            NpcFights.Fight? Trap() => NpcFights.ForElement(room, 503200, pipe.Session.State.ElementsUsed.Contains);
            Assert.Null(Trap());
            var run = QuestEngine.Log!.Restore(1712, QuestEngine.Book!.Objective(10459)!.StepId, null, false);
            Assert.Null(Trap());
            run.Done.Add(10458);
            var trap = Assert.IsType<NpcFights.Fight>(Trap());
            Assert.True(trap.Solo);
            Assert.Equal(-1, trap.ElementType);
            Assert.Equal(450, trap.PlayerCell);
            Assert.Equal(new[] { 315 }, trap.MonsterCells);
            Assert.Equal(new[] { 6514, 6515 }, trap.Rules.Grants);
            run.Done.Add(10459);
            Assert.NotNull(Trap());
            run.Done.Add(10460);
            Assert.Null(Trap());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task Pierre_can_reopen_the_trap_room_until_the_chest_is_searched()
    {
        const long outside = 161481988;
        return WithAgent(8_906_810_459, outside, async pipe =>
        {
            var run = QuestEngine.Log!.Restore(1712, QuestEngine.Book!.Objective(10459)!.StepId, null, false);
            run.Done.UnionWith([10458, 10459]);
            var pierre = Assert.Single(Npcs.OnMap(outside), n => n.NpcId == 3168);
            async Task Open() => await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, outside, (int)pierre.ContextualId));
            await Open();
            Assert.Contains(27245L, pipe.Session.State.LastNpcReplies);
            Assert.False(QuestEngine.Log!.ObjectiveDone(10460));
            run.Done.UnionWith([10460, 10461, 10462]);
            await Open();
            Assert.DoesNotContain(27245L, pipe.Session.State.LastNpcReplies);
        });
    }

    [Theory]
    [InlineData(1700, 161486084, 3183, 10648, 27693)]
    [InlineData(1712, 161483012, 3170, 10474, 27258)]
    public Task A_lost_fight_can_be_restarted_without_repeating_the_previous_objective(
        int quest, long map, int npc, int conversation, int retry)
    {
        return WithAgent(8_906_830_000L + conversation, map, async pipe =>
        {
            var run = QuestEngine.Log!.Restore(quest, QuestEngine.Book!.Objective(conversation)!.StepId, null, false);
            if (quest == 1712)
            {
                Assert.DoesNotContain(Npcs.OnMap(map), n => n.NpcId == 3170 || n.NpcId == 3172);
                run.Done.Add(10473);
            }
            else run.Done.Add(10643);
            run.Done.Add(conversation);
            var actor = Assert.Single(Npcs.OnMap(map), n => n.NpcId == npc);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)actor.ContextualId));
            Assert.Contains((long)retry, pipe.Session.State.LastNpcReplies);
            var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(npc, map, retry));
            if (quest == 1712) Assert.DoesNotContain(17709, fight.WinItems);
            Assert.False(QuestEngine.Log!.ObjectiveDone(conversation + 1));
            run.Done.Add(conversation + 1);
            Assert.DoesNotContain(Npcs.OnMap(map), n => n.NpcId == npc);
            if (quest == 1712) Assert.Single(Npcs.OnMap(map), n => n.NpcId == 3172);
        });
    }

    [Fact]
    public Task The_lady_offers_the_guard_fight_again_after_an_interrupted_trial()
    {
        const long court = 163315712;
        return WithAgent(8_906_810_555, court, async pipe =>
        {
            var run = QuestEngine.Log!.Restore(1701, QuestEngine.Book!.Objective(10655)!.StepId, null, false);
            run.Done.UnionWith([10421, 10651, 10652, 10653, 10654]);
            var lady = Assert.Single(Npcs.OnMap(court), n => n.NpcId == 3125);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, court, (int)lady.ContextualId));
            Assert.Contains(27807L, pipe.Session.State.LastNpcReplies);
            Assert.NotNull(NpcFights.For(3125, court, 27807));
            Assert.False(QuestEngine.Log!.ObjectiveDone(10655));
            run.Done.Add(10655);
            Assert.Null(NpcFights.For(3125, court, 27807));
        });
    }

    [Fact]
    public Task The_refuge_requires_Ecalice_and_releases_the_follower_on_arrival()
    {
        const long outside = 161481986, refuge = 160565248;
        return WithAgent(8_906_810_657, outside, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1701, QuestEngine.Book!.Objective(10657)!.StepId, null, false);
            run.Done.UnionWith([10421, 10651, 10652, 10653, 10654, 10655, 10656]);
            int Followers() => Equipment.HowMany(pipe.Session, 17571);
            Assert.Equal(0, Followers());
            await QuestEngine.OnMapEnteredAsync(pipe.Session, refuge, 854);
            Assert.False(log.ObjectiveDone(10657));
            var ecalice = Assert.Single(Npcs.OnMap(outside), n => n.NpcId == 3183);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, outside, (int)ecalice.ContextualId));
            Assert.Contains(27699L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(27699));
            Assert.Equal(1, Followers());
            await QuestEngine.OnMapEnteredAsync(pipe.Session, refuge, 854);
            Assert.True(log.ObjectiveDone(10657));
            Assert.Equal(0, Followers());
            Assert.False(log.ObjectiveDone(10658));
            Assert.Single(Npcs.OnMap(refuge), n => n.NpcId == 3183);
        });
    }

    [Fact]
    public Task Only_Dominos_account_of_Chagun_unlocks_the_interviews()
    {
        const long map = 163317762;
        return WithAgent(8_906_810_672, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            log.Restore(1711, 2349, null, false);
            Assert.False(log.ObjectiveDone(10672));
            log.Restore(1699, 0, null, true);
            var domino = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 3092);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)domino.ContextualId));
            foreach (int reply in new[] { 27883, 27882 })
            {
                Assert.False(log.ObjectiveDone(10672));
                Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
                await NpcHandler.ReplyAsync(pipe.Session, new(reply));
            }
            Assert.True(log.ObjectiveDone(10672));
            Assert.False(log.ObjectiveDone(10673));
        });
    }

    [Fact]
    public Task The_last_visit_shows_the_fans_story_before_the_reward_dialogue()
    {
        const long map = 160958465;
        return WithAgent(8_906_830_034, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1707, 2342, null, false);
            run.Done.Add(10457);
            run.Done.UnionWith(Enumerable.Range(10620, 14));
            var fan = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 3121);
            async Task Open() => await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)fan.ContextualId));
            await Open();
            Assert.True(log.ObjectiveDone(10634));
            Assert.Contains(27632L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(27635L, pipe.Session.State.LastNpcReplies);
            run.Done.UnionWith([10635, 10636, 10637]);
            await Open();
            Assert.Contains(27635L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(27632L, pipe.Session.State.LastNpcReplies);
        });
    }

    [Fact]
    public Task The_fire_keeper_is_present_when_the_first_map_snapshot_precedes_discovery()
    {
        return WithAgent(8_906_810_425, 160959745, _ =>
        {
            var groups = MobGroupContent.Load(Jondo.Unity.Launcher.Paths.ContentFile(MobGroupContent.AuthoredFile));
            Assert.True(groups.TryGet(new MobGroupKey(160959745, -1698001), out var keeper));
            Assert.Equal(4320, Assert.Single(keeper.Value.Members).MonsterId);
            bool Visible() => ItemCriteria.Holds(keeper.Value.Criterion);
            var run = QuestEngine.Log!.Restore(1698, QuestEngine.Book!.Objective(10425)!.StepId, null, false);
            run.Done.Add(10423);
            Assert.False(Visible());
            run.Done.Add(10424);
            Assert.True(Visible());
            run.Done.Add(10425);
            Assert.True(Visible());
            run.Done.UnionWith([10426, 10427]);
            Assert.False(Visible());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public Task The_mausoleum_only_routes_to_the_guardian_until_victory()
    {
        return WithAgent(8_906_810_616, 160956929, pipe =>
        {
            TeleportManager.Initialize();
            Assert.True(TeleportManager.TryGet(160956929, 502542, out var entrance));
            Assert.True(TeleportManager.TryGet(163315714, 502544, out var exit));
            var groups = MobGroupContent.Load(Jondo.Unity.Launcher.Paths.ContentFile(MobGroupContent.AuthoredFile));
            Assert.True(groups.TryGet(new MobGroupKey(163315714, -1699001), out var guardian));
            Assert.Equal(4343, Assert.Single(guardian.Value.Members).MonsterId);
            bool Visible() => ItemCriteria.Holds(guardian.Value.Criterion);
            static (long, int) Go(InteractiveTeleport door) =>
                TeleportHandler.ResolveDestination(door, c => ItemCriteria.Holds(c));
            Assert.Equal((163316738L, 199), Go(entrance));
            var run = QuestEngine.Log!.Restore(1699, 2333, null, false);
            Assert.Equal((163316738L, 199), Go(entrance));
            Assert.False(Visible());
            run.Done.UnionWith([10419, 10613, 10611, 10612, 10614]);
            Assert.Equal((163315714L, 213), Go(entrance));
            Assert.True(Visible());
            run.Done.Add(10615);
            Assert.True(Visible());
            Assert.Equal((163315714L, 213), Go(entrance));
            Assert.Equal((160956929L, 330), Go(exit));
            run.Done.Add(10616);
            Assert.False(Visible());
            Assert.Equal((163316738L, 199), Go(entrance));
            Assert.Equal((163316738L, 199), Go(exit));
            run.Done.Add(10617);
            Assert.Equal((160956929L, 330), Go(exit));
            return Task.CompletedTask;
        });
    }

    [Theory]
    [InlineData(3134, 27825, 4361, 10666, 3135, 27830)]
    [InlineData(3135, 27828, 4360, 10665, 3134, 27827)]
    public Task Luck_requires_one_victory_then_the_other_npc_pays(
        int opponent, int attack, int monster, int objective, int patron, int collect)
    {
        const long map = 161220622;
        return WithAgent(8_906_820_000L + objective, map, async pipe =>
        {
            var log = QuestEngine.Log!;
            var run = log.Restore(1706, 2341, null, false);
            Assert.Null(NpcFights.For(opponent, map, attack));
            var martin = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 3134);
            await NpcHandler.InteractAsync(pipe.Session,
                new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)martin.ContextualId));
            Assert.Contains(27816L, pipe.Session.State.LastNpcReplies);
            Assert.DoesNotContain(27824L, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(27816));
            run.Done.UnionWith([10456, 10664]);
            var fight = Assert.IsType<NpcFights.Fight>(NpcFights.For(opponent, map, attack));
            Assert.Equal(monster, Assert.Single(fight.Monsters).Monster);
            Assert.Equal(monster, QuestEngine.Book!.Objective(objective)!.Parameters[0]);
            async Task Open()
            {
                var npc = Assert.Single(Npcs.OnMap(map), n => n.NpcId == patron);
                await NpcHandler.InteractAsync(pipe.Session,
                    new Jondo.Unity.Protocol.Game.NpcGenericActionRequest(Npcs.Talk, map, (int)npc.ContextualId));
            }
            await Open();
            Assert.DoesNotContain((long)collect, pipe.Session.State.LastNpcReplies);
            run.Done.Add(objective);
            Assert.Null(NpcFights.For(3134, map, 27825));
            Assert.Null(NpcFights.For(3135, map, 27828));
            await Open();
            Assert.Contains((long)collect, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new(collect));
            Assert.True(log.Finished(1706));
        });
    }

    private static async Task WithAgent(long character, long map, Func<ClientPipe, Task> test)
    {
        QuestEngine.Load();
        QuestEngine.ReloadContent();
        DatabaseManager.EnsureProgressionTables();
        if (MapManager.Maps.Count == 0) MapManager.Initialize();
        Npcs.Initialize();
        NpcDialogues.Reload();

        void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var cmd = db.CreateCommand();
            cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$id; " +
                              "DELETE FROM CharacterItems WHERE CharacterId=$id;";
            cmd.Parameters.AddWithValue("$id", character);
            cmd.ExecuteNonQuery();
        }

        Clean();
        try
        {
            await using var pipe = await ClientPipe.OpenAsync(character, character, map);
            using var context = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(character);
            await test(pipe);
        }
        finally { Clean(); }
    }
}
