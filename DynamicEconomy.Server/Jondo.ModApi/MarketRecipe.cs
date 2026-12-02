using System.Collections.Generic;

namespace Jondo.ModApi;

public record MarketRecipe(int ResultId, IReadOnlyList<RecipePart> Ingredients);
