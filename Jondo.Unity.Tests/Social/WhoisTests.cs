using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Tests.Economy;
using Xunit;

namespace Jondo.Unity.Tests.Social;

[Collection("live character registry")]
public sealed class WhoisTests
{
    [Fact]
    public async Task The_game_date_precedes_the_requested_visible_or_silent_identity()
    {
        Assert.Equal(new DateEvent(656, 7, 10), WhoisHandler.BuildDate(new DateTime(2026, 8, 10)));
        const long account = 8_900_000_074;
        long id = DatabaseManager.CreateCharacter(account, 1, "Quien-Soy", 3, 0, 1,
            [-1, -1, -1, -1, -1], 191105026, 50, 0, 0, []);
        Assert.True(id > 0);
        try
        {
            await using var asker = await ClientPipe.OpenAsync(account - 1, 8_900_100_073, 990_100_173, "Pregunta-Uno");
            var request = new WhoIsRequest(new(new PlayerSearchCaseSearchByCharacterName(new("quien-soy"))), true);
            await asker.DispatchAsync(new WhoIsRequest(null, false));
            await asker.DispatchAsync(request);
            await asker.NextEvent<DateEvent>();
            var offline = await asker.NextEvent<WhoIsEvent>();
            Assert.Equal((id, "Quien-Soy", CharacterState.NotConnected, 0, -1, Hierarchy.RolePlayer, true),
                (offline.CharacterId, offline.CharacterName, offline.State, offline.AreaId, offline.OriginServerId, offline.Position, offline.DisplayInChat));
            await using var target = await ClientPipe.OpenAsync(account, id, 191105026, "Quien-Soy");
            await asker.DispatchAsync(request with { Verbose = false });
            await asker.NextEvent<DateEvent>();
            var online = await asker.NextEvent<WhoIsEvent>();
            Assert.Equal(CharacterState.InRolePlay, online.State);
            Assert.False(online.DisplayInChat);
        }
        finally { DatabaseManager.DeleteCharacter(id, account); }
    }
}
