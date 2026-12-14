using System;
using System.Collections.Generic;
using Jondo.Unity.Server.Bots;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotIdentityTests
{
    [Fact]
    public void Ten_thousand_accounts_have_unique_valid_names_instead_of_wrapping_at_676()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int n = 1; n <= 10_000; n++)
        {
            string name = SimulatedPlayers.NameOf(n);
            Assert.Matches("^Jondobot-[A-Z][a-z]{1,3}$", name);
            Assert.True(names.Add(name), $"Collision at bot {n}: {name}");
        }
        Assert.Equal(10_000, names.Count);
    }

    [Theory]
    [InlineData(1, "Jondobot-Aa")]
    [InlineData(26, "Jondobot-Az")]
    [InlineData(27, "Jondobot-Ba")]
    [InlineData(200, "Jondobot-Hr")]
    [InlineData(676, "Jondobot-Zz")]
    [InlineData(677, "Jondobot-Baa")]
    public void Existing_population_names_remain_stable(int number, string expected)
        => Assert.Equal(expected, SimulatedPlayers.NameOf(number));
}
