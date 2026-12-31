using System.Linq;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>What the transformations show and say. They need the client's data: without it they check nothing.</summary>
public sealed class Dofus2DisguiseTests
{
    private static bool Ready()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Items.Open(client);
        Dofus2Monsters.Open(client);
        return true;
    }

    [Fact]
    public void EveryDisguiseGivesABody()
    {
        if (!Ready()) return;
        Assert.NotEmpty(Dofus2Disguises.Items);
        foreach (int gid in Dofus2Disguises.Items)
        {
            Assert.NotNull(Dofus2Items.Template(gid));
            var look = Dofus2Disguises.LookOf(gid);
            Assert.True(look is { BonesId: > 0 }, $"item {gid} has no body");
            // The value of the item's own effect is no body.
            Assert.DoesNotContain(Dofus2Items.Template(gid)!.Lines, l => l.Id == 149 && l.Value == look!.BonesId);
        }
    }

    [Fact]
    public void AnItemWithNoKnownBodyLeavesTheCharacterAsItIs()
    {
        if (!Ready()) return;
        Assert.Null(Dofus2Disguises.LookOf(10681));
    }

    [Theory]
    [InlineData(101, "Transformation en irdillik", "Trinsfirmitiin in irdillik")]
    [InlineData(102, "Las zanahorias malditas", "Was zanahowias mawditas")]
    [InlineData(204, "Hola, {map,1,2} Ana!", "Mmmm, {map,1,2} Mmm!")]
    [InlineData(101, "Трансформация в белку", "Тринсфирмиции в билки")]
    [InlineData(102, "Проклятая морковь вредит", "Пвоклятая мовковь введит")]
    [InlineData(204, "Привет, {map,1,2} Аня!", "Мммммм, {map,1,2} Ммм!")]
    [InlineData(207, "Hola", "Hola")]
    public void TheWordsComeOutInTheTongueOfTheItem(int tongue, string said, string heard) =>
        Assert.Equal(heard, Dofus2Speech.In(tongue, said));
}
