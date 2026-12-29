using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;
using Xunit;
using Jondo.Unity.Server;
using Jondo.Unity.Tests.Economy;

namespace Jondo.Unity.Tests.Content;

public class PlayerCardPrivacyTests
{
    [Fact]
    public async Task PrivateTabsStayPrivateOnDirectRequestsAndAfterLogout()
    {
        const long account = 8_900_076_141;
        const long map = 990_100_071;
        Wardrobe.Initialize();
        long id = DatabaseManager.CreateCharacter(account, 1, "Card-Privacy", 11, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 120, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var visitor = await ClientPipe.OpenAsync(account + 1, 8_900_076_142, map, "Card-Visitor");
            await using (var owner = await ClientPipe.OpenAsync(account, id, map, "Card-Privacy"))
            {
                await owner.DispatchAsync(new PlayerCardVisibilityRequest([PlayerCardTab.General, PlayerCardTab.Ranking]));
                var update = await owner.NextEvent<PlayerCardVisibilityEvent>();
                Assert.Equal(new[] { PlayerCardTab.General, PlayerCardTab.Ranking },
                    Assert.IsType<PlayerCardVisibilityCaseSuccess>(update.ResultCase).Value.Tabs);
                var gear = new PlayerCardTabRequest(PlayerCardTab.Equipment, id);
                await visitor.DispatchAsync(gear, uid: -5);
                Assert.IsType<PlayerCardTabResponseCaseError>((await visitor.NextResponse<PlayerCardTabResponse>(-5)).ResultCase);
                await owner.DispatchAsync(gear, uid: 6);
                Assert.IsType<PlayerCardTabResponseCaseSuccess>((await owner.NextResponse<PlayerCardTabResponse>(6)).ResultCase);
                await owner.DispatchAsync(new PlayerCardVisibilityRequest([PlayerCardTab.Equipment, PlayerCardTab.Ranking]));
                await owner.NextEvent<PlayerCardVisibilityEvent>();
            }

            var stored = Server.Network.PlayerCardMessages.Gear(id);
            Assert.NotEmpty(stored.Characteristics!.CharacteristicDetailsById);
            Assert.Equal(8_900_076_142, visitor.Session.CharacterId);
            await visitor.DispatchAsync(new PlayerCardRequest(id), uid: 7);
            Assert.IsType<PlayerCardResponseCaseError>((await visitor.NextResponse<PlayerCardResponse>(7)).ResultCase);
            foreach (var tab in Enum.GetValues<PlayerCardTab>())
            {
                await visitor.DispatchAsync(new PlayerCardTabRequest(tab, id), uid: 8);
                Assert.IsType<PlayerCardTabResponseCaseError>((await visitor.NextResponse<PlayerCardTabResponse>(8)).ResultCase);
            }
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }

    [Fact]
    public void EveryCombinationRoundTripsAndTheGeneralSwitchGatesAllTabs()
    {
        using var db = new SqliteConnection("Data Source=:memory:");
        db.Open();
        PlayerCardPrivacy.Initialize(db);
        Assert.Equal(7, PlayerCardPrivacy.Read(db, 100));
        for (int mask = 0; mask <= 7; mask++)
        {
            PlayerCardPrivacy.Save(db, 100, mask);
            PlayerCardPrivacy.Initialize(db);
            int saved = PlayerCardPrivacy.Read(db, 100);
            Assert.Equal(mask, saved);
            Assert.Equal(7, PlayerCardPrivacy.Read(db, 101));
            Assert.Equal(mask, PlayerCardPrivacy.Mask(PlayerCardPrivacy.Tabs(saved)));
            foreach (var tab in Enum.GetValues<PlayerCardTab>())
            {
                Assert.True(PlayerCardPrivacy.Allows(saved, 100, 100, tab));
                Assert.Equal((mask & 1) != 0 && (mask & 1 << (int)tab) != 0,
                    PlayerCardPrivacy.Allows(saved, 101, 100, tab));
                Assert.False(PlayerCardPrivacy.Allows(saved, 0, 100, tab));
            }
            Assert.False(PlayerCardPrivacy.Allows(saved, 100, 100, (PlayerCardTab)3));
        }
    }
}
