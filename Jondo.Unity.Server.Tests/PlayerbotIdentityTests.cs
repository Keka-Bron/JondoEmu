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
    [Fact]
    public void Managed_population_uses_player_like_unique_names_without_renaming_accounts()
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int id = 1; id <= 10_000; id++)
        {
            string name = PlayerbotIdentity.NameOf(id);
            Assert.True(Jondo.Unity.Server.Managers.CharacterNames.IsValid(name), name);
            Assert.DoesNotContain("bot", name, StringComparison.OrdinalIgnoreCase);
            Assert.True(seen.Add(name), name);
        }
        Assert.Equal(10_000, seen.Count);
        Assert.NotEqual(PlayerbotIdentity.NameOf(1), PlayerbotIdentity.NameOf(2));
        Assert.True(Jondo.Unity.Server.Managers.CharacterNames.IsValid(PlayerbotIdentity.Alternative(1)));
        for (int suffix = 0; suffix < 26; suffix++)
            Assert.True(Jondo.Unity.Server.Managers.CharacterNames.IsValid(PlayerbotIdentity.Alternative(1, suffix)));
    }
}
