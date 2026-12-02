namespace Jondo.ModApi;

public record MarketSale(long Id, int ItemId, int Quantity, long BuyerCharacterId, long SoldAt);
