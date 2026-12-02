namespace Jondo.ModApi;

public record CatalogToPublish(int HouseId, int ItemId, int Quantity, long Price, int ExpectedEffects, int? Level = null);
