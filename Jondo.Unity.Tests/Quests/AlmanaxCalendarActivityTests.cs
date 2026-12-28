using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading.Tasks;
using Jondo.Unity.Launcher;
using Jondo.Unity.Protocol.Game;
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

namespace Jondo.Unity.Tests.Quests
{
    [Collection(AlmanaxTests.AlmanaxClock)]
    public sealed class AlmanaxCalendarActivityTests
    {
        private const long Character = 8_900_100_386;
        private static bool Available => File.Exists(Paths.WorldDb) && File.Exists(Paths.QuestsJson)
                                         && File.Exists(Paths.AlmanaxJson);
        private const string NativePlans = """
[{"quest":1063,"name":"La fête aux tire-fesses","date":"2026-10-03","criterion":"PL>19&Ad=18","giver":{"map":88080663,"npc":1756,"cell":303,"orientation":1,"criterion":"(PL>19&Ad=18)|Qa=1063","kept":"Quest 1063 giver; native derived cell retained, or walkable cell for Jean Koche who lacked a placement."},"intro":{"opening":12387,"replies":[14092,14091,14089,14088]},"encounters":[{"npc":1757,"map":88083733,"cell":287,"opening":12285,"fightReply":13970,"healReply":14044,"talkObjective":6207,"winObjective":6211,"monsters":[3322,3323,3324],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13427,"count":2},{"npc":1759,"map":88084749,"cell":287,"opening":12361,"fightReply":14054,"healReply":14055,"talkObjective":6208,"winObjective":6212,"monsters":[3322,3323,3324],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13428,"count":2},{"npc":1758,"map":88081677,"cell":287,"opening":12355,"fightReply":14046,"healReply":14047,"talkObjective":6209,"winObjective":6213,"monsters":[3322,3323,3324],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13429,"count":2},{"npc":1760,"map":88081168,"cell":287,"opening":12362,"fightReply":14057,"healReply":14058,"talkObjective":6210,"winObjective":6214,"monsters":[3322,3323,3324],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13430,"count":2}],"return":{"npc":1756,"map":88080663,"cell":303,"opening":12387,"reply":14101,"objective":6215,"rewardMessage":12394,"repeatReply":14099,"declineReply":14100,"takes":[{"item":13427,"count":2},{"item":13428,"count":2},{"item":13429,"count":2},{"item":13430,"count":2}]},"rewards":{"experienceRatio":0.7,"duration":1,"kamas":0,"items":[],"note":"Exact XP comes from the existing reward catalogue, character level, server bonus and Almanax bonus; battle loot/XP is separate."},"source":"https://www.dofuspourlesnoobs.com/la-fete-aux-tire-fesses.html","validation":"not yet run in native client"},{"quest":1064,"name":"Contrôles anti-baston","date":"2026-12-12","criterion":"PL>19&Ad=90","giver":{"map":172232193,"npc":1763,"cell":330,"orientation":1,"criterion":"(PL>19&Ad=90)|Qa=1064","kept":"Quest 1064 giver; native derived cell retained, or walkable cell for Jean Koche who lacked a placement."},"intro":{"opening":12517,"replies":[14238,14237,14235,14239]},"encounters":[{"npc":1765,"map":172229633,"cell":230,"opening":12524,"fightReply":14250,"healReply":14251,"talkObjective":6216,"winObjective":6217,"monsters":[3325,3326,3327],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13431,"count":2},{"npc":1767,"map":172360199,"cell":284,"opening":12526,"fightReply":14256,"healReply":14257,"talkObjective":6218,"winObjective":6219,"monsters":[3325,3326,3327],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13432,"count":2},{"npc":1764,"map":172234753,"cell":300,"opening":12523,"fightReply":14247,"healReply":14248,"talkObjective":6220,"winObjective":6221,"monsters":[3325,3326,3327],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13434,"count":2},{"npc":1766,"map":172235784,"cell":299,"opening":12525,"fightReply":14253,"healReply":14254,"talkObjective":6222,"winObjective":6223,"monsters":[3325,3326,3327],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":13433,"count":2}],"return":{"npc":1763,"map":172232193,"cell":330,"opening":12517,"reply":14240,"objective":6224,"rewardMessage":12521,"repeatReply":14241,"declineReply":14242,"takes":[{"item":13431,"count":2},{"item":13432,"count":2},{"item":13434,"count":2},{"item":13433,"count":2}]},"rewards":{"experienceRatio":0.7,"duration":1,"kamas":0,"items":[],"note":"Exact XP comes from the existing reward catalogue, character level, server bonus and Almanax bonus; battle loot/XP is separate."},"source":"https://www.dofuspourlesnoobs.com/controles-anti-baston.html","validation":"not yet run in native client"},{"quest":1266,"name":"Le fabuleux festin d'Amélie Poêlon","date":"2026-05-08","criterion":"PL>19&Ad=263","giver":{"map":68552193,"npc":1990,"cell":230,"orientation":1,"criterion":"(PL>19&Ad=263)|Qa=1266","kept":"Quest 1266 giver; native derived cell retained, or walkable cell for Jean Koche who lacked a placement."},"intro":{"opening":14219,"replies":[16538,16537,16536,16534,16533]},"encounters":[{"npc":1988,"map":190578693,"cell":300,"opening":14226,"fightReply":16545,"healReply":16550,"talkObjective":7027,"winObjective":7028,"monsters":[3376,3374],"randomPool":false,"monsterCount":2,"byLevel":true,"solo":true,"item":13852,"count":2},{"npc":1986,"map":190580741,"cell":244,"opening":14230,"fightReply":16552,"healReply":16557,"talkObjective":7029,"winObjective":7030,"monsters":[3375,3375],"randomPool":false,"monsterCount":2,"byLevel":true,"solo":true,"item":13853,"count":2},{"npc":1989,"map":68551172,"cell":272,"opening":14234,"fightReply":16559,"healReply":16564,"talkObjective":7031,"winObjective":7032,"monsters":[3376,3374],"randomPool":false,"monsterCount":2,"byLevel":true,"solo":true,"item":13854,"count":2},{"npc":1987,"map":88081689,"cell":287,"opening":14238,"fightReply":16566,"healReply":16571,"talkObjective":7033,"winObjective":7034,"monsters":[3375,3375],"randomPool":false,"monsterCount":2,"byLevel":true,"solo":true,"item":13855,"count":2}],"return":{"npc":1990,"map":68552193,"cell":230,"opening":14219,"reply":16541,"objective":7035,"rewardMessage":14224,"repeatReply":16539,"declineReply":16540,"takes":[{"item":13852,"count":2},{"item":13853,"count":2},{"item":13854,"count":2},{"item":13855,"count":2}]},"rewards":{"experienceRatio":0.7,"duration":1,"kamas":0,"items":[],"note":"Exact XP comes from the existing reward catalogue, character level, server bonus and Almanax bonus; battle loot/XP is separate."},"source":"https://www.dofuspourlesnoobs.com/le-fabuleux-festin-d-amelie-poelon.html","validation":"not yet run in native client"},{"quest":1419,"name":"Bon comme du bon pain","date":"2026-08-03","criterion":"PL>19&Ad=352","giver":{"map":142086659,"npc":2139,"cell":271,"orientation":1,"criterion":"(PL>19&Ad=352)|Qa=1419","kept":"Quest 1419 giver; native derived cell retained, or walkable cell for Jean Koche who lacked a placement."},"intro":{"opening":15409,"replies":[18116,18115,18114]},"encounters":[{"npc":2135,"map":142085640,"cell":329,"opening":15401,"fightReply":18102,"healReply":18103,"talkObjective":7831,"winObjective":7832,"monsters":[3448,3449,3450],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":14294,"count":2},{"npc":2136,"map":142088205,"cell":287,"opening":15403,"fightReply":18105,"healReply":18106,"talkObjective":7833,"winObjective":7834,"monsters":[3448,3449,3450],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":14295,"count":2},{"npc":2137,"map":142088714,"cell":287,"opening":15405,"fightReply":18108,"healReply":18109,"talkObjective":7835,"winObjective":7836,"monsters":[3448,3449,3450],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":14296,"count":2},{"npc":2138,"map":142090247,"cell":300,"opening":15407,"fightReply":18111,"healReply":18112,"talkObjective":7837,"winObjective":7838,"monsters":[3448,3449,3450],"randomPool":true,"monsterCount":2,"byLevel":true,"solo":true,"item":14297,"count":2}],"return":{"npc":2139,"map":142086659,"cell":271,"opening":15409,"reply":18117,"objective":7839,"rewardMessage":15413,"repeatReply":18120,"declineReply":18121,"takes":[{"item":14294,"count":2},{"item":14295,"count":2},{"item":14296,"count":2},{"item":14297,"count":2}]},"rewards":{"experienceRatio":0.7,"duration":1,"kamas":0,"items":[],"note":"Exact XP comes from the existing reward catalogue, character level, server bonus and Almanax bonus; battle loot/XP is separate."},"source":"https://www.dofuspourlesnoobs.com/bon-comme-du-bon-pain.html","validation":"not yet run in native client"},{"quest":1421,"name":"Troubles à Bonta","date":"2026-09-12","criterion":"PL>19&Ad=123&Ps=1","giver":{"map":217318404,"npc":2157,"cell":342,"orientation":1,"criterion":"(PL>19&Ad=123&Ps=1)|Qa=1421","kept":"Quest 1421 giver; native derived cell retained, or walkable cell for Jean Koche who lacked a placement."},"intro":{"opening":16046,"replies":[18980,18978,18977]},"encounters":[{"npc":2159,"map":212601349,"cell":302,"opening":16051,"fightReply":18987,"monsters":[3491],"solo":true,"byLevel":true,"objective":7893},{"npc":2160,"map":212599296,"cell":302,"opening":16052,"fightReply":18989,"monsters":[3490],"solo":true,"byLevel":true,"objective":7894},{"npc":2161,"map":212598789,"cell":302,"opening":16053,"fightReply":18991,"monsters":[3489],"solo":true,"byLevel":true,"objective":7895}],"return":{"npc":2157,"map":217318404,"cell":342,"opening":16046,"reply":18983,"objective":7896,"rewardMessage":16049,"repeatReply":18981,"declineReply":18982},"rewards":{"experienceRatio":0.7,"duration":1,"kamas":0,"items":[],"note":"Exact XP comes from the existing reward catalogue, character level, server bonus and Almanax bonus; battle loot/XP is separate."},"source":"https://www.dofuspourlesnoobs.com/troubles-a-bonta.html","validation":"not yet run in native client"}]
""";

        private static JsonElement Plan(int quest)
        {
            using var doc = JsonDocument.Parse(NativePlans);
            return doc.RootElement.EnumerateArray().Single(q => q.GetProperty("quest").GetInt32() == quest).Clone();
        }

        [Fact]
        public async Task All_activity_npcs_survive_the_final_official_layer_and_follow_quest_visibility()
        {
            if (!Available) return;
            Prepare();
            Npcs.Initialize();
            var clock = Almanax.Clock;
            try
            {
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, 88080663, "Placements");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 200;
                QuestEngine.LoadFrom(Character);
                using var plans = JsonDocument.Parse(NativePlans);
                foreach (var p in plans.RootElement.EnumerateArray())
                {
                    int quest = p.GetProperty("quest").GetInt32();
                    var date = DateTime.Parse(p.GetProperty("date").GetString()!).AddHours(12);
                    Almanax.Clock = () => date;
                    QuestEngine.Log!.Restore(quest, QuestEngine.Book!.Of(quest)!.Steps[0].Id, null, false);
                    var placements = p.GetProperty("encounters").EnumerateArray().ToList();
                    placements.Add(p.GetProperty("giver"));
                    foreach (var row in placements)
                    {
                        int npc = row.GetProperty("npc").GetInt32();
                        long map = row.GetProperty("map").GetInt64();
                        pipe.Session.State.MapId = map;
                        var spawn = Assert.Single(Npcs.Of(map).Where(s => s.NpcId == npc));
                        Assert.Equal(row.GetProperty("cell").GetInt32(), spawn.Cell);
                        Assert.Contains(Npcs.OnMap(map), s => s.NpcId == npc);
                    }
                    if (quest == 1063)
                    {
                        pipe.Session.State.MapId = 99093007;
                        Assert.Equal(303, Assert.Single(Npcs.Of(99093007).Where(s => s.NpcId == 1756)).Cell);
                        Assert.Contains(Npcs.OnMap(99093007), s => s.NpcId == 1756);
                    }
                    QuestEngine.Log.FinishStep(quest);
                    foreach (var row in p.GetProperty("encounters").EnumerateArray())
                    {
                        int npc = row.GetProperty("npc").GetInt32();
                        long map = row.GetProperty("map").GetInt64();
                        pipe.Session.State.MapId = map;
                        Assert.DoesNotContain(Npcs.OnMap(map), s => s.NpcId == npc);
                    }
                }
            }
            finally { Almanax.Clock = clock; Almanax.Reset(); Clean(); }
        }

        [Fact]
        public void Only_documented_seasonal_and_calendar_exceptions_override_repetition()
        {
            if (!File.Exists(Paths.QuestsJson)) return;
            var book = new QuestCatalogue();
            using var doc = JsonDocument.Parse(File.ReadAllText(Paths.QuestsJson));
            var raw = doc.RootElement.GetProperty("quests");
            var activities = new[] { 1062, 1063, 1064, 1195, 1196, 1266, 1267, 1419, 1421, 1422 };
            foreach (var quest in book.All())
            {
                var row = raw.GetProperty(quest.Id.ToString());
                int type = row.TryGetProperty("repeatType", out var rt) ? rt.GetInt32() : 0;
                int limit = row.TryGetProperty("repeatLimit", out var rl) ? rl.GetInt32() : 0;
                // 496 follows the daily orders, 712 waits 24 hours and 857 is a repeatable race.
                // Edgar uses the weekly guild mission instead of a daily reset. Anniversary missions and the
                // Kolossium captures also allow a new run during their event.
                Assert.Equal(quest.Id == 496 ? 1 : type, quest.RepeatType);
                if (quest.Id == 2546)
                {
                    Assert.Equal(0, quest.RepeatType);
                    Assert.Contains("Nf!508", quest.Criterion);
                }
                bool eventTask = quest.Id is 2096 or 2100 or 2102 or 2103 or 2104 or 2105 or 2501 or 2514 or 2546;
                bool clanTask = quest.Id is 926 or 927 or 928 or 929 or 930 or 931 or 932 or 933 or 937;
                Assert.Equal(type > 0 || limit > 1 || activities.Contains(quest.Id) || clanTask || eventTask
                    || quest.Id is 496 or 712 or 857, quest.Repeatable);
            }
            foreach (int id in activities)
            {
                var quest = book.Of(id)!;
                int day = int.Parse(System.Text.RegularExpressions.Regex.Match(quest.Criterion, @"Ad=(\d+)").Groups[1].Value);
                int activeDay = day;
                int side = id == 1422 ? 2 : 1;
                var log = new QuestLog(book, () => 200, () => 0,
                    scalar: key => key == "Ad" ? activeDay : key == "Ps" ? side : null);
                Assert.NotNull(log.Start(id));
                Assert.True(log.FinishStep(id).QuestFinished);
                Assert.True(log.CanStart(id, out _));
                activeDay = 9999;
                Assert.False(log.CanStart(id, out _));
            }
        }

        private sealed class CyclingRandom : Random
        {
            private int _next;
            public override int Next(int maximum) => _next++ % maximum;
        }

        [Fact]
        public void Random_fights_draw_only_the_authored_pool_and_fixed_fights_stay_fixed()
        {
            using var doc = JsonDocument.Parse("""
                {"npc":1757,"monsterPool":[{"monster":3322,"grade":0},{"monster":3323,"grade":0},{"monster":3324,"grade":0}],"monsterCount":2,"byLevel":true,"solo":true}
                """);
            var fight = NpcFights.Parse(doc.RootElement);
            var dice = new CyclingRandom();
            Assert.Equal(new[] { 3322, 3323 }, fight.DrawMonsters(dice).Select(m => m.Monster));
            Assert.Equal(new[] { 3324, 3322 }, fight.DrawMonsters(dice).Select(m => m.Monster));
            Assert.Empty(fight.Monsters);
            Assert.True(fight.ByLevel);
            Assert.True(fight.Solo);
            var members = new[] { (Monster: 3375, Grade: 4), (Monster: 3375, Grade: 4) };
            var fixedFight = new NpcFights.Fight { Monsters = members };
            Assert.Same(members, fixedFight.DrawMonsters(dice));
        }

        [Fact]
        public void Food_healing_survives_dialogue_save_without_affecting_other_choices()
        {
            string path = Path.Combine(Path.GetTempPath(), "almanax-food-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var tree = new NpcDialogue { NpcId = 1757, Opening = 12285, Lines = new[] {
                    new DialogueLine { Message = 12285, Choices = new[] {
                        new DialogueChoice { Reply = 14044, RestoresLife = true },
                        new DialogueChoice { Reply = 14045 } } } } };
                NpcDialogueContent.Save(path, new[] { tree });
                var line = NpcDialogueContent.For(NpcDialogueContent.Load(path), 1757, 0)!.Line(12285)!;
                Assert.True(line.Choice(14044)!.RestoresLife);
                Assert.False(line.Choice(14045)!.RestoresLife);
                Assert.False(line.Choice(14044)!.ExtensionFields.ContainsKey("restoresLife"));
            }
            finally { File.Delete(path); }
        }

        private static void Prepare()
        {
            QuestEngine.Load();
            QuestEngine.ReloadContent();
            Almanax.Load();
            NpcDialogues.Reload();
            NpcFights.Forget();
            if (Npcs.TemplateOf(1756) == null) Npcs.Initialize();
            DatabaseManager.EnsureProgressionTables();
            Clean();
        }

        private static void Clean()
        {
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = "DELETE FROM CharacterQuests WHERE CharacterId=$c;" +
                "DELETE FROM CharacterItems WHERE CharacterId=$c;" +
                "DELETE FROM CharacterAchievementCounters WHERE CharacterId=$c;" +
                "DELETE FROM CharacterElements WHERE CharacterId=$c;";
            command.Parameters.AddWithValue("$c", Character);
            command.ExecuteNonQuery();
            RestingLife.Clear(Character);
        }

        private static void Talk(GameSession session, int npc, long message)
        {
            session.State.OpenDialogueNpcId = npc;
            session.State.OpenDialogueMapId = session.MapId;
            session.State.OpenDialogueMessage = message;
        }
        private static Task Reply(ClientPipe pipe, long reply)
            => NpcHandler.ReplyAsync(pipe.Session, new NpcDialogReplyRequest(checked((int)reply)));

        private static FightInstance Victory(long map, IEnumerable<(int Monster, int Grade)> monsters)
        {
            var fight = new FightInstance(9_100_386, map);
            fight.AddPlayer(new Fighter { Id = Character, TeamId = 0, MaxHP = 1000, CurrentHP = 1000 });
            long fighter = -1;
            foreach (var member in monsters)
                fight.AddMonster(new Fighter { Id = fighter--, TeamId = 1, IsMonster = true,
                    MonsterId = member.Monster, GradeIndex = 9, Level = 200, MaxHP = 1, CurrentHP = 0 });
            return fight;
        }

        // Exercise the real loot roll without closing a network combat fixture. Native client
        // validation separately plays the actual fights; this checks the table/criteria regression.
        private static Dictionary<int, int> Loot(FightInstance fight)
            => (Dictionary<int, int>)typeof(FightHandler).GetMethod("RollLoot", BindingFlags.NonPublic | BindingFlags.Static)!
                .Invoke(null, new object?[] { fight, 0, null, null })!;

        [Theory]
        [InlineData(1063)]
        [InlineData(1064)]
        [InlineData(1266)]
        [InlineData(1419)]
        public async Task Rescues_require_four_wins_real_goods_and_a_single_reward_before_replay(int quest)
        {
            if (!Available) return;
            Prepare();
            var p = Plan(quest);
            var date = DateTime.Parse(p.GetProperty("date").GetString()!).AddHours(12);
            var clock = Almanax.Clock;
            Almanax.Clock = () => date;
            try
            {
                var giver = p.GetProperty("giver");
                int giverNpc = giver.GetProperty("npc").GetInt32();
                long giverMap = giver.GetProperty("map").GetInt64();
                await using var pipe = await ClientPipe.OpenAsync(Character, Character, giverMap, "Calendrier");
                using var scope = SessionContext.Push(pipe.Session);
                pipe.Session.State.CharacterLevel = 19;
                QuestEngine.LoadFrom(Character);
                Assert.False(QuestEngine.MayTake(quest));
                pipe.Session.State.CharacterLevel = 200;
                Assert.True(QuestEngine.MayTake(quest));
                var intro = p.GetProperty("intro");
                Talk(pipe.Session, giverNpc, intro.GetProperty("opening").GetInt64());
                foreach (var reply in intro.GetProperty("replies").EnumerateArray()) await Reply(pipe, reply.GetInt64());
                Assert.True(QuestEngine.Log!.Active(quest));
                long experience = pipe.Session.State.Experience, kamas = pipe.Session.State.Kamas;
                var finish = p.GetProperty("return");
                Talk(pipe.Session, giverNpc, finish.GetProperty("opening").GetInt64());
                await Reply(pipe, finish.GetProperty("reply").GetInt64());
                Assert.True(QuestEngine.Log.Active(quest));

                // Reverse native order: the four rescues are independent.
                foreach (var e in p.GetProperty("encounters").EnumerateArray().Reverse())
                {
                    int npc = e.GetProperty("npc").GetInt32(), objective = e.GetProperty("winObjective").GetInt32();
                    int item = e.GetProperty("item").GetInt32();
                    long map = e.GetProperty("map").GetInt64(), reply = e.GetProperty("fightReply").GetInt64();
                    pipe.Session.State.MapId = map;
                    await QuestEngine.OnTalkingToAsync(pipe.Session, npc);
                    Assert.True(QuestEngine.Log.ObjectiveDone(e.GetProperty("talkObjective").GetInt32()));
                    Assert.False(QuestEngine.Log.ObjectiveDone(objective));
                    var fightRow = NpcFights.For(npc, map, reply);
                    Assert.NotNull(fightRow);
                    var members = fightRow!.DrawMonsters(new CyclingRandom());
                    Assert.Equal(2, members.Count);
                    Assert.True(fightRow.Solo);
                    var won = Victory(map, members);
                    await QuestWatcher.FightEndedAsync(pipe.Session, won, won: false);
                    Assert.False(QuestEngine.Log.ObjectiveDone(objective));
                    Assert.Equal(0, Equipment.HowMany(pipe.Session, item));

                    foreach (int level in new[] { 20, 30, 39, 50, 109, 110, 200 })
                    {
                        pipe.Session.State.CharacterLevel = level;
                        var table = DatabaseManager.GetMonsterDrops(members[0].Monster, Math.Min(9, level / 20 - 1));
                        var row = Assert.Single(table.Where(d => d.ObjectId == item && PlayerCriteria.Met(d.ReceiverCriterion, map)));
                        Assert.Equal(100d, row.PercentDrop);
                    }
                    pipe.Session.State.CharacterLevel = 200;
                    var loot = Loot(won);
                    Assert.Equal(2, loot[item]);
                    Assert.True(await Equipment.GiveAsync(pipe.Session, item, loot[item]));
                    await QuestWatcher.FightEndedAsync(pipe.Session, won, won: true);
                    Assert.True(QuestEngine.Log.ObjectiveDone(objective));
                    Assert.Null(NpcFights.For(npc, map, reply));
                    Assert.Equal(experience, pipe.Session.State.Experience);
                    Assert.Equal(kamas, pipe.Session.State.Kamas);

                    if (quest == 1063)
                    {
                        RestingLife.Set(Character, 1000, DateTime.UtcNow);
                        Talk(pipe.Session, npc, e.GetProperty("opening").GetInt64());
                        await Reply(pipe, e.GetProperty("healReply").GetInt64());
                        Assert.Equal(0, RestingLife.MissingAt(Character, DateTime.UtcNow));
                        Assert.Equal(2, Equipment.HowMany(pipe.Session, item));
                    }
                }

                pipe.Session.State.MapId = giverMap;
                var step = QuestEngine.Book!.Step(QuestEngine.Log.Run(quest)!.StepId)!;
                long expected = step.Rewards.Where(r => r.For(200)).Sum(r => RewardFormula.Experience(200,
                    step.OptimalLevel, r.ExperienceRatio, step.Duration, CombatExperience.CharacterBonusPercent));
                expected = Almanax.WithBonus(Almanax.BonusType.QuestExperience, expected);
                int bonus = ServerSettings.Current.ExperienceBonusPercent;
                if (bonus > 0) expected += expected * bonus / 100;
                Talk(pipe.Session, giverNpc, finish.GetProperty("opening").GetInt64());
                await Reply(pipe, finish.GetProperty("reply").GetInt64());
                Assert.True(QuestEngine.Log.Finished(quest));
                Assert.Equal(experience + expected, pipe.Session.State.Experience);
                Assert.Equal(kamas, pipe.Session.State.Kamas);
                foreach (var e in p.GetProperty("encounters").EnumerateArray()) Assert.Equal(0, Equipment.HowMany(pipe.Session, e.GetProperty("item").GetInt32()));

                long paid = pipe.Session.State.Experience;
                Talk(pipe.Session, giverNpc, finish.GetProperty("opening").GetInt64());
                await Reply(pipe, finish.GetProperty("reply").GetInt64());
                Assert.Equal(paid, pipe.Session.State.Experience);

                int ownMark = -quest * 1000 - 1, otherMark = -9990001;
                pipe.Session.State.ElementsUsed.Add(ownMark);
                pipe.Session.State.ElementsUsed.Add(otherMark);
                DatabaseManager.RememberElement(Character, ownMark);
                DatabaseManager.RememberElement(Character, otherMark);
                int oldObjective = p.GetProperty("encounters")[0].GetProperty("winObjective").GetInt32();
                pipe.Session.State.QuestElementsTaken.Add((oldObjective, 12345));
                Talk(pipe.Session, giverNpc, finish.GetProperty("rewardMessage").GetInt64());
                await Reply(pipe, finish.GetProperty("repeatReply").GetInt64());
                Assert.True(QuestEngine.Log.Active(quest));
                Assert.Empty(QuestEngine.Log.Run(quest)!.Done);
                Assert.DoesNotContain(ownMark, pipe.Session.State.ElementsUsed);
                Assert.Contains(otherMark, pipe.Session.State.ElementsUsed);
                Assert.DoesNotContain((oldObjective, 12345), pipe.Session.State.QuestElementsTaken);
                Assert.Equal(paid, pipe.Session.State.Experience);
            }
            finally
            {
                Almanax.Clock = clock;
                Almanax.Reset();
                Clean();
            }
        }
    }
}
