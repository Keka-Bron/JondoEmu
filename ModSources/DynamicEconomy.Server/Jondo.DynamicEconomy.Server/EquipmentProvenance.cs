using System;
using System.Globalization;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

internal static class EquipmentProvenance
{
	internal const int House = 1262;

	private const int PaidPriceEffect = -20001;

	private const int PlayerCraftEffect = -20002;

	private const int ModifiedByEffect = 985;

	private const int CraftedByEffect = 988;

	private const int LegacyPriceTextEffect = 990;

	internal static (long? PaidToMarket, bool PlayerCrafted) Read(string effects)
	{
		if (!effects.Contains("-2000", StringComparison.Ordinal))
		{
			return default((long?, bool));
		}
		using JsonDocument jsonDocument = JsonDocument.Parse(effects);
		if (jsonDocument.RootElement.ValueKind != JsonValueKind.Array)
		{
			return default((long?, bool));
		}
		long? item = null;
		string text = null;
		foreach (JsonElement item3 in jsonDocument.RootElement.EnumerateArray())
		{
			if (item3.ValueKind == JsonValueKind.Array && item3.GetArrayLength() >= 2 && item3[0].ValueKind == JsonValueKind.Number && item3[0].TryGetInt32(out var value) && item3[1].ValueKind == JsonValueKind.Number && item3[1].TryGetInt64(out var value2))
			{
				if (value == -20001 && value2 > 0)
				{
					item = value2;
				}
				if (value == -20002 && value2 == 1 && item3.GetArrayLength() >= 5 && item3[4].ValueKind == JsonValueKind.String)
				{
					text = item3[4].GetString();
				}
			}
		}
		bool item2 = !item.HasValue && text != null && string.Equals(text, JetFingerprint(jsonDocument.RootElement), StringComparison.Ordinal);
		return (PaidToMarket: item, PlayerCrafted: item2);
	}

	internal static string MarkPurchase(string effects, long price)
	{
		JsonArray jsonArray = JsonNode.Parse(effects).AsArray();
		InlineArray4<JsonNode> buffer = default(InlineArray4<JsonNode>);
		buffer[0] = -20001;
		buffer[1] = price;
		buffer[2] = 0;
		buffer[3] = 0;
		jsonArray.Add(new JsonArray(buffer));
		return jsonArray.ToJsonString();
	}

	internal static ItemEffectPresentation? Present(int action, long value, string? text, string language, Func<long, long?> ceiling)
	{
		//IL_001c: Unknown result type (might be due to invalid IL or missing references)
		//IL_0022: Expected O, but got Unknown
		//IL_013b: Unknown result type (might be due to invalid IL or missing references)
		//IL_0141: Expected O, but got Unknown
		if (action == 990 && text != null && text.StartsWith("Acheté à DynamicEconomy pour ", StringComparison.Ordinal))
		{
			return new ItemEffectPresentation(0, (string)null, false);
		}
		if (action != -20001 || value <= 0)
		{
			return null;
		}
		string text2 = language.Split('-', 2)[0].ToLowerInvariant();
		(string, string, string) tuple = ((text2 == "fr") ? ("Achat :", "Vente :", "fr-FR") : ((!(text2 == "es")) ? ("Buy:", "Resale:", "en-GB") : ("Compra:", "Venta:", "es-ES")));
		(string, string, string) tuple2 = tuple;
		string item = tuple2.Item1;
		string item2 = tuple2.Item2;
		string item3 = tuple2.Item3;
		CultureInfo culture = CultureInfo.GetCultureInfo(item3);
		string text3 = item + " " + Kamas(value);
		long? num = ceiling(value);
		if (num.HasValue)
		{
			long valueOrDefault = num.GetValueOrDefault();
			if (valueOrDefault < value)
			{
				text3 = text3 + " | " + item2 + " " + Kamas(valueOrDefault);
			}
		}
		return new ItemEffectPresentation(985, text3, false);
		string Kamas(long amount)
		{
			return amount.ToString("N0", culture) + " K";
		}
	}

	internal static string MarkCraft(string effects)
	{
		using JsonDocument jsonDocument = JsonDocument.Parse(effects);
		JsonArray jsonArray = JsonNode.Parse(effects).AsArray();
		InlineArray5<JsonNode> buffer = default(InlineArray5<JsonNode>);
		buffer[0] = -20002;
		buffer[1] = 1;
		buffer[2] = 0;
		buffer[3] = 0;
		buffer[4] = JetFingerprint(jsonDocument.RootElement);
		jsonArray.Add(new JsonArray(buffer));
		return jsonArray.ToJsonString();
	}

	private static string JetFingerprint(JsonElement effects)
	{
		IOrderedEnumerable<string> values = (from row in effects.EnumerateArray()
			where row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 2 && row[0].ValueKind == JsonValueKind.Number && row[0].TryGetInt32(out var value) && value > 0 && value != 988 && value != 985
			select JsonSerializer.Serialize(row)).Order<string>(StringComparer.Ordinal);
		return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', values))));
	}
}
