using System.IO.Compression;
using Jondo.Wakfu.Server.Data;
using Xunit;

namespace Jondo.Wakfu.Tests;

/// <summary>What is told by its name in a language that the client does not bring: what the market and the bags look for and sort by, in a language that the client does not bring.</summary>
public sealed class ItemNamesTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("wakfu-names-").FullName;

    public ItemNamesTests()
    {
        Directory.CreateDirectory(Path.Combine(_root, "contents", "i18n"));
        using (var jar = ZipFile.Open(Path.Combine(_root, "contents", "i18n", "i18n_en.jar"), ZipArchiveMode.Create))
        using (var to = new StreamWriter(jar.CreateEntry("texts_en.properties").Open()))
            to.Write("content.15.1=Tofu Helmet\ncontent.15.2=Old Ring\ncontent.16.1=Warm\n");
        Directory.CreateDirectory(Path.Combine(_root, "content", "ru", "wakfu"));
        File.WriteAllText(Path.Combine(_root, "content", "ru", "wakfu", "items.tsv"), "content.15.1\tТофушлем Ёжика\ncontent.16.1\tТеплый\n");
    }

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public void Russian_is_ours_over_the_English_of_the_client()
    {
        var names = new ItemNames(_root, translations: Path.Combine(_root, "content"));
        Assert.Equal(13, ItemNames.NumberOf("ru"));
        Assert.Equal(("Тофушлем Ёжика", "Old Ring"), (names.Of(1, 13), names.Of(2, "ru")));
        // Without minding capitals nor accents.
        Assert.True(names.Matches(1, 13, "ЕЖИК", whole: false));
        Assert.False(names.Matches(1, 13, "tofu", whole: false));
        Assert.Equal("Tofu Helmet", names.Of(1, "en"));
        Assert.Equal("Tofu Helmet", names.Of(1, "de"));
    }

    [Fact]
    public void Without_our_texts_it_is_told_in_English() =>
        Assert.Equal("Tofu Helmet", new ItemNames(_root, translations: Path.Combine(_root, "nowhere")).Of(1, "ru"));

    /// <summary>The Russian of this repository.</summary>
    internal static string Ours
    {
        get
        {
            string folder = AppContext.BaseDirectory;
            while (!Directory.Exists(Path.Combine(folder, "content", "i18n")))
                folder = Path.GetDirectoryName(folder.TrimEnd(Path.DirectorySeparatorChar))!;
            return Path.Combine(folder, "content", "i18n");
        }
    }

    [Theory]
    [InlineData(ItemNames.Items)]
    [InlineData(ItemNames.Monsters)]
    [InlineData(ItemNames.Territories)]
    [InlineData(ItemNames.Teleporters)]
    [InlineData(ItemNames.Quests)]
    [InlineData(ItemNames.Challenges)]
    public void Each_sort_that_the_server_names_has_its_Russian(int sort)
    {
        if (MapTests.Client is not { } client)
            return;
        var names = new ItemNames(client, sort, Ours);
        int[] all = [.. Enumerable.Range(-3000, 45000).Where(id => names.Of(id, "en").Length > 3)];
        int ours = all.Count(id => names.Of(id, "ru").Any(letter => letter is >= 'А' and <= 'я'));
        Assert.True(all.Length > 0 && ours > all.Length * 9 / 10, $"{ours} of {all.Length}");
    }

    [Fact]
    public void The_Almanax_speaks_Russian()
    {
        if (MapTests.Client is not { } client)
            return;
        const string asked = "/json/Ankama/v5/Almanax/GetEvent?date=2026-12-31&lang=";
        string russian = new Server.World.AlmanaxPage(client, Ours).Read(asked + "ru")!, english = new Server.World.AlmanaxPage(client).Read(asked + "en")!;
        Assert.NotEqual(english, russian);
        Assert.Matches("[А-я]{4}", System.Text.RegularExpressions.Regex.Unescape(russian));
        Assert.Equal(english, new Server.World.AlmanaxPage(client).Read(asked + "ru"));
    }
}
