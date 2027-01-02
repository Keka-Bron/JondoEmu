using System.Net;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>Start from an explicit location and level. From login onward only normal client messages may change the world.</summary>
public sealed class JourneyTests
{
    private sealed class Party : IAsyncDisposable
    {
        private readonly HandClock _clock = new();
        private readonly CharacterStore _store = new();
        private readonly WakfuServer _server;
        private FakeClient? _wire;
        private readonly long[] _ids;
        private const string Login = "journey";
        public Party(string folder, Place start, int level, DateTimeOffset? at = null)
        {
            Assert.Contains(new WorldMaps(folder).At(start.World, start.X, start.Y),
                ground => ground.Walkable && ground.Altitude == start.Altitude);
            var clock = _clock;
            if (at is { } time) clock.Ahead = time - DateTimeOffset.UtcNow;
            _server = new WakfuServer(new WakfuSettings { Address = IPAddress.Loopback, Port = 0 },
                new FakeAccounts(), _store.Storage, _ => { }, clock);
            _server.UseClient(folder);
            _ids = [.. new[] { "Alizane", "Belliane", "Liorane" }.Select(name =>
                _store.Add(new WakfuCharacter(0, Login.Length, name, 8, [1, 2], start)
                    { IsNew = false, Experience = Experience.Of(level) })!.Id)];
            _server.Start();
        }

        public async Task ConnectAsync()
        {
            bool reconnect = _wire is not null;
            if (reconnect)
            {
                _wire!.Dispose();
                for (int i = 0; i < 100 && _server.Parts.Population.Everybody().Any(); i++) await Task.Delay(20);
                Assert.Empty(_server.Parts.Population.Everybody());
            }
            (_wire, _) = await FakeClient.ArriveAsync(_server.Port, Login);
            await _wire.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(_ids[0]).LongText("Alizane").ToArray());
            await _wire.WaitForAsync("EnterWorld");
            await _wire.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await _wire.WaitForAsync("ActorSpawnPhase");
            await SyncAsync();
            Assert.False(_server.Parts.Population.Everybody().Single(p => p.Character?.Id == _ids[0]).Account!.Staff);
            if (!reconnect)
                foreach (long id in _ids.Skip(1))
                {
                    await _wire.SayAsync("HeroFollowRequest", 3, new WireWriter().Long(id).ToArray());
                    Assert.Equal(FollowerAnswer.Ok, (await _wire.WaitForAsync("FollowerAnswer")).Byte());
                }
            await SyncAsync();
            Assert.Equal(2, _wire.Heard.Count(m => m.Name == "HeroInformation"));
        }

        private async Task SyncAsync()
        {
            await _wire!.SayAsync("PlayedTimeRequest", 3, []);
            await _wire.WaitForAsync("PlayedTime");
        }

        public async Task TalkAsync(int kind, long action)
        {
            long npc = _server.Parts.Residents.IdOf(kind);
            await _wire!.SayAsync("NpcActionRequest", 3, new WireWriter().Long(npc).Long(action).ToArray());
            await SyncAsync();
        }

        public async Task FollowAsync(IReadOnlyDictionary<int, Dialog> dialogs, params int[] expected)
        {
            foreach (int wanted in expected)
            {
                var message = _wire!.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep");
                int dialog = new WireReader(message.Body).Int();
                Assert.Equal(wanted, dialog);
                var reply = Assert.Single(dialogs[dialog].Replies, r => r.Kind == 1 || dialogs[dialog].Replies.Count == 1);
                _wire.Heard.Clear();
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(dialog).Int(reply.Id).ToArray());
                await SyncAsync();
            }
            var close = Assert.Single(_wire!.Heard, m => m.Name is "DialogOpen" or "DialogStep");
            Assert.Equal(0, new WireReader(close.Body).Int());
        }

        public async Task VisitModuleAsync()
        {
            await _wire!.SayAsync("EnterHavenBagRequest", 3, new WireWriter().Long(0).ToArray());
            await _wire.WaitForAsync("HavenBagEntered");
            await _wire.WaitForAsync("EnterWorld");
            await _wire.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await _wire.WaitForAsync("ActorSpawnPhase");
            // The installed client talks to Mod'Ule directly from the bag entrance.
            await SyncAsync();
        }

        public async Task ChooseAsync(int reply, bool close = false)
        {
            _wire!.Heard.Clear();
            await TalkAsync(4399, 884);
            var opening = Assert.Single(_wire.Heard, m => m.Name == "DialogOpen");
            Assert.Equal(3972, new WireReader(opening.Body).Int());
            if (close) await _wire.SayAsync("DialogCloseRequest", 3, []);
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(3972).Int(reply).ToArray());
            await SyncAsync();
        }

        public void CheckAssignment(IEnumerable<Quest> pool, int expected)
        {
            var ids = pool.Select(q => q.Id).ToHashSet();
            foreach (long id in _ids)
            {
                var owned = _store.Storage.Quests.Of(id).Started.Keys.Where(ids.Contains);
                if (expected == 0) Assert.Empty(owned);
                else Assert.Equal(expected, Assert.Single(owned));
            }
        }

        public async Task<int> TakeHuntAsync()
        {
            var post = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
                .Single(pair => pair.Item.World == 546 && pair.Item.Kind == 5818);
            _wire!.Heard.Clear();
            await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001 - post.Index).Long(1).ToArray());
            await SyncAsync();
            var opening = Assert.Single(_wire.Heard, m => m.Name == "DialogOpen");
            Assert.Equal(3561, new WireReader(opening.Body).Int());
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(3561).Int(8951).ToArray());
            await SyncAsync();
            return CheckHunt();
        }

        public int CheckHunt()
        {
            var targets = _ids.Select(id =>
            {
                var log = _store.Storage.Quests.Of(id);
                Assert.Contains(3766, log.Started.Keys);
                var daily = Assert.Single(log.Started.Keys, q => q is >= 4140 and <= 4143);
                Assert.NotEqual(4143, daily);
                return daily;
            });
            return Assert.Single(targets.Distinct());
        }

        // Saved at the end of 2158, before speaking to Wikan. Other heroes have no quest.
        public void PrepareChaos(int count)
        {
            foreach (long id in _ids.Take(count))
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [2158] = 1 }, Started = { [2159] = 1 } });
        }

        // Saved at Laura's camp after the temple door. Guests lack the previous chapter.
        public void PrepareLaura(int count)
        {
            foreach (long id in _ids.Take(count))
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [2692] = 1, [2698] = 1 }, Goals = { 5312, 5330, 5331, 5332 }, Started = { [2699] = 1 } });
        }

        public async Task LauraAsync(int count)
        {
            _wire!.Heard.Clear();
            var laura = Assert.Single(_server.Parts.Residents.Everybody.Index(), pair => pair.Item.Kind == 3814 && pair.Item.World == 1134);
            await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001L - laura.Index).Long(698).ToArray());
            await SyncAsync();
            foreach (var (dialog, reply) in new[] { (3219, 8013), (3252, 8051), (3253, 8052), (3254, 8053) })
            {
                if (count > 0) Assert.Equal(dialog, new WireReader(_wire.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep").Body).Int());
                CheckReceipts(2699, 0);
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(dialog).Int(reply).ToArray());
                await SyncAsync();
            }
            CheckReceipts(2699, count);
            _wire.Heard.Clear();
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(3254).Int(8053).ToArray());
            await SyncAsync();
            CheckReceipts(2699, 0);
        }

        public void CheckLaura(int count, long before)
        {
            Assert.Equal(before + count * 500, Kamas);
            Assert.Equal(count > 0, _store.Storage.Looks.Learnt(Login.Length, Lesson.Cosmetic + (int)CosmeticKind.Title).Contains(385));
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < count;
                Assert.Equal(completed, _store.Storage.Quests.Of(id).Finished.ContainsKey(2699));
                Assert.Equal(Experience.Of(20) + (completed ? 3461 : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void PrepareDoor(int count)
        {
            foreach (long id in _ids.Take(count))
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [2700] = 1 }, Started = { [2701] = 1 } });
        }

        public async Task DigAsync(int count, IReadOnlyDictionary<int, Dialog> dialogs)
        {
            _wire!.Heard.Clear();
            await _wire.SayAsync("ElementActionRequest", 3, new WireWriter().Long(25603).Short(1197).ToArray());
            await SyncAsync();
            CheckReceipts(2701, 0);
            if (count == 0)
            {
                Assert.DoesNotContain(_wire.Heard, m => m.Name == "SceneMoment");
                return;
            }
            var scene = new WireReader(Assert.Single(_wire.Heard, m => m.Name == "SceneMoment").Body);
            Assert.False(scene.Bool());
            Assert.Equal((16299, 2055, 5), (scene.Int(), scene.Int(), scene.Byte()));
            var cast = new HashSet<long>();
            for (int i = 0; i < 5; i++) Assert.True(cast.Add(scene.Long()));
            Assert.DoesNotContain(0L, cast);
            await _wire.SayAsync("SceneMomentRequest", 3, new WireWriter().Int(16299).ToArray());
            await SyncAsync();
            CheckReceipts(2701, count);
            foreach (var (quest, kind, action, first, last) in new[] {
                (2702, 3828, 705, 3267, 3274), (2703, 3829, 706, 3269, 3293), (2704, 3827, 704, 3272, 3273) })
            {
                _wire.Heard.Clear();
                var npc = Assert.Single(_server.Parts.Residents.Everybody.Index(), pair => pair.Item.Kind == kind && pair.Item.World == 1003);
                Assert.Contains(-1_000_001L - npc.Index, cast);
                await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001L - npc.Index).Long(action).ToArray());
                await SyncAsync();
                foreach (int page in new[] { first, last })
                {
                    Assert.Equal(page, new WireReader(_wire.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep").Body).Int());
                    CheckReceipts(quest, 0);
                    await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(page).Int(Assert.Single(dialogs[page].Replies).Id).ToArray());
                    await SyncAsync();
                }
                CheckReceipts(quest, count);
            }
        }

        public void CheckDig(int count)
        {
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < count;
                var log = _store.Storage.Quests.Of(id);
                foreach (int quest in Enumerable.Range(2701, 4))
                    Assert.Equal(completed, log.Finished.ContainsKey(quest));
                Assert.Equal(completed, log.Started.ContainsKey(2705));
                Assert.Equal(Experience.Of(20) + (completed ? 4 * 3461 : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void PrepareVisit(int count, int previous, int quest, int artifact = 0)
        {
            foreach (var (index, id) in _ids.Take(artifact == 0 ? count : _ids.Length).Index())
            {
                var log = new QuestLog { Finished = { [previous] = 1 }, Started = { [quest] = 1 } };
                if (artifact != 0 && index < count) log.Finished[artifact] = 1;
                if (quest == 1955) log.Finished[1952] = 1;
                if (quest == 1859)
                {
                    log.Finished[1755] = 1;
                    log.Goals.Add(3836); // The village chief offers dialogue after his defeat.
                }
                if (quest == 1860) log.Finished[1749] = log.Finished[1846] = 1; // 1846 follows 1749 by itself, and he would speak of it first.
                if (quest == 1418) log.Finished[1462] = 1;                     // To land on this island, which follows 1249 too.
                if (quest == 2713)
                {
                    log.Finished[2692] = 1;
                    log.Goals.Add(5312); // Laura's earlier introduction unlocks the camp dialogue.
                }
                if (quest is 2712 or 2713 or 2714)
                    _store.Storage.Items.Save([new OwnedItem(_store.Storage.Items.NextUid(), id, quest == 2712 ? 19660 : 19665)
                        { Bag = OwnedItem.ForQuests, Quantity = 1 }], []);
                _store.Storage.Quests.Save(id, log);
            }
        }

        public async Task VisitAsync(int count, int quest, Place start, int kind, int action,
            IReadOnlyDictionary<int, Dialog> dialogs, (int Page, int Reply)[] steps)
        {
            var npc = Assert.Single(_server.Parts.Residents.Everybody.Index(), pair => pair.Item.Kind == kind && pair.Item.World == start.World
                && Math.Abs(pair.Item.X - start.X) + Math.Abs(pair.Item.Y - start.Y) == 1);
            _wire!.Heard.Clear();
            await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001L - npc.Index).Long(action).ToArray());
            await SyncAsync();
            if (quest == 1955)
            {
                int pageId = new WireReader(_wire.Heard.Last(m => m.Name == "DialogOpen").Body).Int();
                Assert.Equal(start.World == 839 ? 2622 : 2607, pageId);
                CheckReceipts(quest, start.World == 839 ? count : 0);
                _wire.Heard.Clear();
                await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001L - npc.Index).Long(action).ToArray());
                await SyncAsync();
                CheckReceipts(quest, 0);
                return;
            }
            foreach (var (page, reply) in steps)
            {
                if (count > 0) Assert.Equal(page, new WireReader(_wire.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep").Body).Int());
                if (quest is 1949 or 1995 or 1978 or 2705 or 2707 or 2709) CheckReceipts(quest, 0);
                Assert.Contains(dialogs[page].Replies, option => option.Id == reply);
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(page).Int(reply).ToArray());
                await SyncAsync();
            }
            if (quest == 1949 && count > 0)
            {
                Assert.Contains(_wire.Heard, m => m.Name == "EnterWorld");
                await _wire.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
                await _wire.WaitForAsync("ActorSpawnPhase");
                await SyncAsync();
            }
            CheckReceipts(quest, count);
            _wire.Heard.Clear();
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(steps[^1].Page).Int(steps[^1].Reply).ToArray());
            await SyncAsync();
            CheckReceipts(quest, 0);
            if (quest == 1949) Assert.DoesNotContain(_wire.Heard, m => m.Name == "EnterWorld");
        }

        public void CheckVisit(int count, int quest, int level, long xp, int active = 0)
        {
            if (quest == 1949)
            {
                var place = _server.Parts.Population.Everybody().Single(p => p.Character?.Id == _ids[0]).Character!.Place;
                Assert.Equal(count > 0 ? (840, -3, 0, 0) : (838, 2, -1, 0), ((int)place.World, place.X, place.Y, (int)place.Altitude));
            }
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < count;
                Assert.Equal(completed, _store.Storage.Quests.Of(id).Finished.ContainsKey(quest));
                if (quest == 2712)
                    Assert.Equal(index < active && !completed ? 1 : 0, _store.Storage.Items.Of(id).Where(item => item.Kind == 19660).Sum(item => item.Quantity));
                if (quest is 2713 or 2714)
                    Assert.Equal(index < active && (quest == 2713 || !completed) ? 1 : 0, _store.Storage.Items.Of(id).Where(item => item.Kind == 19665).Sum(item => item.Quantity));
                if (quest == 2714)
                    Assert.Equal(completed ? 1 : 0, _store.Storage.Items.Of(id).Where(item => item.Kind == 19799).Sum(item => item.Quantity));
                if (VisitReward(quest) is int reward)
                    Assert.Equal(completed ? 1 : 0, _store.Storage.Items.Of(id).Where(item => item.Kind == reward).Sum(item => item.Quantity));
                Assert.Equal(Experience.Of(level) + (completed ? xp : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void PrepareKeyChest(int eligible)
        {
            foreach (long id in _ids)
            {
                var ready = new QuestLog { Started = { [1998] = 1 } };
                for (int previous = 1995; previous <= 1997; previous++) ready.Finished[previous] = 1;
                _store.Storage.Quests.Save(id, ready);
            }
            foreach (long id in _ids.Take(3 - eligible))
            {
                var log = _store.Storage.Quests.Of(id);
                log.Finished[1998] = log.Finished[1999] = log.Finished[2000] = 1;
                log.Started.Remove(1998);
                _store.Storage.Quests.Save(id, log);
            }
        }

        public async Task TakeKeyAsync(int eligible)
        {
            await _wire!.SayAsync("ElementActionRequest", 3, new WireWriter().Long(22693).Short(447).ToArray());
            await SyncAsync();
            for (int i = 0; i < _ids.Length; i++)
            {
                var id = _ids[i];
                Assert.Equal(i >= 3 - eligible ? 1 : 0,
                    _store.Storage.Items.Of(id).Where(item => item.Kind == 18582).Sum(item => item.Quantity));
                Assert.DoesNotContain(4041, _store.Storage.Quests.Of(id).Goals);
            }
        }

        public async Task VisitHouseAsync(int count)
        {
            _wire!.Heard.Clear();
            if (count > 0)
            {
                await TalkAsync(3405, 654);
                Assert.Equal(3048, new WireReader(Assert.Single(_wire.Heard, m => m.Name == "DialogOpen").Body).Int());
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(3048).Int(7585).ToArray());
                await SyncAsync();
                Assert.Equal(3049, new WireReader(_wire.Heard.Last(m => m.Name == "DialogStep").Body).Int());
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(3049).Int(7587).ToArray());
                await SyncAsync();
            }
            CheckReceipts(2448, 0);
            foreach (var (index, id) in _ids.Index())
            {
                var log = _store.Storage.Quests.Of(id);
                Assert.Equal(index < count, log.Goals.Contains(4850));
                Assert.DoesNotContain(4855, log.Goals);
            }
            await _wire.SayAsync("ElementActionRequest", 3, new WireWriter().Long(25093).Short(1056).ToArray());
            await SyncAsync();
            CheckReceipts(2448, count);
            Assert.Equal(count > 0, _wire.Heard.Any(m => m.Name == "EnterWorld"));
            if (count == 0) return;
            await _wire.SayAsync("PlayerLanguage", 3, "fr"u8.ToArray());
            await _wire.WaitForAsync("ActorSpawnPhase");
            await SyncAsync();
            Assert.Equal(919, _server.Parts.Population.Everybody().Single(p => p.Character?.Id == _ids[0]).Character!.Place.World);
        }

        public async Task ReachChadAsync(int count, Place start)
        {
            var body = new WireWriter().Int(1);
            new WalkPath(start.X, start.Y, start.Altitude, [.. Enumerable.Repeat(new Step(7, 0), 6)]).Write(body);
            await _wire!.SayAsync("WalkRequest", 3, body.ToArray());
            await SyncAsync();
            var leader = _server.Parts.Population.Everybody().Single(p => p.Character?.Id == _ids[0]);
            var at = leader.Character!.Place;
            Assert.Equal((845L, 1, -4, 0), (at.World, at.X, at.Y, (int)at.Altitude));
            _wire.Heard.Clear();
            var chad = Assert.Single(_server.Parts.Residents.Everybody.Index(), pair => pair.Item.Kind == 3238 && pair.Item.World == 845);
            await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(-1_000_001L - chad.Index).Long(584).ToArray());
            await SyncAsync();
            Assert.Equal(2651, new WireReader(_wire.Heard.Last(m => m.Name == "DialogOpen").Body).Int());
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(2651).Int(6365).ToArray());
            await SyncAsync();
            CheckReceipts(1976, count);
            if (count > 0) Assert.Equal(2652, new WireReader(_wire.Heard.Last(m => m.Name == "DialogStep").Body).Int());
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(2652).Int(6366).ToArray());
            await SyncAsync();
            CheckReceipts(1977, 0);
            var fight = _server.Parts.Fights.Of(leader);
            if (count == 0) Assert.Null(fight);
            else
            {
                Assert.NotNull(fight);
                Assert.Equal(new[] { 4654, 4654, 4683 }, fight.Fighters.Where(f => f.Team == 1).Select(f => f.Who.Breed).Order());
            }
        }

        public long Kamas => _store.Storage.Items.Kamas(Login.Length);

        public async Task ReportChaosAsync(int count)
        {
            _wire!.Heard.Clear();
            await TalkAsync(3272, 594);
            Assert.Equal(2814, new WireReader(_wire.Heard.Last(m => m.Name == "DialogOpen").Body).Int());
            CheckReward(2159, 32788, 0);
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(2814).Int(15250).ToArray());
            await SyncAsync();
            if (count > 0)
            {
                Assert.Equal(7144, new WireReader(_wire.Heard.Last(m => m.Name == "DialogStep").Body).Int());
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(7144).Int(15251).ToArray());
                await SyncAsync();
            }
            CheckReceipts(2159, count);
            if (count > 0)
            {
                _wire.Heard.Clear();
                await TalkAsync(3272, 594);
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(2814).Int(15250).ToArray());
                await SyncAsync();
                CheckReceipts(2159, 0);
            }
        }

        private void CheckReceipts(int quest, int count)
        {
            var paid = _wire!.Heard.Where(m => m.Name == "QuestDone").Select(m =>
            {
                var body = new WireReader(m.Body);
                return (Who: body.Long(), Quest: body.Int());
            }).Where(p => p.Quest == quest).Select(p => p.Who).Order();
            Assert.Equal(_ids.Take(count).Order(), paid);
        }

        public void CheckChaos(int count, long before)
        {
            Assert.Equal(before + count * 250, Kamas);
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < count;
                Assert.Equal(completed, _store.Storage.Quests.Of(id).Finished.ContainsKey(2159));
                Assert.Equal(completed ? 1 : 0, _store.Storage.Items.Of(id).Where(i => i.Kind == 32788).Sum(i => i.Quantity));
                Assert.Equal(Experience.Of(5) + (completed ? 577 : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void PrepareBounty(int count)
        {
            foreach (long id in _ids.Take(count))
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [3971] = 1, [3972] = 1, [3973] = 1 }, Started = { [3974] = 1 } });
        }

        public async Task ClaimBountyAsync(int count)
        {
            _wire!.Heard.Clear();
            await TalkAsync(4573, 930);
            var page = new WireReader(_wire.Heard.Last(m => m.Name == "DialogOpen").Body).Int();
            Assert.Equal(count > 0, page == 4144);
            await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(4144).Int(10344).ToArray());
            await SyncAsync();
            CheckReceipts(3974, count);
        }

        public void CheckBounty(int count, long before)
        {
            Assert.Equal(before + count * 3000, Kamas);
            var looks = _store.Storage.Looks;
            Assert.Equal(count > 0, looks.Learnt(Login.Length, Lesson.Cosmetic + (int)CosmeticKind.Title).Contains(518));
            Assert.Equal(count > 0, looks.Learnt(Login.Length, Lesson.Emote).Contains(20230));
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < count;
                Assert.Equal(completed, _store.Storage.Quests.Of(id).Finished.ContainsKey(3974));
                Assert.Equal(Experience.Of(15) + (completed ? 8077 : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void AfterCult(int count)
        {
            foreach (long id in _ids.Take(count))
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [2170] = 1 } });
        }

        public async Task HearUlluAsync(int eligible)
        {
            _wire!.Heard.Clear();
            await TalkAsync(1134, 46);
            if (eligible > 0)
            {
                foreach (var (page, reply) in new[] { (3199, 7944), (3200, 7946), (3201, 7947), (3202, 7948), (3203, 7949) })
                {
                    var shown = _wire.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep");
                    Assert.Equal(page, new WireReader(shown.Body).Int());
                    CheckReward(2675, 18768, 0);
                    await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(page).Int(reply).ToArray());
                    await SyncAsync();
                }
            }
            else
                Assert.DoesNotContain(_wire.Heard, m => m.Name == "DialogOpen" && new WireReader(m.Body).Int() == 3199);
            CheckReceipts(2675, eligible);
        }

        public void CheckUllu(int level, int eligible)
        {
            foreach (var (index, id) in _ids.Index())
            {
                bool completed = index < eligible;
                Assert.Equal(completed, _store.Storage.Quests.Of(id).Finished.ContainsKey(2675));
                Assert.Equal(completed ? 1 : 0, _store.Storage.Items.Of(id).Where(i => i.Kind == 18768).Sum(i => i.Quantity));
                Assert.Equal(Experience.Of(level) + (completed ? 2308 : 0), _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public async Task RuelAsync(bool eligible)
        {
            _wire!.Heard.Clear();
            await TalkAsync(4573, 930);
            async Task Reply(int dialog, int reply)
            {
                var page = _wire.Heard.Last(m => m.Name is "DialogOpen" or "DialogStep");
                Assert.Equal(dialog, new WireReader(page.Body).Int());
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(dialog).Int(reply).ToArray());
                await SyncAsync();
            }
            if (eligible)
            {
                await Reply(4142, 10342);
                await Reply(4143, 10343);
                await Reply(4145, 10345);
                await TalkAsync(4573, 930);
                await Reply(4150, 10351);
            }
            else
            {
                Assert.DoesNotContain(_wire.Heard, m => m.Name == "DialogOpen" && new WireReader(m.Body).Int() == 4142);
                await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(4150).Int(10351).ToArray());
                await SyncAsync();
            }
            var completed = _wire.Heard.Where(m => m.Name == "QuestDone").Select(m =>
            {
                var body = new WireReader(m.Body);
                return (Who: body.Long(), Quest: body.Int());
            }).Where(p => p.Quest == 3971).Select(p => p.Who).Order();
            Assert.Equal(eligible ? _ids.Order().ToArray() : Array.Empty<long>(), completed.ToArray());
            CheckRuel(eligible);
        }

        public void CheckRuel(bool eligible)
        {
            foreach (long id in _ids)
            {
                var log = _store.Storage.Quests.Of(id);
                Assert.Equal(eligible, log.Finished.ContainsKey(3971));
                if (!eligible) Assert.DoesNotContain(3971, log.Started.Keys);
            }
        }

        // A saved party arriving from the hideout, before the court introduction.
        public void PrepareTrial()
        {
            Assert.Null(_wire);
            foreach (long id in _ids)
                _store.Storage.Quests.Save(id, new QuestLog { Finished = { [3971] = 1, [3972] = 1 }, Started = { [3973] = 1 } });
        }

        public async Task TrialAsync(string folder)
        {
            var people = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Index()
                .Where(p => p.Item.World == 1214 && p.Item.Kind is 4694 or 4695).ToDictionary(p => p.Item.Kind, p => -1_000_001L - p.Index);
            var monsters = Monster.All(folder);
            var dialogs = Dialog.All(folder);
            async Task Act(int kind, long action)
            {
                _wire!.Heard.Clear();
                await _wire.SayAsync("NpcActionRequest", 3, new WireWriter().Long(people[kind]).Long(action).ToArray());
                await SyncAsync();
            }
            async Task Interview(int kind, params (int Page, int Answer)[] choices)
            {
                await Act(kind, monsters[kind].Actions.First(a => a.Kind == MonsterAction.Talk).Id);
                foreach (var (page, answer) in choices)
                {
                    var shown = Assert.Single(_wire!.Heard, m => m.Name is "DialogOpen" or "DialogStep");
                    Assert.Equal(page, new WireReader(shown.Body).Int());
                    Assert.Contains(dialogs[page].Replies, r => r.Id == answer);
                    _wire.Heard.Clear();
                    await _wire.SayAsync("DialogReplyRequest", 3, new WireWriter().Int(page).Int(answer).ToArray());
                    await SyncAsync();
                }
            }
            async Task Watch(int moment, int actors, int signal)
            {
                var scene = new WireReader(Assert.Single(_wire!.Heard, m => m.Name == "SceneMoment").Body);
                Assert.False(scene.Bool());
                Assert.Equal((moment, 2321, actors), (scene.Int(), scene.Int(), scene.Byte()));
                for (int i = 0; i < actors; i++) Assert.NotEqual(0, scene.Long());
                await _wire.SayAsync("SceneMomentRequest", 3, new WireWriter().Int(signal).ToArray());
                await SyncAsync();
            }

            await Watch(19518, 3, 2);
            await Act(4694, 974);
            Assert.DoesNotContain(_wire!.Heard, m => m.Name == "SceneMoment");
            await Interview(4695, (4162, 10381), (4164, 10380), (4168, 10390), (4166, 10383), (4165, 10397));
            await Interview(4694, (4173, 10401), (4174, 10431), (4180, 10419), (4181, 10420), (4182, 10421),
                (4177, 10432), (4185, 10433), (4184, 10423), (4178, 10413), (4179, 10417));
            foreach (int clue in new[] { 25015, 25018, 25019 })
                Assert.Contains(_store.Storage.Items.Of(_ids[0]), item => item.Kind == clue);
            await Act(4694, 974);
            foreach (long id in _ids) Assert.Contains(3973, _store.Storage.Quests.Of(id).Started.Keys);
            await Watch(19563, 6, 42);
            var receipts = _wire.Heard.Where(m => m.Name == "QuestDone").Select(m =>
            {
                var reader = new WireReader(m.Body);
                return (Who: reader.Long(), Quest: reader.Int());
            }).Where(x => x.Quest == 3973).Select(x => x.Who).Order();
            Assert.Equal(_ids.Order(), receipts);
        }

        public void CheckTrial()
        {
            foreach (long id in _ids)
            {
                var log = _store.Storage.Quests.Of(id);
                Assert.Contains(3973, log.Finished.Keys);
                Assert.Contains(3974, log.Started.Keys);
                Assert.Equal(Experience.Of(15) + 6235, _store.Of(Login.Length).Single(c => c.Id == id).Experience);
            }
        }

        public void Tomorrow() => _clock.Ahead += TimeSpan.FromDays(1);

        public async Task PrayAsync(bool accepted, bool fiftieth = false)
        {
            _wire!.Heard.Clear();
            await TalkAsync(Residents.AlmanaxAltar, 230);
            var paid = _wire.Heard.Where(m => m.Name == "QuestDone").Select(m =>
            {
                var body = new WireReader(m.Body);
                return (Who: body.Long(), Quest: body.Int());
            }).ToArray();
            foreach (int quest in new[] { QuestHandler.Almanax, 4249 })
            {
                long[] expected = (quest == 4249 ? fiftieth : accepted) ? _ids : [];
                Assert.Equal(expected.Order(), paid.Where(p => p.Quest == quest).Select(p => p.Who).Order());
            }
        }

        public void CheckPrayers(int days)
        {
            CheckReward(QuestHandler.Almanax, 14168, days);
            CheckReward(4249, 23958, days >= 50 ? 1 : 0);
            if (days is > 0 and < 50)
                foreach (long id in _ids)
                    Assert.Equal(days, _store.Storage.Quests.Of(id).Progress[QuestHandler.Prayers]);
        }

        public void CheckReward(int quest, int item, int count)
        {
            foreach (long id in _ids)
            {
                Assert.Equal(count != 0, _store.Storage.Quests.Of(id).Finished.ContainsKey(quest));
                Assert.Equal(count, _store.Storage.Items.Of(id).Where(i => i.Kind == item).Sum(i => i.Quantity));
            }
        }

        public async ValueTask DisposeAsync()
        {
            _wire?.Dispose();
            await _server.DisposeAsync();
            _store.Dispose();
        }
    }

    [Fact]
    public void Dungeon_hunts_bind_to_the_boss_room_and_not_to_similarly_named_monsters()
    {
        if (MapTests.Client is not { } folder) return;
        var goals = QuestContent.Load(new WakfuSettings().ContentFolder).Goals;
        var dungeons = Dungeon.All(folder);
        (int Goal, int Dungeon, int Boss)[] targets =
        [
            (8662, 47, 5114),
            (8680, 9, 2348),
            (8705, 127, 4327),
            (8706, 129, 4400),
            (9151, 152, 4780),
            (9557, 154, 5040),
            (10244, 176, 5277),
            (10245, 177, 5283),
            (10246, 178, 5289),
            (10247, 179, 5295),
            (10501, 185, 5382),
            (10951, 164, 5229),
        ];
        foreach (var (goal, dungeon, boss) in targets)
        {
            Assert.Equal(dungeon, goals[goal].Dungeon);
            Assert.Empty(goals[goal].Kill);
            Assert.Contains(boss, dungeons[dungeon].Monsters);
        }
    }

    [Theory]
    [InlineData(133, 50, 9952, 8411, 8415)]
    [InlineData(134, 200, 9953, 8410, 8412)]
    [InlineData(164, 215, 9955, 9954, 9958)]
    public void Mineral_Tower_brackets_keep_separate_clears_and_competitive_goals(
        int dungeon, int bracket, int first, int repeat, int tierThree)
    {
        if (MapTests.Client is not { } folder) return;
        var goals = QuestContent.Load(new WakfuSettings().ContentFolder).Goals;
        Assert.Equal(bracket, Dungeon.All(folder)[dungeon].HighestLevel);
        Assert.Equal(dungeon, goals[first].Dungeon);
        Assert.Equal(dungeon, goals[repeat].Dungeon);
        for (int tier = 3; tier <= 5; tier++)
        {
            var rule = goals[tierThree + tier - 3];
            Assert.Equal(dungeon, rule.Dungeon);
            Assert.Equal(tier, rule.Stasis);
            Assert.True(rule.Competitive);
        }
    }

    [Fact]
    public void Every_offered_Module_target_has_a_dungeon_of_the_requested_level()
    {
        if (MapTests.Client is not { } folder) return;
        var goals = QuestContent.Load(new WakfuSettings().ContentFolder).Goals;
        var dungeons = Dungeon.All(folder);
        var targets = Quest.All(folder).Values.Where(q => q.Category is 684 or 685 or 686 or 687 or 810);
        var ids = new HashSet<int>();
        foreach (var quest in targets.Where(q => q.Id != 4065))
        {
            var goal = goals[Assert.Single(quest.Goals).Id];
            Assert.Equal(quest.Level, goal.AtLevel);
            Assert.Equal(goal.AtLevel, dungeons[goal.Dungeon].HighestLevel);
            Assert.True(ids.Add(goal.Dungeon), $"Duplicate scoreboard for dungeon {goal.Dungeon}");
        }
        Assert.Equal(103, ids.Count);
    }

    [Theory]
    [InlineData(50)]
    [InlineData(51)]
    [InlineData(231)]
    public async Task Module_offers_one_shared_daily_per_unlocked_bracket(int level)
    {
        if (MapTests.Client is not { } folder) return;
        var noon = new DateTimeOffset(2027, 1, 1, 12, 0, 0, TimeSpan.Zero);
        await using var party = new Party(folder, new Place(527, 8, 53, 0), level, noon);
        await party.ConnectAsync();
        await party.VisitModuleAsync();
        var quests = Quest.All(folder).Values.ToLookup(q => q.Category);
        (int Category, int Reply, int Minimum)[] bands =
            [(684, 10124, 51), (685, 10019, 96), (686, 10020, 141), (687, 10441, 186), (810, 11972, 231)];
        await party.ChooseAsync(10124, close: true);
        party.CheckAssignment(quests[684], 0);
        foreach (var (category, reply, min) in bands)
        {
            await party.ChooseAsync(reply);
            await party.ChooseAsync(reply);
            party.CheckAssignment(quests[category], level < min ? 0 : QuestHandler.DailyHunt(quests[category], noon));
        }
        await party.ConnectAsync();
        foreach (var (category, _, min) in bands)
            party.CheckAssignment(quests[category], level < min ? 0 : QuestHandler.DailyHunt(quests[category], noon));
    }

    [Fact]
    public async Task Independent_parties_keep_the_same_Astrub_hunt_through_reconnect()
    {
        if (MapTests.Client is not { } folder) return;
        var start = new Place(546, -8, 15, 0);
        int target;
        var noon = new DateTimeOffset(2026, 12, 31, 12, 0, 0, TimeSpan.Zero);
        await using (var first = new Party(folder, start, 21, noon))
        {
            await first.ConnectAsync();
            target = await first.TakeHuntAsync();
            await first.ConnectAsync();
            Assert.Equal(target, first.CheckHunt());
        }
        await using var second = new Party(folder, start, 21, noon.AddHours(9));
        await second.ConnectAsync();
        Assert.Equal(target, await second.TakeHuntAsync());
    }

    [Fact]
    public void The_server_day_selects_the_same_hunt_after_a_restart_and_rotates_at_the_client_reset()
    {
        if (MapTests.Client is not { } folder) return;
        var quests = Quest.All(folder).Values;
        var hunts = NpcContent.Load(new WakfuSettings().ContentFolder).Deeds.Values
            .Where(d => d.ShareHunt).Select(d => d.OneOf).Distinct().ToArray();
        Assert.Contains(701, hunts);
        Assert.Contains(684, hunts);
        foreach (int category in hunts)
        {
            var pool = quests.Where(q => q.Category == category).ToArray();
            Assert.NotEmpty(pool);
            var first = pool[0];
            Assert.All(pool, q =>
            {
                Assert.Equal(TimeSpan.FromDays(1), q.Period);
                Assert.Equal(first.PeriodsFrom, q.PeriodsFrom);
                if (category is not (684 or 685 or 686 or 687 or 810))
                {
                    Assert.Equal(first.Level, q.Level);
                    Assert.Contains(q.When.Trim(), new[] { "", "False" });
                }
            });
            var choices = pool.Where(q => q.When.Trim() != "False" && q.Id is not (4065 or 4165)).Select(q => q.Id).Order().ToArray();
            Assert.True(choices.Length > 1);
            HashSet<int> seen = [];
            for (int day = 0; day < choices.Length; day++)
            {
                var reset = first.PeriodsFrom.AddDays(3000 + day);
                int target = QuestHandler.DailyHunt(pool, reset);
                Assert.Equal(target, QuestHandler.DailyHunt(pool.Reverse(), reset.AddDays(1).AddTicks(-1)));
                Assert.NotEqual(target, QuestHandler.DailyHunt(pool, reset.AddDays(1)));
                Assert.True(seen.Add(target));
            }
            Assert.Equal(choices, seen.Order());
        }
    }

    [Fact]
    public async Task Almanax_checks_the_level_before_granting_a_prayer()
    {
        if (MapTests.Client is not { } folder) return;
        await using var party = new Party(folder, new Place(441, 8, 9, 12), 9);
        await party.ConnectAsync();
        await party.PrayAsync(false);
        party.CheckPrayers(0);
    }

    [Fact]
    public async Task Fifty_daily_prayers_pay_each_hero_once_and_survive_reconnect()
    {
        if (MapTests.Client is not { } folder) return;
        var start = new Place(441, 8, 9, 12);
        const int level = 10;
        var daily = Quest.All(folder)[QuestHandler.Almanax];
        Assert.Equal(TimeSpan.FromDays(1), daily.Period);
        Assert.Equal(50, Assert.Single(Quest.All(folder)[4249].Goals).Wanted);
        await using var party = new Party(folder, start, level, daily.PeriodsFrom.AddDays(5000).AddHours(12));
        await party.ConnectAsync();
        party.CheckPrayers(0);
        for (int day = 1; day <= 50; day++)
        {
            if (day > 1) party.Tomorrow();
            await party.PrayAsync(true, day == 50);
            party.CheckPrayers(day);
            if (day is 1 or 49 or 50)
            {
                await party.ConnectAsync();
                party.CheckPrayers(day);
            }
            await party.PrayAsync(false);
            party.CheckPrayers(day);
        }
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new
            {
                Test = nameof(Fifty_daily_prayers_pay_each_hero_once_and_survive_reconnect),
                Start = start, Level = level, Characters = 3, VirtualDays = 50, ReconnectedAfter = new[] { 1, 49, 50 },
                Action = "NpcActionRequest", Npc = Residents.AlmanaxAltar, ActionId = 230, DuplicateAttempts = 50,
                Results = new[] { new { Quest = daily.Id, Reward = 14168, Quantity = 50 }, new { Quest = 4249, Reward = 23958, Quantity = 1 } }
            };
            File.WriteAllText(Path.Combine(directory, "journey-prayers.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Fact]
    public async Task Almanax_pays_each_hero_once_even_after_reconnecting()
    {
        if (MapTests.Client is not { } folder) return;
        await using var party = new Party(folder, new Place(441, 8, 9, 12), 30);
        await party.ConnectAsync();
        party.CheckReward(QuestHandler.Almanax, 14168, 0);
        await party.TalkAsync(Residents.AlmanaxAltar, 230);
        party.CheckReward(QuestHandler.Almanax, 14168, 1);
        await party.ConnectAsync();
        party.CheckReward(QuestHandler.Almanax, 14168, 1);
        await party.TalkAsync(Residents.AlmanaxAltar, 230);
        party.CheckReward(QuestHandler.Almanax, 14168, 1);
    }

    [Fact]
    public async Task Percedal_can_be_spoken_to_again_after_all_his_replies()
    {
        if (MapTests.Client is not { } folder) return;
        var dialogs = Dialog.All(folder);
        var talk = Monster.All(folder)[4687].Actions.First(a => a.Kind == MonsterAction.Talk);
        await using var party = new Party(folder, new Place(527, 12, 156, 0), 6);
        await party.ConnectAsync();
        for (int i = 0; i < 2; i++)
        {
            await party.TalkAsync(4687, talk.Id);
            await party.FollowAsync(dialogs, 4191, 6136, 6137, 6138, 6139, 6140);
        }
    }

    [Theory]
    [InlineData(14, false)]
    [InlineData(15, true)]
    public async Task Ruel_checks_the_level_and_remembers_the_three_hunters(int level, bool eligible)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[3971];
        Assert.Equal(15, quest.Level);
        Assert.Equal(8451, Assert.Single(quest.Goals).Id);
        Assert.Empty(quest.Rewards);
        var start = new Place(527, -24, 2, 0);
        await using var party = new Party(folder, start, level);
        await party.ConnectAsync();
        party.CheckRuel(false);
        await party.RuelAsync(eligible);
        await party.ConnectAsync();
        party.CheckRuel(eligible);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Ruel_checks_the_level_and_remembers_the_three_hunters),
                Start = start, Level = level, Npc = 4573, Quest = quest.Id, Characters = 3,
                CompletionCount = eligible ? 3 : 0, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-ruel-{level}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Chad_waits_for_the_report_before_the_militia_ambush(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[1976];
        Assert.Equal("GetRealLevel() >= 140 and IsAchievementComplete(1975)", quest.When);
        Assert.Equal(3999, Assert.Single(quest.Goals).Id);
        var start = new Place(845, 1, 2, 0);
        await using var party = new Party(folder, start, 140);
        party.PrepareVisit(count, 1975, 1976);
        await party.ConnectAsync();
        party.CheckVisit(0, 1976, 140, 11568230);
        await party.ReachChadAsync(count, start);
        party.CheckVisit(count, 1976, 140, 11568230);
        await party.ConnectAsync();
        party.CheckVisit(count, 1976, 140, 11568230);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Chad_waits_for_the_report_before_the_militia_ambush), Start = start,
                Level = 140, Previous = 1975, Active = count, Npc = 3238, Quest = 1976, Characters = 3, Steps = 6,
                CompletionCount = count, ExperiencePerCompletion = 11568230, Reconnected = true, Ambush = count > 0 };
            File.WriteAllText(Path.Combine(directory, $"journey-chad-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Xelorium_house_requires_the_rescue_and_records_the_visit(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[2448];
        Assert.Equal("GetRealLevel() >= 155 and IsAchievementComplete(2447)", quest.When);
        Assert.Equal(new[] { 4850, 4855 }, quest.Goals.Select(g => g.Id));
        var xp = Experience.FixedQuest(Assert.Single(Assert.Single(quest.Rewards).Values));
        Assert.Equal(54228600, xp);
        var start = new Place(922, -29, 45, -35);
        await using var party = new Party(folder, start, 155);
        party.PrepareVisit(count, 2447, 2448);
        await party.ConnectAsync();
        party.CheckVisit(0, 2448, 155, xp);
        await party.VisitHouseAsync(count);
        party.CheckVisit(count, 2448, 155, xp);
        await party.ConnectAsync();
        party.CheckVisit(count, 2448, 155, xp);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Xelorium_house_requires_the_rescue_and_records_the_visit), Start = start,
                Level = 155, Previous = 2447, Active = count, Npc = 3405, Quest = 2448, Characters = 3,
                Replies = count == 0 ? Array.Empty<int>() : new[] { 7585, 7587 }, Element = 25093, Action = 1056,
                Entered = count > 0 ? 919 : 0, CompletionCount = count, ExperiencePerCompletion = xp, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-house-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Vault_key_chest_respects_each_hero_history_and_never_duplicates(int eligible)
    {
        if (MapTests.Client is not { } folder) return;
        await using var party = new Party(folder, new Place(855, -85, -233, 32), 145);
        party.PrepareKeyChest(eligible);
        await party.ConnectAsync();
        await party.TakeKeyAsync(eligible);
        await party.TakeKeyAsync(eligible);
        await party.ConnectAsync();
        await party.TakeKeyAsync(eligible);
    }

    private static int? VisitReward(int quest) => quest switch { 1764 => 18190, 1995 => 18601, 2712 => 19665, 2713 => 19639, 2714 => 19661, _ => null };

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Field_reports_pay_only_eligible_heroes(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var dialogs = Dialog.All(folder);
        var quests = Quest.All(folder);
        async Task Visit(int id, int previous, int goal, int level, int xp, Place start, int npc, int action, params (int, int)[] steps)
        {
            var quest = quests[id];
            // The laboratory entry lists level 135, but its activation criterion is level 121.
            Assert.Equal(level, quest.Level);
            int minimum = id switch { 1568 => 121, 3233 => 81, 3238 => 115, 3243 => 126, _ => level };
            var gate = id is 2705 or 2707 or 2709 or 2712 or 2713 or 2714 ? "" : $"GetRealLevel()>={minimum}and";
            Assert.Equal($"{gate}IsAchievementComplete({previous})", quest.When.Replace(" ", ""));
            Assert.Equal(goal, Assert.Single(quest.Goals).Id);
            var reward = Assert.Single(quest.Rewards, r => r.Kind == QuestReward.Experience);
            if (id == 2714) Assert.Contains(quest.Rewards, r => r.Kind == QuestReward.Item && r.Values is [19799, 1]);
            int kamas = id switch { 1949 => 5000, 1978 => 10000, 1995 => 20000, 1859 => 10000, 2707 or 2714 => 500, _ => 0 };
            Assert.Equal(1 + (VisitReward(id) != null ? 1 : 0) + (kamas > 0 ? 1 : 0) + (id == 2714 ? 1 : 0), quest.Rewards.Count);
            if (VisitReward(id) is int item) Assert.Contains(quest.Rewards, r => r.Kind == QuestReward.Item && r.Values is [var kind, 1] && kind == item);
            if (kamas > 0) Assert.Contains(quest.Rewards, r => r.Kind == QuestReward.Kamas && r.Values is [var amount] && amount == kamas);
            Assert.Equal(xp, Experience.FixedQuest(Assert.Single(reward.Values)));
            await using var party = new Party(folder, start, level);
            int artifact = id switch { 3233 => 1848, 3238 => 1409, 3243 => 2000, _ => 0 };
            party.PrepareVisit(count, previous, id, artifact);
            await party.ConnectAsync();
            long before = party.Kamas;
            party.CheckVisit(0, id, level, xp, count);
            await party.VisitAsync(count, id, start, npc, action, dialogs, steps);
            party.CheckVisit(count, id, level, xp, count);
            Assert.Equal(before + count * kamas, party.Kamas);
            await party.ConnectAsync();
            party.CheckVisit(count, id, level, xp, count);
            Assert.Equal(before + count * kamas, party.Kamas);
            if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
            {
                var evidence = new { Test = nameof(Field_reports_pay_only_eligible_heroes), Start = start,
                    Level = level, Previous = previous, Active = artifact == 0 ? count : 3, Eligible = count, ArtifactQuest = artifact, Npc = npc, Quest = id, Characters = 3,
                    Replies = steps.Select(p => p.Item2), CompletionCount = count, ExperiencePerCompletion = xp, Reconnected = true };
                File.WriteAllText(Path.Combine(directory, $"journey-visit-{id}-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
            }
        }
        await Visit(1995, 1994, 4035, 145, 32012181, new Place(858, 2, -4, 0), 3119, 572,
            (2630, 6320), (2631, 6321), (2633, 6323));
        await using (var home = new Party(folder, new Place(838, 2, -1, 0), 140))
        {
            home.PrepareVisit(count, 1954, 1955);
            await home.ConnectAsync();
            await home.VisitAsync(count, 1955, new Place(838, 2, -1, 0), 3150, 569, dialogs, []);
            home.CheckVisit(0, 1955, 140, 703818);
        }
        if (count == 3)
        {
            var maps = new WorldMaps(folder);
            var arrival = new Place(840, -3, 0, 0);
            Assert.True(maps.CanStand(arrival));
            Assert.NotEmpty(maps.Steps(arrival));
        }
        await Visit(1949, 1948, 3962, 140, 703818, new Place(838, 2, -1, 0), 3150, 569, (2607, 6253), (2608, 6255));
        await Visit(1955, 1954, 3970, 140, 703818, new Place(839, -8, 3, 5), 3108, 557);
        await Visit(1859, 1848, 3863, 115, 2959497, new Place(800, -14, -11, 0), 2997, 519, (2548, 6236), (2600, 6237));
        await Visit(1860, 1859, 3864, 115, 2959497, new Place(792, -121, -92, -80), 2978, 518, (2574, 6233), (2599, 6235));
        await Visit(2705, 2704, 5339, 20, 3461, new Place(1134, 16, 9, 0), 3819, 703,
            (3225, 8008), (3275, 8074), (3276, 8075), (3277, 8078));
        await Visit(2707, 2706, 5342, 20, 9230, new Place(1134, 16, 9, 0), 3819, 703, (3225, 8080), (3278, 8081));
        await Visit(2709, 2708, 5344, 20, 3461, new Place(1134, 16, 9, 0), 3819, 703, (3225, 8083), (3279, 8084), (3280, 8085));
        await Visit(2712, 2720, 5347, 20, 3461, new Place(1134, 16, 9, 0), 3819, 703, (3225, 8086), (3281, 8087));
        await Visit(2713, 2712, 5348, 20, 3461, new Place(1134, -22, 78, -11), 3814, 698, (3219, 8088), (3282, 8089));
        await Visit(2714, 2713, 5349, 20, 5769, new Place(436, 0, 1, 0), 2805, 436, (2315, 8094), (3283, 8098), (3284, 8102), (3285, 8103));
        await Visit(3233, 3231, 6762, 115, 11538, new Place(1120, 5, 6, 4), 4273, 851, (3849, 9733), (3851, 9734));
        await Visit(3238, 3236, 6772, 120, 11538, new Place(1120, 5, 6, 4), 4273, 851, (3849, 9741), (3857, 9742));
        await Visit(3243, 3241, 6784, 145, 11538, new Place(1120, 5, 6, 4), 4273, 851, (3849, 9747), (3860, 9748));
        await Visit(1568, 1567, 2948, 135, 3905613, new Place(593, -4, 9, 2), 2625, 401, (2259, 5437), (2263, 5434));
        await Visit(1978, 1977, 4001, 140, 23106230, new Place(845, 1, -4, 0), 3238, 584,
            (2651, 6368), (2653, 6369), (2654, 6371), (2655, 6372));
        await Visit(1986, 1983, 4020, 140, 11568230, new Place(859, 179, -4, 0), 3116, 551,
            (2619, 6281), (2671, 6411), (2672, 6413), (2674, 6410), (2675, 6414), (2676, 6415));
        await Visit(1418, 1249, 2681, 102, 230760, new Place(1384, -57, -50, 6), 5537, 1261, (2174, 5299), (2212, 5300));
        await Visit(1761, 1760, 3827, 115, 2959497, new Place(796, 4, 26, 0), 2979, 535, (2559, 6171), (2584, 6208));
        await Visit(1764, 1763, 3830, 115, 3374865, new Place(796, 4, 26, 0), 2979, 535, (2587, 6212), (2588, 6214));
        await Visit(2963, 2928, 6200, 35, 23076, new Place(1063, -59, -2, 0), 4041, 764, (3555, 9099), (3607, 9100));
        await Visit(1112, 1111, 2049, 100, 751412, new Place(507, 13, -18, 0), 2370, 273, (1986, 4589), (1993, 4590));
        await Visit(1125, 1244, 2065, 100, 751412, new Place(508, -9, 12, 0), 2371, 274, (1987, 4649));
        await Visit(1224, 1109, 2194, 100, 876888, new Place(504, 1, -60, 8), 2394, 277, (2047, 4738), (2051, 4739));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Sunken_door_scene_then_three_archaeologists_in_order(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quests = Quest.All(folder);
        foreach (int id in Enumerable.Range(2701, 4))
        {
            Assert.Equal($"IsAchievementComplete({id - 1})", quests[id].When);
            Assert.Equal(id + 2634, Assert.Single(quests[id].Goals).Id);
        }
        var start = new Place(1003, -9, -3, -15);
        await using var party = new Party(folder, start, 20);
        party.PrepareDoor(count);
        await party.ConnectAsync();
        party.CheckDig(0);
        await party.DigAsync(count, Dialog.All(folder));
        party.CheckDig(count);
        await party.ConnectAsync();
        party.CheckDig(count);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Sunken_door_scene_then_three_archaeologists_in_order), Start = start,
                Level = 20, Previous = 2700, Active = count, Door = 25603, Scene = count > 0 ? 2055 : 0,
                Signal = count > 0 ? 16299 : 0, Characters = 3, CompletionCount = count * 4,
                Quests = new[] { 2701, 2702, 2703, 2704 }, ExperiencePerCompletion = 3461, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-dig-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Laura_checks_the_temple_and_pays_each_archaeologist_once(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[2699];
        Assert.Equal("IsAchievementComplete(2698)", quest.When);
        Assert.Equal(5333, Assert.Single(quest.Goals).Id);
        var start = new Place(1134, -22, 78, -11);
        await using var party = new Party(folder, start, 20);
        party.PrepareLaura(count);
        await party.ConnectAsync();
        long before = party.Kamas;
        party.CheckLaura(0, before);
        await party.LauraAsync(count);
        party.CheckLaura(count, before);
        await party.ConnectAsync();
        party.CheckLaura(count, before);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Laura_checks_the_temple_and_pays_each_archaeologist_once), Start = start,
                Level = 20, Previous = 2698, Active = count, Npc = 3814, Quest = quest.Id, Characters = 3,
                CompletionCount = count, Title = 385, Kamas = party.Kamas - before, ExperiencePerCompletion = 3461, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-laura-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task Chaos_seed_requires_an_active_report_and_pays_each_hero_once(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[2159];
        Assert.Equal("IsAchievementComplete(2158)", quest.When);
        Assert.Equal(4278, Assert.Single(quest.Goals).Id);
        var start = new Place(527, 58, 15, 4);
        await using var party = new Party(folder, start, 5);
        party.PrepareChaos(count);
        await party.ConnectAsync();
        long before = party.Kamas;
        await party.ReportChaosAsync(count);
        await party.ConnectAsync();
        party.CheckChaos(count, before);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Chaos_seed_requires_an_active_report_and_pays_each_hero_once), Start = start,
                Level = 5, Previous = 2158, Active = count, Npc = 3272, Quest = quest.Id, Characters = 3,
                CompletionCount = count, Item = 32788, Kamas = party.Kamas - before, ExperiencePerCompletion = 577, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-chaos-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(3)]
    public async Task First_bounty_pays_only_after_the_verdict_and_only_once(int count)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[3974];
        Assert.Equal(8459, Assert.Single(quest.Goals).Id);
        Assert.Contains("IsAchievementComplete(3973)", quest.When);
        var start = new Place(527, -24, 2, 0);
        await using var party = new Party(folder, start, 15);
        party.PrepareBounty(count);
        await party.ConnectAsync();
        long before = party.Kamas;
        party.CheckBounty(0, before);
        await party.ClaimBountyAsync(count);
        await party.ConnectAsync();
        party.CheckBounty(count, before);
        await party.ClaimBountyAsync(0);
        party.CheckBounty(count, before);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(First_bounty_pays_only_after_the_verdict_and_only_once), Start = start,
                Level = 15, Previous = 3973, Active = count, Npc = 4573, Quest = quest.Id, Characters = 3,
                CompletionCount = count, Title = 518, Emote = 20230, Kamas = party.Kamas - before, ExperiencePerCompletion = 8077, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-bounty-{count}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Theory]
    [InlineData(20, 3, 0)]
    [InlineData(21, 0, 0)]
    [InlineData(21, 2, 2)]
    [InlineData(21, 3, 3)]
    public async Task Ullu_needs_the_cult_and_all_five_replies(int level, int cult, int eligible)
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[2675];
        Assert.Equal(21, quest.Level);
        Assert.Equal("IsAchievementComplete(2170)", quest.When);
        Assert.Equal(5319, Assert.Single(quest.Goals).Id);
        var start = new Place(527, 38, 2, 4);
        await using var party = new Party(folder, start, level);
        party.AfterCult(cult);
        await party.ConnectAsync();
        party.CheckReward(2675, 18768, 0);
        await party.HearUlluAsync(eligible);
        await party.ConnectAsync();
        party.CheckUllu(level, eligible);
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(Ullu_needs_the_cult_and_all_five_replies), Start = start,
                Level = level, Previous = 2170, Prepared = cult, Npc = 1134, Quest = quest.Id, Characters = 3,
                CompletionCount = eligible, Item = 18768, ExperiencePerCompletion = 2308, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, $"journey-ullu-{level}-{cult}.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }

    [Fact]
    public async Task The_court_needs_evidence_before_the_verdict()
    {
        if (MapTests.Client is not { } folder) return;
        var quest = Quest.All(folder)[3973];
        Assert.Equal(8458, Assert.Single(quest.Goals).Id);
        Assert.Equal(5404, Assert.Single(Assert.Single(quest.Rewards).Values));
        var start = new Place(1214, 0, 0, 0);
        await using var party = new Party(folder, start, 15);
        party.PrepareTrial();
        await party.ConnectAsync();
        await party.TrialAsync(folder);
        await party.ConnectAsync();
        party.CheckTrial();
        if (Environment.GetEnvironmentVariable("JONDO_PLAY_REPORT") is { Length: > 0 } directory)
        {
            var evidence = new { Test = nameof(The_court_needs_evidence_before_the_verdict), Start = start,
                Level = 15, Previous = 3972, Quest = quest.Id, Next = 3974, Characters = 3, Reconnected = true };
            File.WriteAllText(Path.Combine(directory, "journey-court.json"), System.Text.Json.JsonSerializer.Serialize(evidence));
        }
    }
}
