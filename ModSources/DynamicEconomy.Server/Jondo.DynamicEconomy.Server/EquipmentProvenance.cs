using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Jondo.Unity.ServerMods;

namespace Jondo.DynamicEconomy.Server;

internal static class EquipmentProvenance
{
    internal const int House = 1262;
    // Marqueurs de données du mod dans les effets serveur, masqués par ItemEffectMessages.
    private const int PaidPriceEffect = -20001;
    private const int PlayerCraftEffect = -20002;
    private const int ModifiedByEffect = 985;
    private const int CraftedByEffect = 988;
    private const int LegacyPriceTextEffect = 990;

    internal static (long? PaidToMarket, bool PlayerCrafted) Read(string effects)
    {
        if (!effects.Contains("-2000", StringComparison.Ordinal)) return default;
        using var doc = JsonDocument.Parse(effects);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) return default;
        long? paid = null;
        string? craftFingerprint = null;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            if (row.ValueKind != JsonValueKind.Array || row.GetArrayLength() < 2
                || row[0].ValueKind != JsonValueKind.Number || !row[0].TryGetInt32(out int id)
                || row[1].ValueKind != JsonValueKind.Number || !row[1].TryGetInt64(out long value))
                continue;
            if (id == PaidPriceEffect && value > 0) paid = value;
            if (id == PlayerCraftEffect && value == 1 && row.GetArrayLength() >= 5 && row[4].ValueKind == JsonValueKind.String)
                craftFingerprint = row[4].GetString();
        }
        bool crafted = paid == null && craftFingerprint != null &&
            string.Equals(craftFingerprint, JetFingerprint(doc.RootElement), StringComparison.Ordinal);
        return (paid, crafted);
    }

    internal static string MarkPurchase(string effects, long price)
    {
        var rows = JsonNode.Parse(effects)!.AsArray();
        rows.Add(new JsonArray(PaidPriceEffect, price, 0, 0));
        return rows.ToJsonString();
    }

    internal static ItemEffectPresentation? Present(int action, long value, string? text, string language, Func<long, long?> ceiling)
    {
        // Les objets achetés avec le premier déploiement portent encore une copie du texte français.
        if (action == LegacyPriceTextEffect && text?.StartsWith("Acheté à DynamicEconomy pour ", StringComparison.Ordinal) == true)
            return new(0);
        if (action != PaidPriceEffect || value <= 0) return null;

        var (purchase, sale, locale) = language.Split('-', 2)[0].ToLowerInvariant() switch
        {
            "fr" => ("Achat :", "Vente :", "fr-FR"),
            "es" => ("Compra:", "Venta:", "es-ES"),
            "ru" => ("Покупка:", "Продажа:", "ru-RU"),
            _ => ("Buy:", "Resale:", "en-GB"),
        };
        var culture = CultureInfo.GetCultureInfo(locale);
        string Kamas(long amount) => amount.ToString("N0", culture) + " K";
        string line = $"{purchase} {Kamas(value)}";
        if (ceiling(value) is long max && max < value)
            line += $" | {sale} {Kamas(max)}";
        return new(ModifiedByEffect, line);
    }

    internal static string MarkCraft(string effects)
    {
        using var doc = JsonDocument.Parse(effects);
        var rows = JsonNode.Parse(effects)!.AsArray();
        rows.Add(new JsonArray(PlayerCraftEffect, 1, 0, 0, JetFingerprint(doc.RootElement)));
        return rows.ToJsonString();
    }

    // On compare le jet courant à celui sorti de l'atelier. Une signature seule ne change pas le jet.
    private static string JetFingerprint(JsonElement effects)
    {
        var lines = effects.EnumerateArray()
            .Where(row => row.ValueKind == JsonValueKind.Array && row.GetArrayLength() >= 2 &&
                row[0].ValueKind == JsonValueKind.Number && row[0].TryGetInt32(out int id) &&
                id > 0 && id != CraftedByEffect && id != ModifiedByEffect)
            .Select(row => JsonSerializer.Serialize(row))
            .Order(StringComparer.Ordinal);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(string.Join('\n', lines))));
    }
}
