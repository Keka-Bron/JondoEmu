using System.Runtime.CompilerServices;
using Jondo.Wakfu.Server;

namespace Jondo.Wakfu.Tests;

/// <summary>One error in what the server does by itself does not leave the world still until it starts again.</summary>
public sealed class LoopTests
{
    [ModuleInitializer]
    internal static void Begin() => Loops.Strict = true;

    [Fact]
    public async Task A_step_that_fails_is_told_and_the_next_one_comes()
    {
        using var stop = new CancellationTokenSource();
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(5));
        int steps = 0;
        Task Step() => ++steps switch { 2 => throw new InvalidOperationException("once"), 4 => stop.CancelAsync(), _ => Task.CompletedTask };
        Loops.Strict = false;
        try
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => timer.EachAsync(Step, stop.Token));
        }
        finally
        {
            Loops.Strict = true;
        }

        Assert.Equal(4, steps);
        steps = 0;
        using var other = new CancellationTokenSource();
        await Assert.ThrowsAsync<InvalidOperationException>(() => timer.EachAsync(Step, other.Token));
    }
}
