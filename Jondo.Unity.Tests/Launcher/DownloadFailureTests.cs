using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher.Packs;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI;
using Xunit;

namespace Jondo.Unity.Tests.Launcher
{
    /// <summary>A client's download that cannot go on ends, tries again and says what it was; it never waits for ever.</summary>
    [Collection("download log")]
    public sealed class DownloadFailureTests : IDisposable
    {
        private const string Version = "3.6.10.11";
        private static readonly TimeSpan Patience = TimeSpan.FromMilliseconds(200);
        /// <summary>Far beyond what any of it takes: only a wait without end gets here.</summary>
        private static readonly TimeSpan Never = TimeSpan.FromSeconds(60);

        private readonly string _root = Path.Combine(Path.GetTempPath(), "jondo-download-" + Guid.NewGuid().ToString("N"));
        private readonly string _log = DownloadLog.File;

        public DownloadFailureTests()
        {
            Directory.CreateDirectory(_root);
            DownloadLog.File = Path.Combine(_root, "downloads.log");
        }

        public void Dispose()
        {
            DownloadLog.File = _log;
            try { Directory.Delete(_root, recursive: true); } catch { }
        }

        [Theory]
        [InlineData("")]
        [InlineData("HTTP/1.1 200 OK\r\nContent-Length: 100\r\n\r\nhalf")]
        public async Task A_server_that_takes_the_connection_and_goes_silent_is_given_up(string said)
        {
            using var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var open = new List<TcpClient>();
            var accepting = Task.Run(async () =>
            {
                var client = await listener.AcceptTcpClientAsync();
                lock (open) open.Add(client);
                await client.GetStream().WriteAsync(System.Text.Encoding.ASCII.GetBytes(said));
            });
            using var http = Http.Create(Patience);
            var error = await Assert.ThrowsAnyAsync<Exception>(
                () => http.GetByteArrayAsync($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/x").WaitAsync(Never));
            Assert.Equal(DownloadFault.NoAnswer, DownloadFailure.Of(error));
            Assert.True(DownloadFailure.IsTransient(error));
            await accepting;
            foreach (var client in open) client.Dispose();
        }

        [Fact]
        public async Task The_players_own_cancelling_is_not_a_failure()
        {
            using var http = new HttpClient(new PatientHttp(new Answers((_, _, cancel) => Forever(cancel))) { AnswerTimeout = Never });
            using var cancel = new CancellationTokenSource();
            var asking = http.GetAsync("http://jondo.test/x", cancel.Token);
            cancel.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => asking);
        }

        [Fact]
        public async Task An_address_that_leads_nowhere_does_not_keep_the_others_waiting()
        {
            var asked = new List<string>();
            string got = await PatientHttp.FirstAsync(new[] { "nowhere", "refused", "works" }, TimeSpan.FromMilliseconds(20), async (address, cancel) =>
            {
                lock (asked) asked.Add(address);
                if (address == "nowhere") await Task.Delay(Timeout.Infinite, cancel);
                if (address == "refused") throw new SocketException((int)SocketError.ConnectionRefused);
                return address;
            }, _ => { }, CancellationToken.None).WaitAsync(Never);
            Assert.Equal("works", got);
            Assert.Equal(new[] { "nowhere", "refused", "works" }, asked);

            var six = IPAddress.Parse("2001:db8::1");
            var four = IPAddress.Parse("192.0.2.1");
            var two = IPAddress.Parse("192.0.2.2");
            Assert.Equal(new[] { six, four, two }, PatientHttp.Alternate(new[] { six, four, two }));
            Assert.Equal(new[] { six, four, IPAddress.Parse("2001:db8::2") },
                         PatientHttp.Alternate(new[] { six, IPAddress.Parse("2001:db8::2"), four }));
        }

        [Fact]
        public async Task When_no_address_answers_the_first_error_is_told()
        {
            var error = await Assert.ThrowsAsync<SocketException>(() => PatientHttp.FirstAsync(new[] { 1, 2 }, TimeSpan.Zero,
                (n, _) => Task.FromException<int>(new SocketException((int)(n == 1 ? SocketError.NetworkUnreachable : SocketError.ConnectionRefused))),
                _ => { }, CancellationToken.None));
            Assert.Equal(SocketError.NetworkUnreachable, error.SocketErrorCode);
        }

        /// <summary>A cut index goes on from where it was, and a page of the network's own in its place is not taken for it.</summary>
        [Fact]
        public async Task The_index_of_a_client_is_asked_for_again_and_goes_on_from_the_cut()
        {
            byte[] whole = Index();
            var ranges = new List<long?>();
            var retries = new List<DownloadRetry>();
            var http = new HttpClient(new Answers((request, turn, _) =>
            {
                long from = request.Headers.Range?.Ranges.Single().From ?? 0;
                ranges.Add(request.Headers.Range == null ? null : from);
                return Task.FromResult(turn switch
                {
                    1 => Answer(HttpStatusCode.OK, "<html>welcome</html>"u8.ToArray(), 0),
                    2 => new HttpResponseMessage(HttpStatusCode.ServiceUnavailable),
                    3 => Cut(whole, whole.Length / 2),
                    _ => Answer(HttpStatusCode.PartialContent, whole[(int)from..], from),
                });
            }));
            var store = new ManifestStore(http, Path.Combine(_root, "cache")) { Backoff = _ => TimeSpan.Zero, Retrying = retries.Add };

            var manifest = await store.GetAsync(Version, new ProgressMeter(null), CancellationToken.None).WaitAsync(Never);

            Assert.NotEmpty(manifest.Fragments());
            Assert.Equal(new long?[] { null, null, null, whole.Length / 2 }, ranges);
            Assert.Equal(new[] { 1, 2, 3 }, retries.Select(r => r.Attempt));
            Assert.Equal(new[] { DownloadFault.Damaged, DownloadFault.Busy, DownloadFault.Connection }, retries.Select(r => DownloadFailure.Of(r.Why)));
            Assert.Equal(whole, await File.ReadAllBytesAsync(store.PathFor(Version)));
        }

        [Fact]
        public async Task Whether_a_version_is_served_is_asked_again_when_the_network_fails()
        {
            int turns = 0;
            var http = new HttpClient(new Answers((_, turn, _) => { turns = turn; return turn < 3 ? throw new HttpRequestException("cut") : Task.FromResult(Answer(HttpStatusCode.PartialContent, new byte[16], 0)); }));
            Assert.True(await ClientCdn.IsServedAsync(http, Version, ClientCdn.Windows, CancellationToken.None, null, _ => TimeSpan.Zero));
            Assert.Equal(3, turns);
        }

        public static IEnumerable<object[]> Faults() =>
        [
            [new HttpRequestException(HttpRequestError.ConnectionError, null, new SocketException((int)SocketError.HostNotFound)), DownloadFault.Dns],
            [new HttpRequestException(null, null, HttpStatusCode.ProxyAuthenticationRequired), DownloadFault.Proxy],
            [new HttpRequestException(HttpRequestError.SecureConnectionError), DownloadFault.Secure],
            [new PackException(PackError.DiskError, "x", new IOException("x", unchecked((int)0x80070070))), DownloadFault.DiskFull],
            [new UnauthorizedAccessException(), DownloadFault.Disk],
            [new PackException(PackError.DownloadFailed, "x", new HttpRequestException(null, null, HttpStatusCode.Forbidden)), DownloadFault.Refused],
            [new HttpRequestException(null, null, HttpStatusCode.BadGateway), DownloadFault.Busy],
            [new PackException(PackError.VerifyFailed, "x"), DownloadFault.Damaged],
            [new IOException("x", new TimeoutException()), DownloadFault.NoAnswer],
            [new HttpRequestException(HttpRequestError.ConnectionError, null, new SocketException((int)SocketError.ConnectionRefused)), DownloadFault.Connection],
        ];

        [Theory]
        [MemberData(nameof(Faults))]
        public async Task What_stops_a_download_is_told_in_every_language_and_written_without_personal_data(Exception why, object fault)
        {
            Assert.Equal(fault, DownloadFailure.Of(why));
            const string mine = @"C:\Users\Somebody\Dofus";
            var told = new HashSet<string>();
            foreach (var language in Enum.GetValues<Language>())
            {
                var error = await Assert.ThrowsAsync<SetupException>(() => DownloadFailure.ToldAsync<int>(language, Version, "windows",
                    CancellationToken.None, () => throw new IOException(mine, why)));
                Assert.Contains("downloads.log", error.Message);
                Assert.DoesNotContain(mine, error.Message);
                told.Add(error.Message);
            }
            Assert.Equal(Enum.GetValues<Language>().Length, told.Count);

            string[] lines = await File.ReadAllLinesAsync(DownloadLog.File);
            Assert.Equal(told.Count, lines.Length);
            Assert.All(lines, line =>
            {
                Assert.Contains($"client={Version} platform=windows host=cytrus.cdn.ankama.com", line);
                Assert.Contains($"fault={fault}", line);
                Assert.DoesNotContain("Somebody", line);
                Assert.DoesNotContain(Environment.UserName + "\\", line);
            });
        }

        private static async Task<HttpResponseMessage> Forever(CancellationToken cancel)
        {
            await Task.Delay(Timeout.Infinite, cancel);
            throw new InvalidOperationException();
        }

        private static HttpResponseMessage Answer(HttpStatusCode code, byte[] body, long from)
        {
            var answer = new HttpResponseMessage(code) { Content = new ByteArrayContent(body) };
            if (code == HttpStatusCode.PartialContent)
                answer.Content.Headers.ContentRange = new System.Net.Http.Headers.ContentRangeHeaderValue(from, from + body.Length - 1);
            return answer;
        }

        private static HttpResponseMessage Cut(byte[] whole, int at)
        {
            var answer = new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new MemoryStream(whole, 0, at)) };
            answer.Content.Headers.ContentLength = whole.Length;
            return answer;
        }

        private sealed class Answers(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> answer) : HttpMessageHandler
        {
            private int _turn;

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancel)
                => answer(request, Interlocked.Increment(ref _turn), cancel);
        }

        /// <summary>The smallest index: one part, «game», with nothing in it.</summary>
        private static byte[] Index()
        {
            int[] words = [12, 6 | 8 << 16, 4, 8, 4, 1, 4, 24, 4, 4];
            return words.SelectMany(BitConverter.GetBytes).Concat("game"u8.ToArray()).ToArray();
        }
    }
}
