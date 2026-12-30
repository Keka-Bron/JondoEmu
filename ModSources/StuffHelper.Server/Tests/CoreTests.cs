using StuffHelper.Core;
using Xunit;

namespace StuffHelper.Tests;

public class CraftPlanTests
{
    // 1 is made of 2x item 10 and 3x item 11; 10 of 4x item 11 and 1x item 12. 20 and 21 make each other.
    private static IReadOnlyList<Ingredient>? Recipe(int gid) => gid switch
    {
        1 => [new(10, 2), new(11, 3)],
        10 => [new(11, 4), new(12, 1)],
        20 => [new(21, 1)],
        21 => [new(20, 1)],
        _ => null,
    };

    private static Stock Own(params (Place Place, int Gid, int Quantity)[] units)
    {
        var stock = new Stock();
        foreach (var (place, gid, quantity) in units) stock.Add(place, gid, quantity);
        return stock;
    }

    private static CraftPlan Plan(Stock stock, bool sub, params int[] pieces) => new(pieces, Recipe!, stock, sub);

    private static (int, int, Place)[] Read(IEnumerable<CraftLine> lines) => lines.Select(l => (l.Gid, l.Quantity, l.Place)).ToArray();

    [Fact]
    public void AResourceIsTakenFromTheBagThenTheHavenBagThenTheBankAndTheRestIsMissing()
    {
        var plan = Plan(Own((Place.Bank, 11, 5), (Place.HavenBag, 10, 1), (Place.Bag, 11, 1), (Place.HavenBag, 11, 1)), false, 1);
        Assert.Equal([(10, 1, Place.HavenBag), (10, 1, Place.Missing), (11, 1, Place.Bag), (11, 1, Place.HavenBag), (11, 1, Place.Bank)],
            Read(plan.Together()));
    }

    [Fact]
    public void SubRecipesOnlyCraftTheIntermediateItemsThatAreShort()
    {
        var plan = Plan(Own((Place.Bank, 10, 1)), true, 1);
        Assert.Equal([(10, 1, Place.Bank), (11, 7, Place.Missing), (12, 1, Place.Missing)], Read(plan.Together()));
        Assert.Equal([(1, 1), (10, 1)], plan.Groups.Select(g => (g.Gid, g.Quantity)));
        Assert.Equal([(10, 1, Place.Bank), (10, 1, Place.ToCraft), (11, 3, Place.Missing)], Read(plan.Groups[0].Lines));
    }

    [Fact]
    public void TwoCraftsDoNotCountTheSameStockTwice()
    {
        var plan = Plan(Own((Place.Bag, 11, 4)), false, 1, 1);
        Assert.Equal([(10, 4, Place.Missing), (11, 4, Place.Bag), (11, 2, Place.Missing)], Read(plan.Together()));
    }

    [Fact]
    public void RecipesThatMakeEachOtherEnd()
        => Assert.Equal([(20, 1, Place.Missing)], Read(Plan(Own(), true, 20).Together()));

    [Fact]
    public void APieceWithoutRecipeIsSaidApart()
    {
        var plan = Plan(Own(), true, 99);
        Assert.Empty(plan.Groups);
        Assert.Equal([99], plan.WithoutRecipe);
    }

    [Fact]
    public void APieceIsWornBeforeStoredAndEachUnitServesOnce()
    {
        var stock = Own((Place.Bank, 1, 1), (Place.Worn, 1, 1));
        Assert.Equal([Place.Worn, Place.Bank, Place.Missing], new[] { stock.TakePiece(1), stock.TakePiece(1), stock.TakePiece(1) });
    }
}

public class DofusbookTests
{
    [Theory]
    [InlineData("17922892-sadi-terre-pvm-50", "17922892-sadi-terre-pvm-50")]
    [InlineData(" 17922892 ", "17922892")]
    [InlineData("https://www.dofusbook.net/desktop/fr/equipement/17922892-sadi-terre-pvm-50/objets", "17922892-sadi-terre-pvm-50")]
    [InlineData("www.dofusbook.net/desktop/fr/equipement/17922892-sadi-terre-pvm-50?x=1", "17922892-sadi-terre-pvm-50")]
    [InlineData("https://example.com/equipement/17922892-sadi/objets", null)]
    [InlineData("https://dofusbook.net.example.com/equipement/17922892-sadi", null)]
    [InlineData("https://www.dofusbook.net/desktop/fr/membre/464797-huz/equipements", null)]
    [InlineData("sadi-terre", null)]
    [InlineData("17922892-a b&c", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void ASetIsNamedByItsIdOrItsAddress(string? typed, string? id) => Assert.Equal(id, Dofusbook.StuffId(typed!));

    [Fact]
    public void AnIdLeadsToItsPageAndName()
    {
        string url = Dofusbook.StuffUrl("17922892-sadi-terre-pvm-50");
        Assert.Equal("https://www.dofusbook.net/desktop/fr/equipement/17922892-sadi-terre-pvm-50/objets", url);
        Assert.Equal("Sadi terre pvm 50", Dofusbook.NameOf(url));
        Assert.Equal("", Dofusbook.NameOf(null!));
    }

    [Fact]
    public void TheLevelsAreTwentyAroundTheCharacters()
    {
        Assert.Equal((1, 25), Dofusbook.LevelsAround(5));
        Assert.Equal((180, 200), Dofusbook.LevelsAround(200));
    }

    [Fact]
    public void ACopiedPageGivesTheNamesOfItsPictures()
    {
        const string html = "Version:0.9\r\nSourceURL:https://www.dofusbook.net/desktop/fr/equipement/1-a/objets\r\n" +
                            "<img class=\"x\" src=\"a.png\" alt=\"Amulette d&#39;Été\"><img alt='' src='b'><img alt=\"Pub\"><img src=\"c\" alt=\"Amulette d&#39;Été\">";
        Assert.Equal(["amulette d'ete"], Dofusbook.ItemNames(html, "Cape", ["amulette d'ete", "cape"]).Distinct());
        Assert.Equal("https://www.dofusbook.net/desktop/fr/equipement/1-a/objets", Dofusbook.SourceOf(html));
        Assert.Null(Dofusbook.SourceOf("SourceURL:file:///C:/x.html"));
    }

    [Fact]
    public void WithoutPicturesTheLinesOfTheTextAreTheNames()
        => Assert.Equal(["cape", "coeur"], Dofusbook.ItemNames("", "Cape\r\nNiveau 50\n Cœur \n", ["cape", "coeur"]));

    // What the browser copied from the page of a set, cut to the parts that matter.
    private const string Page = """
        Sorts
        Dofusbook
        SADIDA 200 PVM FEU ABORDABLE
        3903

        PdV
        155

        PP
        Amulette d'Otomaï
        Fiole d'Otomaï
        Anneau Tamie
        Bottes d'Otomaï

        Boosts actifs (0)
        Anneau Tamie
        Cape de Diondin
        Panoplie d'Otomaï
        Niveau 197
        Amulette d'Otomaï
        Amulette
        https://d-bk.net/fr/d/19ilZ


        Il y a 2 mois - 16669 vues
        """;

    private static readonly string[] Known = ["amulette d'otomai", "fiole d'otomai", "anneau tamie", "bottes d'otomai", "cape de diondin", "anneau", "publicite"];

    private static readonly string[] Set = ["amulette d'otomai", "fiole d'otomai", "anneau tamie", "bottes d'otomai", "anneau tamie", "cape de diondin", "amulette d'otomai"];

    [Theory]
    [InlineData("")]
    [InlineData("<img alt=\"Publicité\">")] // One picture that is an item does not hide the list.
    public void APageCopiedAsTextGivesItsItemsWithTheRingWornTwice(string html) => Assert.Equal(Set, Dofusbook.ItemNames(html, Page, Known));

    [Fact]
    public void APageIsReadWithoutItsTextOrItsLineBreaks()
    {
        Assert.Equal(["cape de diondin", "anneau tamie"], Dofusbook.ItemNames("<b>Cape de Diondin</b><i>x</i><b>Anneau&nbsp;Tamie</b>", "", Known));
        Assert.Equal(Set, Dofusbook.ItemNames("", Page.Replace("\r", "").Replace('\n', ' '), Known));
        Assert.Empty(Dofusbook.ItemNames(null!, null!, Known));
    }

    [Fact]
    public void APageGivesItsTitleAndItsShortLink()
    {
        Assert.Equal(("SADIDA 200 PVM FEU ABORDABLE", "https://d-bk.net/fr/d/19ilZ"), (Dofusbook.TitleIn(Page), Dofusbook.LinkIn(Page)));
        Assert.Equal(("", null), (Dofusbook.TitleIn("Cape"), Dofusbook.LinkIn("Cape")));
        Assert.Equal("https://d-bk.net/fr/d/19ilZ", Dofusbook.PageOf(" https://d-bk.net/fr/d/19ilZ "));
        Assert.Equal(Dofusbook.StuffUrl("1-a"), Dofusbook.PageOf("1-a"));
        Assert.Null(Dofusbook.PageOf(Page));
    }

    [Fact]
    public void NamesAreComparedWithoutAccentsOrCase()
        => Assert.Equal("epee d'ete coeur ocean noel", Dofusbook.Fold(" ÉPÉE  d’Été Cœur\u00A0Oce\u0301an NO\u200BËL "));
}

public class StuffTests
{
    [Fact]
    public void TheSecondRingGoesToTheOtherHandAndAThirdIsLeft()
    {
        var slots = new Dictionary<int, int>();
        Assert.Equal([33], StuffSlots.Arrange([(31, 3), (31, 3), (32, 3), (33, 3), (5, 13), (6, 999)], slots, _ => true));
        Assert.Equal(new Dictionary<int, int> { [2] = 31, [4] = 32, [9] = 5 }, slots);
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 1)]
    public void ARingNamedTwiceIsOnBothHandsOnlyWhenItCanBe(bool can, int rings)
    {
        var slots = new Dictionary<int, int>();
        Assert.Empty(StuffSlots.Arrange([(31, 3), (5, 13), (31, 3), (5, 13)], slots, _ => can));
        Assert.Equal(rings, slots.Values.Count(gid => gid == 31));
        Assert.Single(slots.Values, 5);
    }

    [Theory]
    [InlineData("Ctrl+F6", "Ctrl+F6")]
    [InlineData("alt+shift+k", "Alt+Shift+K")]
    [InlineData("Ctrl+1", "Ctrl+1")]
    [InlineData("F6", "F6")]
    [InlineData("K", "Ctrl+F6")]
    [InlineData("", "Ctrl+F6")]
    [InlineData("F99", "Ctrl+F6")]
    public void AnUnusableShortcutIsTheDefaultOne(string written, string read) => Assert.Equal(read, Shortcut.Parse(written).ToString());

    [Fact]
    public void ASetIsKeptPerCharacterAndABrokenFileIsNone()
    {
        string folder = Path.Combine(Path.GetTempPath(), "stuffhelper-" + Guid.NewGuid().ToString("N"));
        try
        {
            Assert.Null(SavedStuff.Load(folder, 1));
            new SavedStuff { Name = "Été", Url = Dofusbook.StuffUrl("1-a"), Slots = { [0] = 44 } }.Save(folder, 1);
            var read = SavedStuff.Load(folder, 1);
            Assert.Equal(("Été", Dofusbook.StuffUrl("1-a"), 44), (read!.Name, read.Url, read.Slots[0]));
            Assert.Null(SavedStuff.Load(folder, 2));
            File.WriteAllText(Path.Combine(folder, "2.json"), "{");
            Assert.Null(SavedStuff.Load(folder, 2));
            SavedStuff.Forget(folder, 1);
            Assert.Null(SavedStuff.Load(folder, 1));
        }
        finally { Directory.Delete(folder, true); }
    }
}

public class ItemSearchTests
{
    private static readonly WearableItem[] Items =
        [new(1, "coiffe du bouftou", 20), new(2, "grande coiffe", 60), new(3, "coiffe ancienne", 200), new(4, "coiffe du tofu", 50)];

    [Theory]
    [InlineData("", 60, new[] { 2, 4, 1, 3 })]
    [InlineData("Coiffé", 60, new[] { 4, 1, 3, 2 })]
    [InlineData("bouftou coiffe", 60, new[] { 1 })]
    [InlineData("cape", 60, new int[0])]
    public void ASlotsItemsAreFoundByTheWordsOfTheirName(string typed, int level, int[] found)
        => Assert.Equal(found, ItemSearch.Find(Items, typed, level).Select(item => item.Gid));
}

public class HuzounetTests
{
    [Fact]
    public void TheSearchIsWrittenAsTheSiteReadsIt()
    {
        Assert.Equal(Huzounet.Api + "?classes=sadida&tags=terre,air&level=200&budget=high",
            Huzounet.SearchUrl(10, 200, false, "high", ["terre", "air", "x&y"], 1));
        Assert.Equal(Huzounet.Api + "?classes=iop&level=60&page=2", Huzounet.SearchUrl(8, 60, false, "high", [], 2));
        Assert.Equal(Huzounet.Api + "?mode=pvp&level=200", Huzounet.SearchUrl(0, 200, true, "legendary", [], 1));
    }

    [Fact]
    public void OnlyTheSitesOwnLevelsAreAsked()
    {
        Assert.Equal([200, 199, 180], Huzounet.LevelsIn(180, 200, false));
        Assert.Equal([60, 40], Huzounet.LevelsIn(30, 70, false));
        Assert.Equal([20], Huzounet.LevelsIn(1, 5, false));
        Assert.Equal([120], Huzounet.LevelsIn(30, 70, true));
    }

    [Fact]
    public void AnAnswerGivesTheItemOfEachSlotAndSkipsTheEmptyOnes()
    {
        var (stuffs, more) = Huzounet.Read("""
            {"docs":[{"id":1,"name":"SADIDA 60 PVM FEU","link":"https://d-bk.net/fr/d/1JLaD","budget":null,"items":{
              "a2":{"name":"Anneau Lunaire","image_url":"https://api.dofusdb.fr/img/items/9338.png"},
              "d1":{"name":"Robuste majeur","image_url":null},"d4":{"name":null,"image_url":null},"d5":null,"zz":{"name":"X"}}},
              {"id":2,"name":"Vide","link":"https://example.com/x","items":{}}],"hasNextPage":true,"totalDocs":2}
            """);
        Assert.True(more);
        var stuff = Assert.Single(stuffs);
        Assert.Equal(("SADIDA 60 PVM FEU", "https://d-bk.net/fr/d/1JLaD"), (stuff.Name, stuff.Link));
        Assert.Equal([(4, "Anneau Lunaire", 9338), (9, "Robuste majeur", 0)], stuff.Items.Select(i => (i.Slot, i.Name, i.Icon)));
    }

    [Fact]
    public void EverySlotHasTheFamilyOfWhatItTakes()
        => Assert.All(Enumerable.Range(0, StuffSlots.Count), slot => Assert.True(StuffSlots.IsWorn(StuffSlots.FamilyOf(slot))));
}
