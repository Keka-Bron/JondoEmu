using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>Anonymous releases from a GitLab project on GitLab.com or a self-managed host.</summary>
    internal sealed class GitLabReleaseSource
    {
        private static readonly Regex ProjectPath = new(
            @"^/[A-Za-z0-9_][A-Za-z0-9._-]*(?:/[A-Za-z0-9_][A-Za-z0-9._-]*)+$",
            RegexOptions.CultureInvariant);

        private readonly Uri _project;
        private readonly string _api;

        private GitLabReleaseSource(Uri project)
        {
            _project = project;
            string id = Uri.EscapeDataString(project.AbsolutePath.TrimStart('/'));
            _api = $"{project.GetLeftPart(UriPartial.Authority)}/api/v4/projects/{id}";
        }

        public string ProjectUrl => _project.AbsoluteUri;
        public string LatestUrl => $"{_api}/releases/permalink/latest";
        public string ReleaseUrl(string tag) => $"{ProjectUrl}/-/releases/{Uri.EscapeDataString(tag)}";

        public string RawUrl(string reference, string path)
            => $"{_api}/repository/files/{Uri.EscapeDataString(path.Replace('\\', '/'))}/raw?ref={Uri.EscapeDataString(reference)}";

        public static GitLabReleaseSource? TryCreate(string text)
        {
            if (!Uri.TryCreate(text, UriKind.Absolute, out var url) || url.Scheme != Uri.UriSchemeHttps
                || url.UserInfo.Length != 0 || url.Query.Length != 0 || url.Fragment.Length != 0
                || url.Host is "github.com" or "www.github.com")
                return null;

            string path = url.AbsolutePath.TrimEnd('/');
            if (path.EndsWith(".git", StringComparison.Ordinal)) path = path[..^4];
            if (!ProjectPath.IsMatch(path)) return null;
            return new GitLabReleaseSource(new Uri(url.GetLeftPart(UriPartial.Authority) + path));
        }

        public static Release Parse(JsonElement root)
        {
            var assets = new List<ReleaseAsset>();
            if (root.TryGetProperty("assets", out var assetGroup) && assetGroup.ValueKind == JsonValueKind.Object
                && assetGroup.TryGetProperty("links", out var links) && links.ValueKind == JsonValueKind.Array)
            {
                foreach (var link in links.EnumerateArray())
                {
                    string name = ReadString(link, "name");
                    if (!ReleaseManifest.IsSafeRelativePath(name) || name.Contains('/') || name.Contains('\\'))
                        continue;
                    string url = ReadString(link, "direct_asset_url");
                    if (!IsHttpsDownload(url)) url = ReadString(link, "url");
                    if (IsHttpsDownload(url)) assets.Add(new ReleaseAsset(name, url, 0));
                }
            }

            DateTime published = root.TryGetProperty("released_at", out var date) && date.ValueKind == JsonValueKind.String
                && date.TryGetDateTime(out var time)
                ? time : DateTime.MinValue;
            string tag = ReadString(root, "tag_name");
            if (!ReleaseManifest.IsSafeRelativePath(tag))
                throw new JsonException("GitLab release has an invalid tag_name.");
            return new Release(tag, ReadString(root, "name"), ReadString(root, "description"), published, assets);
        }

        private static string ReadString(JsonElement element, string field)
            => element.ValueKind == JsonValueKind.Object && element.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

        private static bool IsHttpsDownload(string text)
            => Uri.TryCreate(text, UriKind.Absolute, out var url) && url.Scheme == Uri.UriSchemeHttps
                && url.UserInfo.Length == 0;
    }
}
