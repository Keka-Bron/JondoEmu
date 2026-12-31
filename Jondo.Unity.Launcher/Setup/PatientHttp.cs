using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>
    /// What keeps a download from waiting for ever: a request whose answer does not begin in time, or whose
    /// body stops arriving, ends in an error that can be tried again and told.
    /// </summary>
    /// <remarks>
    /// HttpClient has no such limits when its whole-request timeout is off, as it must be for files of hundreds of
    /// megabytes: a proxy, a firewall or an antivirus that takes the connection and says nothing left the launcher
    /// at 0 % with nothing to read, while the rest of the setup, from other hosts, went fast.
    /// </remarks>
    internal sealed class PatientHttp : DelegatingHandler
    {
        public PatientHttp(HttpMessageHandler inner) : base(inner) { }

        /// <summary>From the request to the first line of its answer, the connection included.</summary>
        public TimeSpan AnswerTimeout { get; init; } = TimeSpan.FromSeconds(45);

        /// <summary>Without a single byte of the body.</summary>
        public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(45);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            limit.CancelAfter(AnswerTimeout);
            HttpResponseMessage answer;
            try
            {
                answer = await base.SendAsync(request, limit.Token);
            }
            catch (OperationCanceledException ex) when (!cancel.IsCancellationRequested)
            {
                throw new HttpRequestException(HttpRequestError.ConnectionError, $"{request.RequestUri?.Host} did not answer",
                                               ex.InnerException as TimeoutException ?? new TimeoutException());
            }
            answer.Content = new PatientContent(answer.Content, StallTimeout);
            return answer;
        }

        /// <summary>
        /// Connects to whichever of a host's addresses answers first, starting another one each half second. One after
        /// the other, as a socket does it alone, a computer with an IPv6 address that leads nowhere spends
        /// the whole time allowed on it and never gets to the IPv4 one that works.
        /// </summary>
        public static async ValueTask<Stream> ConnectAsync(SocketsHttpConnectionContext context, CancellationToken cancel)
        {
            var addresses = await Dns.GetHostAddressesAsync(context.DnsEndPoint.Host, cancel);
            var socket = await FirstAsync(Alternate(addresses), TimeSpan.FromMilliseconds(500),
                (address, token) => OpenAsync(address, context.DnsEndPoint.Port, token), s => s.Dispose(), cancel);
            return new NetworkStream(socket, ownsSocket: true);
        }

        /// <summary>The addresses by turns of their family, the system's first choice first.</summary>
        internal static IReadOnlyList<IPAddress> Alternate(IReadOnlyList<IPAddress> addresses)
            => addresses.GroupBy(a => a.AddressFamily)
                        .SelectMany(family => family.Select((address, turn) => (address, turn)))
                        .OrderBy(a => a.turn).Select(a => a.address).ToList();

        private static async Task<Socket> OpenAsync(IPAddress address, int port, CancellationToken cancel)
        {
            var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            try
            {
                await socket.ConnectAsync(new IPEndPoint(address, port), cancel);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        /// <summary>The first of <paramref name="candidates"/> that opens; when none does, the first one's error.</summary>
        internal static async Task<T> FirstAsync<TCandidate, T>(IReadOnlyList<TCandidate> candidates, TimeSpan stagger,
            Func<TCandidate, CancellationToken, Task<T>> open, Action<T> discard, CancellationToken cancel)
        {
            if (candidates.Count == 0) throw new SocketException((int)SocketError.HostNotFound);
            using var rest = CancellationTokenSource.CreateLinkedTokenSource(cancel);
            var running = new List<Task<T>>();
            Exception? first = null;
            int next = 0;
            try
            {
                while (true)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (next < candidates.Count) running.Add(open(candidates[next++], rest.Token));
                    var any = Task.WhenAny(running);
                    if (next < candidates.Count) await Task.WhenAny(any, Task.Delay(stagger, cancel));
                    else await any;
                    foreach (var done in running.Where(t => t.IsCompleted).ToList())
                    {
                        running.Remove(done);
                        if (done.IsCompletedSuccessfully) return done.Result;
                        first ??= done.Exception?.InnerException ?? new OperationCanceledException(cancel);
                    }
                    if (running.Count == 0 && next == candidates.Count)
                    {
                        cancel.ThrowIfCancellationRequested();
                        System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(first!);
                    }
                }
            }
            finally
            {
                rest.Cancel();
                foreach (var late in running)
                    _ = late.ContinueWith(t => { if (t.IsCompletedSuccessfully) discard(t.Result); else _ = t.Exception; }, TaskScheduler.Default);
            }
        }

        /// <summary>A body that fails, instead of waiting, when nothing of it arrives.</summary>
        private sealed class PatientContent : HttpContent
        {
            private readonly HttpContent _inner;
            private readonly TimeSpan _limit;

            public PatientContent(HttpContent inner, TimeSpan limit)
            {
                _inner = inner;
                _limit = limit;
                foreach (var header in inner.Headers) Headers.TryAddWithoutValidation(header.Key, header.Value);
            }

            protected override async Task<Stream> CreateContentReadStreamAsync()
                => new PatientStream(await _inner.ReadAsStreamAsync(), _limit);

            protected override async Task<Stream> CreateContentReadStreamAsync(CancellationToken cancel)
                => new PatientStream(await _inner.ReadAsStreamAsync(cancel), _limit);

            protected override Task SerializeToStreamAsync(Stream stream, TransportContext? context)
                => SerializeToStreamAsync(stream, context, CancellationToken.None);

            protected override async Task SerializeToStreamAsync(Stream stream, TransportContext? context, CancellationToken cancel)
            {
                await using var source = new PatientStream(await _inner.ReadAsStreamAsync(cancel), _limit);
                await source.CopyToAsync(stream, cancel);
            }

            protected override bool TryComputeLength(out long length)
            {
                length = _inner.Headers.ContentLength ?? 0;
                return _inner.Headers.ContentLength != null;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing) _inner.Dispose();
                base.Dispose(disposing);
            }
        }

        private sealed class PatientStream : Stream
        {
            private readonly Stream _inner;
            private readonly TimeSpan _limit;

            public PatientStream(Stream inner, TimeSpan limit) => (_inner, _limit) = (inner, limit);

            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancel = default)
            {
                using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                limit.CancelAfter(_limit);
                try
                {
                    return await _inner.ReadAsync(buffer, limit.Token);
                }
                catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
                {
                    throw new IOException("the transfer stalled", new TimeoutException());
                }
            }

            public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancel)
                => ReadAsync(buffer.AsMemory(offset, count), cancel).AsTask();

            public override int Read(byte[] buffer, int offset, int count) => ReadAsync(buffer, offset, count, default).GetAwaiter().GetResult();

            public override bool CanRead => true;
            public override bool CanSeek => false;
            public override bool CanWrite => false;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

            protected override void Dispose(bool disposing)
            {
                if (disposing) _inner.Dispose();
                base.Dispose(disposing);
            }
        }
    }
}
