using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Xunit;
using Harvest = Jondo.Unity.Server.Managers.ScriptedElementHarvests;

namespace Jondo.Unity.Tests.Quests;

public sealed class ScriptedElementHarvestTests
{
    private static Harvest.Site Site(int element = 529508, Harvest.CooldownScope scope = Harvest.CooldownScope.World)
        => new(element == 529506 ? 224790021 : 224790532, element, 27748, 50, 300, scope);
    private const string Row = """{"map":224790532,"element":529508,"item":27748,"chancePercent":50,"regrowthSeconds":300,"scope":"world"}""";

    [Fact]
    public async Task One_world_reservation_survives_simultaneous_clicks()
    {
        var clock = DateTimeOffset.UtcNow;
        var state = new Harvest.HarvestState(() => clock);
        var attempts = await Task.WhenAll(Enumerable.Range(1, 64).Select(id => Task.Run(() => state.TryHold(Site(), id))));
        var held = Assert.Single(attempts.Where(x => x != null))!;
        Assert.Equal(ResourceState.Busy, state.StateOf(Site(), 999));
        Assert.True(state.Spend(held));
        Assert.False(state.Spend(held));
        Assert.Null(state.TryHold(Site(), 999));
    }

    [Fact]
    public void Three_native_elements_have_independent_regrowth()
    {
        var state = new Harvest.HarvestState(() => DateTimeOffset.UtcNow);
        var held = state.TryHold(Site(), 1)!;
        Assert.True(state.Spend(held));
        Assert.Equal(ResourceState.Depleted, state.StateOf(Site(), 2));
        Assert.Equal(ResourceState.Full, state.StateOf(Site(529509), 2));
        Assert.Equal(ResourceState.Full, state.StateOf(Site(529506), 2));
    }

    [Fact]
    public void Exactly_five_minutes_and_stale_timer_cannot_expire_next_harvest()
    {
        var clock = DateTimeOffset.Parse("2026-12-11T00:00:00Z");
        var state = new Harvest.HarvestState(() => clock);
        var old = state.TryHold(Site(), 1)!;
        Assert.True(state.Spend(old));
        clock = clock.AddMilliseconds(299999);
        Assert.Equal(ResourceState.Depleted, state.StateOf(Site(), 1));
        Assert.False(state.Expire(old));
        clock = clock.AddMilliseconds(1);
        Assert.Equal(ResourceState.Full, state.StateOf(Site(), 1));
        Assert.True(state.OwnsSpent(old)); // Snapshot cannot suppress timer's update.
        var current = state.TryHold(Site(), 2)!;
        Assert.True(state.Spend(current));
        Assert.False(state.Expire(old));
        state.Release(old);
        Assert.Equal(ResourceState.Depleted, state.StateOf(Site(), 2));
    }

    [Fact]
    public void Failed_start_releases_only_its_own_reservation()
    {
        var state = new Harvest.HarvestState(() => DateTimeOffset.UtcNow);
        var old = state.TryHold(Site(), 1)!;
        state.Release(old);
        var current = state.TryHold(Site(), 2)!;
        state.Release(old);
        Assert.False(state.Spend(old));
        Assert.Equal(ResourceState.Busy, state.StateOf(Site(), 2));
        Assert.True(state.Spend(current));
    }

    [Fact]
    public void Explicit_character_scope_keeps_other_players_independent_and_same_identity_spent()
    {
        var site = Site(scope: Harvest.CooldownScope.Character);
        var state = new Harvest.HarvestState(() => DateTimeOffset.UtcNow);
        var held = state.TryHold(site, 1)!;
        Assert.True(state.Spend(held));
        Assert.Null(state.TryHold(site, 1));
        Assert.NotNull(state.TryHold(site, 2));
    }

    [Theory]
    [InlineData("\"scope\":\"world\"", "\"scope\":\"inferred\"")]
    [InlineData("\"chancePercent\":50", "\"chancePercent\":-1")]
    [InlineData("\"chancePercent\":50", "\"chancePercent\":101")]
    [InlineData("\"regrowthSeconds\":300", "\"regrowthSeconds\":0")]
    [InlineData("\"regrowthSeconds\":300", "\"regrowthSeconds\":86401")]
    [InlineData("\"map\":224790532", "\"map\":0")]
    public void Malformed_parameters_are_rejected_without_an_implicit_cooldown_default(string before, string after)
        => Assert.Throws<FormatException>(() => Harvest.Parse("{\"sites\":[" + Row.Replace(before, after) + "]}"));

    [Fact]
    public void Duplicate_placement_cannot_have_two_independent_reservations()
        => Assert.Throws<FormatException>(() => Harvest.Parse("{\"sites\":[" + Row + "," + Row + "]}"));
}
