using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Microsoft.Data.Sqlite;
using Xunit;
using Game = Jondo.Unity.Protocol.Game;
using QuestEngine = Jondo.Unity.Server.Managers.Quests;

namespace Jondo.Unity.Tests.Quests;

[Collection("resource reload")]
public sealed class PandalaFieldworkTests
{
    private const int Quest = 2157, Step = 2813, Reports = 16651, Notebook = 23317;
    private const long Character = 8_900_215_710, SurivitnaMap = 207619072;
    private static readonly int[] Earlier = [16630, 16631, 16632, 16633, 16634, 16636, 16639, 16640, 16642, 16645];

    [Fact]
    public async Task Dorotaboo_needs_the_last_stalk_and_takes_two_hundred_rice_once()
    {
        const long field = 204998914;
        const int rice = 7018, spirit = 5746, objective = 16642;
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Interactives.Initialize();
            Resources.Initialize();
            Npcs.Initialize();
            NpcDialogues.Reload();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, field);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            QuestEngine.Log!.Restore(Quest, Step, "16630", false);
            Add(Notebook, 1);
            var plants = Resources.On(field).Where(p => p.ItemId == rice).ToList();
            Assert.Equal(14, plants.Count);
            Assert.False(Resources.AllDepleted(SurivitnaMap, rice));
            foreach (var plant in plants)
            {
                var harvest = Assert.IsType<Resources.Harvest>(Resources.TryHold(plant, Character));
                Assert.DoesNotContain(Npcs.OnMap(field), n => n.NpcId == spirit);
                Assert.True(Resources.Spend(harvest));
            }
            Assert.True(Resources.AllDepleted(field, rice));
            Add(rice, 199);
            await OpenNpc(pipe, field, spirit);
            await Choose(pipe, 55059);
            Assert.DoesNotContain(55057L, pipe.Session.State.LastNpcReplies);
            await Choose(pipe, 55058);
            Assert.False(QuestEngine.Log.ObjectiveDone(objective));
            Assert.Equal(199, Equipment.HowMany(pipe.Session, rice));
            Add(rice, 2);
            await OpenNpc(pipe, field, spirit);
            await Choose(pipe, 55059);
            Assert.DoesNotContain(55058L, pipe.Session.State.LastNpcReplies);
            await Choose(pipe, 55057);
            Assert.True(QuestEngine.Log.ObjectiveDone(objective));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, rice));
            Assert.DoesNotContain(Npcs.OnMap(field), n => n.NpcId == spirit);
            await Choose(pipe, 55060);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, rice));
            Assert.False(QuestEngine.Log.ObjectiveDone(Reports));
        }
        finally
        {
            Resources.Initialize();
            Clean();
        }
    }

    [Fact]
    public async Task Yonakiba_requires_a_new_wish_after_the_four_frogs_and_one_lotus()
    {
        const long palace = 206308866, bridge = 204999681;
        const int lotus = 23502, waterfall = 518704, spirit = 5753;
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Interactives.Initialize();
            Resources.Initialize();
            Npcs.Initialize();
            NpcDialogues.Reload();
            InteractiveMessages.Forget();
            InteractiveRegistry.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, palace);
            using var scope = SessionContext.Push(pipe.Session);
            var state = pipe.Session.State;
            state.CharacterLevel = 200;
            state.Kamas = 16;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, "16630", false);
            Add(Notebook, 1);
            Assert.DoesNotContain(Npcs.OnMap(palace), n => n.NpcId == 5621);
            log.Restore(2153, 0, null, true);
            await OpenNpc(pipe, palace, 5621);
            await Choose(pipe, 54864, 54863, 54862);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, lotus));
            Assert.DoesNotContain(Npcs.OnMap(palace), n => n.NpcId == 5621);
            state.MapId = bridge;
            state.CellId = 261;
            state.ElementsUsed.Add(-2153015);
            Task Wish() => InteractiveActionHandler.UseAsync(pipe.Session,
                new Game.InteractiveUseRequest(Interactives.SkillInstanceOf(waterfall), waterfall, null));
            await Wish();
            Assert.DoesNotContain(-215716640, state.ElementsUsed);
            Assert.DoesNotContain(Npcs.OnMap(bridge), n => n.NpcId == spirit);
            await OpenNpc(pipe, bridge, 5688);
            await Choose(pipe, 54082, 54081, 54079, 54078, 54082, 54081, 54079, 54078);
            Assert.Equal(8, state.Kamas);
            Assert.DoesNotContain(Npcs.OnMap(bridge), n => n.NpcId == 5688);
            await OpenNpc(pipe, bridge, 5687);
            await Choose(pipe, 54074, 54072, 54071, 54070);
            Assert.Equal(4, state.Kamas);
            await OpenNpc(pipe, bridge, 5686);
            await Choose(pipe, 54066, 54064);
            Assert.Equal(2, state.Kamas);
            await OpenNpc(pipe, bridge, 5685);
            await Choose(pipe, 54059);
            Assert.Equal(1, state.Kamas);
            await NpcHandler.CloseAsync(pipe.Session);
            Assert.DoesNotContain(Npcs.OnMap(bridge), n => n.NpcId == spirit);
            var waterfallMenu = Assert.Single(MapInteractiveMessages.Snapshot(bridge, Character).Elements,
                e => e.ElementId == waterfall);
            Assert.Contains(waterfallMenu.EnabledSkills, s => s.SkillId == 184 && s.NameId == 112);
            await Wish();
            Assert.Contains(-215716640, state.ElementsUsed);
            Assert.False(log.ObjectiveDone(16640));
            await OpenNpc(pipe, bridge, spirit);
            await Choose(pipe, 55027, 55026, 55025, 55021);
            Assert.True(log.ObjectiveDone(16640));
            Assert.Equal(0, Equipment.HowMany(pipe.Session, lotus));
            Assert.DoesNotContain(Npcs.OnMap(bridge), n => n.NpcId == spirit);
            Assert.False(log.ObjectiveDone(Reports));
        }
        finally { Clean(); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Altar_offerings_share_the_realm_timer_and_give_one_personal_encounter(bool harvest)
    {
        const int offering = 24102;
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Interactives.Initialize();
            Resources.Initialize();
            InteractiveMessages.Forget();
            InteractiveRegistry.Initialize();
            Npcs.Initialize();
            NpcDialogues.Reload();
            ItemLifetimes.Forget();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, 210501632L);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            QuestEngine.Log!.Restore(2203, 2861, null, false);
            foreach (bool ink in new[] { true, false })
            {
                long map = ink ? 210501632L : 210763776L;
                int element = ink ? 520860 : 520865;
                int timer = ink ? 24092 : 24093;
                int first = harvest ? (ink ? 24109 : 24112) : (ink ? 24103 : 24106);
                int npc = harvest ? (ink ? 6114 : 6118) : (ink ? 6055 : 6056);
                int label = ink ? 129 : 128;
                long[] maps = harvest
                    ? (ink ? [210503170, 210503174, 210502152] : [210896129, 210896131, 210764036])
                    : (ink ? [210633217, 210634243, 210502148] : [210765057, 210764034, 210766083]);
                pipe.Session.State.MapId = map;
                pipe.Session.State.CellId = ink ? 332 : 127;
                var menu = Assert.Single(MapInteractiveMessages.Snapshot(map, Character).Elements, e => e.ElementId == element);
                Assert.Equal(2, menu.EnabledSkills.Count);
                Assert.All(menu.EnabledSkills, a => Assert.Equal(184, a.SkillId));
                Task Use(int name) => InteractiveActionHandler.UseAsync(pipe.Session,
                    new Game.InteractiveUseRequest(menu.EnabledSkills.Single(s => s.NameId == name).SkillInstanceUid, element, null));
                if (ink)
                {
                    await Use(label);
                    Assert.Equal(0, Equipment.HowMany(pipe.Session, timer));
                    Add(offering, 3);
                }
                await Use(harvest ? 130 : label);
                Assert.Equal(ink ? 2 : 1, Equipment.HowMany(pipe.Session, offering));
                var clock = Assert.Single(Equipment.All(pipe.Session), item => item.Template == timer);
                long started = clock.Effects.Single(e => e.Effect == Equipment.ReceivedOn).Value;
                Assert.True(started > 0);
                Assert.False(ItemLifetimes.Ended(clock, started + 3599));
                Assert.True(ItemLifetimes.Ended(clock, started + 3600));
                int pos = Assert.Single(Enumerable.Range(0, 3), i => Equipment.HowMany(pipe.Session, first+i) == 1);
                for (int i = 0; i < 3; i++)
                {
                    pipe.Session.State.MapId = maps[i];
                    Assert.Equal(i == pos, Npcs.OnMap(maps[i]).Any(n => n.NpcId == npc));
                }
                await OpenNpc(pipe, maps[pos], npc);
                if (harvest) await Choose(pipe, ink ? 58340 : 58343);
                int reply = harvest ? (ink ? 58339 : 58342) : (ink ? 58344 : 58345);
                var choice = NpcDialogues.For(npc, maps[pos])!.Lines.SelectMany(l => l.Choices).Single(c => c.Reply == reply);
                int prize = harvest ? 23891 : (ink ? 23892 : 23893);
                Assert.Equal(100, choice.GiftRolls);
                Assert.Equal(harvest ? 10 : 33, Enumerable.Range(0, 100).Count(roll => choice.DrawGift(roll) == prize));
                int Count() => choice.GivesOneOf.Sum(gid => Equipment.HowMany(pipe.Session, gid));
                int before = Count();
                await Choose(pipe, reply);
                Assert.Equal(0, Equipment.HowMany(pipe.Session, first + pos));
                Assert.Equal(before + 1, Count());
                Assert.DoesNotContain(Npcs.OnMap(maps[pos]), n => n.NpcId == npc);
                await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(reply));
                Assert.Equal(before + 1, Count());
                pipe.Session.State.MapId = map;
                await Use(harvest ? label : 130);
                Assert.Equal(ink ? 2 : 1, Equipment.HowMany(pipe.Session, offering));
                Assert.Equal(1, Equipment.HowMany(pipe.Session, timer));
                Assert.False(QuestEngine.Log!.ObjectiveDone(ink ? 17075 : 17076));
            }
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Unsupported_spirits_leave_the_report_pending()
    {
        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, SurivitnaMap);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(Quest, Step, string.Join(",", Earlier), false);
            Add(Notebook, 1);

            var unimplemented = QuestEngine.Book!.Step(Step)!.Objectives
                .Where(objective => objective.Id != Reports && !Earlier.Contains(objective.Id))
                .ToArray();
            Assert.Equal(12, unimplemented.Length);
            Assert.All(unimplemented, objective => Assert.False(log.ObjectiveDone(objective.Id)));
            Assert.All(unimplemented, objective =>
            {
                var order = QuestEngine.Bindings.Of(objective.Id)!;
                Assert.Equal(Jondo.Unity.World.Quests.QuestBindingKind.Order, order.Kind);
                Assert.True(order.AnyOrder);
                Assert.False(QuestEngine.NotYetRevealed(objective.Id));
            });
            await OpenReport(pipe);
            Assert.DoesNotContain(54488L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.Finished(Quest));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Main_dans_la_main_can_resume_the_lemonade_handoff_without_spending_twice()
    {
        const int quest = 2200, step = 2857, priest = 5955, grandapan = 5796, lemonade = 23731;
        const int permission = 16979, wake = 16980, giveLemonade = 56987;
        const long prayerRoom = 211294208;

        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, prayerRoom);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;
            log.Restore(quest, step, "16974,16975,16976,16977,16978", false);

            await OpenNpc(pipe, prayerRoom, priest);
            Assert.DoesNotContain(56993L, pipe.Session.State.LastNpcReplies);
            Add(lemonade, 2);
            await OpenNpc(pipe, prayerRoom, priest);
            await Choose(pipe, 56993, 56992, 56991, 56989, 56988);
            Assert.True(log.ObjectiveDone(permission));
            Assert.Equal(2, Equipment.HowMany(pipe.Session, lemonade));
            await NpcHandler.CloseAsync(pipe.Session);

            await OpenNpc(pipe, prayerRoom, grandapan);
            Assert.DoesNotContain(57369L, pipe.Session.State.LastNpcReplies);
            Assert.False(log.ObjectiveDone(wake));

            await OpenNpc(pipe, prayerRoom, priest);
            await Choose(pipe, giveLemonade);
            Assert.Equal(1, Equipment.HowMany(pipe.Session, lemonade));
            await OpenNpc(pipe, prayerRoom, priest);
            Assert.DoesNotContain((long)giveLemonade, pipe.Session.State.LastNpcReplies);

            await OpenNpc(pipe, prayerRoom, grandapan);
            await Choose(pipe, 57369, 57375, 57378, 57374, 57373, 57372);
            Assert.True(log.ObjectiveDone(wake));
            Assert.Equal(1, Equipment.HowMany(pipe.Session, lemonade));
        }
        finally { Clean(); }
    }

    [Fact]
    public async Task Main_dans_la_main_keeps_the_two_ether_visits_separate()
    {
        const int quest = 2200, step = 2857, grandapan = 5570;
        const int firstVisit = 16974, secondVisit = 16978;
        const long ether = 207618048;

        DatabaseManager.Initialize();
        Clean();
        try
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            MapManager.Initialize();
            DungeonManager.Initialize();
            Npcs.Initialize();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, ether);
            using var scope = SessionContext.Push(pipe.Session);
            pipe.Session.State.CharacterLevel = 200;
            QuestEngine.LoadFrom(Character);
            var log = QuestEngine.Log!;

            log.Restore(quest, step, "", false);
            await OpenNpc(pipe, ether, grandapan);
            await Choose(pipe, 56976, 56975, 56974);
            Assert.Equal(43601, pipe.Session.State.OpenDialogueMessage);
            Assert.False(log.ObjectiveDone(firstVisit));
            Assert.DoesNotContain(56979L, pipe.Session.State.LastNpcReplies);
            await Choose(pipe, 56973);
            Assert.True(log.ObjectiveDone(firstVisit));

            log.Restore(quest, step, "16974,16975,16976,16977", false);
            await OpenNpc(pipe, ether, grandapan);
            await Choose(pipe, 56980);
            Assert.Equal(43602, pipe.Session.State.OpenDialogueMessage);
            Assert.False(log.ObjectiveDone(secondVisit));
            await Choose(pipe, 56979);
            Assert.Equal(43603, pipe.Session.State.OpenDialogueMessage);
            await Choose(pipe, 56978);
            Assert.True(log.ObjectiveDone(secondVisit));
        }
        finally { Clean(); }
    }

    private static Task OpenReport(ClientPipe pipe) => OpenNpc(pipe, SurivitnaMap, 5561);

    private static async Task OpenNpc(ClientPipe pipe, long map, int npcId)
    {
        pipe.Session.State.MapId = map;
        var npc = Assert.Single(Npcs.OnMap(map), row => row.NpcId == npcId);
        await NpcHandler.InteractAsync(pipe.Session, new Game.NpcGenericActionRequest(Npcs.Talk, map, (int)npc.ContextualId));
    }

    private static async Task Choose(ClientPipe pipe, params int[] replies)
    {
        foreach (int reply in replies)
        {
            Assert.Contains((long)reply, pipe.Session.State.LastNpcReplies);
            await NpcHandler.ReplyAsync(pipe.Session, new Game.NpcDialogReplyRequest(reply));
        }
    }

    private static void Add(int item, int count)
    {
        long uid = DatabaseManager.NextItemUid();
        Assert.True(DatabaseManager.InsertCharacterItem(uid, Character, item, count, Equipment.Bag, ""));
        Equipment.Add(SessionContext.Current, uid, item, count, Equipment.Bag, "");
    }

    private static void Clean()
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c; DELETE FROM CharacterItems WHERE CharacterId=$c; DELETE FROM CharacterElements WHERE CharacterId=$c;";
        command.Parameters.AddWithValue("$c", Character);
        command.ExecuteNonQuery();
    }
}
