using Jondo.Wakfu.Protocol.Messages;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>What an account has bought and not taken yet. Ours: it is of the account, and any of its characters takes it.</summary>
public sealed partial class ShopWallet
{
    private const string SeedMark = "S", GiftMark = "G";

    /// <summary>What waits for an account, by what it was bought as, the seeds of ascension too.</summary>
    internal IReadOnlyList<GiftPackage> GiftsOf(WakfuConnection client)
    {
        if (client.Account is not { IsSimulated: false } account || client.Character is not { } hero || hero.AccountId != account.Id)
            return [];
        List<(string Offer, string Id, int Item, int Quantity)> all = [];
        using (var db = Open())
        using (var cmd = db.CreateCommand())
        {
            cmd.CommandText = "SELECT Id,Offer,Item,Quantity FROM ShopGifts WHERE Account=$a AND Quantity>0 ORDER BY Id";
            cmd.Parameters.AddWithValue("$a", account.Id);
            using var row = cmd.ExecuteReader();
            while (row.Read())
                all.Add((row.GetString(1), GiftMark + row.GetInt64(0), row.GetInt32(2), row.GetInt32(3)));
        }

        all.AddRange(PendingSeeds(client).Select(seed => (PreviewCatalog.SeedKey, SeedMark + seed.Id, SeedIcon, 1)));
        // The client tells the packages from each other by their titles.
        return [.. all.GroupBy(each => each.Offer == FromTheServer ? Texts.Sent(client.Language) : PreviewCatalog.Find(each.Offer)?.Name ?? each.Offer)
            .Select(same => new GiftPackage(same.Key, same.First().Offer == FromTheServer ? Texts.SentWords(client.Language) : Texts.Bought(client.Language), [.. same.Select(each => (each.Id, each.Item, Math.Min(each.Quantity, short.MaxValue)))]))];
    }

    /// <summary>Takes one of a gift of an account, or all there are of it, so that nobody else can.</summary>
    /// <returns>What it was; nothing when it is not there.</returns>
    internal (int Item, int Quantity)? TakeGift(long account, string id, bool all)
    {
        if (id.Length < 2 || !long.TryParse(id.AsSpan(1), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out long number))
            return null;
        if (id.StartsWith(SeedMark, StringComparison.Ordinal))
            return ClaimSeed(account, number) ? (SeedIcon, 1) : null;
        if (!id.StartsWith(GiftMark, StringComparison.Ordinal))
            return null;
        using var db = Open();
        using var tx = db.BeginTransaction(deferred: false);
        using var cmd = db.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$a", account);
        cmd.Parameters.AddWithValue("$id", number);
        cmd.CommandText = "SELECT Item,Quantity FROM ShopGifts WHERE Id=$id AND Account=$a AND Quantity>0";
        int item, there;
        using (SqliteDataReader row = cmd.ExecuteReader())
        {
            if (!row.Read())
                return null;
            (item, there) = (row.GetInt32(0), row.GetInt32(1));
        }

        int taken = all ? Math.Min(there, short.MaxValue) : 1;
        cmd.Parameters.AddWithValue("$n", taken);
        cmd.CommandText = "UPDATE ShopGifts SET Quantity=Quantity-$n WHERE Id=$id; DELETE FROM ShopGifts WHERE Id=$id AND Quantity<=0";
        cmd.ExecuteNonQuery();
        tx.Commit();
        return (item, taken);
    }

    internal static bool IsSeed(string gift) => gift.StartsWith(SeedMark, StringComparison.Ordinal);
}
