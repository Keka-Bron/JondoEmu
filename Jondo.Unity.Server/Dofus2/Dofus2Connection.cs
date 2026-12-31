using System.Net.Sockets;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// One TCP connection from a Dofus 2.x (Flash) client: reads 2.x frames, hands each message
/// to the frontend that owns the port and writes replies in order.
/// </summary>
internal sealed class Dofus2Connection
{
    private readonly TcpClient _client;
    private readonly NetworkStream _stream;
    private readonly SemaphoreSlim _writeGate = new(1, 1);
    private readonly string _tag;

    public Dofus2Connection(TcpClient client, string tag)
    {
        _client = client;
        _stream = client.GetStream();
        _tag = tag;
        Remote = client.Client.RemoteEndPoint?.ToString() ?? "?";
        LocalIp = (client.Client.LocalEndPoint as System.Net.IPEndPoint)?.Address.MapToIPv4().ToString() ?? "127.0.0.1";
        Simulated = Dofus2Bots.IsExpected(client.Client.RemoteEndPoint);
    }

    /// <summary>The other end is one of the players the server plays by itself: it is nobody's client, and nothing of it is logged.</summary>
    public bool Simulated { get; }

    /// <summary>The address the client reached us on; the game server is announced on the same one.</summary>
    public string LocalIp { get; }

    public string Remote { get; }
    public string RemoteIp => Remote.Contains(':') ? Remote[..Remote.LastIndexOf(':')] : Remote;

    /// <summary>Session state the frontends fill in as the client goes through login and game.</summary>
    public long AccountId { get; set; }
    public string AccountLogin { get; set; } = "";
    public string AccountNickname { get; set; } = "";

    /// <summary>The client's language, as it gives it with its ticket ("es", "en", "fr", "pt", "ru").</summary>
    public string Language { get; set; } = "es";
    public long CharacterId { get; set; }
    public Dofus2Player? Player { get; set; }
    /// <summary>The character the client was sent back in with, its fight not being over.</summary>
    public long ForcedCharacter { get; set; }
    public bool GiftsOffered { get; set; }
    public bool Closed { get; private set; }

    /// <summary>How many messages went out so far: tells whether handling a request answered it.</summary>
    public long Sent => Interlocked.Read(ref _sent);
    private long _sent;

    public async Task SendAsync(params NetworkMessage[] messages)
    {
        if (Closed) return;
        await _writeGate.WaitAsync();
        try
        {
            foreach (var message in messages)
            {
                var frame = MessageFraming.Pack(message);
                await _stream.WriteAsync(frame);
                Interlocked.Increment(ref _sent);
                if (!Simulated) Dofus2Log.Out(_tag, message, frame.Length);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException)
        {
            Close();
        }
        finally
        {
            _writeGate.Release();
        }
    }

    public void Close()
    {
        if (Closed) return;
        Closed = true;
        try { _client.Close(); } catch (Exception) { /* already gone */ }
    }

    /// <summary>Reads until the client leaves. Unknown or broken messages are logged and skipped.</summary>
    public async Task RunAsync(Func<Dofus2Connection, NetworkMessage, Task> handle, CancellationToken token)
    {
        var buffer = new byte[64 * 1024];
        int filled = 0;
        var frames = new List<(ushort Id, byte[] Body)>();
        try
        {
            while (!token.IsCancellationRequested && !Closed)
            {
                if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                int read = await _stream.ReadAsync(buffer.AsMemory(filled), token);
                if (read == 0) break;
                filled += read;
                frames.Clear();
                int used = MessageFraming.Unpack(buffer.AsSpan(0, filled), frames);
                if (used > 0)
                {
                    Buffer.BlockCopy(buffer, used, buffer, 0, filled - used);
                    filled -= used;
                }
                foreach (var (id, body) in frames)
                {
                    // Closed by what came before (another login of the account): its player has been saved and is gone.
                    if (Closed) break;
                    NetworkMessage? message;
                    try
                    {
                        message = MessageFraming.Read(id, body);
                    }
                    catch (Exception ex)
                    {
                        Dofus2Log.Warn(_tag, $"message {id} ({body.Length} bytes) did not parse: {ex.Message}");
                        continue;
                    }
                    if (message is null)
                    {
                        Dofus2Log.Warn(_tag, $"unknown message id {id} ({body.Length} bytes)");
                        continue;
                    }
                    if (!Simulated) Dofus2Log.In(_tag, message, body.Length);
                    try
                    {
                        await handle(this, message);
                    }
                    catch (Exception ex)
                    {
                        Dofus2Log.Warn(_tag, $"{message.GetType().Name} failed: {ex}");
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException or OperationCanceledException)
        {
            // the client went away
        }
        finally
        {
            Close();
        }
    }
}

/// <summary>Console trace of the 2.x traffic, one line per message.</summary>
internal static class Dofus2Log
{
    public static bool Verbose { get; set; } = true;

    public static void In(string tag, NetworkMessage message, int size)
    {
        if (Verbose) Console.WriteLine($"[2.x {tag}] <- {message.GetType().Name} ({size} B)");
    }

    public static void Out(string tag, NetworkMessage message, int size)
    {
        if (Verbose) Console.WriteLine($"[2.x {tag}] -> {message.GetType().Name} ({size} B)");
    }

    public static void Info(string tag, string text) => Console.WriteLine($"[2.x {tag}] {text}");

    /// <summary>Also receives every warning (tests print them).</summary>
    public static Action<string>? WarningSink { get; set; }

    public static void Warn(string tag, string text)
    {
        WarningSink?.Invoke($"[2.x {tag}] {text}");
        // The window hears nothing of the simulated players: what goes wrong with them is in their own journal.
        if (ConsoleLogBuffer.Quiet)
        {
            Dofus2Bots.Journal($"[{tag}] {text}");
            return;
        }
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"[2.x {tag}] {text}");
        Console.ResetColor();
    }
}

/// <summary>A TCP port served with the 2.x protocol.</summary>
internal sealed class Dofus2Listener(string tag, int port,
                                     Func<Dofus2Connection, Task> onConnect,
                                     Func<Dofus2Connection, NetworkMessage, Task> handle,
                                     Action<Dofus2Connection>? onClose = null)
{
    private TcpListener? _listener;
    private readonly CancellationTokenSource _cts = new();

    /// <summary>Throws, as <see cref="Start"/> would, when somebody else has the port.</summary>
    public void Probe()
    {
        if (_listener is not null) return;
        var probe = new TcpListener(Network.ServerBinding.TcpAddress, port);
        probe.Start();
        probe.Stop();
    }

    public void Start()
    {
        _listener = new TcpListener(Network.ServerBinding.TcpAddress, port);
        _listener.Start();
        Dofus2Log.Info(tag, $"listening on TCP port {port}");
        _ = Task.Run(async () =>
        {
            while (!_cts.IsCancellationRequested)
            {
                TcpClient client;
                try
                {
                    client = await _listener.AcceptTcpClientAsync(_cts.Token);
                }
                catch (Exception) when (_cts.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    Dofus2Log.Warn(tag, $"accept failed: {ex.Message}");
                    continue;
                }
                client.NoDelay = true;
                var connection = new Dofus2Connection(client, tag);
                _ = Task.Run(async () =>
                {
                    if (connection.Simulated) ConsoleLogBuffer.QuietFromHere();
                    try
                    {
                        await onConnect(connection);
                        await connection.RunAsync(handle, _cts.Token);
                    }
                    finally
                    {
                        onClose?.Invoke(connection);
                    }
                });
            }
        });
    }

    public void Stop()
    {
        _cts.Cancel();
        _listener?.Stop();
    }
}
