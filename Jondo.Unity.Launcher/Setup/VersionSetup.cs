using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Launcher.Packs;

namespace Jondo.Unity.Launcher.Setup
{
    /// <summary>What there is on this machine of a version of the game: its client and its server.</summary>
    /// <param name="Client">The client's executable; empty when none is found.</param>
    /// <param name="ClientVersion">The version that client says it is; empty when it cannot be read.</param>
    /// <param name="ServerThere">Whether its server is installed, up to date or not.</param>
    /// <param name="ServerReady">Whether its server can be started as it is.</param>
    /// <param name="Halfway">Whether a download of that client stopped before its end: its executable is there already, it is not a client yet.</param>
    internal sealed record VersionState(GameVersion Game, string Client, string ClientVersion, bool ServerThere, bool ServerReady, bool Halfway = false)
    {
        /// <summary>A client that says it is another version is not its client; one that says nothing is taken as before.</summary>
        public bool ClientReady => Client.Length > 0 && !Halfway
                                   && (Game.Supports(ClientVersion) || (ClientVersion.Length == 0 && Game.UsesClientMods));

        public bool WrongClient => Client.Length > 0 && !Halfway && !ClientReady;

        public bool Ready => ClientReady && ServerReady;

        /// <param name="serverIsLocal">Whether the launcher runs the server; somebody else's is never missing here.</param>
        public static VersionState Look(GameVersion game, bool serverIsLocal)
        {
            string client = LauncherService.ResolveClient(game);
            string root = client.Length > 0 ? Path.GetDirectoryName(Path.GetFullPath(client))! : "";
            // The usual one was never asked this, and a check of it cut short leaves the same folder in a whole client.
            bool halfway = root.Length > 0 && !game.UsesClientMods && Directory.Exists(Path.Combine(root, ClientCdn.WorkFolder));
            string version = client.Length > 0 ? Packs.ClientVersion.Read(root) ?? "" : "";
            // Any server plays the Flash client; what it may lack besides its client is the AIR it runs on.
            if (game.IsFlash) return new VersionState(game, client, version, FlashClient.RuntimeThere, FlashClient.RuntimeThere);
            if (game.IsWakfu) return new VersionState(game, client, version, true, true, halfway);
            bool there = !serverIsLocal || VersionSetup.ServerThere(game);
            return new VersionState(game, client, version, there, there && (!serverIsLocal || VersionSetup.ServerReady(game)), halfway);
        }
    }

    /// <summary>
    /// The versions of the game installed side by side: where each one's server lives, whether it can be started, and
    /// changing from one to the other.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The usual version is the emulator's own folder. Each other one is a folder inside it with the same shape --
    /// its server, its data, its databases -- so its server runs there like any other, and the world of one never
    /// mixes with the other's: a character of the newer client may be of a class the usual one does not have. Only
    /// the accounts are shared (<see cref="Paths.SharedAccountsFile"/>), so nobody signs up twice.
    /// </para>
    /// <para>Both speak on the same ports, so one server runs at a time: opening one closes the other.</para>
    /// </remarks>
    internal static class VersionSetup
    {
        private static string EmulatorRoot => Program.Installation?.Root ?? Paths.Root;

        /// <summary>The folder of a version's own, inside the emulator's: «Experimental 3.8.2.5».</summary>
        public static string FolderName(GameVersion game) => game.Folder;

        // A standalone build already carries its own protocol's server at the root.
        internal static bool IsRootVersion(GameVersion game, string? emulatorRoot = null)
            => game == (File.Exists(Path.Combine(emulatorRoot ?? EmulatorRoot, UserDirectories.PortableProfileFile))
                ? GameVersion.Compiled : GameVersion.Stable);

        internal static bool UsesBundledMods(GameVersion game, string? emulatorRoot = null)
            => game.UsesClientMods || (game == GameVersion.Compiled
                && File.Exists(Path.Combine(emulatorRoot ?? EmulatorRoot, UserDirectories.PortableProfileFile)));

        public static InstallLayout LayoutOf(GameVersion game, string? emulatorRoot = null)
        {
            string root = emulatorRoot ?? EmulatorRoot;
            return new InstallLayout(IsRootVersion(game, root) || game.PlayedByAnyServer ? root : Path.Combine(root, FolderName(game)));
        }

        /// <summary>
        /// The folder with the client mods that came with a version played without the emulator's own, and the data they
        /// read; null when it brought none. The game works without them.
        /// </summary>
        public static string? OwnModRoot(GameVersion game, string? emulatorRoot = null)
        {
            if (UsesBundledMods(game, emulatorRoot)) return null;
            string root = LayoutOf(game, emulatorRoot).Root;
            return File.Exists(Path.Combine(root, "JondoFix", ClientModManifest.RequiredClientDll)) ? root : null;
        }

        /// <summary>Whether a version's folder has what hands the client the mods its server gives out; the first ones had not.</summary>
        internal static bool HasModLoader(string root)
            => File.Exists(Path.Combine(root, "JondoModLoader", ClientModManifest.BootstrapFileName));

        /// <summary>The usual version's is the emulator itself: that one is always there.</summary>
        public static bool ServerThere(GameVersion game)
            => IsRootVersion(game) || game.PlayedByAnyServer || File.Exists(LayoutOf(game).ServerExecutable);

        /// <summary>
        /// Whether a version's server is whole and of the same release as the emulator: they are the same code and read
        /// the same accounts, so an update of one brings the other along.
        /// </summary>
        public static bool ServerReady(GameVersion game)
        {
            if (game.PlayedByAnyServer) return true;
            if (IsRootVersion(game)) return File.Exists(LayoutOf(game).ServerExecutable);
            var layout = LayoutOf(game);
            if (!File.Exists(layout.ServerExecutable)) return false;
            string installed = layout.Load().Version;
            return installed.Length > 0 && (Program.Installation is not { } emulator || emulator.Load().Version == installed);
        }

        /// <summary>
        /// Opens a version's server and waits for it to answer, closing the others first; false when it never does,
        /// or when a server the launcher did not find on disk holds the ports.
        /// </summary>
        public static async Task<bool> OpenServerAsync(GameVersion game, CancellationToken cancel = default)
        {
            // Whichever is open plays the Flash and Wakfu clients too; with none, the usual one is opened for them.
            if (game.PlayedByAnyServer)
            {
                if (Network.ControlClient.ServidorVivo()) return true;
                // Nor is one that is still on its way up closed for the usual one.
                game = GameVersion.Offered.FirstOrDefault(v => !v.PlayedByAnyServer && IsRunning(LayoutOf(v).ServerExecutable)) ?? GameVersion.Stable;
            }
            foreach (var other in GameVersion.Offered.Where(v => v != game && !v.PlayedByAnyServer))
                await Updater.StopServerAsync(LayoutOf(other), cancel);

            if (Network.ControlClient.ServidorVivo()) return LauncherService.GetStatus().Protocol == game.Protocol;

            string server = LayoutOf(game).ServerExecutable;
            // Already on its way up: a second one would only find the door shut.
            if (IsRunning(server)) return await Task.Run(() => Network.ControlClient.EsperarAlServidor(Network.ControlClient.PlazoDeArranque), cancel);
            return File.Exists(server) && await Program.StartServerAsync(server, Path.GetDirectoryName(server)!, ownRoot: game != GameVersion.Stable);
        }

        private static bool IsRunning(string server)
        {
            var running = Updater.ServersOf(server);
            foreach (var process in running) process.Dispose();
            return running.Count > 0;
        }

        /// <summary>
        /// Whether a client is the one Ankama's own launcher keeps and plays: pointing it at the emulator would take the
        /// player out of the official servers.
        /// </summary>
        public static bool IsAnkamas(string executable)
            => Path.GetFullPath(executable).Split(Path.DirectorySeparatorChar)
                .Contains("Ankama", StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Gets what a version of the game lacks to be played: its server and data, its client, and the server started.
    /// </summary>
    /// <remarks>
    /// The release carries a manifest of its own for each version besides the usual one,
    /// <c>manifest-experimental-win-x64.json</c>: nearly every file is the emulator's own and is copied from there;
    /// the few that differ -- the server and the data of that client -- come in a small zip, and any other from the
    /// repository. The same work brings an older one up to date.
    /// </remarks>
    internal sealed class VersionInstaller
    {
        /// <summary>The client to fetch: which platform's, and where.</summary>
        internal readonly record struct ClientPlan(string Platform, string Folder, bool There);

        /// <summary>The settings the owner has set on the usual server, taken along the first time.</summary>
        private static readonly string[] Settings = { "server_settings.json", "events.json" };

        private readonly GameVersion _game;
        private readonly bool _server;
        private readonly ClientPlan? _client;
        private readonly UI.Language _lang;
        private readonly string? _flashArchive;

        /// <param name="flashArchive">The archive the player downloaded with the 2.07 client in it, to unpack.</param>
        public VersionInstaller(GameVersion game, bool server, bool startServer, ClientPlan? client, UI.Language language,
                                string? flashArchive = null)
        {
            _game = game;
            _flashArchive = flashArchive;
            if (game.IsFlash && flashArchive != null)
                Steps.Add(new("flash-client", UI.SetupTexts.StepClient(language), 20, TimeSpan.FromMinutes(3)));
            _server = server;
            _client = client;
            _lang = language;
            if (game.IsFlash && !FlashClient.RuntimeThere)
                Steps.Add(new("flash-runtime", UI.VersionTexts.StepFlashRuntime(language), 4, TimeSpan.FromMinutes(1)));
            if (server) Steps.Add(new("version-files", UI.VersionTexts.StepFiles(language, game.Client), 3, TimeSpan.FromMinutes(1)));
            if (client is { } c)
                Steps.Add(new("client-download", c.There ? UI.SetupTexts.StepClient(language) : UI.SetupTexts.StepClientDownload(language),
                              30, TimeSpan.FromMinutes(c.There ? 10 : 40)));
            // Where MelonLoader runs by itself; elsewhere the player puts it in, as with the usual version.
            if (OperatingSystem.IsWindows() && !game.UsesClientMods && !game.PlayedByAnyServer)
                Steps.Add(new("version-mod", UI.SetupTexts.StepMods(language), 8, TimeSpan.FromMinutes(5)));
            if (startServer) Steps.Add(new("version-server", UI.SetupTexts.StepServer(language), 2, TimeSpan.FromSeconds(40)));
        }

        public List<SetupStep> Steps { get; } = new();

        /// <summary>The executable of the client fetched, once it is.</summary>
        public string Client { get; private set; } = "";

        public double Fraction
        {
            get
            {
                double total = Steps.Sum(s => s.Weight);
                return total <= 0 ? 0 : Steps.Sum(s => s.Weight * s.Fraction) / total;
            }
        }

        public TimeSpan? Remaining
        {
            get
            {
                TimeSpan sum = TimeSpan.Zero;
                foreach (var step in Steps)
                {
                    if (step.State is StepState.Done or StepState.Skipped) continue;
                    if (step.Remaining is not { } left) return null;
                    sum += left;
                }
                return sum;
            }
        }

        public async Task RunAsync(CancellationToken cancel)
        {
            foreach (var step in Steps)
            {
                step.Start();
                try
                {
                    string done = step.Key switch
                    {
                        "version-files" => await FilesAsync(step, cancel),
                        "client-download" => await ClientAsync(step, _client!.Value, cancel),
                        "version-mod" => await ModAsync(step, cancel),
                        "flash-runtime" => await FlashRuntimeAsync(step, cancel),
                        "flash-client" => await FlashClientAsync(step, cancel),
                        _ => await ServerAsync(step, cancel),
                    };
                    step.Finish(done);
                }
                catch (OperationCanceledException) { step.Fail("—"); throw; }
                catch (Exception ex) { step.Fail(ex.Message); throw; }
            }
        }

        private async Task<string> FilesAsync(SetupStep step, CancellationToken cancel)
        {
            var emulator = VersionSetup.LayoutOf(GameVersion.Stable);
            var target = VersionSetup.LayoutOf(_game);
            var state = Program.Installation?.Load() ?? new InstallState();
            var feed = new ReleaseFeed(state.Repository.Length > 0 ? state.Repository : ReleaseFeed.DefaultRepository, state.Provider);

            var release = await feed.LatestAsync(cancel);
            var asset = release.Asset($"manifest-{_game.Key}-{Installer.Platform}.json")
                        ?? throw new SetupException(UI.VersionTexts.NotInRelease(_lang, release.Tag, _game.Client));
            var manifest = ReleaseManifest.Parse(await Http.Shared.GetStringAsync(asset.Url, cancel));

            await Updater.StopServerAsync(target, cancel);
            await InstallAsync(emulator.Root, target, manifest, release, feed, step, cancel);
            Share(emulator.Root, target.Root, Paths.AuthDb);
            target.Save(new InstallState
            {
                Version = release.Tag, Repository = feed.Repository, Provider = state.Provider, Platform = Installer.Platform,
                Files = manifest.Files.ToDictionary(f => f.Path, f => f.Sha256.ToLowerInvariant(), StringComparer.OrdinalIgnoreCase),
                InstalledAt = DateTime.Now, UpdatedAt = DateTime.Now,
            });
            return target.Root;
        }

        /// <summary>
        /// Every file of the manifest into the version's folder: left when it is already there, copied from the emulator's
        /// when it is the same one, else from the repository or the version's zip. What an older release left goes.
        /// </summary>
        internal static async Task InstallAsync(string emulatorRoot, InstallLayout target, ReleaseManifest manifest, Release release,
                                                ReleaseFeed feed, SetupStep step, CancellationToken cancel)
        {
            string downloads = Path.Combine(target.DownloadsDirectory, release.Tag);
            long total = Math.Max(1, manifest.Files.Sum(f => f.Size)), done = 0;
            var raw = new List<ManifestFile>();
            var packed = new List<ManifestFile>();

            await Task.Run(() =>
            {
                foreach (var file in manifest.Files)
                {
                    cancel.ThrowIfCancellationRequested();
                    string to = Path.Combine(target.Root, file.Path), from = Path.Combine(emulatorRoot, file.Path);
                    if (!Same(to, file))
                    {
                        if (!Same(from, file)) { (file.Raw ? raw : packed).Add(file); continue; }
                        Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                        File.Copy(from, to + ".jondo-new", overwrite: true);
                        ArchiveExtractor.ReplaceFile(to + ".jondo-new", to);
                    }
                    done += file.Size;
                    step.Report(done / (double)total, file.Path);
                }
            }, cancel);

            void Say(string what, long bytes, double speed)
                => step.Report((done + bytes) / (double)total, what + (speed > 0 ? $" · {Format.Speed(speed)}" : ""));

            foreach (var file in raw)
            {
                string to = Path.Combine(target.Root, file.Path);
                Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                await Downloader.DownloadAsync(feed.RawUrl(release.Tag, file.Path), to + ".jondo-new", file.Size, file.Sha256,
                    new Progress<Transfer>(t => Say(file.Path, t.Done, t.BytesPerSecond)), cancel);
                ArchiveExtractor.ReplaceFile(to + ".jondo-new", to);
                done += file.Size;
            }

            if (packed.Count > 0)
            {
                var pack = release.Asset(manifest.Full) ?? throw new SetupException($"Release {release.Tag} has no {manifest.Full}.");
                Directory.CreateDirectory(downloads);
                string zip = Path.Combine(downloads, pack.Name);
                long size = packed.Sum(f => f.Size);
                await Downloader.DownloadAsync(pack.Url, zip, pack.Size, null,
                    new Progress<Transfer>(t => Say($"{pack.Name} · {Format.Bytes(t.Done)} / {Format.Bytes(t.Total)}",
                                                    (long)(size * t.Fraction), t.BytesPerSecond)), cancel);
                await Task.Run(() => ArchiveExtractor.Extract(zip, target.Root, ArchiveExtractor.CommonRoot(zip), null, cancel,
                    onlyThese: packed.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase)), cancel);
                var wrong = packed.FirstOrDefault(f => !Same(Path.Combine(target.Root, f.Path), f));
                if (wrong != null) throw new SetupException($"{pack.Name} did not bring {wrong.Path} as the release says.");
            }

            var wanted = manifest.Files.Select(f => f.Path).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (string gone in target.Load().Files.Keys.Where(p => !wanted.Contains(p) && ReleaseManifest.IsSafeRelativePath(p)))
                try { File.Delete(Path.Combine(target.Root, gone)); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                { Console.WriteLine($"[Version] {gone} could not be removed: {ex.Message}"); }
            target.MarkExecutables();
            if (Directory.Exists(target.DownloadsDirectory)) Directory.Delete(target.DownloadsDirectory, recursive: true);
        }

        /// <summary>The same accounts as the emulator's, and the owner's server settings the first time.</summary>
        internal static void Share(string emulatorRoot, string root, string accounts)
        {
            string databases = Path.Combine(root, Paths.DatabaseFolder);
            Directory.CreateDirectory(databases);
            File.WriteAllText(Path.Combine(databases, Paths.SharedAccountsFile),
                              Path.GetRelativePath(root, accounts).Replace('\\', '/'));
            string config = Path.Combine(root, "config");
            foreach (string name in Settings)
            {
                string from = Path.Combine(emulatorRoot, "config", name), to = Path.Combine(config, name);
                if (!File.Exists(from) || File.Exists(to)) continue;
                Directory.CreateDirectory(config);
                File.Copy(from, to);
            }
        }

        private static bool Same(string path, ManifestFile file)
            => File.Exists(path) && new FileInfo(path).Length == file.Size
               && UpdatePlan.HashOf(path).Equals(file.Sha256, StringComparison.OrdinalIgnoreCase);

        private Task<string> ClientAsync(SetupStep step, ClientPlan plan, CancellationToken cancel)
            => DownloadFailure.ToldAsync(_lang, _game.Client, plan.Platform, cancel, () => FetchClientAsync(step, plan, cancel));

        private async Task<string> FetchClientAsync(SetupStep step, ClientPlan plan, CancellationToken cancel)
        {
            var retrying = DownloadFailure.Telling(step, _lang, _game.Client, plan.Platform);
            var reading = new Progress<PackProgress>(p => step.Report(0, UI.SetupTexts.ReadingFileList(_lang, p.Fraction)));
            step.Say(UI.SetupTexts.FromAnkama(_lang, _game.Client, plan.Platform));
            if (!await ClientCdn.IsServedAsync(Http.Shared, _game.Client, plan.Platform, cancel, retrying))
                throw new SetupException(UI.SetupTexts.ClientNotOnCdn(_lang, _game.Client, plan.Platform));
            if (!plan.There)
            {
                var manifest = await ClientCdn.ManifestAsync(Http.Shared, _game.Client, plan.Platform, reading, cancel, retrying);
                long needed = ClientCdn.SpaceNeeded(ClientCdn.Size(manifest));
                long free = new DriveInfo(Path.GetPathRoot(Path.GetFullPath(plan.Folder))!).AvailableFreeSpace;
                if (free < needed) throw new SetupException(UI.SetupTexts.NotEnoughSpace(_lang, Format.Bytes(needed), Format.Bytes(free)));
            }
            Client = await ClientCdn.FetchAsync(Http.Shared, _game.Client, plan.Platform, plan.Folder, reading,
                                                Installer.FromCdn(step, _lang), cancel, retrying);
            if (!_game.UsesClientMods && !_game.PlayedByAnyServer) new ClientInstallation(Client).Configure();
            return plan.Folder;
        }

        /// <summary>
        /// MelonLoader and the version's own mod into its client, with the long first run. The game is played without
        /// them, so what goes wrong here is said and does not stop the rest.
        /// </summary>
        private async Task<string> ModAsync(SetupStep step, CancellationToken cancel)
        {
            string client = Client.Length > 0 ? Client : LauncherService.ResolveClient(_game);
            if (client.Length == 0 || VersionSetup.OwnModRoot(_game) is not { } root) return UI.VersionTexts.NoMod(_lang);
            string clientRoot = Path.GetDirectoryName(Path.GetFullPath(client))!;
            string downloads = new InstallLayout(root).DownloadsDirectory;
            try
            {
                if (!MelonLoaderSetup.IsInstalled(clientRoot))
                {
                    Directory.CreateDirectory(downloads);
                    await MelonLoaderSetup.DownloadAsync(downloads, Installer.Scaled(step, 0, 0.15), cancel);
                    await Task.Run(() => MelonLoaderSetup.Unpack(downloads, clientRoot, Installer.Scaled(step, 0.15, 0.2), cancel), cancel);
                }
                BundledClientMods.InstallRequiredClientDll(root, clientRoot);
                if (!MelonLoaderSetup.IsGenerated(clientRoot))
                    await MelonLoaderSetup.GenerateAsync(client, root,
                        (done, stage) => step.Report(0.2 + 0.8 * done, UI.SetupTexts.GenerationStage(_lang, stage)), cancel);
                return ClientModManifest.RequiredClientDll;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Console.WriteLine($"[Version] The mod of {_game.Client} could not be installed: {ex.Message}");
                return UI.VersionTexts.ModFailed(_lang);
            }
            finally
            {
                if (Directory.Exists(downloads)) Directory.Delete(downloads, recursive: true);
            }
        }

        /// <summary>Where the 2.07 client goes: beside the emulator, where the other clients are looked for.</summary>
        public static string FlashClientFolder
            => Path.Combine(Path.GetDirectoryName(VersionSetup.LayoutOf(GameVersion.Stable).Root.TrimEnd(Path.DirectorySeparatorChar))!,
                            "Cliente " + GameVersion.Flash.Client);

        private async Task<string> FlashClientAsync(SetupStep step, CancellationToken cancel)
        {
            string folder = FlashClientFolder;
            long needed = FlashClient.ClientSize + (64L << 20);
            long free = new DriveInfo(Path.GetPathRoot(folder)!).AvailableFreeSpace;
            if (free < needed) throw new SetupException(UI.SetupTexts.NotEnoughSpace(_lang, Format.Bytes(needed), Format.Bytes(free)));
            Client = await Task.Run(() => FlashClient.Unpack(_flashArchive!, folder,
                new Progress<Transfer>(t => step.Report(t.Fraction, $"{Format.Bytes(t.Done)} / {Format.Bytes(t.Total)}")), cancel), cancel);
            return folder;
        }

        private Task<string> FlashRuntimeAsync(SetupStep step, CancellationToken cancel)
            => DownloadFailure.ToldAsync(_lang, _game.Client, "air", cancel, async () =>
            {
                await FlashClient.DownloadRuntimeAsync(step, cancel, DownloadFailure.Telling(step, _lang, _game.Client, "air", DownloadFailure.GitHubHost));
                return FlashClient.Folder;
            }, DownloadFailure.GitHubHost);

        private async Task<string> ServerAsync(SetupStep step, CancellationToken cancel)
        {
            step.Say(UI.SetupTexts.ServerStarting(_lang));
            if (!await VersionSetup.OpenServerAsync(_game, cancel)) throw new SetupException(UI.VersionTexts.ServerDidNotOpen(_lang, _game.Client));
            return UI.SetupTexts.ServerOnline(_lang);
        }
    }
}
