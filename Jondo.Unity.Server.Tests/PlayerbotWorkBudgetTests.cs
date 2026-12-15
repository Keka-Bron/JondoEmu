using System.Collections.Concurrent;
using Jondo.Unity.Server.Bots;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class PlayerbotWorkBudgetTests
{
    private sealed class Clock : TimeProvider
    {
        private long _ticks;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Interlocked.Read(ref _ticks);
        internal void Advance(TimeSpan by) => Interlocked.Add(ref _ticks, by.Ticks);
    }

    [Fact]
    public void Priorities_filling_first_do_not_allow_a_second_full_background_population()
    {
        using var budget = new PlayerbotWorkBudget(500, 32);
        var leases = Enumerable.Range(0, 48).Select(_ => budget.TryAcquire(true)).ToArray();
        Assert.All(leases, l => Assert.NotNull(l));
        Assert.Null(budget.TryAcquire(false));
        Assert.Null(budget.TryAcquire(true));
        Assert.Equal(48, budget.Busy);
        foreach (var lease in leases) lease!.Dispose();
        Assert.Equal(0, budget.Busy);
    }

    [Fact]
    public void Human_groups_have_reserved_slots_after_background_slots_are_used()
    {
        using var budget = new PlayerbotWorkBudget(500, 32);
        var background = Enumerable.Range(0, 32).Select(_ => budget.TryAcquire(false)).ToArray();
        Assert.All(background, l => Assert.NotNull(l));
        Assert.Null(budget.TryAcquire(false));
        var priority = Enumerable.Range(0, 16).Select(_ => budget.TryAcquire(true)).ToArray();
        Assert.All(priority, l => Assert.NotNull(l));
        Assert.Null(budget.TryAcquire(true));
        Assert.Equal(48, budget.Busy);
        foreach (var lease in background.Concat(priority)) lease!.Dispose();
    }

    [Fact]
    public void Ten_thousand_simultaneous_callers_cannot_exceed_the_same_global_limit()
    {
        using var budget = new PlayerbotWorkBudget(500, 32);
        var leases = new ConcurrentBag<IDisposable>();
        Parallel.For(0, 10_000, i =>
        {
            if (budget.TryAcquire(i % 2 == 0) is { } lease) leases.Add(lease);
        });
        Assert.Equal(48, leases.Count);
        Assert.Equal(48, budget.Busy);
        Parallel.ForEach(leases, lease => { lease.Dispose(); lease.Dispose(); });
        Assert.Equal(0, budget.Busy);
        Assert.Equal(0, budget.BackgroundBusy);
    }

    [Fact]
    public void Decision_rates_and_reserved_rates_are_independent_of_roster_size()
    {
        var clock = new Clock();
        using var budget = new PlayerbotWorkBudget(24, 32, clock);
        for (int i = 0; i < 24; i++) budget.TryAcquire(false)!.Dispose();
        Assert.Null(budget.TryAcquire(false));
        for (int i = 0; i < 12; i++) budget.TryAcquire(true)!.Dispose();
        Assert.Null(budget.TryAcquire(true));
        clock.Advance(TimeSpan.FromSeconds(0.5));
        for (int i = 0; i < 12; i++) budget.TryAcquire(false)!.Dispose();
        Assert.Null(budget.TryAcquire(false));
        for (int i = 0; i < 6; i++) budget.TryAcquire(true)!.Dispose();
        Assert.Null(budget.TryAcquire(true));
    }

    [Fact]
    public void Shrinking_settings_keeps_in_flight_work_but_does_not_admit_more()
    {
        using var budget = new PlayerbotWorkBudget(500, 32);
        var leases = Enumerable.Range(0, 40).Select(_ => budget.TryAcquire(true)!).ToArray();
        budget.Configure(500, 2);
        Assert.Null(budget.TryAcquire(true));
        foreach (var lease in leases.Take(31)) lease.Dispose();
        Assert.Equal(9, budget.Busy);
        using var last = budget.TryAcquire(true);
        Assert.NotNull(last);
        Assert.Null(budget.TryAcquire(false));
        foreach (var lease in leases) lease.Dispose();
    }

    [Fact]
    public void Closing_blocks_admission_while_old_leases_can_still_drain_safely()
    {
        var budget = new PlayerbotWorkBudget(24, 32);
        var lease = budget.TryAcquire(false)!;
        budget.Dispose();
        Assert.Null(budget.TryAcquire(true));
        Assert.Null(budget.TryAcquire(false));
        Parallel.For(0, 100, _ => lease.Dispose());
        Assert.Equal(0, budget.Busy);
        Assert.Equal(0, budget.BackgroundBusy);
    }
}
