using System.Collections.Frozen;
using System.Net;
using System.Net.Sockets;
using System.Threading.Channels;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// A simulated player's end of a socket to the server's own ports: it writes the client's messages and hands over, in
/// their order, those of the server's that such a player heeds. The rest is read and dropped without being parsed.
/// </summary>
internal sealed class Dofus2BotWire : IDisposable
{
    private static readonly FrozenSet<ushort> Heeded = new[]
    {
        // The way in.
        HelloConnectMessage.ProtocolId, IdentificationFailedMessage.ProtocolId, IdentificationFailedForBadVersionMessage.ProtocolId,
        IdentificationFailedBannedMessage.ProtocolId, ServersListMessage.ProtocolId, SelectedServerDataMessage.ProtocolId,
        SelectedServerRefusedMessage.ProtocolId, HelloGameMessage.ProtocolId, AuthenticationTicketAcceptedMessage.ProtocolId,
        AuthenticationTicketRefusedMessage.ProtocolId, CharactersListMessage.ProtocolId, CharacterSelectedForceMessage.ProtocolId,
        CharacterCreationResultMessage.ProtocolId, CharacterSelectedSuccessMessage.ProtocolId, CharacterSelectedErrorMessage.ProtocolId,
        // The world.
        GameContextCreateMessage.ProtocolId, CurrentMapMessage.ProtocolId, GameMapNoMovementMessage.ProtocolId, CharacterLevelUpMessage.ProtocolId,
        // What others ask of it.
        GameRolePlayPlayerFightFriendlyRequestedMessage.ProtocolId, GameRolePlayFightRequestCanceledMessage.ProtocolId,
        PartyInvitationMessage.ProtocolId, PartyInvitationDungeonMessage.ProtocolId, GuildInvitedMessage.ProtocolId,
        ExchangeRequestedTradeMessage.ProtocolId, ExchangeOkMultiCraftMessage.ProtocolId,
        // A fight.
        GameFightJoinMessage.ProtocolId, GameFightTurnStartMessage.ProtocolId, GameFightTurnResumeMessage.ProtocolId,
        GameFightTurnEndMessage.ProtocolId, GameFightTurnReadyRequestMessage.ProtocolId, GameActionFightNoSpellCastMessage.ProtocolId,
        GameFightEndMessage.ProtocolId,
    }.ToFrozenSet();

    private readonly TcpClient _tcp;
    private readonly int _port;
    private readonly NetworkStream _stream;
    private readonly Channel<NetworkMessage> _inbox =
        Channel.CreateUnbounded<NetworkMessage>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });

    private Dofus2BotWire(TcpClient tcp, int port)
    {
        (_tcp, _port, _stream) = (tcp, port, tcp.GetStream());
        _ = ReadAsync();
    }

    /// <summary>Its local port is known to the server before the connection comes in: it is one of these from its first line.</summary>
    public static async Task<Dofus2BotWire> DialAsync(string address, int port, CancellationToken stop)
    {
        var tcp = new TcpClient(new IPEndPoint(IPAddress.Loopback, 0)) { NoDelay = true };
        int local = ((IPEndPoint)tcp.Client.LocalEndPoint!).Port;
        Dofus2Bots.Expect(local);
        try
        {
            await tcp.ConnectAsync(IPAddress.Parse(address), port, stop);
            return new Dofus2BotWire(tcp, local);
        }
        catch
        {
            tcp.Dispose();
            Dofus2Bots.Forget(local);
            throw;
        }
    }

    public Task SendAsync(NetworkMessage message) => _stream.WriteAsync(MessageFraming.Pack(message)).AsTask();

    /// <summary>The next message it heeds, or null when none comes in that time.</summary>
    /// <exception cref="IOException">The server has hung up.</exception>
    public async Task<NetworkMessage?> NextAsync(TimeSpan patience, CancellationToken stop)
    {
        if (_inbox.Reader.TryRead(out var ready)) return ready;
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(stop);
        limit.CancelAfter(patience);
        try
        {
            if (await _inbox.Reader.WaitToReadAsync(limit.Token)) return _inbox.Reader.TryRead(out var message) ? message : null;
        }
        catch (OperationCanceledException) when (!stop.IsCancellationRequested) { return null; }
        throw new IOException("the server has hung up");
    }

    private async Task ReadAsync()
    {
        var buffer = new byte[8 * 1024];
        int filled = 0;
        var frames = new List<(ushort Id, byte[] Body)>();
        try
        {
            while (true)
            {
                if (filled == buffer.Length) Array.Resize(ref buffer, buffer.Length * 2);
                int read = await _stream.ReadAsync(buffer.AsMemory(filled));
                if (read == 0) break;
                filled += read;
                frames.Clear();
                int used = MessageFraming.Unpack(buffer.AsSpan(0, filled), frames);
                if (used > 0) Buffer.BlockCopy(buffer, used, buffer, 0, filled -= used);
                foreach (var (id, body) in frames)
                    if (Heeded.Contains(id) && MessageFraming.Read(id, body) is { } message) _inbox.Writer.TryWrite(message);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or SocketException) { /* It hung up, or the server did. */ }
        finally { _inbox.Writer.TryComplete(); }
    }

    public void Dispose()
    {
        _tcp.Dispose();
        // The system may give the port to anybody next.
        Dofus2Bots.Forget(_port);
    }
}
