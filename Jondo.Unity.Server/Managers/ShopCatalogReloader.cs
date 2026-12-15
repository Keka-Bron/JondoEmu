using System.Text.Json;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// Refreshes the server-owned catalogue without restarting the game server.
/// A candidate must pass all ShopCatalog validations and remain unchanged
/// during the read before the immutable snapshot is published.
/// An interrupted or invalid edit leaves the previous safe snapshot in service.
/// </summary>
internal sealed class ShopCatalogReloader
{
    private readonly string _path;
    private readonly long _pollMilliseconds;
    private readonly Func<long> _clock;
    private readonly object _gate = new();
    private ShopCatalog? _catalogue;
    private DateTime _lastWriteUtc;
    private long _lastLength = -1;
    private long _nextPoll;
    private string? _lastLoggedFailure;
    internal string? LastError { get; private set; }

    internal ShopCatalogReloader(string path, TimeSpan? poll = null, Func<long>? clock = null)
    {
        if (string.IsNullOrWhiteSpace(path)) throw new ArgumentException("Missing catalogue path.", nameof(path));
        _path = Path.GetFullPath(path);
        var delay = poll ?? TimeSpan.FromSeconds(5);
        if (delay < TimeSpan.Zero || delay > TimeSpan.FromHours(1))
            throw new ArgumentOutOfRangeException(nameof(poll));
        _pollMilliseconds = checked((long)delay.TotalMilliseconds);
        _clock = clock ?? (() => Environment.TickCount64);
    }

    internal ShopCatalog Current
    {
        get
        {
            long now = _clock();
            ShopCatalog? current = Volatile.Read(ref _catalogue);
            if (current is not null && now < Volatile.Read(ref _nextPoll))
                return current;
            lock (_gate)
            {
                now = _clock();
                current = _catalogue;
                if (current is not null && now < _nextPoll)
                    return current;
                Volatile.Write(ref _nextPoll, checked(now + _pollMilliseconds));
                try
                {
                    var file = new FileInfo(_path);
                    if (!file.Exists) throw new FileNotFoundException("Shop catalogue is missing.");
                    DateTime stamp = file.LastWriteTimeUtc;
                    long size = file.Length;
                    if (current is not null && stamp == _lastWriteUtc && size == _lastLength)
                        return current;
                    string json = File.ReadAllText(_path);
                    file.Refresh();
                    // Operators should write a temporary file then rename it.
                    // Even direct edits must never expose a half-written JSON document.
                    if (!file.Exists || stamp != file.LastWriteTimeUtc || size != file.Length)
                        throw new IOException("Shop catalogue changed during reading.");
                    ShopCatalog replacement = ShopCatalog.Parse(json);
                    _lastWriteUtc = stamp;
                    _lastLength = size;
                    LastError = null;
                    _lastLoggedFailure = null;
                    if (current is not null && replacement.Fingerprint == current.Fingerprint)
                        return current;
                    Volatile.Write(ref _catalogue, replacement);
                    return replacement;
                }
                catch (Exception ex) when (current is not null &&
                    ex is IOException or UnauthorizedAccessException or JsonException or InvalidDataException)
                {
                    // A broken deployment cannot make checkout use a partially
                    // validated catalogue, or take an otherwise running server down.
                    LastError = ex.GetType().Name;
                    if (_lastLoggedFailure != LastError)
                    {
                        Program.LogDebug("[Shop] Invalid catalogue update ignored (" + LastError +
                            "); previous verified snapshot retained.");
                        _lastLoggedFailure = LastError;
                    }
                    return current;
                }
            }
        }
    }
}
