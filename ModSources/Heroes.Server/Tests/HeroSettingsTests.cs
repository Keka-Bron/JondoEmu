using System.Text.Json;
using Heroes.Server;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Jondo.Unity.Tests.Economy;
using Jondo.Unity.World.Fights;
using Xunit;

namespace Jondo.Unity.Tests.World;

[Collection("Heroes gameplay")]
public sealed class HeroSettingsTests
{
    private const long Map = 990311002;

    [Fact]
    public void Manifest_matches_server_defaults_and_saved_values_survive_presets()
    {
        var schema = ServerModLoader.ListInstalled(HeroesTestPackage.Directory).Single(m => m.Id == "heroes").Configuration!;
        var defaults = ServerModConfiguration.Resolve(new ServerSettings(), "heroes", schema);
        Assert.Equal(9, schema.Tabs!.Length);
        foreach (var field in JsonSerializer.SerializeToElement(new HeroesSettings()).EnumerateObject())
        {
            Assert.True(JsonElement.DeepEquals(field.Value, defaults.GetProperty(field.Name)), field.Name);
            Assert.Contains(schema.Fields, f => f.Key == field.Name && f.IsEditable);
        }
        var config = new ServerSettings();
        ServerModConfiguration.Set(config, schema, "KamasPercent", 27);
        ServerModConfiguration.Set(config, schema, "Preset", "Original");
        HeroesSettings Current() => ServerModConfiguration.Resolve(config, "heroes", schema).Deserialize<HeroesSettings>()!.Effective();
        Assert.False(Current().SyncMissedFightXp);
        ServerModConfiguration.Set(config, schema, "Preset", "Custom");
        Assert.Equal(27, Current().KamasPercent);
        Assert.True(Current().SyncMissedFightXp);
        Assert.Equal(0L, HeroGroups.Owed(400, 200, 50));
        Assert.Equal(75L, HeroGroups.Owed(400, 25, 25));
        Assert.Equal(long.MaxValue, HeroGroups.Owed(long.MaxValue, 0, 100));
    }

    [Fact]
    public void Map_and_solo_filters_use_the_original_room_not_the_arena()
    {
        var settings = new HeroesSettings { RequireSameMap = true, SyncOtherFights = false };
        var fight = new FightInstance(56328, 456) { PeopleCap = 1, RoleplayMapId = Map };
        Assert.True(HeroGroups.ShareFight(settings, fight, 456, Map));
        Assert.False(HeroGroups.ShareFight(settings, fight, 456, 456));
        fight.PeopleCap = 2;
        Assert.False(HeroGroups.ShareFight(settings, fight, 456, Map));
        Assert.True(HeroGroups.ShareFight(settings with { SyncOtherFights = true }, fight, 456, Map));
    }

    [Fact]
    public async Task Quest_categories_gate_real_host_actions_and_catch_up_does_not_issue_skipped_rewards()
    {
        using var package = new HeroesTestPackage();
        await WithTeam(async (master, heroId) =>
        {
            Quests.Load();
            using var context = SessionContext.Push(master);
            Quests.LoadFrom(master.CharacterId);
            Assert.Equal("ok", package.Groups.Connect(master, heroId));
            var hero = CompanionSessions.SessionOf(heroId)!;
            const int quest = 1633, inspect = 9895;
            package.Configure(new { SyncQuestStarts = false });
            Assert.True(await Quests.StartSharedAsync(master, quest));
            Assert.False(hero.State.Quests!.Active(quest));
            Assert.True(await Quests.StartAsync(hero, quest));
            hero.State.MapId = master.State.MapId = 153358340;
            package.Configure(new { SyncInteractives = false });
            Assert.True(await Quests.OnInteractiveUsedAsync(master, 153358340, 489505));
            Assert.True(master.State.Quests!.ObjectiveDone(inspect));
            Assert.False(hero.State.Quests.ObjectiveDone(inspect));
            long xp = hero.State.Experience, kamas = hero.State.Kamas;
            package.Configure(new { CatchUpQuests = true });
            await package.Groups.ShareQuestActionAsync(master, _ => Task.CompletedTask, quests: [quest]);
            Assert.True(hero.State.Quests.ObjectiveDone(inspect));
            Assert.Equal((xp, kamas), (hero.State.Experience, hero.State.Kamas));
            package.Groups.DisconnectAll(master.CharacterId);
        });
    }

    [Fact]
    public async Task Hero_settings_and_named_teams_survive_restart_and_respect_ownership()
    {
        string directory = Directory.CreateTempSubdirectory("heroes-preferences").FullName;
        try
        {
            await WithTeam(async (master, heroId) =>
            {
                var options = new { RestoreTeam = true, RememberPreferences = true, SyncJobXp = true };
                ModCommandRequest Request(string args) => new(master.AccountId, master.CharacterId, 1, args, "en");
                using (var first = new HeroesTestPackage())
                {
                    first.Configure(options);
                    var groups = first.Groups;
                    groups.LoadPreferences(directory);
                    master.State.AddJobExperience(26, 500, out _, out _);
                    Assert.Equal("ok", groups.Connect(master, heroId));
                    var hero = CompanionSessions.SessionOf(heroId)!;
                    string Command(string text) => groups.ConfigureHero(master, Request($"{hero.State.CharacterName} {text}"));
                    Assert.Contains("quests False", Command("quests off"));
                    Assert.Contains("rewards True", Command("rewards on"));
                    Assert.Contains("fights False", Command("fights off"));
                    Assert.Contains("AI True", Command("ai on"));
                    Assert.Empty(groups.SelectOpeningParticipants(master.CharacterId, 2));
                    Assert.Contains("Saved", groups.ManageTeam(master, Request("save duo")));
                    Assert.DoesNotContain("Saved", groups.ManageTeam(master, Request("save bad") with { AccountId = 45 }));
                    master.State.AddJobExperience(26, 65, out _, out _);
                    first.Configure(options);
                    await groups.MasterMovedAsync(master, 0);
                    await groups.MasterMovedAsync(master, 0);
                    Assert.Equal(65, hero.State.JobExperienceOf(26));
                    groups.MasterLeft(master);
                    first.Configure(new { Preset = "Original" });
                }
                using var second = new HeroesTestPackage();
                second.Groups.LoadPreferences(directory);
                second.Configure(new { Preset = "Original" });
                second.Configure(options);
                second.Groups.Regroup(master);
                Assert.Single(second.Groups.Of(master.CharacterId));
                Assert.False(second.Groups.SharesQuests(heroId));
                Assert.True(second.Groups.ShouldPlayAutomatically(heroId));
                Assert.Empty(second.Groups.SelectOpeningParticipants(master.CharacterId, 2));
                Assert.True(second.Groups.Disconnect(master.CharacterId, heroId));
                Assert.Contains("1 joined", second.Groups.ManageTeam(master, Request("load duo")));
                second.Groups.DisconnectAll(master.CharacterId);
            });
        }
        finally
        {
            File.Delete(Path.Combine(directory, "teams.json"));
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task Reserves_are_only_paid_once_after_reconnecting()
    {
        string directory = Directory.CreateTempSubdirectory("heroes-reserve").FullName;
        try
        {
            await WithTeam(async (master, heroId) =>
            {
                long initialXp, initialKamas;
                using (var first = new HeroesTestPackage())
                {
                    first.Groups.LoadPreferences(directory);
                    first.Configure(new { RewardReserves = true, XpPercent = 25 });
                    var groups = first.Groups;
                    Assert.Equal("ok", groups.Connect(master, heroId));
                    var initial = CompanionSessions.SessionOf(heroId)!.State;
                    initialXp = initial.Experience;
                    initialKamas = initial.Kamas;
                    Assert.Contains("Saved", groups.ManageTeam(master, new(master.AccountId, master.CharacterId, 1, "save reserve", "en")));
                    Assert.True(groups.Disconnect(master.CharacterId, heroId));
                    groups.SelectLootRecipients([master.CharacterId]);
                    master.State.Experience += 400;
                    master.State.Kamas += 5;
                    await groups.RestoreFollowerPresenceAsync(master);
                    await groups.RestoreFollowerPresenceAsync(master);
                }
                using var second = new HeroesTestPackage();
                second.Groups.LoadPreferences(directory);
                for (int n = 0; n < 2; n++)
                {
                    Assert.Equal("ok", second.Groups.Connect(master, heroId));
                    var state = CompanionSessions.SessionOf(heroId)!.State;
                    Assert.Equal(initialXp + 100, state.Experience);
                    Assert.Equal(initialKamas + 5, state.Kamas);
                    Assert.True(second.Groups.Disconnect(master.CharacterId, heroId));
                }
            });
        }
        finally
        {
            File.Delete(Path.Combine(directory, "teams.json"));
            Directory.Delete(directory);
        }
    }

    [Fact]
    public async Task Packaged_mod_can_deliver_rewards_through_the_server_loader()
    {
        using var mods = ServerModLoader.LoadConfigured(HeroesTestPackage.Directory,
            new ServerSettings { ServerMods = ["heroes"] }, _ => { });
        mods.StartGameplay();
        await WithTeam(async (master, heroId) =>
        {
            var groups = CompanionSessions.Policy!;
            Assert.Equal("ok", groups.GetType().GetMethod("Connect")!.Invoke(groups, [master, heroId]));
            var hero = CompanionSessions.SessionOf(heroId)!;
            long before = hero.State.Kamas;
            var fights = FightParticipants.Policy!;
            fights.SelectLootRecipients([master.CharacterId]);
            master.State.Kamas += 100;
            await fights.RestoreFollowerPresenceAsync(master);
            Assert.Equal(before + 100, hero.State.Kamas);
        });
    }

    [Fact]
    public async Task Keyring_and_checkpoints_are_independent_and_room_scoped()
    {
        using var package = new HeroesTestPackage();
        DungeonManager.Initialize();
        var dungeon = DungeonManager.All.Values.First(d => !d.Authored && d.OnKeyring && d.Hub == null
            && d.Rooms.Count > 1 && DungeonManager.OfRoom(d.FirstRoom) == d
            && DungeonManager.NextRoom(d, d.FirstRoom) != 0);
        await WithTeam(async (master, heroId) =>
        {
            using var context = SessionContext.Push(master);
            Assert.Equal("ok", package.Groups.Connect(master, heroId));
            var hero = CompanionSessions.SessionOf(heroId)!;
            var fight = new FightInstance(56329, dungeon.FirstRoom) { RoleplayMapId = dungeon.FirstRoom };
            var settings = new HeroesSettings { SyncCheckpoints = true };
            HeroGroups.RecordCheckpoint(settings, hero, fight);
            Assert.Equal(0, DungeonProgress.SavedRoom(heroId, dungeon));
            master.State.MapId = dungeon.FirstRoom;
            DungeonKeyring.SpendFreeEntry(master.CharacterId, dungeon.Id, DateTime.Now);
            Assert.True(DungeonKeyring.FreeEntryLeft(heroId, dungeon.Id, DateTime.Now));
            package.Configure(new { SyncKeyring = true });
            await package.Groups.MoveDungeonFollowersAsync(master, Map, package.Groups.Of(master.CharacterId));
            Assert.False(DungeonKeyring.FreeEntryLeft(heroId, dungeon.Id, DateTime.Now));
            HeroGroups.RecordCheckpoint(new(), hero, fight);
            Assert.Equal(0, DungeonProgress.SavedRoom(heroId, dungeon));
            HeroGroups.RecordCheckpoint(settings, hero, fight);
            Assert.Equal(DungeonManager.NextRoom(dungeon, dungeon.FirstRoom), DungeonProgress.SavedRoom(heroId, dungeon));
        });
    }

    [Fact]
    public async Task Resource_transfers_respect_category_and_conserve_items()
    {
        using var package = new HeroesTestPackage();
        await WithTeam(async (master, heroId) =>
        {
            using var context = SessionContext.Push(master);
            Assert.Equal("ok", package.Groups.Connect(master, heroId));
            const int wheat = 289;
            var hero = CompanionSessions.SessionOf(heroId)!;
            Assert.True(await Equipment.GiveAsync(master, wheat, 5));
            Task<string> Move(string args) => package.Groups.MoveSuppliesAsync(master,
                new(master.AccountId, master.CharacterId, 1, args, "en"));
            string give = $"give {wheat} 3 {hero.State.CharacterName}";
            Assert.Contains("not enabled", await Move(give));
            package.Configure(new { ShareResources = true });
            Assert.Contains("Moved 3", await Move(give));
            Assert.Equal(3, Equipment.HowMany(hero, wheat));
            Assert.Equal(2, Equipment.HowMany(master, wheat));
            Assert.Contains("Moved 3", await Move($"get {wheat} 99"));
            Assert.Equal(0, Equipment.HowMany(hero, wheat));
            Assert.Equal(5, Equipment.HowMany(master, wheat));
        });
    }

    private static async Task WithTeam(Func<GameSession, long, Task> test)
    {
        long account = Random.Shared.NextInt64(8_680_000_000_000L, 8_690_000_000_000L);
        string tag = Guid.NewGuid().ToString("N")[..6];
        long Make(string prefix) => DatabaseManager.CreateCharacter(account, 1, prefix + tag, 1, 0, 1,
            [-1, -1, -1, -1, -1], Map, 50, 0, 0, []);
        long leader = Make("Main-"), hero = Make("Idle-");
        await using var pipe = await ClientPipe.OpenAsync(account, leader, Map, "Main-" + tag);
        try { await test(pipe.Session, hero); }
        finally
        {
            CompanionSessions.OnSessionLeaving(pipe.Session);
            SessionRegistry.Unregister(pipe.Session);
            DatabaseManager.DeleteCharacter(hero, account);
            DatabaseManager.DeleteCharacter(leader, account);
        }
    }
}
