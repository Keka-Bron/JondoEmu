namespace Jondo.ModApi;

public interface ICatalogGrowth
{
	(int Min, int Max)? GrowthLevels(int itemId);
}
