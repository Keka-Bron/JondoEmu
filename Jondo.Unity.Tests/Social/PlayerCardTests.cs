using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Tests.Economy;
using Xunit;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.Social;

public sealed class PlayerCardTests
{
    private const long Account = 8_900_000_071;
    private const long Map = 990_100_071;

    private static long Create(string name)
    {
        Wardrobe.Initialize();
        using var world = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
        world.Open();
        Marriages.Initialize(world);
        long id = DatabaseManager.CreateCharacter(Account, 1, name, 11, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 120, 0, 0, []);
        Assert.True(id > 0);
        return id;
    }

    private static async Task<CharacterCardInformation> Card(ClientPipe reader, long character, int uid)
    {
        await reader.DispatchAsync(new PlayerCardRequest(character), uid: uid);
        var response = await reader.NextResponse<PlayerCardResponse>(uid);
        var card = Assert.IsType<PlayerCardResponseCaseSuccess>(response.ResultCase).Value;
        Assert.Equal(new[] { PlayerCardTab.General, PlayerCardTab.Equipment, PlayerCardTab.Ranking }, card.AvailableTabs);
        Assert.True(DateTime.TryParse(card.LastUpdated, out _));
        return Assert.IsType<CharacterCardInformation>(card.Character);
    }

    private static async Task<PlayerCardTabSuccessCase> Tab(ClientPipe reader, long character, PlayerCardTab tab, int uid)
    {
        await reader.DispatchAsync(new PlayerCardTabRequest(tab, character), uid: uid);
        var response = await reader.NextResponse<PlayerCardTabResponse>(uid);
        return Assert.IsType<PlayerCardTabResponseCaseSuccess>(response.ResultCase).Value.TabCase;
    }

    [Fact]
    public async Task Card_uses_the_viewed_players_live_equipment_then_storage_after_logout()
    {
        const int cape = 958, capeSkin = 2004;
        long id = Create("Ficha-Cape");
        try
        {
            await using var reader = await ClientPipe.OpenAsync(Account + 1, 8_900_100_081, Map, "Card-Alice");
            await using var bystander = await ClientPipe.OpenAsync(Account + 2, 8_900_100_082, Map, "Card-Charlie");
            using var ambient = SessionContext.Push(bystander.Session);
            await using (var viewed = await ClientPipe.OpenAsync(Account, id, Map, "Ficha-Cape"))
            {
                // Only the viewed player has this cape, and only in memory.
                viewed.Session.State.EquipmentItems[42] = new() { Uid = 42, Template = cape, Position = 7 };
                var online = await Card(reader, id, -51);
                Assert.True(online.IsOnline);
                Assert.Contains(capeSkin, online.LookWithOutfit!.Skins);
                Assert.DoesNotContain(capeSkin, online.Look!.Skins);
                Assert.Same(bystander.Session, SessionContext.Actual);
                Assert.False(viewed.FromServer.DataAvailable);
            }

            var offline = await Card(reader, id, 52);
            Assert.False(offline.IsOnline);
            Assert.DoesNotContain(capeSkin, offline.LookWithOutfit!.Skins);
            Assert.True(DatabaseManager.InsertCharacterItem(DatabaseManager.NextItemUid(), id, cape, 1, 7, "[]"));
            Assert.Contains(capeSkin, (await Card(reader, id, 53)).LookWithOutfit!.Skins);
            var character = DatabaseManager.GetCharacterById(id)!;
            Assert.Contains(capeSkin, CharacterLookBuilder.Build(reader.Session, character).Skins);
            Assert.DoesNotContain(capeSkin, CharacterLookBuilder.Build(reader.Session, character,
                CharacterLookPurpose.AppearancePreview, new() { Equipment = [] }).Skins);
            Assert.Same(bystander.Session, SessionContext.Actual);
            Assert.False(bystander.FromServer.DataAvailable);
        }
        finally { DatabaseManager.DeleteCharacter(id, Account); }
    }

    [Fact]
    public async Task Card_and_private_background_changes_preserve_signed_uids_and_offline_looks()
    {
        long id = Create("Ficha-Uno");
        try
        {
            await using var other = await ClientPipe.OpenAsync(Account + 1, 8_900_100_072, Map, "Card-Reader");
            await using (var owner = await ClientPipe.OpenAsync(Account, id, Map, "Ficha-Uno"))
            {
                var first = await Card(owner, id, 0);
                Assert.Equal(("Ficha-Uno", 11, Gender.Male, 120, true, 0),
                    (first.Name, first.BreedId, first.Gender, first.Level, first.IsOnline, first.BackgroundId));
                Assert.NotNull(first.Look);
                Assert.NotNull(first.LookWithOutfit);
                await owner.DispatchAsync(new PlayerCardSetBackgroundRequest(1000));
                await owner.DispatchAsync(new PlayerCardSetBackgroundRequest(5));
                var update = await owner.NextEvent<PlayerCardBackgroundUpdateEvent>();
                Assert.Equal(5, Assert.IsType<PlayerCardBackgroundUpdateEventCaseSuccess>(update.ResultCase).Value.BackgroundId);
                Assert.Equal(5, (await Card(other, id, -1)).BackgroundId);
                await owner.DispatchAsync(new PlayerCardRequest(0));
                await owner.Quiet();
            }
            var offline = await Card(other, id, 3);
            Assert.False(offline.IsOnline);
            Assert.Equal(5, offline.BackgroundId);
            Assert.NotNull(offline.LookWithOutfit);
            var gear = Assert.IsType<PlayerCardTabSuccessCaseEquipment>(await Tab(other, id, PlayerCardTab.Equipment, 0));
            var sheet = gear.Value.Characteristics!.CharacteristicDetailsById;
            Assert.True(sheet[0].FromBase > 0);
            Assert.True(sheet[1].FromBase > 0);
        }
        finally { DatabaseManager.DeleteCharacter(id, Account); }
    }

    [Fact]
    public async Task GeneralTabReflectsMarriageAndDivorceEvenWhenTheSpouseIsOffline()
    {
        long id = Create("Ficha-Unida");
        long partner = Create("Ficha-Pareja");
        try
        {
            await using var owner = await ClientPipe.OpenAsync(Account, id, Map, "Ficha-Unida");
            async Task<PlayerCardSpouse?> Spouse() => Assert.IsType<PlayerCardTabSuccessCaseGeneral>(
                await Tab(owner, id, PlayerCardTab.General, 27)).Value.Spouse;
            Assert.Null(await Spouse());
            using var db = new Microsoft.Data.Sqlite.SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            Assert.True(Marriages.Marry(db, id, partner));
            Assert.Equal(new PlayerCardSpouse(partner, "Ficha-Pareja"), await Spouse());
            Assert.True(Marriages.Divorce(db, id, partner, Marriages.DivorceFee));
            Assert.Null(await Spouse());
        }
        finally
        {
            DatabaseManager.DeleteCharacter(partner, Account);
            DatabaseManager.DeleteCharacter(id, Account);
        }
    }

    [Fact]
    public async Task Tabs_include_displayed_jobs_present_stats_and_rankings()
    {
        long id = Create("Ficha-Tres");
        try
        {
            DatabaseManager.SaveJobExperience(Account, 1, 26, JobExperience.Floor(200));
            await using var owner = await ClientPipe.OpenAsync(Account, id, Map, "Ficha-Tres");
            async Task<PlayerCardGeneralInformation> General() => Assert.IsType<PlayerCardTabSuccessCaseGeneral>(
                await Tab(owner, id, PlayerCardTab.General, 7)).Value;
            var general = await General();
            Assert.Equal(200, general.JobLevels[26]);
            Assert.Empty(general.DisplayedJobIds);
            await owner.DispatchAsync(new PlayerCardSetJobsRequest([26, 999, 26]));
            Assert.Equal(26, Assert.Single((await General()).DisplayedJobIds));
            await owner.DispatchAsync(new PlayerCardSetJobsRequest([]));
            Assert.Empty((await General()).DisplayedJobIds);
            var gear = Assert.IsType<PlayerCardTabSuccessCaseEquipment>(await Tab(owner, id, PlayerCardTab.Equipment, -17));
            Assert.NotEmpty(gear.Value.Characteristics!.CharacteristicDetailsById);
            var ranks = Assert.IsType<PlayerCardTabSuccessCaseRanking>(await Tab(owner, id, PlayerCardTab.Ranking, 0));
            Assert.All(ranks.Value.Rankings, row => Assert.True(row.RankingCase is
                PlayerCardRankingEntryCaseExperience or PlayerCardRankingEntryCaseAchievements));
        }
        finally { DatabaseManager.DeleteCharacter(id, Account); }
    }
}
