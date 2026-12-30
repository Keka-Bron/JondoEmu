using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy
{
    [Collection("MapManager")]
    public class GatheringTests
    {
        private const long Account = 8_810_000_091, Character = 8_810_100_090, Map = 30670857;
        private const int Element = 495388, ResourceItem = 312; // iron

        private static Resources.Resource LoadResource()
        {
            Interactives.Initialize();
            Resources.Initialize();
            InteractiveRegistry.Initialize();
            Assert.True(Resources.TryGet(Map, Element, out var r));
            Assert.Equal(ResourceItem, r.ItemId);
            return r;
        }

        private static Task Click(ClientPipe pipe) => pipe.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(Element), Element, null),
            new GameEntryService(pipe.Session, new GameEntryBackend()));

        private static void SetXp(ClientPipe pipe, int job, long xp) =>
            pipe.Session.State.Jobs[job] = new() { JobId = job, Experience = xp };

        private static async Task State(ClientPipe pipe, Resources.Resource r, ResourceState state)
        {
            Assert.Equal(new StatedElement(Element, r.Cell, (int)state, false), (await pipe.NextEvent<StatedElementUpdatedEvent>()).StatedElement);
            var declaration = (await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!;
            Assert.Equal(Element, declaration.ElementId);
            Assert.Empty(declaration.EnabledSkills);
            Assert.Equal(new InteractiveElementSkill(r.SkillId, Interactives.SkillInstanceOf(Element), null), Assert.Single(declaration.DisabledSkills));
        }

        private static async Task Started(ClientPipe pipe, Resources.Resource r)
        {
            await State(pipe, r, ResourceState.Busy);
            Assert.Equal(new InteractiveUsedEvent(false, Element, Resources.GatherTenths, r.SkillId, pipe.Session.CharacterId),
                await pipe.NextEvent<InteractiveUsedEvent>());
        }

        [Theory]
        [InlineData(0, -1)]
        [InlineData(7, 7)]
        [InlineData(7, 2)]
        [InlineData(7, -1)]
        public async Task Harvested_resources_survive_a_workshop_inventory_refresh(int stored, int cached)
        {
            var resource = LoadResource();
            Forget();
            await using var pipe = await ClientPipe.OpenAsync(Account, Character, Map, "Gatherer");
            pipe.Session.State.CellId = resource.Cell;
            SetXp(pipe, resource.JobId, Server.Managers.JobExperience.Floor(10)); // enough room for the daily XP bonus
            using var context = SessionContext.Push(pipe.Session);
            try
            {
                // An unrelated equipped item must survive the refresh, including its effects.
                var worn = DatabaseManager.AddItemToInventory(Character, 2478, 1);
                worn.Position = 0;
                worn.RawEffects = "[[118,5,0,0]]";
                DatabaseManager.SaveInventoryItem(Character, worn);
                Equipment.Add(pipe.Session, worn.Uid, worn.ItemId, 1, 0, worn.RawEffects);

                long resourceUid = 0;
                if (stored > 0)
                {
                    var existing = DatabaseManager.AddItemToInventory(Character, ResourceItem, stored);
                    resourceUid = existing.Uid;
                    if (cached >= 0)
                        Equipment.Add(pipe.Session, existing.Uid, ResourceItem, cached, Equipment.Bag, null);
                }
                pipe.Session.State.SetInventory(DatabaseManager.LoadInventory(Character));

                await Click(pipe);
                await Started(pipe, resource);
                Assert.Equal(InteractiveUseMessages.Ended(Element), await pipe.NextEvent<InteractiveUseEndedEvent>());
                var delta = stored == 0 ? (await pipe.NextEvent<ObjectAddedEvent>()).Object.Item.Quantity
                                       : (await pipe.NextEvent<ObjectQuantityEvent>()).Object.Quantity - stored;
                Assert.True(delta > 0);
                await pipe.NextEvent<InventoryWeightEvent>();
                Assert.Equal(new ObtainedItemEvent(ResourceItem, delta), await pipe.NextEvent<ObtainedItemEvent>());
                var xp = Assert.Single((await pipe.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
                Assert.Equal(resource.JobId, xp.JobId);
                await State(pipe, resource, ResourceState.Depleted);

                var saved = Assert.Single(DatabaseManager.LoadInventory(Character), i => i.ItemId == ResourceItem);
                Assert.Equal(stored + delta, saved.Quantity);
                if (stored > 0) Assert.Equal(resourceUid, saved.Uid);
                Assert.Equal(saved.Quantity, Equipment.ByUid(pipe.Session, saved.Uid)!.Quantity);
                Assert.Equal(saved.Quantity, pipe.Session.State.GetInventoryItem(saved.Uid)!.Quantity);

                await WorkshopHandler.InventoryAsync(pipe.Session);
                var frame = new GameCodec().Decode(await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer)
                    .WaitAsync(TimeSpan.FromSeconds(10)));
                var inventory = Assert.IsType<InventoryContentEvent>(frame.Content);
                var resourceItem = Assert.Single(inventory.Objects, item => item.Item.Gid == ResourceItem);
                Assert.Equal(saved.Quantity, resourceItem.Item.Quantity);
                Assert.Equal(saved.Uid, resourceItem.Item.Uid);
                Assert.Equal(Equipment.Bag, resourceItem.Position);
                Assert.Equal(2, inventory.Objects.Count);
                var equipped = Assert.Single(inventory.Objects, item => item.Position == 0);
                Assert.Equal(worn.Uid, equipped.Item.Uid);
                Assert.Equal(new ObjectEffect(118, new ObjectEffectCaseValueInt(5)), Assert.Single(equipped.Item.Effects));
                Assert.Null(frame.Uid);
                Assert.Equal(0, Equipment.ByUid(pipe.Session, worn.Uid)!.Position);
                Assert.Equal(5, Assert.Single(Equipment.ByUid(pipe.Session, worn.Uid)!.Effects).Value);
#if !JONDO_MODERN_PROTOCOL
                await pipe.NextEvent<TagStoragesRefreshEvent>();
#endif

                // Updating this character's views must not populate another session's bag.
                Assert.Empty(Equipment.All(GameSession.SinSocket()));
            }
            finally
            {
                Forget();
            }
        }

        [Fact]
        public async Task Leaving_and_returning_releases_the_node_without_awarding_or_cancelling_its_next_owner()
        {
            var r = LoadResource();
            const long other = Character + 1;
            Forget();
            Forget(other);
            await using var a = await ClientPipe.OpenAsync(Character, Character, Map);
            await using var b = await ClientPipe.OpenAsync(other, other, Map);
            a.Session.State.CellId = r.Cell;
            SetXp(a, r.JobId, Server.Managers.JobExperience.Floor(10));
            b.Session.State.CellId = r.Cell;
            SetXp(b, r.JobId, Server.Managers.JobExperience.Floor(10));
            try
            {
                await Click(a);
                await Started(a, r);
                await State(b, r, ResourceState.Busy); // b stands on the map: it sees a at it
                await Click(b); // already held; no gesture or credit
                Assert.Equal(Element, (await b.NextEvent<InteractiveUseErrorEvent>()).ElementId);
                Assert.Null(b.Session.State.Harvest);
                a.Session.State.MapId++;
                a.Session.State.MapId = Map;
                Assert.Equal(ResourceState.Full, Resources.StateOf(Map, Element));
                await Click(b);
                await Started(b, r);
                await State(a, r, ResourceState.Busy); // and a, back on the map, sees b at it
                await Click(a); // old timer is still outstanding
                Assert.Equal(Element, (await a.NextEvent<InteractiveUseErrorEvent>()).ElementId);
                await b.NextEvent<InteractiveUseEndedEvent>();
                var item = (await b.NextEvent<ObjectAddedEvent>()).Object.Item;
                await b.NextEvent<InventoryWeightEvent>();
                Assert.Equal(new ObtainedItemEvent(ResourceItem, item.Quantity), await b.NextEvent<ObtainedItemEvent>());
                var xp = Assert.Single((await b.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
                await State(b, r, ResourceState.Depleted);
                await State(a, r, ResourceState.Depleted); // taken for a too
                await Click(a); // still depleted
                Assert.Equal(Element, (await a.NextEvent<InteractiveUseErrorEvent>()).ElementId);
                await a.Quiet();
                Assert.Empty(DatabaseManager.LoadInventory(Character));
                Assert.Empty(DatabaseManager.LoadJobExperience(Character, 1));
                Assert.Equal(item.Quantity, Assert.Single(DatabaseManager.LoadInventory(other)).Quantity);
                Assert.Equal(xp.JobXp, DatabaseManager.LoadJobExperience(other, 1)[r.JobId]);
            }
            finally { Forget(); Forget(other); }
        }

        /// <summary>
        /// Two days and two hours whole: the tooltip's bonus is 50, the harvest pays half as much again in
        /// experience and quantity, and the count starts again, across a reload of the resources too.
        /// </summary>
        [Fact]
        public async Task A_resource_left_alone_gives_more_and_starts_again()
        {
            var r = LoadResource();
            Forget();
            ResourceAges.Restart(r.StateKey, DateTime.UtcNow.AddHours(-50.5));
            Resources.Initialize();                                    // the age is kept in the database
            Assert.Equal(50, Resources.AgeBonusOf(Map, Element));
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map);
            pipe.Session.State.CellId = r.Cell;
            long before = Server.Managers.JobExperience.Floor(10);
            SetXp(pipe, r.JobId, before);
            try
            {
                await Click(pipe);
                await pipe.NextEvent<StatedElementUpdatedEvent>();
                Assert.Equal(50, (await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!.AgeBonus);
                await pipe.NextEvent<InteractiveUsedEvent>();
                await pipe.NextEvent<InteractiveUseEndedEvent>();
                await pipe.NextEvent<ObjectAddedEvent>();
                await pipe.NextEvent<InventoryWeightEvent>();
                Assert.True((await pipe.NextEvent<ObtainedItemEvent>()).Quantity >= 3);      // two at least, and half again
                var xp = Assert.Single((await pipe.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
                Assert.Equal(before + GatheringHandler.ExperienceFor(r, 50), xp.JobXp);
                await pipe.NextEvent<StatedElementUpdatedEvent>();
                Assert.Null((await pipe.NextEvent<InteractiveElementUpdatedEvent>()).InteractiveElement!.AgeBonus);
                Assert.Null(Resources.AgeBonusOf(Map, Element));                             // taken
                Resources.Initialize();                                                      // back at once
                Assert.Equal(0, Resources.AgeBonusOf(Map, Element));
            }
            finally { Forget(); }
        }

        [Theory]
        [InlineData(0.9, 0)]
        [InlineData(1, 1)]
        [InlineData(39.5, 39)]
        [InlineData(200, 200)]
        [InlineData(5000, 200)]
        [InlineData(-0.05, 0)]       // not back yet
        public void The_bonus_grows_one_percent_an_hour_up_to_two_hundred(double hours, int percent)
            => Assert.Equal(percent, ResourceAges.Percent(new DateTime(2026, 1, 1), new DateTime(2026, 1, 1).AddHours(hours)));

        /// <summary>26 at 1 percent paid 27 in the capture of the fishing, and 34 at 3 percent, 35.</summary>
        [Theory]
        [InlineData(26, 0, 26)]
        [InlineData(26, 1, 27)]
        [InlineData(34, 3, 35)]
        [InlineData(10, 200, 30)]
        public void The_experience_grows_with_the_bonus(long experience, int percent, long expected)
            => Assert.Equal(expected, ResourceAges.Experience(experience, percent));

        /// <summary>What needs no profession has no bonus: the wells and the like come without it in the captures.</summary>
        [Fact]
        public void Only_a_profession_s_resources_have_it()
        {
            LoadResource();
            foreach (long map in Interactives.MapIds)
                foreach (var r in Resources.On(map).Where(r => r.JobId == WorkshopHandler.BaseJob))
                {
                    Assert.Null(Resources.AgeBonusOf(map, r.ElementId));
                    return;
                }
        }

        [Fact]
        public async Task Harvest_crossing_a_level_threshold_uses_only_a_supported_settlement()
        {
            var r = LoadResource();
            Forget();
            await using var pipe = await ClientPipe.OpenAsync(Character, Character, Map);
            pipe.Session.State.CellId = r.Cell;
            SetXp(pipe, r.JobId, 19);
            try
            {
                await Click(pipe);
                await Started(pipe, r);
                await pipe.NextEvent<InteractiveUseEndedEvent>();
                await pipe.NextEvent<ObjectAddedEvent>();
                await pipe.NextEvent<InventoryWeightEvent>();
                await pipe.NextEvent<ObtainedItemEvent>();
                var up = await pipe.NextEvent<JobLevelUpEvent>();
                Assert.Equal(r.JobId, up.Job!.JobId);
                var xp = Assert.Single((await pipe.NextEvent<JobExperiencesUpdateEvent>()).Experiences);
                Assert.True(xp.JobLevel >= 2);
                Assert.Equal(xp.JobLevel, up.NewLevel);
                Assert.Equal(xp.JobXp, DatabaseManager.LoadJobExperience(Character, 1)[r.JobId]);
                await State(pipe, r, ResourceState.Depleted);
            }
            finally { Forget(); }
        }

        [Fact]
        public async Task Tutorial_wheat_validates_the_harvest_objective_and_leaves_the_step_open()
        {
            const long map = 241440769, id = Character + 5;
            const int element = 541424, quest = 1629, objective = 9657;
            LoadResource();
            Server.Managers.Quests.Load();
            Forget(id);
            await using var pipe = await ClientPipe.OpenAsync(id, id, map);
            using var scope = SessionContext.Push(pipe.Session);
            Server.Managers.Quests.LoadFrom(id);
            var step = Server.Managers.Quests.Book!.Objective(objective)!.StepId;
            var run = Server.Managers.Quests.Log!.Restore(quest, step, null, false);
            Assert.True(Resources.TryGet(map, element, out var wheat));
            pipe.Session.State.CellId = wheat.Cell;
            SetXp(pipe, wheat.JobId, Server.Managers.JobExperience.Floor(10));
            try
            {
                await pipe.DispatchAsync(new InteractiveUseRequest(Interactives.SkillInstanceOf(element), element, null), new(pipe.Session, new GameEntryBackend()));
                await pipe.NextEvent<StagingEvent>(); // tutorial camera on the wheat
                await pipe.NextEvent<StatedElementUpdatedEvent>();
                await pipe.NextEvent<InteractiveElementUpdatedEvent>();
                await pipe.NextEvent<InteractiveUsedEvent>();
                await pipe.NextEvent<InteractiveUseEndedEvent>();
                await pipe.NextEvent<ObjectAddedEvent>();
                await pipe.NextEvent<InventoryWeightEvent>();
                await pipe.NextEvent<ObtainedItemEvent>();
                await pipe.NextEvent<JobExperiencesUpdateEvent>();
                await pipe.NextEvent<StatedElementUpdatedEvent>();
                await pipe.NextEvent<InteractiveElementUpdatedEvent>();
                await pipe.NextEvent<TextInformationEvent>();
                Assert.Equal(new QuestObjectiveValidatedEvent(quest, objective), await pipe.NextEvent<QuestObjectiveValidatedEvent>());
                Assert.Contains(objective, run.Done);
                Assert.Equal(step, run.StepId);
            }
            finally
            {
                using var turn = await pipe.Session.EnterTurnAsync();
                pipe.Session.State.CancelHarvest();
                Forget(id);
            }
        }

        private static void Forget(long character = Character)
        {
            using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "DELETE FROM CharacterItems WHERE CharacterId = $id; " +
                                  "DELETE FROM AccountJobs WHERE AccountId IN ($id, $account); " +
                                  "DELETE FROM CharacterQuests WHERE CharacterId = $id; " +
                                  "DELETE FROM CharacterElements WHERE CharacterId = $id;";
            command.Parameters.AddWithValue("$id", character);
            command.Parameters.AddWithValue("$account", Account);   // what one case earned would make the next go up a level
            command.ExecuteNonQuery();
        }

        /// <summary>
        /// A harvest is worth ten plus one for every five levels of the resource: the job window's own
        /// resource list (ash 10, chestnut 14, level 60 22, level 70 24), which the client computes.
        /// </summary>
        [Theory]
        [InlineData(1, 10)]
        [InlineData(20, 14)]
        [InlineData(40, 18)]
        [InlineData(60, 22)]
        [InlineData(70, 24)]
        [InlineData(200, 50)]
        public void A_harvest_is_worth_ten_plus_a_fifth_of_the_resource_level(int resourceLevel, int expected)
            => Assert.Equal(expected, Server.Managers.JobExperience.ForGathering(resourceLevel));
    }
}
