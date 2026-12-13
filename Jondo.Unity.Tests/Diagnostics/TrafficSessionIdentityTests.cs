using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Protocol;
using Jondo.Unity.Server.Diagnostics;
using Jondo.Unity.Server.Network;
using Xunit;

namespace Jondo.Unity.Tests.Diagnostics;

[CollectionDefinition("Traffic session diagnostics", DisableParallelization = true)]
public sealed class TrafficSessionDiagnosticsCollection;

[Collection("Traffic session diagnostics")]
public sealed class TrafficSessionIdentityTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task Outbound_identity_belongs_to_the_recipient_stream_not_the_ambient_actor()
    {
        await using var actor = await Pipe.Open(9_183_201, 9_183_211, register: true);
        await using var recipient = await Pipe.Open(9_183_202, 9_183_212, register: true);
        using var context = SessionContext.Push(actor.Session);
        string? recorded = null;
        byte[] frame = [7, 11, 13, 17];

        await NetworkMessage.WriteSerializedAsync(recipient.Server, frame, Timeout,
            recordTraffic: () => recorded = TrafficSessionIdentity.For(recipient.Server)).WaitAsync(Timeout);
        byte[] received = new byte[frame.Length];
        await recipient.Client.ReadExactlyAsync(received).AsTask().WaitAsync(Timeout);

        Assert.Equal(frame, received);
        Assert.Equal(Expected(recipient), recorded);
        Assert.DoesNotContain(actor.Session.Id.ToString("D"), recorded!);
        Assert.Same(actor.Session, SessionContext.Actual);
        Assert.Equal(Expected(actor), TrafficSessionIdentity.For(actor.Server));
    }

    [Fact]
    public async Task An_unregistered_socket_never_borrows_an_ambient_identity()
    {
        await using var actor = await Pipe.Open(9_183_203, 9_183_213, register: true);
        await using var anonymous = await Pipe.Open(9_183_204, 9_183_214, register: false);
        using var context = SessionContext.Push(actor.Session);

        string metadata = TrafficSessionIdentity.For(anonymous.Server);

        Assert.Equal($" [sid=- aid=0 cid=0 local={anonymous.Server.Socket.LocalEndPoint}" +
                     $" peer={anonymous.Server.Socket.RemoteEndPoint}]", metadata);
        Assert.DoesNotContain(actor.Session.Id.ToString("D"), metadata);
        Assert.DoesNotContain(anonymous.Session.Id.ToString("D"), metadata);
        using var memory = new MemoryStream();
        Assert.Equal("", TrafficSessionIdentity.For(memory));
    }

    [Fact]
    public async Task A_record_follows_its_completed_write_and_keeps_that_sockets_gate()
    {
        using var stream = new ControlledStream(pauseFirst: true);
        using var releaseRecord = new ManualResetEventSlim(false);
        var recordEntered = NewSignal();
        var records = new ConcurrentQueue<byte>();
        Task first = Task.Run(() => NetworkMessage.WriteSerializedAsync(stream, [1], Timeout,
            recordTraffic: () =>
            {
                records.Enqueue(1);
                recordEntered.TrySetResult(true);
                if (!releaseRecord.Wait(Timeout)) throw new TimeoutException("Diagnostic record was not released");
            }));
        Task? second = null;
        try
        {
            await stream.FirstWriteEntered.Task.WaitAsync(Timeout);
            Assert.Empty(stream.Frames);
            Assert.Empty(records); // No delivery record while the actual write is still blocked.

            stream.ReleaseFirst();
            await recordEntered.Task.WaitAsync(Timeout);
            Assert.Equal(new byte[] { 1 }, stream.Frames.Select(frame => frame[0]).ToArray());

            // With the first record held, a released socket gate would make this
            // synchronous memory write finish immediately. It must remain pending.
            second = NetworkMessage.WriteSerializedAsync(stream, [2], Timeout,
                recordTraffic: () => records.Enqueue(2));
            Assert.False(second.IsCompleted);
            Assert.Equal(1, stream.WritesStarted);
        }
        finally
        {
            stream.ReleaseFirst();
            releaseRecord.Set();
            await first.WaitAsync(Timeout);
            if (second != null) await second.WaitAsync(Timeout);
        }
        Assert.Equal(new byte[] { 1, 2 }, stream.Frames.Select(frame => frame[0]).ToArray());
        Assert.Equal(new byte[] { 1, 2 }, records.ToArray());
    }

    [Fact]
    public async Task A_blocked_socket_does_not_hold_another_clients_record()
    {
        using var blocked = new ControlledStream(pauseFirst: true);
        using var other = new ControlledStream();
        var records = new ConcurrentQueue<string>();
        Task first = NetworkMessage.WriteSerializedAsync(blocked, [1], Timeout,
            recordTraffic: () => records.Enqueue("blocked"));
        try
        {
            await blocked.FirstWriteEntered.Task.WaitAsync(Timeout);
            await NetworkMessage.WriteSerializedAsync(other, [2], Timeout,
                recordTraffic: () => records.Enqueue("other")).WaitAsync(Timeout);
            Assert.Equal(new[] { "other" }, records.ToArray());
            Assert.False(first.IsCompleted);
        }
        finally
        {
            blocked.ReleaseFirst();
            await first.WaitAsync(Timeout);
        }
        Assert.Equal(new[] { "other", "blocked" }, records.ToArray());
    }

    [Fact]
    public async Task Failed_and_already_dead_writes_emit_no_delivery_record()
    {
        using var broken = new ControlledStream(failWrites: true);
        int records = 0;
        await NetworkMessage.WriteSerializedAsync(broken, [1], Timeout,
            recordTraffic: () => records++).WaitAsync(Timeout);
        await NetworkMessage.WriteSerializedAsync(broken, [2], Timeout,
            recordTraffic: () => records++).WaitAsync(Timeout);

        Assert.Equal(0, records);
        Assert.Equal(1, broken.WritesStarted);
        Assert.Empty(broken.Frames);
    }

    [Fact]
    public async Task A_diagnostic_failure_does_not_alter_bytes_or_block_the_next_write()
    {
        using var stream = new ControlledStream();
        int secondRecords = 0;
        await NetworkMessage.WriteSerializedAsync(stream, [1, 3], Timeout,
            recordTraffic: () => throw new IOException("Isolated diagnostic sink unavailable")).WaitAsync(Timeout);
        await NetworkMessage.WriteSerializedAsync(stream, [2, 4], Timeout,
            recordTraffic: () => secondRecords++).WaitAsync(Timeout);

        byte[][] frames = stream.Frames.ToArray();
        Assert.Equal(2, frames.Length);
        Assert.Equal(new byte[] { 1, 3 }, frames[0]);
        Assert.Equal(new byte[] { 2, 4 }, frames[1]);
        Assert.Equal(1, secondRecords);
    }

    private static string Expected(Pipe pipe)
        => $" [sid={pipe.Session.Id:D} aid={pipe.Session.AccountId} cid={pipe.Session.CharacterId}" +
           $" local={pipe.Server.Socket.LocalEndPoint} peer={pipe.Server.Socket.RemoteEndPoint}]";

    private static TaskCompletionSource<bool> NewSignal()
        => new(TaskCreationOptions.RunContinuationsAsynchronously);

    private sealed class ControlledStream(bool pauseFirst = false, bool failWrites = false) : Stream
    {
        private readonly TaskCompletionSource<bool> _releaseFirst = NewSignal();
        private int _writes;
        internal TaskCompletionSource<bool> FirstWriteEntered { get; } = NewSignal();
        internal ConcurrentQueue<byte[]> Frames { get; } = new();
        internal int WritesStarted => Volatile.Read(ref _writes);
        internal void ReleaseFirst() => _releaseFirst.TrySetResult(true);

        public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer,
                                                   CancellationToken cancellationToken = default)
        {
            int number = Interlocked.Increment(ref _writes);
            if (pauseFirst && number == 1)
            {
                FirstWriteEntered.TrySetResult(true);
                await _releaseFirst.Task.WaitAsync(cancellationToken);
            }
            if (failWrites) throw new IOException("Isolated broken transport");
            Frames.Enqueue(buffer.ToArray());
        }

        public override bool CanRead => false;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        protected override void Dispose(bool disposing) { ReleaseFirst(); base.Dispose(disposing); }
    }

    private sealed class Pipe(TcpListener listener, TcpClient client, TcpClient server, bool registered) : IAsyncDisposable
    {
        internal NetworkStream Client { get; } = client.GetStream();
        internal NetworkStream Server { get; } = server.GetStream();
        internal GameSession Session { get; } = new(server.GetStream());

        internal static async Task<Pipe> Open(long account, long character, bool register)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            TcpClient? server = null;
            try
            {
                await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port).WaitAsync(Timeout);
                server = await listener.AcceptTcpClientAsync().WaitAsync(Timeout);
                var pipe = new Pipe(listener, client, server, register);
                pipe.Session.BindAccount(account, 1);
                pipe.Session.State.CharacterId = character;
                if (register) Assert.True(SessionRegistry.Register(pipe.Session));
                return pipe;
            }
            catch { server?.Dispose(); client.Dispose(); listener.Stop(); throw; }
        }

        public ValueTask DisposeAsync()
        {
            if (registered) SessionRegistry.Unregister(Session);
            client.Dispose();
            server.Dispose();
            listener.Stop();
            return ValueTask.CompletedTask;
        }
    }
}
