using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>Anonymous releases and repository files from a Gitea project.</summary>
    internal sealed class GiteaReleaseSource
    {
        private static readonly Regex PathSegment = new(
            @"^[A-Za-z0-9_][A-Za-z0-9._-]*$",
            RegexOptions.CultureInvariant);

        private readonly Uri _project;
        private readonly string _api;

        private GiteaReleaseSource(Uri project)
        {
            _project = project;
            string[] segments = project.AbsolutePath.Trim('/').Split('/');
            string owner = Uri.UnescapeDataString(segments[^2]);
            string repository = Uri.UnescapeDataString(segments[^1]);
            string prefix = segments.Length > 2 ? "/" + string.Join('/', segments[..^2]) : "";
            _api = $"{project.GetLeftPart(UriPartial.Authority)}{prefix}/api/v1/repos/" +
                   $"{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}";
        }

        public string ProjectUrl => _project.AbsoluteUri;
        public string LatestUrl => $"{_api}/releases?limit=50";
        public string ReleaseUrl(string tag) => $"{ProjectUrl}/releases/tag/{Uri.EscapeDataString(tag)}";

        public string RawUrl(string reference, string path)
            => $"{_api}/raw/{string.Join('/', path.Replace('\\', '/').Split('/').Select(Uri.EscapeDataString))}" +
               (reference == "HEAD" ? "" : $"?ref={Uri.EscapeDataString(reference)}");

        public static GiteaReleaseSource? TryCreate(string text)
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0
                || url.Host is "github.com" or "www.github.com")
                return null;

            string path = url.AbsolutePath.TrimEnd('/');
            if (path.EndsWith(".git", StringComparison.Ordinal)) path = path[..^4];
            string[] segments = path.Trim('/').Split('/');
            if (segments.Length < 2 || segments.Any(segment => !PathSegment.IsMatch(segment))) return null;
            return new GiteaReleaseSource(new Uri(url.GetLeftPart(UriPartial.Authority) + path));
        }

        public static Release ParseLatest(JsonElement root)
        {
            if (root.ValueKind != JsonValueKind.Array)
                throw new JsonException("Gitea releases response is not an array.");

            foreach (var item in root.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object || ReadBool(item, "draft") || ReadBool(item, "prerelease"))
                    continue;

                string tag = ReadString(item, "tag_name");
                if (!ReleaseManifest.IsSafeRelativePath(tag))
                    throw new JsonException("Gitea release has an invalid tag_name.");

                var assets = new List<ReleaseAsset>();
                if (item.TryGetProperty("assets", out var links) && links.ValueKind == JsonValueKind.Array)
                {
                    foreach (var link in links.EnumerateArray())
                    {
                        string name = ReadString(link, "name");
                        string url = ReadString(link, "browser_download_url");
                        if (!ReleaseManifest.IsSafeRelativePath(name) || name.Contains('/') || name.Contains('\\')
                            || !IsHttpsDownload(url))
                            continue;
                        long size = link.TryGetProperty("size", out var sizeValue) && sizeValue.TryGetInt64(out long parsedSize)
                            ? parsedSize : 0;
                        assets.Add(new ReleaseAsset(name, url, size));
                    }
                }

                DateTime published = item.TryGetProperty("published_at", out var date) && date.ValueKind == JsonValueKind.String
                    && date.TryGetDateTime(out var time) ? time : DateTime.MinValue;
                return new Release(tag, ReadString(item, "name"), ReadString(item, "body"), published, assets);
            }

            throw new SetupException("Gitea has no published release.");
        }

        private static string ReadString(JsonElement element, string field)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

        private static bool ReadBool(JsonElement element, string field)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.True;

        private static bool IsHttpsDownload(string text)
            => Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
                && url.UserInfo.Length == 0;
    }
}
