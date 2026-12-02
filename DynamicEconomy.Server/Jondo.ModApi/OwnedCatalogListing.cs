namespace Jondo.ModApi;

public record OwnedCatalogListing(int HouseId, long AccountId, int Id, int ItemId, int Quantity, long Price, int? Level = null, long? PaidToMarket = null, bool PlayerCrafted = false);
