using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IRecipeCatalog
{
	IReadOnlyList<MarketRecipe> Recipes();
}
