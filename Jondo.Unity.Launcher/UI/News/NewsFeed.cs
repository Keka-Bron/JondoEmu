using System;
using System.IO;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher.Setup;

namespace Jondo.Unity.Launcher.UI.News
{
    /// <summary>What the News page shows of a release: its tag, title, date, notes and page.</summary>
    internal sealed record ReleaseNews(string Repository, string Tag, string Name, DateTime PublishedAt, string Notes,
                                       ReleaseProvider? Provider = null)
    {
        /// <summary>The release's page on its repository host.</summary>
        public string Url => new ReleaseFeed(Repository, Provider ?? new ReleaseFeed(Repository).Provider).ReleaseUrl(Tag);

        public static ReleaseNews From(string repository, Release release, ReleaseProvider? provider = null)
            => new(repository, release.Tag, release.Name, release.PublishedAt, release.Notes,
                provider ?? new ReleaseFeed(repository).Provider);
    }

    /// <summary>
    /// The latest release's notes for the News page: fetched once per start of the launcher,
    /// and kept on disk so that the page still has something to say without a connection.
    /// </summary>
    /// <remarks>
    /// The same anonymous API the updater uses; a start asks
    /// once more, only when the page is opened. The copy lives next to the launcher's
    /// preferences, «news.json»; a broken copy is as good as none.
    /// </remarks>
    internal sealed class NewsFeed
    {
        private readonly Func<CancellationToken, Task<Release>> _latest;
        private readonly string _cacheFile;

        public NewsFeed(string repository, string cacheFile, Func<CancellationToken, Task<Release>>? latest = null,
                        ReleaseProvider? provider = null)
        {
            Repository = repository;
            _cacheFile = cacheFile;
            Provider = provider ?? new ReleaseFeed(repository).Provider;
            _latest = latest ?? (cancel => new ReleaseFeed(repository, Provider).LatestAsync(cancel));
        }

        public string Repository { get; }
        public ReleaseProvider Provider { get; }

        /// <summary>The copy saved the last time the repository answered; null when there is none.</summary>
        public ReleaseNews? Cached()
        {
            try
            {
                if (!File.Exists(_cacheFile)) return null;
                var news = JsonSerializer.Deserialize<ReleaseNews>(File.ReadAllText(_cacheFile));
                return news is { Tag.Length: > 0 } && news.Repository == Repository
                    && (news.Provider ?? new ReleaseFeed(news.Repository).Provider) == Provider
                    ? news : null;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or NotSupportedException)
            {
                return null;
            }
        }

        /// <summary>The latest release, saved for the next time.</summary>
        public async Task<ReleaseNews> FetchAsync(CancellationToken cancel = default)
        {
            var news = ReleaseNews.From(Repository, await _latest(cancel), Provider);
            try
            {
                string? folder = Path.GetDirectoryName(_cacheFile);
                if (!string.IsNullOrEmpty(folder)) Directory.CreateDirectory(folder);
                File.WriteAllText(_cacheFile, JsonSerializer.Serialize(news));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Without a copy the page only loses its offline fallback.
            }
            return news;
        }

        /// <summary>Where the launcher keeps its copy: beside its preferences.</summary>
        public static string DefaultCacheFile
            => Path.Combine(Path.GetDirectoryName(Jondo.Unity.Launcher.ClientInstallation.PreferencesFile) ?? Path.GetTempPath(),
                            "news.json");
    }
}
