using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The skins of worn hats, capes, backpacks, shields and weapons the measured table lacks (content/dofus2/item_skins.json).</summary>
public sealed class Dofus2ItemSkinsTests
{
    private const int Hat = 16, Cape = 17, Backpack = 81, Shield = 82;

    /// <summary>Bow, wand, staff, dagger, sword, hammer, shovel, axe, tool, pickaxe and scythe: the types the client's
    /// blow has a weapon in the hand for (AnimArme2 to 8 and 19 to 22).</summary>
    private static readonly int[] Weapons = { 2, 3, 4, 5, 6, 7, 8, 19, 20, 21, 22 };

    private static (int Item, int Skin, string? Source)[] Rows()
    {
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/item_skins.json")));
        return file.RootElement.GetProperty("skins").EnumerateArray()
            .Select(s => (s.GetProperty("item").GetInt32(), s.GetProperty("skin").GetInt32(), s.GetProperty("source").GetString()))
            .ToArray();
    }

    [Fact]
    public void EveryRowNamesOneItemItsSkinAndItsSource()
    {
        var rows = Rows();
        Assert.NotEmpty(rows);
        Assert.Equal(rows.Length, rows.Select(r => r.Item).Distinct().Count());
        Assert.All(rows, r =>
        {
            Assert.True(r.Skin > 0);
            Assert.Contains(r.Source, new[] { "table", "picture" });
            Assert.Equal(r.Skin, Dofus2ItemSkins.Of(r.Item));
        });
        Assert.Equal(0, Dofus2ItemSkins.Of(-1));
    }

    /// <summary>Needs the client's data: without it, it checks nothing.</summary>
    [Fact]
    public void TheClientDrawsEveryRowAndTheMeasuredSkinGoesFirst()
    {
        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Items.Open(client);

        // A skin the client does not have would come out as another one, or none. The measured one, where it can be
        // drawn, goes first, so a row for an item that already has it needs its "over".
        Assert.All(Rows(), r => Assert.Equal(r.Skin, Dofus2Items.SkinOf(r.Item)));
        Assert.All(Rows(), r => Assert.Contains(Dofus2Items.Template(r.Item)!.TypeId, Weapons.Concat(new[] { Hat, Cape, Backpack, Shield })));

        Assert.Equal(1661, Dofus2Items.SkinOf(13015)); // a hat no measure has
        Assert.Equal(44, Dofus2Items.SkinOf(9016)); // a shield
        Assert.Equal(5631, EquipmentSkins.SkinOf(7097)); // measured with a newer client, which this one cannot draw
        Assert.Equal(44, Dofus2Items.SkinOf(7097));
        Assert.Equal(1089, EquipmentSkins.SkinOf(6863));
        Assert.Equal(1089, Dofus2Items.SkinOf(6863));
        Assert.Equal(929, Dofus2Items.Template(10414)!.AppearanceId); // a hat with a weapon's skin in the client's data
        Assert.Equal(1230, Dofus2Items.SkinOf(10414));
        Assert.Equal(1334, Dofus2Items.SkinOf(11813));
        Assert.Equal(816, Dofus2Items.SkinOf(1351)); // a bow
        Assert.Equal(975, Dofus2Items.SkinOf(8540)); // a scythe
    }

    /// <summary>The measured skin of these is another item's in this client: their rows go before it.</summary>
    [Theory]
    [InlineData(8246, 283)]
    [InlineData(8247, 284)]
    [InlineData(8236, 170)]
    [InlineData(8233, 168)]
    public void ARowMarkedOverGoesBeforeTheMeasuredSkin(int item, int skin)
    {
        Assert.True(Dofus2ItemSkins.Over(item));
        Assert.Equal(skin, Dofus2ItemSkins.Of(item));
        Assert.NotEqual(skin, EquipmentSkins.SkinOf(item));
        Assert.True(EquipmentSkins.SkinOf(item) > 0);
        Assert.False(Dofus2ItemSkins.Over(7097));

        if (Dofus2Maps.FindClient() is not { } client) return;
        Dofus2Items.Open(client);
        Assert.Equal(skin, Dofus2Items.SkinOf(item));
    }
}
