using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Quests;

public sealed class TemporisDrawTests
{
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
