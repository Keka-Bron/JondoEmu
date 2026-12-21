using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using System.Runtime.Versioning;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Jondo.Unity.Launcher.Setup;
using Jondo.Unity.Launcher.UI.News;
using Xunit;

namespace Jondo.Unity.Tests.Launcher
{
    /// <summary>
    /// The launcher's installer and updater: where updates come from, what an update fetches,
    /// how archives are unpacked, how the client is decrypted from MEGA and how MelonLoader's
    /// first run is followed.
    /// </summary>
    public class SetupTests
    {
        // ─── The repository and its releases ───────────────────────────────────

        [Theory]
        [InlineData("Keka-Bron/JondoEmu", "Keka-Bron/JondoEmu")]
        [InlineData("https://github.com/Keka-Bron/JondoEmu", "Keka-Bron/JondoEmu")]
        [InlineData("https://github.com/Keka-Bron/JondoEmu.git", "Keka-Bron/JondoEmu")]
        [InlineData("github.com/someone/fork-of-it/", "someone/fork-of-it")]
        [InlineData("  owner/name  ", "owner/name")]
        [InlineData("not a repo", null)]
        [InlineData("https://gitlab.com/a/b", "https://gitlab.com/a/b")]
        [InlineData("https://git.example.org/a/team/repo.git/", "https://git.example.org/a/team/repo")]
        [InlineData("https://gitlab.com/group/project/-/releases", null)]
        [InlineData("https://token@gitlab.com/a/b", null)]
        [InlineData("https://gitlab.com/a/b?token=example", null)]
        [InlineData("http://gitlab.com/a/b", null)]
        [InlineData("", null)]
        public void A_repository_is_normalized_for_its_host(string text, string? expected)
            => Assert.Equal(expected, ReleaseFeed.Normalize(text));

        [Fact]
        public void A_repository_is_normalized_using_the_explicit_provider()
        {
            Assert.Equal("owner/name", ReleaseFeed.Normalize("owner/name", ReleaseProvider.GitHub));
            Assert.Equal("owner/name", ReleaseFeed.Normalize("https://github.com/owner/name", ReleaseProvider.GitHub));
            Assert.Equal("https://gitea.example/owner/name",
                ReleaseFeed.Normalize("https://gitea.example/owner/name", ReleaseProvider.Gitea));
            Assert.Equal("https://nas.example/gitea/owner/name",
                ReleaseFeed.Normalize("https://nas.example/gitea/owner/name", ReleaseProvider.Gitea));
            Assert.Equal("https://gitlab.example/group/name",
                ReleaseFeed.Normalize("https://gitlab.example/group/name", ReleaseProvider.GitLab));
            Assert.Equal("https://gitea.example/owner/name",
                ReleaseFeed.Normalize("https://gitea.example/owner/name", ReleaseProvider.GitLab));
        }

        [Theory]
        [InlineData("owner/name", true)]
        [InlineData("https://github.com/owner/name", true)]
        [InlineData("github.com/owner/name.git", true)]
        [InlineData("https://gitea.example/owner/name", false)]
        [InlineData("https://gitlab.com/group/name", false)]
        public void GitHub_repositories_can_be_selected_automatically(string text, bool isGitHub)
            => Assert.Equal(isGitHub, ReleaseFeed.IsGitHubRepository(text));

        [Theory]
        [InlineData("v0.2.34", "v0.2.33", true)]
        [InlineData("v0.3.0", "v0.2.99", true)]
        [InlineData("v0.2.33", "v0.2.33", false)]
        [InlineData("v0.2.32", "v0.2.33", false)]
        [InlineData("v1.0.0", "", true)]
        public void A_release_is_newer_by_its_version(string candidate, string installed, bool newer)
            => Assert.Equal(newer, ReleaseFeed.IsNewer(candidate, installed));

        [Fact]
        public void The_client_link_is_found_in_the_readme_as_it_is_written()
        {
            string readme = System.IO.File.Exists(ReadmePath) ? System.IO.File.ReadAllText(ReadmePath)
                : "**⬇️ [Dofus 3.6.10.11 — download](https://mega.nz/file/EIcmDRaK#lRP1LPKjc1fBLzRHDNWieTxPWNeufdNhE-OYEUTj_f0)**";
            var link = ReleaseFeed.ClientLinkIn(readme);
            Assert.NotNull(link);
            Assert.Equal("3.6.10.11", link!.Value.Version);
            Assert.StartsWith("https://mega.nz/file/", link.Value.Url);
            Assert.NotNull(MegaLink.TryParse(link.Value.Url));
        }

        private static string ReadmePath
        {
            get
            {
                string? configured = Environment.GetEnvironmentVariable("JONDO_EMULATOR_ROOT");
                if (!string.IsNullOrEmpty(configured)) return Path.Combine(configured, "README.md");
                var dir = new DirectoryInfo(AppContext.BaseDirectory);
                while (dir != null && !System.IO.File.Exists(Path.Combine(dir.FullName, ".jondo-root"))) dir = dir.Parent;
                return dir == null ? "" : Path.Combine(dir.FullName, "README.md");
            }
        }

        [Fact]
        public void A_release_is_read_from_github_s_answer()
        {
            using var json = JsonDocument.Parse("""
                { "tag_name": "v0.3.0", "name": "v0.3.0", "body": "notes", "published_at": "2026-11-15T10:00:00Z",
                  "assets": [ { "name": "manifest-win-x64.json", "browser_download_url": "https://x/m.json", "size": 1234 },
                              { "name": "JondoEmu-v0.3.0-win-x64.zip", "browser_download_url": "https://x/f.zip", "size": 99 } ] }
                """);
            var release = ReleaseFeed.Parse(json.RootElement);
            Assert.Equal("v0.3.0", release.Tag);
            Assert.Equal(1234, release.Asset("manifest-win-x64.json")!.Size);
            Assert.Null(release.Asset("nothing"));
        }

        [Fact]
        public void Raw_urls_escape_the_spaces_of_a_path()
        {
            var feed = new ReleaseFeed("owner/name", rawBase: "https://raw.example");
            Assert.Equal("https://raw.example/owner/name/v1/datos/a%20b.json", feed.RawUrl("v1", "datos/a b.json"));
        }

        [Fact]
        public async Task GitLab_uses_release_links_and_reads_raw_files_at_the_tag()
        {
            const string repository = "https://git.example.org/group/subgroup/project";
            using var handler = new GitLabReleaseHandler();
            using var http = new HttpClient(handler);
            var feed = new ReleaseFeed(repository, http);
            var release = await feed.LatestAsync();
            Assert.Equal("https://git.example.org/api/v4/projects/group%2Fsubgroup%2Fproject/releases/permalink/latest",
                handler.LastUrl);
            Assert.Equal("v1.2.3", release.Tag);
            Assert.Equal("Notes", release.Notes);
            Assert.Equal("https://git.example.org/group/subgroup/project/-/releases/v1.2.3/downloads/manifest-win-x64.json",
                release.Asset("manifest-win-x64.json")?.Url);
            Assert.Equal("https://cdn.example.org/QuestHelper.dll", release.Asset("QuestHelper.dll")?.Url);
            Assert.Null(release.Asset("../unsafe.zip"));
            Assert.Null(release.Asset("insecure.dll"));
            Assert.Equal("https://git.example.org/group/subgroup/project/-/releases/v1.2.3",
                ReleaseNews.From(repository, release).Url);

            Assert.Equal("https://git.example.org/api/v4/projects/group%2Fsubgroup%2Fproject/repository/files/datos%2Fa%20b.json/raw?ref=v1.2.3",
                feed.RawUrl(release.Tag, "datos/a b.json"));
            await feed.ReadmeAsync("HEAD");
            Assert.Equal("https://git.example.org/api/v4/projects/group%2Fsubgroup%2Fproject/repository/files/README.md/raw?ref=HEAD",
                handler.LastUrl);
        }

        [Fact]
        public async Task Gitea_reads_the_latest_published_release_and_raw_files()
        {
            const string repository = "https://gitea.example/gitea/team/project";
            using var handler = new GiteaReleaseHandler();
            using var http = new HttpClient(handler);
            var feed = new ReleaseFeed(repository, ReleaseProvider.Gitea, http);

            var release = await feed.LatestAsync();

            Assert.Equal("https://gitea.example/gitea/api/v1/repos/team/project/releases?limit=50", handler.LastUrl);
            Assert.Equal("v1.2.3", release.Tag);
            Assert.Equal("Release", release.Name);
            Assert.Equal("Notes", release.Notes);
            Assert.Equal(1234, release.Asset("manifest-win-x64.json")?.Size);
            Assert.Null(release.Asset("insecure.dll"));
            Assert.Equal("https://gitea.example/gitea/team/project/releases/tag/v1.2.3",
                feed.ReleaseUrl(release.Tag));
            Assert.Equal("https://gitea.example/gitea/api/v1/repos/team/project/raw/data/a%20b.json?ref=v1.2.3",
                feed.RawUrl(release.Tag, "data/a b.json"));
            await feed.ReadmeAsync("HEAD");
            Assert.Equal("https://gitea.example/gitea/api/v1/repos/team/project/raw/README.md", handler.LastUrl);
        }

        [Fact]
        public void An_installation_remembers_its_release_provider_and_old_files_default_to_github()
        {
            string folder = Path.Combine(Path.GetTempPath(), "jondo-provider-test-" + Guid.NewGuid().ToString("N"));
            string stateFile = Path.Combine(folder, InstallLayout.StateFileName);
            try
            {
                new InstallState
                {
                    Repository = "https://gitea.example/gitea/team/project",
                    Provider = ReleaseProvider.Gitea,
                }.Write(stateFile);

                Assert.Equal(ReleaseProvider.Gitea, InstallState.Read(stateFile).Provider);

                File.WriteAllText(stateFile, """{ "repository": "owner/name" }""");
                Assert.Equal(ReleaseProvider.GitHub, InstallState.Read(stateFile).Provider);

                File.WriteAllText(stateFile, """{ "repository": "https://gitlab.example/group/project" }""");
                Assert.Equal(ReleaseProvider.GitLab, InstallState.Read(stateFile).Provider);
            }
            finally
            {
                if (File.Exists(stateFile)) File.Delete(stateFile);
                if (Directory.Exists(folder)) Directory.Delete(folder);
            }
        }

        private sealed class GiteaReleaseHandler : HttpMessageHandler
        {
            public string? LastUrl { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastUrl = request.RequestUri?.AbsoluteUri;
                string body = request.RequestUri?.AbsolutePath.EndsWith("/raw/README.md", StringComparison.Ordinal) == true
                    ? "# README"
                    : """
                      [
                        { "tag_name": "v2.0.0-rc1", "prerelease": true, "assets": [] },
                        { "tag_name": "v1.2.3", "name": "Release", "body": "Notes",
                          "published_at": "2026-10-01T12:00:00Z",
                          "assets": [
                            { "name": "manifest-win-x64.json", "browser_download_url": "https://gitea.example/files/manifest.json", "size": 1234 },
                            { "name": "insecure.dll", "browser_download_url": "http://gitea.example/files/insecure.dll", "size": 1 }
                          ]
                        }
                      ]
                      """;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent(body)
                });
            }
        }

        private sealed class GitLabReleaseHandler : HttpMessageHandler
        {
            public string? LastUrl { get; private set; }

            protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
            {
                LastUrl = request.RequestUri?.AbsoluteUri;
                return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
                {
                    Content = new StringContent("""
                        {
                          "tag_name": "v1.2.3", "name": "Release", "released_at": "2026-10-01T12:00:00Z", "description": "Notes",
                          "assets": { "links": [
                            { "name": "manifest-win-x64.json", "url": "https://cdn.example.org/win.json",
                              "direct_asset_url": "https://git.example.org/group/subgroup/project/-/releases/v1.2.3/downloads/manifest-win-x64.json" },
                            { "name": "QuestHelper.dll", "url": "https://cdn.example.org/QuestHelper.dll" },
                            { "name": "../unsafe.zip", "url": "https://cdn.example.org/file.zip" },
                            { "name": "insecure.dll", "url": "http://cdn.example.org/insecure.dll" }
                          ] }
                        }
                        """)
                });
            }
        }

        // ─── The manifest and the update plan ──────────────────────────────────

        [Theory]
        [InlineData("datos/world.zip", true)]
        [InlineData("Jondo Server.exe", true)]
        [InlineData("../evil.dll", false)]
        [InlineData("datos/../../evil.dll", false)]
        [InlineData("/etc/passwd", false)]
        [InlineData("C:/Windows/x.dll", false)]
        [InlineData("datos//x", false)]
        [InlineData("", false)]
        public void Only_paths_inside_the_folder_are_allowed(string path, bool safe)
            => Assert.Equal(safe, ReleaseManifest.IsSafeRelativePath(path));

        [Fact]
        public void A_manifest_that_names_a_file_outside_the_folder_is_refused()
        {
            string json = """{ "version": "v1", "files": [ { "path": "../x.dll", "size": 1, "sha256": "%" } ] }"""
                .Replace("%", new string('a', 64));
            Assert.Throws<SetupException>(() => ReleaseManifest.Parse(json));
        }

        private static ManifestFile Entry(string path, long size, char hash, bool raw = true, string asset = "")
            => new() { Path = path, Size = size, Sha256 = new string(hash, 64), Raw = raw, Asset = asset };

        private static (string Root, InstallState State) Installed(params (string Path, string Content)[] files)
        {
            string root = Path.Combine(Path.GetTempPath(), "jondo-setup-test-" + Guid.NewGuid().ToString("N"));
            var state = new InstallState { Version = "v1" };
            foreach (var (path, content) in files)
            {
                string full = Path.Combine(root, path);
                Directory.CreateDirectory(Path.GetDirectoryName(full)!);
                System.IO.File.WriteAllText(full, content);
                state.Files[path] = UpdatePlan.HashOf(full);
            }
            return (root, state);
        }

        [Fact]
        public void An_update_fetches_only_what_changed_and_removes_what_is_gone()
        {
            var (root, state) = Installed(("datos/a.json", "aaa"), ("datos/b.json", "bbb"), ("datos/old.json", "old"));
            try
            {
                var release = new ReleaseManifest
                {
                    Files =
                    {
                        new ManifestFile { Path = "datos/a.json", Size = 3, Sha256 = state.Files["datos/a.json"], Raw = true },
                        Entry("datos/b.json", 4, 'c'),
                        Entry("datos/new.json", 10, 'd'),
                        Entry("Jondo Server.exe", 1000, 'e', raw: false, asset: "server-win-x64.exe"),
                    },
                };
                var plan = UpdatePlan.For(release, state, root, fullZipSize: 1_000_000);
                Assert.False(plan.Full);
                Assert.Equal(new[] { "datos/b.json", "datos/new.json", "Jondo Server.exe" }, plan.Fetch.Select(f => f.Path));
                Assert.Equal(new[] { "datos/old.json" }, plan.Remove);
                Assert.False(plan.ReplacesLauncher);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void An_empty_file_with_no_asset_does_not_send_the_update_to_the_full_zip()
        {
            var (root, state) = Installed(("datos/a.json", "aaa"));
            try
            {
                var release = new ReleaseManifest
                {
                    Files =
                    {
                        new ManifestFile { Path = "datos/a.json", Size = 3, Sha256 = state.Files["datos/a.json"], Raw = true },
                        Entry("Dofus 2.07/Dofus.exe", 1000, 'e', raw: false, asset: "flash-runtime-win-x64-Dofus.exe"),
                        Entry("Dofus 2.07/Adobe AIR/empty.vch", 0, 'f', raw: false),
                    },
                };
                var plan = UpdatePlan.For(release, state, root, fullZipSize: 1_000_000);
                Assert.False(plan.Full);
                Assert.Equal(2, plan.Fetch.Count);
                // Any other file with neither still comes only in the full zip.
                release.Files.Add(Entry("Dofus 2.07/lost.dll", 5, 'a', raw: false));
                Assert.True(UpdatePlan.For(release, state, root, fullZipSize: 1_000_000).Full);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void A_file_changed_by_hand_on_the_disk_is_fetched_again()
        {
            var (root, state) = Installed(("datos/a.json", "aaa"));
            try
            {
                System.IO.File.WriteAllText(Path.Combine(root, "datos/a.json"), "edited");
                var release = new ReleaseManifest
                {
                    Files = { new ManifestFile { Path = "datos/a.json", Size = 3, Sha256 = state.Files["datos/a.json"], Raw = true } },
                };
                Assert.Single(UpdatePlan.For(release, state, root, 1_000_000).Fetch);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void Most_of_the_folder_changed_comes_in_the_full_zip()
        {
            var (root, state) = Installed(("datos/a.json", "aaa"));
            try
            {
                var release = new ReleaseManifest { Files = { Entry("datos/world.zip", 900, 'f') } };
                Assert.True(UpdatePlan.For(release, state, root, fullZipSize: 1000).Full);
                Assert.False(UpdatePlan.For(release, state, root, fullZipSize: 10_000).Full);

                // A file that cannot be had alone, and a first install, come in the zip too.
                var lone = new ReleaseManifest { Files = { Entry("x.bin", 1, 'a', raw: false) } };
                Assert.True(UpdatePlan.For(lone, state, root, 1_000_000).Full);
                Assert.True(UpdatePlan.For(release, new InstallState(), root, 1_000_000).Full);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void The_launcher_among_the_files_means_it_starts_again()
        {
            var (root, state) = Installed(("datos/a.json", "aaa"));
            try
            {
                var release = new ReleaseManifest
                {
                    Files = { Entry(InstallLayout.LauncherFileName, 10, 'a', raw: false, asset: "launcher.exe") },
                };
                Assert.True(UpdatePlan.For(release, state, root, 1_000_000).ReplacesLauncher);
            }
            finally { Directory.Delete(root, true); }
        }

        [Fact]
        public void The_installation_s_state_survives_a_write_and_a_read()
        {
            string file = Path.Combine(Path.GetTempPath(), "jondo-state-" + Guid.NewGuid().ToString("N") + ".json");
            try
            {
                var state = new InstallState { Version = "v0.3.0", Repository = "a/b", Client = @"C:\x\Dofus.exe", Generated = true };
                state.Files["Datos/A.json"] = new string('a', 64);
                state.Write(file);
                var read = InstallState.Read(file);
                Assert.Equal("v0.3.0", read.Version);
                Assert.True(read.Generated);
                Assert.True(read.Files.ContainsKey("datos/a.json"));   // paths compare without case
            }
            finally { System.IO.File.Delete(file); }
        }

        /// <summary>
        /// A repair as the player, of a folder he may write in but whose rights he may not change --
        /// Program Files after the install gave it to him: the rights are left as they are, where
        /// changing them again threw "Attempted to perform an unauthorized operation".
        /// </summary>
        [Fact]
        public void A_repair_leaves_the_rights_of_a_folder_the_player_can_already_write_in()
        {
            // An administrator may change any folder's rights; the case is the player's.
            if (!OperatingSystem.IsWindows() || SystemIntegration.IsElevated()) return;

            VerifyRepairPreservesFolderRights();
        }

        [SupportedOSPlatform("windows")]
        private static void VerifyRepairPreservesFolderRights()
        {
            string root = Path.Combine(Path.GetTempPath(), "jondo-rights-" + Guid.NewGuid().ToString("N"));
            var folder = Directory.CreateDirectory(root);
            string player = SystemIntegration.CurrentUserSid();
            try
            {
                // Modify for the player, and «owner rights» to Modify too, which takes away the
                // owner's own right to change the folder's rights.
                var rights = new System.Security.AccessControl.DirectorySecurity();
                rights.SetAccessRuleProtection(true, false);
                foreach (var who in new[] { "S-1-3-4", player })
                    rights.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                        new System.Security.Principal.SecurityIdentifier(who),
                        System.Security.AccessControl.FileSystemRights.Modify | System.Security.AccessControl.FileSystemRights.Synchronize,
                        System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit,
                        System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                folder.SetAccessControl(rights);
                // The case itself: adding a rule, as the install does, is refused to the player.
                var again = folder.GetAccessControl();
                again.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(
                    new System.Security.Principal.SecurityIdentifier(player),
                    System.Security.AccessControl.FileSystemRights.ReadAndExecute,
                    System.Security.AccessControl.AccessControlType.Allow));
                Assert.Throws<UnauthorizedAccessException>(() => folder.SetAccessControl(again));

                Assert.False(SystemIntegration.GiveThePlayerTheFolder(root, player));
                Assert.False(SystemIntegration.NeedsElevation(root));
            }
            finally { Directory.Delete(root, true); }
        }

        // ─── Archives ──────────────────────────────────────────────────────────

        private static string Zip(params (string Name, string Content)[] entries)
        {
            string path = Path.Combine(Path.GetTempPath(), "jondo-zip-" + Guid.NewGuid().ToString("N") + ".zip");
            using var zip = ZipFile.Open(path, ZipArchiveMode.Create);
            foreach (var (name, content) in entries)
            {
                using var stream = zip.CreateEntry(name).Open();
                stream.Write(Encoding.UTF8.GetBytes(content));
            }
            return path;
        }

        [Fact]
        public void A_zip_with_one_folder_at_its_root_unpacks_without_it()
        {
            string zip = Zip(("JondoEmu/.jondo-root", ""), ("JondoEmu/datos/a.json", "a"), ("JondoEmu/Jondo Server.exe", "exe"));
            string into = Path.Combine(Path.GetTempPath(), "jondo-unzip-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.Equal("JondoEmu", ArchiveExtractor.CommonRoot(zip));
                ArchiveExtractor.Extract(zip, into, ArchiveExtractor.CommonRoot(zip), null, default);
                Assert.Equal("a", System.IO.File.ReadAllText(Path.Combine(into, "datos", "a.json")));
                Assert.True(System.IO.File.Exists(Path.Combine(into, "Jondo Server.exe")));
            }
            finally { System.IO.File.Delete(zip); if (Directory.Exists(into)) Directory.Delete(into, true); }
        }

        [Fact]
        public void Only_the_files_asked_for_are_unpacked_from_a_full_zip()
        {
            string zip = Zip(("JondoEmu/datos/a.json", "a"), ("JondoEmu/datos/b.json", "b"));
            string into = Path.Combine(Path.GetTempPath(), "jondo-unzip-" + Guid.NewGuid().ToString("N"));
            try
            {
                ArchiveExtractor.Extract(zip, into, "JondoEmu", null, default,
                    onlyThese: new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "datos/b.json" });
                Assert.False(System.IO.File.Exists(Path.Combine(into, "datos", "a.json")));
                Assert.True(System.IO.File.Exists(Path.Combine(into, "datos", "b.json")));
            }
            finally { System.IO.File.Delete(zip); if (Directory.Exists(into)) Directory.Delete(into, true); }
        }

        [Fact]
        public void A_zip_that_writes_outside_its_folder_is_refused()
        {
            string zip = Zip(("../escape.txt", "x"));
            string into = Path.Combine(Path.GetTempPath(), "jondo-unzip-" + Guid.NewGuid().ToString("N"));
            try
            {
                Assert.ThrowsAny<Exception>(() => ArchiveExtractor.Extract(zip, into, null, null, default));
                Assert.False(System.IO.File.Exists(Path.Combine(Path.GetDirectoryName(into)!, "escape.txt")));
            }
            finally { System.IO.File.Delete(zip); if (Directory.Exists(into)) Directory.Delete(into, true); }
        }

        // ─── MEGA ──────────────────────────────────────────────────────────────

        [Fact]
        public void Mega_links_old_and_new_are_read()
        {
            Assert.NotNull(MegaLink.TryParse("https://mega.nz/file/EIcmDRaK#lRP1LPKjc1fBLzRHDNWieTxPWNeufdNhE-OYEUTj_f0"));
            Assert.NotNull(MegaLink.TryParse("https://mega.nz/#!EIcmDRaK!lRP1LPKjc1fBLzRHDNWieTxPWNeufdNhE-OYEUTj_f0"));
            Assert.Null(MegaLink.TryParse("https://example.com/file.7z"));
            Assert.Equal("EIcmDRaK", MegaLink.TryParse("https://mega.nz/file/EIcmDRaK#lRP1LPKjc1fBLzRHDNWieTxPWNeufdNhE-OYEUTj_f0")!.Handle);
        }

        /// <summary>AES-CTR the long way: each block's counter encrypted on its own.</summary>
        private static byte[] ReferenceCtr(byte[] key, byte[] nonce, byte[] data)
        {
            using var aes = Aes.Create();
            aes.Key = key;
            var output = new byte[data.Length];
            for (int block = 0; block * 16 < data.Length; block++)
            {
                var counter = new byte[16];
                nonce.CopyTo(counter, 0);
                System.Buffers.Binary.BinaryPrimitives.WriteUInt64BigEndian(counter.AsSpan(8), (ulong)block);
                var stream = aes.EncryptEcb(counter, PaddingMode.None);
                for (int i = 0; i < 16 && block * 16 + i < data.Length; i++)
                    output[block * 16 + i] = (byte)(data[block * 16 + i] ^ stream[i]);
            }
            return output;
        }

        [Fact]
        public void The_decryptor_matches_aes_ctr_however_the_data_is_cut_and_from_where_it_resumes()
        {
            var random = new Random(7);
            var key = new byte[16]; random.NextBytes(key);
            var nonce = new byte[8]; random.NextBytes(nonce);
            var data = new byte[5000]; random.NextBytes(data);
            byte[] expected = ReferenceCtr(key, nonce, data);

            // In uneven pieces, as the network delivers them.
            var whole = (byte[])data.Clone();
            using (var ctr = new CtrDecryptor(key, nonce, 0))
                foreach (var (start, length) in new[] { (0, 7), (7, 100), (107, 1), (108, 4000), (4108, 892) })
                    ctr.Transform(whole.AsSpan(start, length));
            Assert.Equal(expected, whole);

            // Resumed from a block boundary, as after a cut download.
            var tail = data.Skip(2048).ToArray();
            using (var ctr = new CtrDecryptor(key, nonce, 2048)) ctr.Transform(tail);
            Assert.Equal(expected.Skip(2048).ToArray(), tail);
        }

        // ─── MelonLoader's first run ───────────────────────────────────────────

        [Fact]
        public void The_first_run_is_followed_stage_by_stage_from_the_log()
        {
            var lines = new List<string> { "[12:00:00.000] Loading Il2CppAssemblyGenerator..." };
            var (f1, s1, d1, _) = MelonLoaderSetup.Read(lines.ToArray(), TimeSpan.Zero);
            Assert.Equal("starting", s1);
            Assert.False(d1);

            lines.Add("[12:00:05.000] Checking GameAssembly...");
            lines.Add("[12:00:05.100] Assembly Generation Needed!");
            var (f2, s2, _, _) = MelonLoaderSetup.Read(lines.ToArray(), TimeSpan.FromSeconds(60));
            Assert.Equal("cpp2il", s2);
            Assert.True(f2 > f1);
            Assert.True(f2 < 0.56);   // within the stage, never past it

            lines.Add("[12:05:00.000] Generating Interop Assemblies...");
            var (f3, s3, _, _) = MelonLoaderSetup.Read(lines.ToArray(), TimeSpan.Zero);
            Assert.Equal("interop", s3);
            Assert.True(f3 >= 0.60);

            lines.Add("[12:09:00.000] 3 Mods loaded.");
            var (f4, _, d4, error) = MelonLoaderSetup.Read(lines.ToArray(), TimeSpan.Zero);
            Assert.True(d4);
            Assert.Equal(1, f4);
            Assert.Null(error);
        }

        [Fact]
        public void A_failed_generation_is_reported()
        {
            var (_, _, _, error) = MelonLoaderSetup.Read(new[]
            {
                "[12:00:00.000] Assembly Generation Needed!",
                "[12:03:00.000] [ERROR] Error Generating Interop Assemblies!",
            }, TimeSpan.Zero);
            Assert.NotNull(error);
        }

        // ─── The steps ─────────────────────────────────────────────────────────

        [Fact]
        public void A_step_s_bar_never_goes_back()
        {
            var step = new SetupStep("x", "X", 1, TimeSpan.FromSeconds(10));
            step.Start();
            step.Report(0.5);
            step.Report(0.3);
            Assert.Equal(0.5, step.Fraction);
            step.Finish();
            Assert.Equal(1, step.Fraction);
            Assert.Equal(StepState.Done, step.State);
            Assert.Equal(TimeSpan.Zero, step.Remaining);
        }

        [Fact]
        public void The_time_left_follows_the_pace_measured()
        {
            var eta = new EtaEstimator(TimeSpan.FromMinutes(10));
            // Before any measure: what is expected.
            Assert.Equal(TimeSpan.FromMinutes(10), eta.Remaining(0, TimeSpan.Zero));
            // Ten percent in ten seconds, steadily: about ninety seconds left.
            TimeSpan? left = null;
            for (int s = 1; s <= 10; s++) left = eta.Remaining(s / 100.0, TimeSpan.FromSeconds(s));
            Assert.NotNull(left);
            Assert.InRange(left!.Value.TotalSeconds, 60, 120);
        }

        [Theory]
        [InlineData("", true)]
        [InlineData("127.0.0.1", true)]
        [InlineData("127.0.0.1", false)]
        [InlineData("localhost", false)]
        [InlineData("203.0.113.7", false)]
        public void The_setup_starts_the_server_only_when_the_selected_mode_manages_it(string host, bool started)
        {
            var steps = new Installer(new InstallOptions { Root = Path.GetTempPath(), ServerHost = host, ServerIsLocal = started }, Jondo.Unity.Launcher.UI.Language.Es).Steps
                .Select(s => s.Key).ToList();

            Assert.Equal(started, steps.Contains("server"));
            // Always the last real step: the launcher that opens next finds it answering.
            Assert.Equal("finish", steps[^1]);
            if (started) Assert.Equal("server", steps[^2]);
        }

        [Fact]
        public void Server_mode_is_persisted_independently_of_the_address_and_preserves_legacy_settings()
        {
            string path = Path.Combine(Path.GetTempPath(), "jondo-server-mode-" + Guid.NewGuid().ToString("N") + ".cfg");
            try
            {
                var preferences = Jondo.Unity.Launcher.UI.LauncherPreferences.ReadServerConnection(path);
                Assert.Equal((true, "127.0.0.1"), preferences);
                File.WriteAllText(path, "servidor=example.org\nidioma=fr\n");
                Assert.Equal((false, "example.org"), Jondo.Unity.Launcher.UI.LauncherPreferences.ReadServerConnection(path));
                File.WriteAllText(path, "servidor=127.0.0.1\nidioma=fr\n");
                Assert.Equal((true, "127.0.0.1"), Jondo.Unity.Launcher.UI.LauncherPreferences.ReadServerConnection(path));

                Jondo.Unity.Launcher.UI.LauncherPreferences.SaveServerConnection(false, "127.0.0.1", path);
                Assert.Equal((false, "127.0.0.1"), Jondo.Unity.Launcher.UI.LauncherPreferences.ReadServerConnection(path));
                Assert.Contains("idioma=fr", File.ReadAllText(path));
                Jondo.Unity.Launcher.UI.LauncherPreferences.SaveServerConnection(true, "", path);
                Assert.Equal((true, "127.0.0.1"), Jondo.Unity.Launcher.UI.LauncherPreferences.ReadServerConnection(path));
            }
            finally { if (File.Exists(path)) File.Delete(path); }
        }

        [Theory]
        [InlineData(true, "127.0.0.1", false)]
        [InlineData(false, "127.0.0.1", false)]
        [InlineData(false, "localhost", false)]
        [InlineData(false, "203.0.113.7", true)]
        public void Only_external_non_loopback_servers_need_a_relay(bool local, string host, bool expected)
            => Assert.Equal(expected, Jondo.Unity.Launcher.Program.NeedsRelay(local, host));
    }
}
