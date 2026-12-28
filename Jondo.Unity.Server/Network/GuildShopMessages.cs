using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class GuildShopMessages
{
    internal static GuildShopListEvent List(int accounts)
    {
        var available = new GuildShopBoostState(new GuildShopBoostStateCaseAvailable(new()));
        var boosts = GuildOracles.All.ToDictionary(o => o.Id,
            o => new GuildShopBoost(GuildOracles.PriceFor(o.Id, accounts), available));
        return new(new GuildShopListEventCaseSuccess(new(accounts, boosts)));
    }

    internal static GuildBoostStateRefreshEvent Pending(int boostId, string deadline)
        => new(new GuildShopBoostState(new GuildShopBoostStateCaseUnavailable(
            new(GuildShopBoostUnavailableReason.Unknown5, deadline))), boostId);

    internal static Task PurchaseAsync(GameSession owner, int boostId, bool success, int uid)
#if JONDO_MODERN_PROTOCOL
        => owner.SendAsync(new GuildShopBuyBoostResponse(boostId, success
            ? new GuildShopBuyBoostResponseCaseSuccess(new())
            : new GuildShopBuyBoostResponseCaseError(new())), uid);
#else
        => owner.SendAsync(new GuildShopBuyBoostEvent(success));
#endif
}
