using System;
using System.Collections.Generic;

namespace Jondo.ModApi;

public interface IPluginContext
{
	string PluginDirectory { get; }

	string DataDirectory => PluginDirectory;

	string? SettingsJson => null;

	void TransformWelcomeMessage(Func<string, string> transform);

	void TransformGlobalCooldown(Func<int, int, int> transform);

	void WhenMarketplaceReady(Action<IMarketplace> callback);

	void SetMarketReferencePrices(IReadOnlyDictionary<int, long> prices)
	{
	}

	void RegisterChatCommand(string name, Func<long, string, string> handler)
	{
	}

	void OnMarketplacePurchase(Action<MarketPurchase> handler)
	{
	}

	void OnMarketplaceListed(Action<MarketListed> handler)
	{
	}

	void Log(string message);
}
