using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The crusher against the rates players measured in 2011.</summary>
[Collection("Dofus2Estates")]
public class Dofus2CrusherTests
{
    // The weights are read at the server's start; run alone, nobody else would have read them.
    static Dofus2CrusherTests() => Jondo.Unity.Server.Managers.Forgemagic.Initialize();

    private const int Strength = 118, Vitality = 125, ActionPoint = 111, MovementPoint = 128, Range = 117;
    private const int Fo = 1519, PaFo = 1545, RaFo = 1551, Vi = 1523, PaVi = 1548, RaVi = 1554;

    private sealed class Loaded(double roll) : Random
    {
        public override double NextDouble() => roll;
    }

    private static Dictionary<int, int> Crush(int effect, int value, double roll) =>
        Dofus2Crusher.Crush(200, [(effect, value)], new Loaded(roll));

    [Theory]
    [InlineData(Strength, 9, PaFo)]
    [InlineData(Strength, 34, RaFo)]
    [InlineData(Vitality, 27, PaVi)]
    [InlineData(Vitality, 104, RaVi)]
    public void A_big_rune_is_certain_from_the_value_the_table_gives(int effect, int value, int rune)
    {
        if (!EstateSeat.OpenData()) return;
        Assert.Equal(1, Crush(effect, value, 0)[rune]);
        Assert.DoesNotContain(rune, Crush(effect, value - 1, 0).Keys);
    }

    [Fact]
    public void A_big_rune_comes_with_the_small_ones_that_make_its_lot()
    {
        if (!EstateSeat.OpenData()) return;
        var strength = Crush(Strength, 34, 0);
        Assert.Equal((4, 2, 1), (strength[Fo] - 1, strength[PaFo], strength[RaFo]));
        // The level 196 cape that once gave a thousand: 200 vitality are some 133 points.
        var vitality = Crush(Vitality, 200, 0.5);
        Assert.Equal((2, 4), (vitality[RaVi], vitality[PaVi]));
        Assert.InRange(vitality[Vi], 11, 12);
    }

    [Theory]
    [InlineData(27, Range, 8)]
    [InlineData(33, Range, 12)]
    [InlineData(53, MovementPoint, 14.93)]
    [InlineData(72, ActionPoint, 23.1)]
    [InlineData(200, ActionPoint, 66.66)]
    public void A_single_point_comes_back_as_often_as_measured(int level, int effect, double percent)
    {
        if (!EstateSeat.OpenData()) return;
        Assert.InRange(100 * Dofus2Crusher.RateOf(level, effect, 1), percent - 2, percent + 2);
    }

    [Fact]
    public void A_malus_and_the_damage_of_a_weapon_give_nothing()
    {
        if (!EstateSeat.OpenData()) return;
        const int lessStrength = 157, neutralDamage = 100;
        Assert.Empty(Dofus2Crusher.Crush(200, [(lessStrength, 50), (neutralDamage, 50), (Strength, 0)], new Loaded(0)));
    }
}
