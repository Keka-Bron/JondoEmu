using System.IO.Compression;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Data;

/// <summary>A piece of 9 by 9 cells of the ground of the haven worlds (<c>contents/hm/hm.jar!/patches.lib</c>).</summary>
public sealed class HavenGround
{
    public const int Side = 9;

    /// <summary>The sorts of the client's own pieces that are no ground to build on, by the first four bits of their number: the sea around, and the bridge.</summary>
    private const int Shore = 1, Bridge = 2, SortBits = 12;

    private readonly byte[] _closed;
    private readonly short[] _altitudes;

    private HavenGround(byte[] closed, short[] altitudes) => (_closed, _altitudes) = (closed, altitudes);

    /// <summary>Nothing but sea.</summary>
    public static int Sea => NumberOf(Shore, 0);

    public static int NumberOf(int sort, int which) => sort << SortBits | which;

    /// <summary>Whether something may be put on it.</summary>
    public static bool IsLand(int number) => number >> SortBits is not (Shore or Bridge);

    /// <summary>The floor of one of its cells; null when nobody can stand there.</summary>
    public Ground? At(int x, int y)
    {
        int cell = y * Side + x;
        return _closed.Length > 0 && (_closed[cell >> 3] & (0x80 >> (cell & 7))) != 0 ? null : new Ground(_altitudes[cell], 0, false, 0, 0, 0);
    }

    public static IReadOnlyDictionary<int, HavenGround> All(string clientFolder)
    {
        string file = Path.Combine(clientFolder, "contents", "hm", "hm.jar");
        if (!File.Exists(file))
            return new Dictionary<int, HavenGround>();
        using ZipArchive archive = ZipFile.OpenRead(file);
        using Stream packed = archive.GetEntry("patches.lib")!.Open();
        using var bytes = new MemoryStream();
        packed.CopyTo(bytes);
        var reader = new BuildingShape.Reader(bytes.ToArray());
        return Enumerable.Range(0, reader.Int()).Select(_ => (Number: reader.Int(), Ground: Read(reader))).ToDictionary(each => each.Number, each => each.Ground);
    }

    /// <summary>What each kind of ground costs; the ones that are not here cannot be bought.</summary>
    public static IReadOnlyDictionary<int, int> Prices(string clientFolder) => GameTable.Open(clientFolder, TableId.HavenPatch).Rows(row =>
    {
        row.Int();
        (int Number, int Kamas) ground = (row.Int(), row.Int());
        row.Int();
        row.Int();
        return ground;
    }, whole: true).ToDictionary(ground => ground.Number, ground => ground.Kamas);

    private static HavenGround Read(BuildingShape.Reader reader)
    {
        byte[] closed = reader.Raw(reader.Byte());
        short[] altitudes = Values(reader);
        for (int others = 0; others < 3; others++)       // how it sounds, what it does and what it looks like
            Values(reader);
        SkipSquare(reader);
        reader.Skip(4 + 4 * 2);                          // its wind
        SkipLight(reader);
        for (int left = reader.UShort(); left > 0; left--)
        {
            reader.Skip(4 + 4 + 1 + 4 + 2 + 1);
            if (reader.Byte() != 0)
                reader.Skip(3);
        }

        return new HavenGround(closed, altitudes);
    }

    /// <summary>A number for each cell: the different ones there are, and which one each cell has.</summary>
    private static short[] Values(BuildingShape.Reader reader)
    {
        var all = new short[Side * Side];
        var values = new short[reader.Byte()];
        for (int at = 0; at < values.Length; at++)
            values[at] = reader.Short();
        if (values.Length < 2)
        {
            Array.Fill(all, values.Length == 0 ? short.MinValue : values[0]);
            return all;
        }

        byte[] which = reader.Raw(reader.Byte());
        int inAByte = values.Length switch { 2 => 8, <= 4 => 4, _ => 2 }, bits = 8 / inAByte;
        for (int cell = 0; cell < all.Length; cell++)
            all[cell] = values[which[cell / inAByte] >> cell % inAByte * bits & (1 << bits) - 1];
        return all;
    }

    /// <summary>What a square of any map has besides its floor; the pieces have nothing to use.</summary>
    private static void SkipSquare(BuildingShape.Reader reader)
    {
        reader.Skip(2 + 2);
        reader.Skip(reader.Byte() * (4 + 4 + 1 + 4 + 4));
        reader.Skip(reader.Byte() * (4 + 4));
        if (reader.Byte() is var moods and > 0)
        {
            reader.Skip(moods * 4);
            reader.Skip(reader.Byte());
        }

        if (reader.Byte() != 0)
            throw new InvalidDataException("a piece of ground with something to use");
        for (int left = reader.Byte(); left > 0; left--)
        {
            reader.Skip(4 + 4 + 4 + 2 + 1 + 1 + 1);
            for (int text = 0; text < 2; text++)
                while (reader.Byte() != 0)
                {
                }
        }
    }

    private static void SkipLight(BuildingShape.Reader reader)
    {
        reader.Skip(reader.UShort() * (1 + 3 * 4));
        reader.Skip(2);
        reader.Skip(reader.UShort() * 4);
    }
}
