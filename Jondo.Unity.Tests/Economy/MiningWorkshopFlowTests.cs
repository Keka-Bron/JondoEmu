using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Protocol.Game.Wire;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.Economy;

// The registry, item templates and Almanax clock are shared with other test collections.
[CollectionDefinition("Mining workshop flow", DisableParallelization = true)]
public sealed class MiningWorkshopFlowCollection { }

[Collection("Mining workshop flow")]
public sealed class MiningWorkshopFlowTests
{
    private const long Map = 99352588;

    private static void Load()
    {
        Interactives.Initialize();
        Workshops.Initialize();
        if (!SkillManager.TryGet(32, out _)) SkillManager.Initialize();
        if (RecipeManager.ForSkill(32).Count == 0) RecipeManager.Initialize();
        if (!JobManager.TryGet(24, out _)) JobManager.Initialize();
        if (Forgemagic.TemplateOf(16440) == null) Forgemagic.Initialize();
        InteractiveRegistry.Initialize();
        DatabaseManager.EnsureProgressionTables();
    }

    [Fact]
    public void Old_mining_workshop_graphics_advertise_their_measured_actions()
    {
        Load();
        foreach (long map in Interactives.MapIds)
        {
            foreach (var element in Interactives.ElementsOf(map).Where(e => e.Gfx is 9794 or 9795))
            {
                var station = Assert.Single(InteractiveRegistry.OnMap(map), i => i.Element.Id == element.Id);
                int expectedSkill = element.Gfx == 9794 ? 32 : 48;
                Assert.Equal(element.Gfx == 9794 ? 27 : 41, station.Type);
                var action = Assert.Single(station.Actions);
                Assert.Equal(InteractiveActionKind.Workshop, action.Kind);
                Assert.Equal(expectedSkill, action.SkillId);
            }
        }
        // The reported workshop has two furnaces and a polishing wheel.
        Assert.Equal(3, Workshops.On(Map).Count(s => s.Element.Gfx is 9794 or 9795));
    }

    [Theory]
    [InlineData(474692, 32, 16440)]
    [InlineData(474694, 32, 16440)]
    [InlineData(474693, 48, 466)]
    public async Task Scaraleaf_workshop_opens_crafts_and_closes_through_client_requests(int element, int skill, int result)
    {
        Load();
        long character = 8_811_000_000L + element;
        var station = Assert.Single(InteractiveRegistry.OnMap(Map), i => i.Element.Id == element);
        var action = Assert.Single(station.Actions, a => a.SkillId == skill);
        Assert.True(RecipeManager.TryGetByResult(result, out var recipe));
        Assert.Equal(skill, recipe.SkillId);
        Assert.NotNull(Forgemagic.TemplateOf(result));
        Clean(character);
        var previousClock = Almanax.Clock;
        try
        {
            // A day without bonuses: ingredient consumption must not depend on the test date.
            Almanax.Clock = () => new DateTime(2026, 9, 25);
            await using var pipe = await ClientPipe.OpenAsync(character, character, Map, "Foundry");
            using var actor = SessionContext.Push(pipe.Session);
            var entry = new GameEntryService(pipe.Session, new GameEntryBackend());
            long before = JobExperience.Floor(recipe.ResultLevel);
            pipe.Session.State.Jobs[recipe.JobId] = new() { JobId = recipe.JobId, Experience = before };
            foreach (var ingredient in recipe.Ingredients)
                Assert.NotNull(Equipment.Create(pipe.Session, ingredient.ItemId, ingredient.Quantity, []));
            pipe.Session.State.ElementsUsed.Add(element);

            await pipe.DispatchAsync(new InteractiveUseRequest(action.SkillInstanceId, element, null), entry);
            Assert.Equal(new InteractiveUsedEvent(true, element, 0, skill, character),
                await pipe.NextEvent<InteractiveUsedEvent>());
            await pipe.NextEvent<InventoryContentEvent>();
#if !JONDO_MODERN_PROTOCOL
            await pipe.NextEvent<TagStoragesRefreshEvent>();
#endif
            Assert.Equal(new ExchangeCraftStartedEvent(skill), await pipe.NextEvent<ExchangeCraftStartedEvent>());
            Assert.Equal((element, skill), (pipe.Session.State.Workshop!.ElementId, pipe.Session.State.Workshop.SkillId));

            await pipe.DispatchAsync(new ExchangeSetCraftRecipeRequest(result), entry);
            foreach (var ingredient in recipe.Ingredients)
            {
                var offered = Assert.Single((await pipe.NextEvent<ExchangeObjectsAddedEvent>()).Objects).Item;
                Assert.Equal(ingredient.Quantity, offered.Quantity);
            }

            await pipe.DispatchAsync(new ExchangeReadyRequest(true), entry);
            Assert.Equal(CraftResult.Success, (await Until<ExchangeCraftResultEvent>(pipe)).Result);
            var progress = Assert.Single((await Until<JobExperiencesUpdateEvent>(pipe)).Experiences);
            Assert.Equal(recipe.JobId, progress.JobId);
            Assert.True(progress.JobXp > before);
            Assert.Equal(progress.JobXp, DatabaseManager.LoadJobExperience(character)[recipe.JobId]);
            await pipe.NextEvent<InventoryWeightEvent>();
            Assert.Contains(Equipment.All(pipe.Session), item => item.Template == result && item.Quantity > 0);
            foreach (var ingredient in recipe.Ingredients)
                Assert.DoesNotContain(Equipment.All(pipe.Session), item => item.Template == ingredient.ItemId);
            Assert.Empty(pipe.Session.State.Workshop.Slots);

            await pipe.DispatchAsync(new DialogLeaveRequest(), entry);
            Assert.Equal(new ExchangeLeaveEvent(false, DialogType.DialogExchange), await pipe.NextEvent<ExchangeLeaveEvent>());
            await pipe.NextEvent<InventoryContentEvent>();
#if !JONDO_MODERN_PROTOCOL
            await pipe.NextEvent<TagStoragesRefreshEvent>();
#endif
            Assert.Null(pipe.Session.State.Workshop);
        }
        finally
        {
            Almanax.Clock = previousClock;
            Clean(character);
        }
    }

    private static async Task<T> Until<T>(ClientPipe pipe) where T : GameEvent
    {
        var codec = new GameCodec();
        for (int i = 0; i < 32; i++)
        {
            var frame = await Jondo.Protocol.NetworkMessage.ReadFrameAsync(pipe.FromServer).WaitAsync(TimeSpan.FromSeconds(10));
            if (codec.Decode(frame).Content is T expected) return expected;
        }
        throw new InvalidOperationException($"No {typeof(T).Name} in the craft response.");
    }

    private static void Clean(long character)
    {
        using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = """
            DELETE FROM CharacterItems WHERE CharacterId = $id;
            DELETE FROM CharacterJobs WHERE CharacterId = $id;
            DELETE FROM CharacterAchievementCounters WHERE CharacterId = $id;
            """;
        command.Parameters.AddWithValue("$id", character);
        command.ExecuteNonQuery();
    }
}
