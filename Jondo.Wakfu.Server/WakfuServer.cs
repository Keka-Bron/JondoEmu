using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

public delegate Task WakfuHandler(WakfuConnection client, WireReader body);

/// <summary>Listens for Wakfu clients and hands each message to whoever answers it, by its name.</summary>
public sealed class WakfuServer : IAsyncDisposable
{
    private readonly ProtocolProfile _profile;
    private readonly TcpListener _listener;
    private readonly LoginKey _key = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly Dictionary<string, WakfuHandler> _handlers = [];
    private readonly Population _population = new();
    private readonly WalkHandler _walks;
    private readonly Action<string> _log;
    private Task _accepting = Task.CompletedTask;

    public WakfuServer(
        WakfuSettings settings, IWakfuAccounts accounts, IWakfuCharacters characters, Action<string> log,
        TimeProvider? clock = null)
    {
        _profile = ProtocolProfile.For(settings.ClientVersion);
        _log = log;
        _listener = new TcpListener(settings.Address, settings.Port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;

        settings = settings with { Port = Port };
        var world = new WorldEntry(characters, _population, log);
        world.AddTo(_handlers);
        _walks = new WalkHandler(characters, _population, log);
        _walks.AddTo(_handlers);
        new ChatHandler(_population, new StaffCommands(world, _walks, log)).AddTo(_handlers);
        var choice = new CharacterHandler(settings, characters, world, log);
        choice.AddTo(_handlers);
        new LoginHandler(
                settings, accounts, characters, choice, _key, new WorldTickets(clock ?? TimeProvider.System), log)
            .AddTo(_handlers);
    }

    public int Port { get; }

    /// <summary>Takes the ground of the worlds from a client's folder; before that every walk is believed.</summary>
    public void UseClient(string folder) => _walks.Maps = new WorldMaps(folder);

    public void Start() => _accepting = AcceptAsync();

    private async Task AcceptAsync()
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                TcpClient client = await _listener.AcceptTcpClientAsync(_stop.Token);
                client.NoDelay = true;
                _ = ServeAsync(client);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (SocketException e)
            {
                _log($"a connection could not be taken: {e.SocketErrorCode}");
            }
        }
    }

    private async Task ServeAsync(TcpClient socket)
    {
        using (socket)
        {
            var client = new WakfuConnection(socket, _profile);
            try
            {
                while (await client.ReadAsync(_stop.Token) is { } frame)
                    await AnswerAsync(client, frame);
            }
            catch (InvalidDataException)
            {
                // The client tries an encrypted link first and falls back to a plain one when it is hung up on.
            }
            catch (CryptographicException)
            {
                _log("a login was not locked with our key");
            }
            catch (Exception e) when (e is IOException or OperationCanceledException or ObjectDisposedException)
            {
            }
            catch (Exception e)
            {
                _log($"connection dropped: {e}");
            }
            finally
            {
                await _population.LeaveAsync(client);
            }
        }
    }

    private async Task AnswerAsync(WakfuConnection client, Frame frame)
    {
        string? name = _profile.NameOf(frame.Opcode);
        if (name is null || !_handlers.TryGetValue(name, out WakfuHandler? handler))
        {
            _log($"nobody answers {name ?? "message"} {frame.Opcode} ({frame.Body.Length} bytes)");
            return;
        }

        await handler(client, new WireReader(frame.Body));
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        _listener.Stop();
        await _accepting;
        _key.Dispose();
        _stop.Dispose();
    }
}
