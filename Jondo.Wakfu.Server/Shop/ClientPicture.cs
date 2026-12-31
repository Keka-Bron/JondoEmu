using System.Buffers.Binary;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>
/// A picture of the client's, 32 bits for each point. The shop draws those of its offers at 64 points and more, and the client only has the Ogrine at 28 and
/// the sign of its boosters at 42: stretched by it they are a blur, so they are enlarged here with their edges kept.
/// </summary>
internal sealed class ClientPicture(int width, int height, byte[] points)
{
    private const int Header = 18, Each = 4, TrueColour = 2, FromTheTop = 0x20, Alpha = 8;

    public int Width => width;
    public int Height => height;

    /// <summary>Blue, green, red and how solid it is.</summary>
    public ReadOnlySpan<byte> At(int x, int y) => points.AsSpan((y * width + x) * Each, Each);

    /// <summary>Null when it is written in some other way than the client's own.</summary>
    public static ClientPicture? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < Header || file[2] != TrueColour || file[16] != 8 * Each)
            return null;
        int width = BinaryPrimitives.ReadUInt16LittleEndian(file[12..]), height = BinaryPrimitives.ReadUInt16LittleEndian(file[14..]);
        ReadOnlySpan<byte> rows = file[(Header + file[0])..];
        if (rows.Length < width * height * Each)
            return null;
        var points = new byte[width * height * Each];
        for (int y = 0; y < height; y++)
            rows.Slice(((file[17] & FromTheTop) != 0 ? y : height - 1 - y) * width * Each, width * Each).CopyTo(points.AsSpan(y * width * Each));
        return new ClientPicture(width, height, points);
    }

    public byte[] Write()
    {
        var file = new byte[Header + points.Length];
        file[2] = TrueColour;
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(12), (ushort)width);
        BinaryPrimitives.WriteUInt16LittleEndian(file.AsSpan(14), (ushort)height);
        (file[16], file[17]) = (8 * Each, Alpha);
        for (int y = 0; y < height; y++)
            points.AsSpan(y * width * Each, width * Each).CopyTo(file.AsSpan(Header + (height - 1 - y) * width * Each));
        return file;
    }

    /// <summary>The round part of a sheet of pictures, by itself.</summary>
    public ClientPicture? Round(int left, int top, int side)
    {
        if (left + side > width || top + side > height)
            return null;
        var part = new byte[side * side * Each];
        double middle = (side - 1) / 2.0;
        for (int y = 0; y < side; y++)
            for (int x = 0; x < side; x++)
            {
                Span<byte> to = part.AsSpan((y * side + x) * Each, Each);
                At(left + x, top + y).CopyTo(to);
                to[3] = (byte)(to[3] * Math.Clamp(side / 2.0 - Math.Sqrt((x - middle) * (x - middle) + (y - middle) * (y - middle)), 0, 1));
            }

        return new ClientPicture(side, side, part);
    }

    /// <summary>One of only two tones, as the signs of the client are, so many times larger and in the middle of a square.</summary>
    /// <param name="tones">The dark one and the light one instead of its own, in red, green and blue.</param>
    public ClientPicture Sign(int times, (int Dark, int Light)? tones = null)
    {
        double[][] own = Tones();
        double[] apart = [.. own[1].Zip(own[0], (light, dark) => light - dark)];
        double size = Math.Max(1, apart.Sum(each => each * each));
        double[][] to = tones is { } other ? [Parts(other.Dark), Parts(other.Light)] : own;
        int side = Math.Max(width, height) * times, left = (side - width * times) / 2, top = (side - height * times) / 2;
        var large = new byte[side * side * Each];
        var between = new double[Each];
        for (int y = 0; y < height * times; y++)
            for (int x = 0; x < width * times; x++)
            {
                Between((x + 0.5) / times - 0.5, (y + 0.5) / times - 0.5, between);
                double solid = between[3];
                if (solid <= 0)
                    continue;
                double light = 0;
                for (int part = 0; part < 3; part++)
                    light += (between[part] / solid - own[0][part]) * apart[part];
                light = Sharp(light / size, times);
                Span<byte> point = large.AsSpan(((top + y) * side + left + x) * Each, Each);
                for (int part = 0; part < 3; part++)
                    point[part] = (byte)Math.Clamp(to[0][part] + (to[1][part] - to[0][part]) * light, 0, 255);
                point[3] = (byte)(255 * Sharp(solid, times));
            }

        return new ClientPicture(side, side, large);

        static double[] Parts(int colour) => [colour & 255, colour >> 8 & 255, colour >> 16 & 255];
    }

    /// <summary>What was one step between two points of the small one is again about one of the large one.</summary>
    private static double Sharp(double value, int times) => Math.Clamp((value - 0.5) * times * 0.8 + 0.5, 0, 1);

    /// <summary>Its dark tone and its light one: those a tenth from each end.</summary>
    private double[][] Tones()
    {
        List<(int Sum, int At)> solid = [.. Enumerable.Range(0, width * height).Where(at => points[at * Each + 3] > 200)
            .Select(at => (points[at * Each] + points[at * Each + 1] + points[at * Each + 2], at)).Order()];
        double[] Of(int at) => [points[at * Each], points[at * Each + 1], points[at * Each + 2]];
        return solid.Count == 0 ? [[0, 0, 0], [255, 255, 255]] : [Of(solid[solid.Count / 10].At), Of(solid[solid.Count * 9 / 10].At)];
    }

    /// <summary>What there is between its points (Catmull and Rom), with the colours by how solid each one is.</summary>
    private void Between(double x, double y, double[] into)
    {
        Array.Clear(into);
        int left = (int)Math.Floor(x), top = (int)Math.Floor(y);
        for (int row = top - 1; row <= top + 2; row++)
            for (int column = left - 1; column <= left + 2; column++)
            {
                if ((uint)row >= (uint)height || (uint)column >= (uint)width)
                    continue;
                double weight = Weight(x - column) * Weight(y - row);
                ReadOnlySpan<byte> point = At(column, row);
                double solid = point[3] / 255.0 * weight;
                for (int part = 0; part < 3; part++)
                    into[part] += point[part] * solid;
                into[3] += solid;
            }

        static double Weight(double away)
        {
            away = Math.Abs(away);
            return away < 1 ? (1.5 * away - 2.5) * away * away + 1 : away < 2 ? ((-0.5 * away + 2.5) * away - 4) * away + 2 : 0;
        }
    }
}
