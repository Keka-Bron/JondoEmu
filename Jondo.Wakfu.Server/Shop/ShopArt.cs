using System.Collections.Concurrent;
using System.IO.Compression;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>
/// The pictures of the shop. Its client only takes them from a web address, and nothing of ours has them: they are read from the client that
/// the server knows, so that each offer shows the picture its own item has in the bags. Without a client there are none.
/// </summary>
public sealed class ShopArt(string clientFolder, ItemBook book)
{
    /// <summary>What the client writes its own pictures in, and so the names we give them.</summary>
    internal const string Ending = ".tga";

    private const string Things = "icons/items/64/", Ogrines = "miscellaneous/currency/0", Stones = "theme/images/themeDefault",
        Booster = "theme/booster/_3_3", Vault = "theme/booster/_1_2", Slots = "theme/booster/_4_2", CategoryPrefix = "category-";

    /// <summary>How much larger the signs are given. The client has no larger one of any of them.</summary>
    private const int Times = 4;

    /// <summary>Where the coin of the button of the Kama Stones is, in the sheet of the client's interface.</summary>
    private const int CoinLeft = 772, CoinTop = 186, CoinSide = 62;

    /// <summary>Ours: the star of the boosters in the gold of the other stars of the client. Its own tones are for a light ground and are lost on the dark one of the shop.</summary>
    private static readonly (int Dark, int Light) Gold = (0xF5B82E, 0x5A3A0C);

    private readonly ConcurrentDictionary<string, byte[]?> _read = new();

    /// <summary>The picture that is asked for by the key of an offer or of a category; null when there is none.</summary>
    public byte[]? Get(string file)
    {
        if (!file.EndsWith(Ending, StringComparison.Ordinal))
            return null;
        string key = file[..^Ending.Length];
        PreviewCatalog.Offer? offer = key.StartsWith(CategoryPrefix, StringComparison.Ordinal) ? OfCategory(key[CategoryPrefix.Length..]) : PreviewCatalog.Find(key);
        return offer is not null && NameOf(offer) is { } name ? _read.GetOrAdd(name, Read) : null;
    }

    /// <summary>What a category is shown by: the first offer that is of no other, for the packs are in several.</summary>
    private static PreviewCatalog.Offer? OfCategory(string id)
    {
        if (PreviewCatalog.Categories.FirstOrDefault(each => each.Id == id) is not { } category)
            return null;
        HashSet<string> elsewhere = [.. PreviewCatalog.Categories.Where(each => each != category).SelectMany(each => each.Keys)];
        return PreviewCatalog.Find(category.Keys.FirstOrDefault(key => !elsewhere.Contains(key)) ?? category.Keys[0]);
    }

    /// <summary>Where the picture of an offer is in the client.</summary>
    internal string? NameOf(PreviewCatalog.Offer offer) =>
        offer == PreviewCatalog.Seed ? PictureOf(ShopWallet.SeedIcon)
        : offer.Contents is [var first, ..] ? PictureOf(first[0])
        : offer.Stones > 0 ? Stones : offer.Bonus > 0 ? Ogrines : offer.Days > 0 ? Booster : offer.Vault > 0 ? Vault : offer.Slots > 0 ? Slots : null;

    private string? PictureOf(int item) => book.Items.TryGetValue(item, out Item? kind) ? $"{Things}{kind.Picture}" : null;

    private byte[]? Read(string name)
    {
        string file = Path.Combine(clientFolder, "contents", "gui_jar", "gui.jar");
        if (!File.Exists(file))
            return null;
        using ZipArchive archive = ZipFile.OpenRead(file);
        if (archive.GetEntry(name + Ending) is not { } entry)
            return null;
        using Stream packed = entry.Open();
        using var bytes = new MemoryStream();
        packed.CopyTo(bytes);
        byte[] own = bytes.ToArray();
        return name.StartsWith(Things, StringComparison.Ordinal) || ClientPicture.Read(own) is not { } picture ? own
            : (name == Stones ? picture.Round(CoinLeft, CoinTop, CoinSide) : picture.Sign(Times, name == Booster ? Gold : null))?.Write() ?? own;
    }
}
