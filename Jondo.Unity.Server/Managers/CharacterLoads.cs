using System.Collections.Concurrent;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// One at a time at a character's sheet: while the end of his fight is being settled for somebody who lost the
/// connection, his next session waits to read it. Read in between and saved later, it would undo what he won.
/// </summary>
internal static class CharacterLoads
{
    /// <summary>
    /// The longest anybody waits at a door. A settlement takes an instant; whoever still finds it shut is
    /// refused, and can try again, rather than left waiting for good.
    /// </summary>
    internal static TimeSpan Patience { get; set; } = TimeSpan.FromSeconds(10);

    private static readonly ConcurrentDictionary<long, SemaphoreSlim> _doors = new();

    private sealed class Hold(SemaphoreSlim door) : IDisposable
    {
        private SemaphoreSlim? _door = door;
        public void Dispose() => Interlocked.Exchange(ref _door, null)?.Release();
    }

    /// <summary>The character, until what comes back is disposed; null when somebody else kept him too long.</summary>
    internal static async Task<IDisposable?> HoldAsync(long characterId)
    {
        var door = _doors.GetOrAdd(characterId, _ => new SemaphoreSlim(1, 1));
        return await door.WaitAsync(Patience) ? new Hold(door) : null;
    }

    /// <summary>Loads the character once nobody else is at his sheet.</summary>
    /// <param name="wait">
    /// False for whoever holds a lock the settlement may want (the hero mode's, while it connects one): he is
    /// not loaded at all when somebody is at his sheet, which lasts an instant.
    /// </param>
    internal static bool Alone(long characterId, Func<bool> load, bool wait = true)
    {
        var door = _doors.GetOrAdd(characterId, _ => new SemaphoreSlim(1, 1));
        if (!door.Wait(wait ? Patience : TimeSpan.Zero))
        {
            Console.WriteLine($"[Characters] {characterId} is not loaded: the end of a fight of his is still being settled.");
            return false;
        }
        try { return load(); }
        finally { door.Release(); }
    }
}
