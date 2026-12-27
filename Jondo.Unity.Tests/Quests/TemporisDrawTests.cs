using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisDrawTests
{
    [Theory]
    [InlineData(6988,7148,27058,27161)]
    [InlineData(6984,7149,27162,27163)]
    [InlineData(6982,7150,27164,27165)]
    [InlineData(6986,7151,27166,27167)]
    public void BrutalAppearanceIsReversibleAndSpecific(int normal, int skin, int enable, int restore)
    {
        Assert.Equal(restore, OsatopiaDeck.ReverseItem(enable));
        Assert.Equal(enable, OsatopiaDeck.ReverseItem(restore));
        Assert.Equal(normal, OsatopiaDeck.Appearance(normal, id=>id==enable));
        Assert.Equal(skin, OsatopiaDeck.Appearance(normal, id=>id==restore));
        Assert.Equal(6992, OsatopiaDeck.Appearance(6992, id=>id==restore));
    }

    [Fact]
    public void SeventhUsesFractionalWeightsIncludingTheLastTicket()
    {
        int[] weights = [17500,17500,17500,17500,15000,15000];
        int Pick(int roll) => OsatopiaSeason.DrawWeighted(Enumerable.Range(0,6).ToArray(),i=>weights[i],roll,weights.Sum());
        Assert.Equal(0, Pick(17499));
        Assert.Equal(1, Pick(17500));
        Assert.Equal(5, Pick(99999));
        Assert.Throws<ArgumentOutOfRangeException>(()=>Pick(100000));
    }

    [Theory]
    [InlineData(0, 0)]
    [InlineData(96, 0)]
    [InlineData(97, 1)]
    [InlineData(99, 1)]
    public void Kroma_boundary(int roll, int expected)
        => Assert.Equal(expected, OsatopiaSeason.Draw(new[] { 0, 1 }, x => x == 0 ? 97 : 3, roll));

    [Fact]
    public void Each_species_gets_exactly_its_allocated_rolls()
    {
        int[] weights = { 8, 18, 18, 18, 18, 10, 10 };
        var ids = Enumerable.Range(0, weights.Length).ToArray();
        int[] counts = new int[weights.Length];
        for (int roll = 0; roll < 100; roll++)
            counts[OsatopiaSeason.Draw(ids, i => weights[i], roll)]++;
        Assert.Equal(weights, counts);
    }

    [Fact]
    public void Reject_invalid_rolls_and_incomplete_tables()
    {
        int[] items = { 50 };
        Assert.Throws<ArgumentOutOfRangeException>(() => OsatopiaSeason.Draw(items, w => w, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => OsatopiaSeason.Draw(items, w => w, 100));
        Assert.Throws<InvalidDataException>(() => OsatopiaSeason.Draw(items, w => w, 50));
    }
}
