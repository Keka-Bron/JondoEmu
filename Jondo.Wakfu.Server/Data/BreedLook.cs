namespace Jondo.Wakfu.Server.Data;

/// <summary>What the creation screen offers for one sex of a breed.</summary>
/// <param name="Heads">How many heads there are to choose from.</param>
/// <param name="Clothes">For each of its clothes, the colour that each part of the body comes with.</param>
public sealed record BreedLook(int Breed, byte Sex, int Heads, IReadOnlyList<IReadOnlyDictionary<int, int>> Clothes)
{
    /// <summary>The parts of a body, by the client's numbers.</summary>
    public const int Skin = 1, Hair = 2, Pupils = 8, FirstCostume = 10, LastCostume = 15;

    /// <summary>The parts in the order in which a look packs their colours; its first field is the first of them.</summary>
    private static readonly int[] Packed = [Skin, Hair, Pupils, .. Enumerable.Range(FirstCostume, LastCostume - FirstCostume + 1)];

    private const int ClothesField = 10, HeadField = 11, SexField = 12;

    /// <summary>Packs a look as the client does when it makes a character.</summary>
    public byte[] Pack(int clothes, int head, Func<int, int> colourOf)
    {
        var look = new Protocol.Wire.ProtoWriter();
        foreach (var (at, part) in Packed.Index())
            look.Number(at + 1, colourOf(part));
        return look.Number(ClothesField, clothes).Number(HeadField, head).Number(SexField, Sex).ToArray();
    }

    /// <summary>Every breed that can be played, once for each sex.</summary>
    public static IReadOnlyList<BreedLook> All(string clientFolder) =>
        [.. GameTable.Open(clientFolder, TableId.BreedColours).Rows(Read, whole: true).SelectMany(both => both)];

    private static BreedLook[] Read(RowReader row)
    {
        int breed = row.Int();
        (int Part, int Colour, int Clothes)[] ReadColours() => row.Many(() =>
        {
            int part = row.Int();
            row.Byte();                                  // whether it can be changed
            return (part, Colour(row.Float(), row.Float(), row.Float(), row.Float()), (int)row.Short());
        });
        var colours = new[] { ReadColours(), ReadColours() };
        var counts = new[] { (Heads: row.Byte(), Clothes: row.Byte()), (Heads: row.Byte(), Clothes: row.Byte()) };
        row.Many(() => (row.Short(), row.Byte()));       // whose drawing each of the clothes takes
        row.Many(() => (row.Short(), row.Byte()));
        return [.. counts.Index().Select(sex => new BreedLook(breed, (byte)sex.Index, sex.Item.Heads,
            [.. Enumerable.Range(0, sex.Item.Clothes).Select(clothes => colours[sex.Index].Where(each => each.Clothes == clothes).DistinctBy(each => each.Part).ToDictionary(each => each.Part, each => each.Colour))]))];
    }

    private static int Colour(float red, float green, float blue, float alpha)
    {
        static int Of(float part) => (int)(Math.Clamp(part, 0, 1) * 255);
        return Of(alpha) << 24 | Of(blue) << 16 | Of(green) << 8 | Of(red);
    }
}
