namespace Jondo.Wakfu.Server;

/// <summary>What the server does by itself every so often.</summary>
internal static class Loops
{
    /// <summary>For the tests: what goes wrong stops the loop and is thrown when its owner is disposed of.</summary>
    internal static bool Strict { get; set; }

    /// <summary>Does something at each tick until it is stopped. What goes wrong once is told, and the next tick comes all the same.</summary>
    internal static async Task EachAsync(this PeriodicTimer timer, Func<Task> step, CancellationToken stop)
    {
        while (await timer.WaitForNextTickAsync(stop))
            try
            {
                await step();
            }
            catch (Exception e) when (!Strict && e is not OperationCanceledException)
            {
                Console.WriteLine($"[Wakfu] what is done every so often went wrong, and goes on: {e}");
            }
    }
}
