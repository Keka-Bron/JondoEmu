using DofusQoL.Core;
using Jondo.Unity.ServerMods;

namespace DofusQoL.Modules.UnifiedMarket;

internal static class UnifiedMarketRoutes
{
    public static void Register(IServerModHost host, UnifiedMarketService service)
    {
        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/catalog", req =>
        {
            int houseId = QoLProtocol.ReadInt(req.Body, "houseId");
            var typeIds = QoLProtocol.ReadIntList(req.Body, "typeIds");
            return service.GetCatalog(req.AccountId, houseId, typeIds);
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/offers", req =>
        {
            int houseId = QoLProtocol.ReadInt(req.Body, "houseId");
            int gid = QoLProtocol.ReadInt(req.Body, "gid");
            return service.GetOffersAsync(req.AccountId, houseId, gid).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/buy", req =>
        {
            long buyerCharId = QoLProtocol.ReadLong(req.Body, "buyerCharacterId");
            int houseId = QoLProtocol.ReadInt(req.Body, "houseId");
            int offerId = QoLProtocol.ReadInt(req.Body, "offerId");
            int lot = QoLProtocol.ReadInt(req.Body, "lot");
            long price = QoLProtocol.ReadLong(req.Body, "price");
            return service.BuyOfferAsync(req.AccountId, buyerCharId, houseId, offerId, lot, price).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/sellable", req =>
        {
            long charId = QoLProtocol.ReadLong(req.Body, "characterId");
            return service.GetSellableItemsAsync(req.AccountId, charId).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/sell", req =>
        {
            long ownerCharId = QoLProtocol.ReadLong(req.Body, "characterId");
            long objectUid = QoLProtocol.ReadLong(req.Body, "objectUid");
            int lot = QoLProtocol.ReadInt(req.Body, "lot");
            long price = QoLProtocol.ReadLong(req.Body, "price");
            return service.SellItemAsync(req.AccountId, ownerCharId, objectUid, lot, price).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/sell-all", req =>
        {
            long ownerCharId = QoLProtocol.ReadLong(req.Body, "characterId");
            long objectUid = QoLProtocol.ReadLong(req.Body, "objectUid");
            int selectedLot = QoLProtocol.ReadInt(req.Body, "selectedLot");
            long manualPrice = QoLProtocol.ReadLong(req.Body, "price");
            return service.SellStackAllAsync(req.AccountId, ownerCharId, objectUid, selectedLot, manualPrice).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/my-listings", req =>
            service.GetMyListingsAsync(req.AccountId).GetAwaiter().GetResult());

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/modify-price", req =>
        {
            int listingId = QoLProtocol.ReadInt(req.Body, "listingId");
            long newPrice = QoLProtocol.ReadLong(req.Body, "newPrice");
            return service.ModifyListingPriceAsync(req.AccountId, listingId, newPrice).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/withdraw", req =>
        {
            int listingId = QoLProtocol.ReadInt(req.Body, "listingId");
            long targetCharId = QoLProtocol.ReadLong(req.Body, "targetCharacterId");
            return service.WithdrawListingAsync(req.AccountId, listingId, targetCharId).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/batch-loot/preview", req =>
        {
            bool res = QoLProtocol.ReadBool(req.Body, "includeResources", fallback: true);
            bool cons = QoLProtocol.ReadBool(req.Body, "includeConsumables", fallback: false);
            bool runes = QoLProtocol.ReadBool(req.Body, "includeRunes", fallback: false);
            return service.PreviewTeamLootBatchAsync(req.AccountId, res, cons, runes).GetAwaiter().GetResult();
        });

        host.RegisterAuthenticatedControlRoute(QoLProtocol.RoutePrefix + "market/batch-loot/execute", req =>
        {
            bool res = QoLProtocol.ReadBool(req.Body, "includeResources", fallback: true);
            bool cons = QoLProtocol.ReadBool(req.Body, "includeConsumables", fallback: false);
            bool runes = QoLProtocol.ReadBool(req.Body, "includeRunes", fallback: false);
            return service.ExecuteTeamLootBatchAsync(req.AccountId, res, cons, runes).GetAwaiter().GetResult();
        });
    }
}
