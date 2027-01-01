using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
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
public sealed class TebesOcreAmberTests
{
    const long Character = 8_900_244_404;
    const int Quest = 2444, Step = 3100, Egg = 26368, Amber = 26369;
    const long BossMap = 149165056, Clearing = 221249536;
    const int AmberTaken = -2444003, BirdsDefeated = -2444002;

    [Fact]
    public async Task Queen_Nyee_native_loot_awards_exactly_one_black_egg()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize(); DungeonManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, BossMap);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "18475,18476,18477", finished: false);
            var drop = Assert.Single(DatabaseManager.GetMonsterDrops(3996, 0), d => d.ObjectId == Egg);
            Assert.Equal(100d, drop.PercentDrop);
            var f = new FightInstance(Character, BossMap, 0);
            f.AddPlayer(new Fighter { Id=Character, Level=200, MaxHP=1000, CurrentHP=1000 });
            f.AddMonster(new Fighter { Id=-1, MonsterId=3996, IsMonster=true, GradeIndex=0, Level=90, MaxHP=100, CurrentHP=0 });
            Assert.True(FightHandler.SeLoLleva(p.Session, f, drop.ReceiverCriterion, _ => 0, 3996));
            Assert.False(FightHandler.SeLoLleva(p.Session, f, drop.ReceiverCriterion, i => i == Egg ? 1 : 0, 3996));
            Assert.True(await FightHandler.CheckFightOverAsync(p.ToClient, f));
            Assert.True(log.ObjectiveDone(18478));
            Assert.Equal(1, Equipment.HowMany(p.Session, Egg));
            await QuestEngine.OnGatheredAsync(p.Session, Egg, BossMap);
            Assert.Equal(1, Equipment.HowMany(p.Session, Egg));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Black_egg_objective_requires_actual_loot_on_its_map_and_prior_negotiation()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, BossMap);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "18475,18476", finished: false);
            await QuestEngine.OnGatheredAsync(p.Session, Egg, BossMap);
            Assert.False(log.ObjectiveDone(18478));
            Add(Egg, 1);
            await QuestEngine.OnGatheredAsync(p.Session, Egg, BossMap);
            Assert.False(log.ObjectiveDone(18478));
            log.Run(Quest)!.Done.Add(18477);
            await QuestEngine.OnGatheredAsync(p.Session, Egg, Clearing);
            Assert.False(log.ObjectiveDone(18478));
            await QuestEngine.OnGatheredAsync(p.Session, Egg, BossMap);
            Assert.True(log.ObjectiveDone(18478));
            Assert.Equal(1, Equipment.HowMany(p.Session, Egg));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Ancestral_amber_is_taken_once_and_returned_only_after_the_birds()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Clearing);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "18475,18476,18477,18478,18479", finished: false);
            // The test fixture represents the workshop's actual crafted output.
            Add(Amber, 1);
            p.Session.State.Workshop = new WorkshopHandler.Bench();
            p.Session.State.Workshop.Made.Add(Amber, 1);
            await WorkshopHandler.CloseAsync(p.Session);
            Assert.True(log.ObjectiveDone(18578));
            await Open(p, 50643);
            await Reply(p, 67889);
            Assert.True(log.ObjectiveDone(18481));
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
            // Closing the window here must not skip the confiscation.
            await NpcHandler.CloseAsync(p.Session);
            await Open(p, 50644);
            await Reply(p, 67887);
            Assert.Equal(0, Equipment.HowMany(p.Session, Amber));
            Assert.Contains(AmberTaken, p.Session.State.ElementsUsed);
            await NpcHandler.CloseAsync(p.Session);
            await Open(p, 50646);
            Assert.Contains(67890L, p.Session.State.LastNpcReplies);
            Assert.DoesNotContain(67875L, p.Session.State.LastNpcReplies);
            // Isolated fixture for the server's post-victory mark; no live character is changed.
            p.Session.State.ElementsUsed.Add(BirdsDefeated);
            await NpcHandler.CloseAsync(p.Session);
            await Open(p, 50635);
            await Reply(p, 67879);
            Assert.True(log.ObjectiveDone(18482));
            await Reply(p, 67878);
            await Reply(p, 67875);
            Assert.True(log.ObjectiveDone(18483));
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
            await NpcHandler.CloseAsync(p.Session);
            await Open(p, 50637);
            Assert.DoesNotContain(67875L, p.Session.State.LastNpcReplies);
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Enchanted_amber_is_really_crafted_from_the_five_materials_and_credited_on_close()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        SkillManager.Initialize(); RecipeManager.Initialize();
        Almanax.Reset();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Clearing);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "18475,18476,18477,18478,18479", finished: false);
            var ingredients = new[] { (463,30), (464,6), (1660,6), (1528,6), (2540,1) };
            foreach (var (item, count) in ingredients) Add(item, count);
            await WorkshopHandler.OpenAsync(p.Session, 524200, 401);
            Assert.NotNull(p.Session.State.Workshop);
            var recipe = Amber;
            await WorkshopHandler.SelectRecipeAsync(p.Session, recipe);
            Assert.Equal(5, p.Session.State.Workshop!.Slots.Count);
            // The instruction item is a real condition of the client recipe.
            await WorkshopHandler.CraftAsync(p.Session, true);
            Assert.Equal(0, Equipment.HowMany(p.Session, Amber));
            foreach (var (item, count) in ingredients) Assert.Equal(count, Equipment.HowMany(p.Session, item));
            Add(26685, 1);
            // The actual craft packet cannot create an item if any required material is missing.
            await Equipment.TakeAsync(p.Session, 2540, 1);
            await WorkshopHandler.SelectRecipeAsync(p.Session, recipe);
            await WorkshopHandler.CraftAsync(p.Session, true);
            Assert.Equal(0, Equipment.HowMany(p.Session, Amber));
            Add(2540, 1);
            await WorkshopHandler.SelectRecipeAsync(p.Session, recipe);
            Assert.True(await WorkshopHandler.CraftAsync(p.Session, true));
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
            foreach (var (item, _) in ingredients) Assert.Equal(0, Equipment.HowMany(p.Session, item));
            Assert.False(log.ObjectiveDone(18578));
            await WorkshopHandler.CloseAsync(p.Session);
            Assert.True(log.ObjectiveDone(18578));
            QuestEngine.LoadFrom(Character);
            Assert.True(QuestEngine.Log!.ObjectiveDone(18578));
            await WorkshopHandler.CloseAsync(p.Session);
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Amber_purification_requires_wearing_the_ocre_ring_and_is_not_repeatable()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, Clearing);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "18475,18476,18477,18478,18479,18578,18481,18482,18483", finished: false);
            Add(Amber, 1);
            Add(26366, 1);
            long uid = Equipment.All(p.Session).Single(i => i.Template == Amber).Uid;
            var use = new Game.ObjectUseRequest(checked((int)uid));
            await ItemUseHandler.UseAsync(p.Session, use);
            Assert.False(log.ObjectiveDone(18484));
            Assert.Equal(1, Equipment.HowMany(p.Session, Amber));
            Assert.Equal(0, Equipment.HowMany(p.Session, 26370));
            Assert.True(Equipment.Move(p.Session, Equipment.All(p.Session).Single(i => i.Template == 26366).Uid, 4));
            await ItemUseHandler.UseAsync(p.Session, use);
            Assert.True(log.ObjectiveDone(18484));
            Assert.Equal(0, Equipment.HowMany(p.Session, Amber));
            Assert.Equal(1, Equipment.HowMany(p.Session, 26370));
            await ItemUseHandler.UseAsync(p.Session, use);
            Assert.Equal(1, Equipment.HowMany(p.Session, 26370));
            await QuestEngine.OnMapEnteredAsync(p.Session, Clearing, 300);
            Assert.False(log.ObjectiveDone(18485));
            p.Session.State.MapId = 147850754;
            await QuestEngine.OnMapEnteredAsync(p.Session, 147850754, 285);
            Assert.True(log.ObjectiveDone(18485));
            Assert.False(log.Finished(Quest));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Seal_requires_the_real_enchanterelle_alteration_and_hell_mina_marker()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize();
        const long map = 220729859;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            QuestEngine.Log!.Restore(2446, 3102, "18501,18502", finished: false);
            var seal = Assert.Single(Npcs.Of(map), n => n.NpcId == 6680);
            Assert.True(CriterionActors.NamesAlterations(seal.Criterion, new[] {80}));
            Assert.False(CriterionActors.NamesAlterations(seal.Criterion, new[] {8}));
            Assert.False(CriterionActors.Names(seal.Criterion, new[] {80}));
            Assert.False(Npcs.VisibleNow(seal));
            Add(26716, 1);
            Add(26715, 1);
            Assert.False(Npcs.VisibleNow(seal));
            await Equipment.TakeAsync(p.Session, 26715, 1);
            Add(26710, 1);
            var uid = Equipment.All(p.Session).Single(i => i.Template == 26710).Uid;
            await ItemUseHandler.UseAsync(p.Session, new Game.ObjectUseRequest(checked((int)uid)));
            Assert.True(Alterations.Has(Character, 80));
            Assert.Equal(0, Equipment.HowMany(p.Session, 26710));
            Assert.True(Npcs.VisibleNow(seal));
            await Equipment.TakeAsync(p.Session, 26716, 1);
            Assert.False(Npcs.VisibleNow(seal));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Seal_reply_requires_and_consumes_three_purified_ambers_once()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize();
        const long map = 220729859;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2446, 3102, "18501,18502,18503,18505", finished: false);
            Add(26716, 1); Add(26710, 1);
            await ItemUseHandler.UseAsync(p.Session, new Game.ObjectUseRequest(checked((int)Equipment.All(p.Session).Single(i => i.Template == 26710).Uid)));
            Add(26367, 1); Add(26370, 1);
            var seal = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 6680);
            var talk = new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)seal.ContextualId);
            await NpcHandler.InteractAsync(p.Session, talk);
            Assert.DoesNotContain(68008L, p.Session.State.LastNpcReplies);
            Assert.Empty(await QuestEngine.OnReplyChosenAsync(p.Session, 68008));
            Assert.Equal(1, Equipment.HowMany(p.Session, 26367));
            Assert.Equal(1, Equipment.HowMany(p.Session, 26370));
            await NpcHandler.CloseAsync(p.Session);
            Add(26372, 1);
            await NpcHandler.InteractAsync(p.Session, talk);
            await Reply(p, 68008);
            Assert.True(log.ObjectiveDone(18506));
            foreach (int i in new[] {26367,26370,26372}) Assert.Equal(0, Equipment.HowMany(p.Session, i));
            Assert.Empty(await QuestEngine.OnReplyChosenAsync(p.Session, 68008));
            Assert.False(log.Finished(2446));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Karnhell_capture_reply_requires_the_net_equipped()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); Npcs.Initialize(); MapManager.Initialize();
        const long map = 220989443;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            QuestEngine.Log!.Restore(2451, 3107, "18565,18566,18567,18569,18570", finished: false);
            Add(32521, 1);
            var npc = Assert.Single(Npcs.OnMap(map), n => n.NpcId == 6717);
            var talk = new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)npc.ContextualId);
            await NpcHandler.InteractAsync(p.Session, talk);
            Assert.Equal(50749L, p.Session.State.OpenDialogueMessage);
            Assert.DoesNotContain(81506L, p.Session.State.LastNpcReplies);
            Assert.Contains(67986L, p.Session.State.LastNpcReplies);
            await NpcHandler.CloseAsync(p.Session);
            Assert.True(Equipment.Move(p.Session, Equipment.All(p.Session).Single(i => i.Template == 32521).Uid, RideCapture.ConsumableSlot));
            await NpcHandler.InteractAsync(p.Session, talk);
            Assert.Contains(81506L, p.Session.State.LastNpcReplies);
            Assert.DoesNotContain(67986L, p.Session.State.LastNpcReplies);
            Assert.False(QuestEngine.Log!.ObjectiveDone(18571));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Three_trolls_must_be_defeated_together_on_the_quest_map()
    {
        DatabaseManager.EnsureProgressionTables(); Clean();
        QuestEngine.Load(); QuestEngine.ReloadContent(); MapManager.Initialize();
        const long map = 155976192;
        try
        {
            await using var p = await ClientPipe.OpenAsync(Character, Character, map);
            using var scope = SessionContext.Push(p.Session);
            p.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(2445, 3101, "18487,18488,18489,18490,18491,18492,18493,18494", finished: false);
            async Task Win(long m, params int[] monsters)
            {
                var f = new FightInstance(Character, m, 0);
                f.AddPlayer(new Fighter { Id=Character, Level=200, MaxHP=1000, CurrentHP=1000 });
                for (int i = 0; i < monsters.Length; i++)
                    f.AddMonster(new Fighter { Id=-i-1, MonsterId=monsters[i], IsMonster=true, GradeIndex=0, Level=90, MaxHP=100, CurrentHP=0 });
                await QuestWatcher.FightEndedAsync(p.Session, f, true);
            }
            await Win(map, 6913);
            Assert.False(log.ObjectiveDone(18495));
            await Win(map, 6914, 6915);
            Assert.False(log.ObjectiveDone(18495));
            await Win(map+1, 6913, 6914, 6915);
            Assert.False(log.ObjectiveDone(18495));
            await Win(map, 6913, 6914, 6915);
            Assert.True(log.ObjectiveDone(18495));
        }
        finally { Clean(); }
    }

    static async Task Open(ClientPipe p, long message)
    {
        var npc = Assert.Single(Npcs.OnMap(Clearing), n => n.NpcId == 2863);
        await NpcHandler.InteractAsync(p.Session, new Game.NpcGenericActionRequest(Npcs.Talk, Clearing, (int)npc.ContextualId));
        Assert.Equal(message, p.Session.State.OpenDialogueMessage);
    }

    static async Task Reply(ClientPipe p, int reply)
    {
        Assert.Contains((long)reply, p.Session.State.LastNpcReplies);
        await NpcHandler.ReplyAsync(p.Session, new(reply));
    }

    static void Add(int template, int quantity)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, template, quantity, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, template, quantity, Equipment.Bag, "");
    }

    static void Clean()
    {
        foreach (var active in Alterations.Of(Character)) Alterations.Lose(Character, active.Id);
        Alterations.Forget(Character);
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString); db.Open();
        using var cmd = db.CreateCommand();
        cmd.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        cmd.Parameters.AddWithValue("$c", Character); cmd.ExecuteNonQuery();
    }
}
