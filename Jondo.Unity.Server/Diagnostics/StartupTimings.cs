using System.Diagnostics;

namespace Jondo.Unity.Server;

/// <summary>Optional checkpoints for synchronous startup work. Only fixed labels and aggregate counts.</summary>
internal sealed class StartupTimings
{
    private static readonly bool Enabled = Environment.GetEnvironmentVariable("JONDO_STARTUP_TIMINGS") == "1";
    private readonly string _section;
    private long _allocated;
    private long _start;

    internal static StartupTimings? Begin(string section) => Enabled ? new(section) : null;

    private StartupTimings(string section)
    {
        _section = section;
        Reset();
    }

    private void Reset()
    {
        _allocated = GC.GetAllocatedBytesForCurrentThread();
        _start = Stopwatch.GetTimestamp();
    }

    // Each interval starts after the previous report. Nested sections are included in their parent.
    internal void Mark(string step, long? count = null)
    {
        var elapsed = Stopwatch.GetElapsedTime(_start);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - _allocated;
        Console.Error.WriteLine(FormattableString.Invariant(
            $"[StartupTiming] {_section}.{step} ms={elapsed.TotalMilliseconds:F3} allocated={bytes} count={count}"));
        Reset();
    }
}
