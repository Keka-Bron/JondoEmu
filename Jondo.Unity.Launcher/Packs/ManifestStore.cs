using System;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Cytrus;

namespace Jondo.Unity.Launcher.Packs
{
    /// <summary>
    /// The Cytrus manifest of one client version, fetched from Ankama's CDN and kept on disk.
    /// </summary>
    /// <remarks>
    /// The cache is <c>%LOCALAPPDATA%\Jondo\cytrus\6.0_&lt;version&gt;.manifest</c>: keyed by the
    /// version, so a client that moves to another version never reads the old one. When a new
    /// version's manifest arrives, the others are deleted; they are about 50 MB each.
    ///
    /// There is no fallback to another version. If the CDN does not serve the manifest for the
    /// client's version, the operation stops and says so.
    /// </remarks>
    internal sealed class ManifestStore
    {
        public const string Game = "dofus";
        private readonly string _platform;

        private readonly HttpClient _http;
        private readonly string _folder;

        public ManifestStore(HttpClient http, string folder, string platform = "windows")
        {
            _http = http;
            _folder = folder;
            _platform = platform;
        }

        public static string DefaultFolder { get; } = Path.Combine(
            UserDirectories.Data, "Jondo", "cytrus");

        /// <summary>How long a transfer may go without a single byte before it is abandoned.</summary>
        public TimeSpan StallTimeout { get; init; } = TimeSpan.FromSeconds(30);

        public int Attempts { get; init; } = 4;

        public Func<int, TimeSpan> Backoff { get; init; } = attempt => TimeSpan.FromSeconds(1 << attempt);

        /// <summary>Told before each new try.</summary>
        public Action<Setup.DownloadRetry>? Retrying { get; init; }

        /// <summary>The CDN's name for a client version: 3.6.10.11 is <c>6.0_3.6.10.11</c>.</summary>
        public static string ReleaseName(string version) => CytrusCdn.ReleasePrefix + (SourceOf(version).Build ?? version);

        /// <summary>Where the CDN keeps that client; Dofus for a number of no version offered.</summary>
        public static CdnSource SourceOf(string version) => GameVersion.ByClient(version)?.Cdn ?? GameVersion.Stable.Cdn;

        public static string UrlFor(string version, string platform = "windows")
            => CytrusCdn.ManifestUrl(SourceOf(version).Game, SourceOf(version).Release, platform, ReleaseName(version));

        public string PathFor(string version)
            => Path.Combine(SourceOf(version).Game == Game ? _folder : Path.Combine(_folder, SourceOf(version).Game),
                            _platform, ReleaseName(version) + ".manifest");

        /// <summary>The manifest for <paramref name="version"/>, from the cache or from the CDN.</summary>
        public async Task<CytrusManifest> GetAsync(string version, ProgressMeter meter, CancellationToken cancel)
        {
            string file = PathFor(version);
            if (File.Exists(file))
            {
                try
                {
                    return CytrusManifest.Parse(await File.ReadAllBytesAsync(file, cancel));
                }
                catch (InvalidDataException)
                {
                    // Damaged on disk: fetch it again rather than fail forever.
                    File.Delete(file);
                }
            }

            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            string url = UrlFor(version, _platform);
            string half = file + ".download";

            for (int attempt = 1; ; attempt++)
            {
                try
                {
                    var manifest = await FetchAsync(url, half, meter, cancel);
                    File.Move(half, file, overwrite: true);
                    PruneOthers(file);
                    return manifest;
                }
                catch (PackException ex) when (attempt < Attempts && !cancel.IsCancellationRequested && IsWorthAnother(ex))
                {
                    Program.LogDebug($"[Packs] The manifest, attempt {attempt} failed: {ex.Message}");
                    Retrying?.Invoke(new Setup.DownloadRetry("manifest", attempt, Attempts, ex));
                    await Task.Delay(Backoff(attempt), cancel);
                }
            }
        }

        /// <summary>A page of a network's own in its place comes as a damaged one: the next try may get the real one.</summary>
        private static bool IsWorthAnother(PackException ex)
            => ex.Error == PackError.ManifestCorrupt || ex.InnerException is { } why && Setup.DownloadFailure.IsTransient(why);

        /// <summary>One try, from where the one before left <paramref name="half"/>; what has arrived stays when the network cuts it.</summary>
        private async Task<CytrusManifest> FetchAsync(string url, string half, ProgressMeter meter, CancellationToken cancel)
        {
            try
            {
                long have = File.Exists(half) ? new FileInfo(half).Length : 0;
                using var stall = CancellationTokenSource.CreateLinkedTokenSource(cancel);
                stall.CancelAfter(StallTimeout);

                using var request = new HttpRequestMessage(HttpMethod.Get, url);
                if (have > 0) request.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(have, null);
                using var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, stall.Token);
                if (have > 0 && response.StatusCode == System.Net.HttpStatusCode.RequestedRangeNotSatisfiable)
                {
                    // It was all there, or is something else: read, it says which.
                    return await ReadAsync(url, half, cancel);
                }
                if (!response.IsSuccessStatusCode)
                    throw new PackException(PackError.ManifestUnavailable, url + ": HTTP " + (int)response.StatusCode,
                                            new HttpRequestException(null, null, response.StatusCode));
                // Whoever ignores the range sends it all again.
                if (response.StatusCode != System.Net.HttpStatusCode.PartialContent || response.Content.Headers.ContentRange?.From != have) have = 0;

                long? expected = have + response.Content.Headers.ContentLength;
                meter.Start(PackPhase.Manifest, expected ?? 0, have);

                await using (var output = new FileStream(half, have > 0 ? FileMode.Append : FileMode.Create, FileAccess.Write, FileShare.None))
                await using (var input = await response.Content.ReadAsStreamAsync(stall.Token))
                {
                    var buffer = new byte[81920];
                    while (true)
                    {
                        stall.CancelAfter(StallTimeout);
                        int read = await input.ReadAsync(buffer, stall.Token);
                        if (read == 0) break;
                        await output.WriteAsync(buffer.AsMemory(0, read), cancel);
                        meter.Add(read);
                    }

                    if (expected is long length && output.Length != length)
                    {
                        string got = url + ": got " + output.Length + " bytes of " + length;
                        throw new PackException(PackError.ManifestUnavailable, got, new EndOfStreamException(got));
                    }
                }
            }
            catch (OperationCanceledException) when (!cancel.IsCancellationRequested)
            {
                throw new PackException(PackError.ManifestUnavailable, url + ": the transfer stalled", new HttpRequestException(null, new TimeoutException()));
            }
            catch (Exception ex) when (ex is HttpRequestException or IOException)
            {
                bool disk = Setup.DownloadFailure.Of(ex) is Setup.DownloadFault.DiskFull or Setup.DownloadFault.Disk;
                throw new PackException(disk ? PackError.DiskError : PackError.ManifestUnavailable, url + ": " + ex.Message, ex);
            }
            return await ReadAsync(url, half, cancel);
        }

        private static async Task<CytrusManifest> ReadAsync(string url, string half, CancellationToken cancel)
        {
            try
            {
                return CytrusManifest.Parse(await File.ReadAllBytesAsync(half, cancel));
            }
            catch (InvalidDataException ex)
            {
                TryDelete(half);
                throw new PackException(PackError.ManifestCorrupt, url, ex);
            }
        }

        /// <summary>Deletes the manifests of other versions: they no longer match the client.</summary>
        private void PruneOthers(string keep)
        {
            try
            {
                string folder = Path.GetDirectoryName(keep)!;
                foreach (string other in Directory.GetFiles(folder, CytrusCdn.ReleasePrefix + "*.manifest"))
                {
                    if (!string.Equals(Path.GetFullPath(other), Path.GetFullPath(keep), StringComparison.OrdinalIgnoreCase))
                        TryDelete(other);
                }
                foreach (string cut in Directory.GetFiles(folder, CytrusCdn.ReleasePrefix + "*.manifest.download")) TryDelete(cut);

                // Before the cache was split by platform, the Windows manifests lay one folder up.
                // Nothing reads them there any more.
                string? parent = Path.GetDirectoryName(Path.GetFullPath(folder));
                if (parent != null && Directory.Exists(parent))
                    foreach (string legacy in Directory.GetFiles(parent, CytrusCdn.ReleasePrefix + "*.manifest"))
                        TryDelete(legacy);
            }
            catch (IOException)
            {
                // Leftovers cost disk space, not correctness: they are never read.
            }
        }

        private static void TryDelete(string path)
        {
            try { File.Delete(path); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }
}
