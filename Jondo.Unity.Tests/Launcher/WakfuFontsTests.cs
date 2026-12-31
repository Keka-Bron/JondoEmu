using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using Jondo.Unity.Launcher.Setup;
using Xunit;

namespace Jondo.Unity.Tests.Launcher;

/// <summary>Wakfu's titles and names with the letters their font lacks, in every language, and what it could write as it was.</summary>
public sealed class WakfuFontsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("jondo-wakfu-fonts-").FullName;
    private readonly string _client, _own;

    public WakfuFontsTests()
    {
        (_client, _own) = (Path.Combine(_root, "Клиент Wakfu"), Path.Combine(_root, "Свой 1"));
        foreach (string folder in new[] { "lib", "jre/bin", "contents/i18n", "contents/gui_jar" }) Directory.CreateDirectory(Path.Combine(_client, folder));
        File.WriteAllText(WakfuClient.Java(_client), "");
        File.WriteAllText(Path.Combine(_client, "config.properties"), "branch=prod\n");
        File.WriteAllText(Path.Combine(_client, "classpath"), "-cp\nlib/one.jar;lib/wakfu-client.jar\n");
        using (var classes = ZipFile.Open(Path.Combine(_client, "lib", "wakfu-client.jar"), ZipArchiveMode.Create))
        {
            Write(classes, "aaa.class", [1, 2, 3]);
            Write(classes, "avJ.class", [9, .. WakfuFonts.Constant("AWT_FILE_FONT"), 7, .. WakfuFonts.Constant("\u0001\u0001.ttf"), 8]);
        }
        using var looks = ZipFile.Open(Path.Combine(_client, "contents", "gui_jar", "gui.jar"), ZipArchiveMode.Create);
        Write(looks, "theme/fonts/bagnard.ttf", Latin);
        Write(looks, "theme/fonts/fondamento.ttf", Latin);
        Write(looks, "theme/fonts/ibmplexsans.ttf", Cyrillic);
        Write(looks, "theme/fonts/ibmplexsansb.ttf", Cyrillic);
        Write(looks, "theme/images/other.tga", [1]);
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    private static void Write(ZipArchive jar, string name, byte[] bytes)
    {
        using var to = jar.CreateEntry(name).Open();
        to.Write(bytes);
    }

    private static byte[] Read(ZipArchive jar, string name)
    {
        using var from = jar.GetEntry(name)!.Open();
        using var all = new MemoryStream();
        from.CopyTo(all);
        return all.ToArray();
    }

    /// <summary>A font with «A», at 2048 to the em and with an instruction of its own.</summary>
    private static byte[] Latin => Drawn(2048, new() { ['A'] = 1 }, [[], Triangle(700, instructions: 2)], [(500, 0), (900, 50)]);

    /// <summary>One with «A», «и» and «й», which is an «и» and a mark, at half the size.</summary>
    private static byte[] Cyrillic => Drawn(1024, new() { ['A'] = 1, ['и'] = 2, ['й'] = 3 },
        [[], Triangle(100, 0), Triangle(300, 3), Pieces((2, 0, 0), (4, 40, 310)), Triangle(60, 0)], [(500, 0), (300, 1), (600, 25), (610, 25), (0, 5)]);

    [Fact]
    public void A_font_gets_the_letters_it_lacks_and_keeps_its_own()
    {
        FontWithMore.Font before = new(Latin), after = new(FontWithMore.Make(Latin, Cyrillic));
        Assert.Equal("Aий", string.Concat(after.Letters.Keys.Select(letter => (char)letter)));
        Assert.Equal(before.Letters['A'], after.Letters['A']);
        for (int glyph = 0; glyph < before.Glyphs; glyph++)
        {
            Assert.Equal(before.Drawing(glyph).ToArray(), after.Drawing(glyph).ToArray().Take(before.Drawing(glyph).Length));
            Assert.Equal(before.Width(glyph), after.Width(glyph));
        }
        // How high a line is.
        Assert.Equal(before.Table("hhea")[..34].ToArray(), after.Table("hhea")[..34].ToArray());
        Assert.Equal(before.UnitsPerEm, after.UnitsPerEm);

        // Twice as big, for its em is, and without instructions, that were for its own font.
        Assert.Equal((1200, 50), after.Width(after.Letters['и']));
        Assert.Equal([(0, 0), (600, 0), (0, 600)], Points(after.Drawing(after.Letters['и'])));
        var joined = after.Drawing(after.Letters['й']);
        Assert.Equal(-1, Signed(joined, 0));
        Assert.Equal(after.Letters['и'], Signed(joined, 12));
        Assert.Equal((80, 620), (Signed(joined, 22), Signed(joined, 24)));
        Assert.Equal([(0, 0), (120, 0), (0, 120)], Points(after.Drawing(Signed(joined, 20))));
    }

    [Fact]
    public void They_are_used_in_every_language_and_the_players_copy_is_not_touched()
    {
        string looks = Path.Combine(_client, "contents", "gui_jar", "gui.jar");
        byte[] before = File.ReadAllBytes(looks);
        var start = WakfuClient.StartInfo(_client, "10.0.0.5", "es", 1, "hash", _own);
        Assert.DoesNotContain("@classpath", start.ArgumentList);
        string classes = start.ArgumentList[start.ArgumentList.IndexOf("-cp") + 1], jar = classes[..classes.IndexOf(Path.PathSeparator)];
        Assert.EndsWith(Path.PathSeparator + "lib/one.jar;lib/wakfu-client.jar", classes);
        Assert.Equal(Assert.Single(Directory.GetFiles(_own, "fonts-*", SearchOption.AllDirectories)), jar);
        Assert.Equal(before, File.ReadAllBytes(looks));

        using var made = ZipFile.OpenRead(jar);
        // The class asks for a font of the client's by its whole address, inside our jar.
        string address = $"jar:{new Uri(jar).AbsoluteUri}!/";
        Assert.All(address, letter => Assert.True(char.IsAscii(letter) && letter != ' '));
        Assert.Equal([9, .. WakfuFonts.Constant("AWT_FILE_FONT"), 7, .. WakfuFonts.Constant(address + "\u0001\u0001.ttf"), 8], Read(made, "avJ.class"));
        const string theirs = "jar:file:./contents/gui_jar/gui.jar!/theme/fonts/";
        Assert.Contains('й', new FontWithMore.Font(Read(made, theirs + "bagnard.ttf")).Letters.Keys.Select(letter => (char)letter));
        Assert.Contains('й', new FontWithMore.Font(Read(made, theirs + "fondamento.ttf")).Letters.Keys.Select(letter => (char)letter));
        Assert.Equal(Cyrillic, Read(made, theirs + "ibmplexsans.ttf"));
        Assert.Equal(5, made.Entries.Count);
    }

    [Fact]
    public void They_are_made_once_and_again_for_another_client()
    {
        string first = WakfuFonts.For(_client, _own)!;
        DateTime written = File.GetLastWriteTimeUtc(first);
        Assert.Equal((first, written), (WakfuFonts.For(_client, _own), File.GetLastWriteTimeUtc(first)));
        File.SetLastWriteTimeUtc(Path.Combine(_client, "lib", "wakfu-client.jar"), DateTime.UtcNow.AddDays(-3));
        Assert.NotEqual(first, WakfuFonts.For(_client, _own));
        Assert.Single(Directory.GetFiles(_own));
    }

    [Fact]
    public void A_client_whose_fonts_are_of_another_kind_plays_as_it_comes()
    {
        string looks = Path.Combine(_client, "contents", "gui_jar", "gui.jar");
        File.Delete(looks);
        using (var jar = ZipFile.Open(looks, ZipArchiveMode.Create)) Write(jar, "theme/fonts/bagnard.ttf", [1, 2, 3]);
        Assert.Null(WakfuFonts.For(_client, _own));
        Assert.Empty(Directory.GetFiles(_own));
        Assert.Contains("@classpath", WakfuClient.StartInfo(_client, "10.0.0.5", "es", 1, "hash", _own).ArgumentList);
        File.Delete(looks);
        Assert.Null(WakfuFonts.For(_client, _own));
    }

    private static int Signed(ReadOnlySpan<byte> bytes, int at) => (short)(bytes[at] << 8 | bytes[at + 1]);

    /// <summary>The corners of a drawing whose steps are all written in two bytes.</summary>
    private static List<(int X, int Y)> Points(ReadOnlySpan<byte> drawing)
    {
        Assert.Equal(1, Signed(drawing, 0));
        Assert.Equal(0, Signed(drawing, 12));
        int count = Signed(drawing, 10) + 1, x = 0, y = 0;
        var points = new List<(int, int)>();
        for (int point = 0; point < count; point++)
            points.Add((x += Signed(drawing, 14 + count + 2 * point), y += Signed(drawing, 14 + 3 * count + 2 * point)));
        return points;
    }

    private static byte[] Shorts(params int[] values) => [.. values.SelectMany(value => new[] { (byte)(value >> 8), (byte)value })];

    /// <summary>Three corners, written the short way: steps of a byte where they fit, or none.</summary>
    private static byte[] Triangle(int size, int instructions)
    {
        byte[] head = [.. Shorts(1, 0, 0, size, size, 2, instructions), .. new byte[instructions]];
        return size < 256
            ? [.. head, 1 | 16 | 32, 1 | 2 | 16 | 32, 1 | 2 | 4 | 32, (byte)size, (byte)size, (byte)size]
            : [.. head, 1 | 16 | 32, 1 | 32, 1, .. Shorts(size, -size), .. Shorts(size)];
    }

    private static byte[] Pieces(params (int Glyph, int X, int Y)[] pieces)
        => [.. Shorts(-1, 0, 0, 300, 400), .. pieces.SelectMany((piece, at) => Shorts(1 | 2 | (at < pieces.Length - 1 ? 32 : 0), piece.Glyph, piece.X, piece.Y))];

    private static byte[] Drawn(int em, SortedDictionary<char, int> letters, byte[][] glyphs, (int Advance, int Left)[] widths)
    {
        var places = new List<int> { 0 };
        var shapes = new List<byte>();
        foreach (byte[] glyph in glyphs)
        {
            shapes.AddRange(glyph);
            if (shapes.Count % 2 != 0) shapes.Add(0);
            places.Add(shapes.Count / 2);
        }
        int runs = letters.Count + 1;
        byte[] list = [.. Shorts(4, 16 + 8 * runs, 0, 2 * runs, 0, 0, 0), .. letters.Keys.SelectMany(letter => Shorts(letter)), 255, 255, 0, 0,
            .. letters.Keys.SelectMany(letter => Shorts(letter)), 255, 255, .. letters.SelectMany(each => Shorts(each.Value - each.Key)), 0, 1, .. new byte[2 * runs]];
        byte[] head = new byte[54], across = new byte[36], most = new byte[32], names = new byte[32];
        Shorts(em).CopyTo(head, 18);
        Shorts(900, -200).CopyTo(across, 4);
        Shorts(widths.Length).CopyTo(across, 34);
        Shorts(glyphs.Length).CopyTo(most, 4);
        var tables = new SortedDictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["cmap"] = [.. Shorts(0, 1, 3, 1, 0, 12), .. list], ["glyf"] = [.. shapes], ["head"] = head, ["hhea"] = across, ["maxp"] = most, ["post"] = names,
            ["hmtx"] = [.. widths.SelectMany(width => Shorts(width.Advance, width.Left))], ["loca"] = [.. places.SelectMany(place => Shorts(place))],
        };
        List<byte> file = [0, 1, 0, 0, .. Shorts(tables.Count, 0, 0, 0)], bodies = [];
        foreach (var (name, bytes) in tables)
        {
            int at = 12 + 16 * tables.Count + bodies.Count;
            file.AddRange([.. Encoding.ASCII.GetBytes(name), 0, 0, 0, 0, .. Shorts(0, at, 0, bytes.Length)]);
            bodies.AddRange(bytes);
        }
        return [.. file, .. bodies];
    }
}
