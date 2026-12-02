using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Threading;
using Jondo.ModApi;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

internal sealed class NativeContext(IServerModHost host, NativeMarket market, DynamicEconomyPlugin economy, string dataDirectory) : IPluginContext, IMarketplaceEvents, IMarketplaceReferencePrices, IMarketplacePurchaseEffects, IItemCraftEffects, IItemEffectPresentation
{
	private Action<IMarketplace>? ready;

	private IReadOnlyDictionary<int, long> references = new Dictionary<int, long>();

	private readonly List<Action<MarketPurchase>> purchases = new List<Action<MarketPurchase>>();

	private readonly List<Action<MarketListed>> listed = new List<Action<MarketListed>>();

	private readonly Lazy<HashSet<int>> equipmentTypes = new Lazy<HashSet<int>>(market.EquipmentTypes);

	private readonly Func<long, long?> purchasedCeiling = economy.PurchasedEquipmentCeiling;

	public string PluginDirectory => host.PackageDirectory;

	public string DataDirectory => dataDirectory;

	public string? SettingsJson
	{
		get
		{
			if (host.Settings.ValueKind != JsonValueKind.Object)
			{
				return null;
			}
			return host.Settings.GetRawText();
		}
	}

	public void Log(string message)
	{
		host.Log(message);
	}

	public void WhenMarketplaceReady(Action<IMarketplace> callback)
	{
		ready = callback;
	}

	public void Ready()
	{
		ready?.Invoke(market);
	}

	public void OnMarketplacePurchase(Action<MarketPurchase> handler)
	{
		purchases.Add(handler);
	}

	public void OnMarketplaceListed(Action<MarketListed> handler)
	{
		listed.Add(handler);
	}

	public void RegisterChatCommand(string name, Func<long, string, string> handler)
	{
		host.RegisterCommand("." + name, 5, (Func<ModCommandRequest, string>)((ModCommandRequest request) => handler(request.AccountId, request.Arguments)));
	}

	public void SetMarketReferencePrices(IReadOnlyDictionary<int, long> prices)
	{
		Volatile.Write(ref references, prices);
	}

	public IReadOnlyDictionary<int, long> ReferencePrices()
	{
		return Volatile.Read(in references);
	}

	public void TransformWelcomeMessage(Func<string, string> transform)
	{
	}

	public void TransformGlobalCooldown(Func<int, int, int> transform)
	{
	}

	public string? PurchasedEffects(MarketplaceListing listing, string effects)
	{
		if (listing.HouseId != 1262 || listing.Quantity != 1 || listing.Price <= 0 || !economy.IsReadySeller(listing.SellerAccountId, listing.SellerCharacterId))
		{
			return null;
		}
		return EquipmentProvenance.MarkPurchase(effects, listing.Price);
	}

	public string? CraftedEffects(int itemId, int itemType, string effects)
	{
		if (!economy.TracksPlayerCrafts || !equipmentTypes.Value.Contains(itemType))
		{
			return null;
		}
		return EquipmentProvenance.MarkCraft(effects);
	}

	public ItemEffectPresentation? Present(int action, long value, string? text, string language)
	{
		return EquipmentProvenance.Present(action, value, text, language, purchasedCeiling);
	}

	public void ListingBought(MarketplaceListing listing, long buyerCharacterId)
	{
		MarketPurchase obj = new MarketPurchase(listing.HouseId, listing.Id, listing.SellerAccountId, listing.ItemId, listing.Quantity, listing.Price, buyerCharacterId);
		foreach (Action<MarketPurchase> purchase in purchases)
		{
			purchase(obj);
		}
	}

	public void ListingAdded(MarketplaceListing listing)
	{
		Raise(listing, changed: false);
	}

	public void ListingPriceChanged(MarketplaceListing listing, long previousPrice)
	{
		Raise(listing, changed: true);
	}

	private void Raise(MarketplaceListing listing, bool changed)
	{
		(long?, bool) tuple = ((listing.HouseId == 1262) ? EquipmentProvenance.Read(listing.Effects) : default((long?, bool)));
		MarketListed obj = new MarketListed(listing.HouseId, listing.Id, listing.SellerAccountId, listing.SellerCharacterId, listing.ItemId, listing.Quantity, listing.Price, changed, tuple.Item1, tuple.Item2);
		foreach (Action<MarketListed> item in listed)
		{
			item(obj);
		}
	}
}
