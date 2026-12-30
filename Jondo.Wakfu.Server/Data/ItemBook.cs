namespace Jondo.Wakfu.Server.Data;

/// <summary>Every item of the client with its family, the sets they make and what the bags can hold.</summary>
public sealed class ItemBook(string clientFolder)
{
    private readonly Lazy<IReadOnlyDictionary<int, Item>> _items = new(() => Keep(clientFolder, TableId.Item, Item.Read, item => item.Id));
    private readonly Lazy<IReadOnlyDictionary<int, ItemType>> _types = new(() => Keep(clientFolder, TableId.ItemType, ItemType.Read, type => type.Id));
    private readonly Lazy<IReadOnlyDictionary<int, ItemSet>> _sets = new(() => Keep(clientFolder, TableId.ItemSet, ItemSet.Read, set => set.Id));
    private readonly Lazy<IReadOnlyDictionary<int, BagKind>> _bags = new(() => Keep(clientFolder, TableId.Bags, BagKind.Read, bag => bag.Id));

    private readonly Lazy<IReadOnlyDictionary<int, PetKind>> _pets = new(() => PetKind.All(clientFolder));

    public IReadOnlyDictionary<int, Item> Items => _items.Value;
    public IReadOnlyDictionary<int, ItemType> Types => _types.Value;
    public IReadOnlyDictionary<int, ItemSet> Sets => _sets.Value;
    public IReadOnlyDictionary<int, BagKind> Bags => _bags.Value;

    /// <summary>The pets and the mounts, by their items.</summary>
    public IReadOnlyDictionary<int, PetKind> Pets => _pets.Value;

    /// <summary>
    /// Whether an item can be worn at a level, by the rule of its client (fsF.a): pets, mounts and what grows by the hand of the staff
    /// go with any, and everything else, amulets and emblems too, has to be of that level or below.
    /// </summary>
    public bool Fits(Item kind, int level) => kind.Level <= level || kind.Properties.Contains(Item.GrowsByStaff) || Pets.ContainsKey(kind.Id);

    /// <summary>A family of items and those it belongs to.</summary>
    public IEnumerable<int> FamiliesOf(int type)
    {
        for (int left = 8; left > 0 && Types.GetValueOrDefault(type) is { } family; left--, type = family.Parent)
            yield return family.Id;
    }

    private static IReadOnlyDictionary<int, T> Keep<T>(string folder, TableId table, Func<RowReader, T> read, Func<T, int> id) =>
        GameTable.Open(folder, table).Rows(read, whole: true).ToDictionary(id);
}
