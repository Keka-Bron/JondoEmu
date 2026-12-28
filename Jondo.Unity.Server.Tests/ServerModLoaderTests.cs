using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Mods;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;
using Xunit;

namespace Jondo.Unity.Server.Tests;

public sealed class ServerModLoaderTests : IDisposable
{
    private const string AssemblyFile = "Fixture.ServerMod.dll";
    private const string DependencyFile = "Fixture.ServerModDependency.dll";
    private readonly DirectoryInfo _root = Directory.CreateTempSubdirectory();
    private readonly List<string> _messages = [];

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Active_package_client_assets_keep_localized_metadata_without_rejecting_older_descriptions(bool localized)
    {
        InstallFixture("localized", "Client.dll", [1]);
        string path = Path.Combine(_root.FullName, "localized", "manifest.json");
        var metadata = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(path))!;
        metadata["description"] = localized
            ? new System.Text.Json.Nodes.JsonObject { ["fr"] = "Description du mod" }
            : System.Text.Json.Nodes.JsonValue.Create("Older description");
        metadata["settings"] = new System.Text.Json.Nodes.JsonObject
        {
            ["title"] = new System.Text.Json.Nodes.JsonObject { ["fr"] = "Mod localisé" },
        };
        File.WriteAllText(path, metadata.ToJsonString());

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.localized"], _messages.Add);
        var asset = Assert.Single(mods.ClientAssets);
        Assert.Equal("fixture.localized", asset.Id);
        if (localized) Assert.Equal("Description du mod", asset.Description!["fr"]);
        else
        {
            Assert.Null(asset.Description);
            Assert.Contains(_messages, message => message.Contains("Could not read localized description"));
        }
        Assert.Equal("Mod localisé", asset.Title!["fr"]);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void InitializesExternalAssemblyWithSharedContractAndPrivateDependency(bool includeDepsFile)
    {
        var package = CreatePackage("external", serverAssembly: $"lib/{AssemblyFile}", clientAsset: "client.dat");
        string lib = Directory.CreateDirectory(Path.Combine(package, "lib")).FullName;
        CopyFixture(AssemblyFile, lib);
        CopyFixture(DependencyFile, lib);
        if (includeDepsFile)
            CopyFixture("Fixture.ServerMod.deps.json", lib);
        string hostContract = typeof(IServerMod).Assembly.Location;
        File.Copy(hostContract, Path.Combine(lib, Path.GetFileName(hostContract)));
        File.WriteAllText(Path.Combine(package, "client.dat"), "fixture client asset");
        CreatePackage("broken");

        using var mods = ServerModLoader.Load(_root.FullName, ["Fixture.External"], _messages.Add);

        Assert.Empty(mods.ClientAssets);
        Assert.Contains("[Server mods] external (fixture.external): fixture initialized through its private dependency", _messages);
        Assert.Contains("[Server mods] external (fixture.external) initialized (version 1.0.0).", _messages);
        Assert.DoesNotContain(_messages, message => message.Contains("fixture.broken"));
        Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies,
            assembly => assembly.GetName().Name is "Fixture.ServerMod" or "Fixture.ServerModDependency");
        Assert.DoesNotContain(typeof(ServerModLoader).Assembly.GetReferencedAssemblies(),
            assembly => assembly.Name is "Fixture.ServerMod" or "Fixture.ServerModDependency" or "Headhunters" or "Headhunters.Server" or "Heroes" or "Heroes.Server");
    }

    [Fact]
    public async Task DroppedDllLoadsWithPackagesInConfiguredOrderAfterRestart()
    {
        const string file = "Dropped.DLL";
        InstallFixture("package");
        string path = Path.Combine(_root.FullName, file);
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ServerModFixture", AssemblyFile), path);
        CopyFixture(DependencyFile, _root.FullName);
        File.WriteAllBytes(Path.Combine(_root.FullName, "JondoFix.dll"), [1]);
        var installed = ServerModLoader.ListInstalled(_root.FullName);
        Assert.Contains(installed, mod => mod.Id == file && mod.IsStandalone);
        Assert.DoesNotContain(installed, mod => mod.Id is "JondoFix.dll" or DependencyFile);

        Task Start(string json) => Program.RunEmulationAsync(_root.FullName, ServerSettings.Read(json),
            new TaskCompletionSource().Task, (mods, catalog) =>
            {
                Assert.Empty(mods.ClientAssets);
                Assert.Empty(catalog.CreateManifest().Mods);
                _messages.Add("ready");
                return Task.CompletedTask;
            }, () => { }, _messages.Add);

        await Start("""{"ServerMods":["fixture.package"]}""");
        Assert.DoesNotContain(_messages, message => message.Contains(file));
        _messages.Clear();

        await Start("""{"ServerMods":["dropped.dll","fixture.package","DROPPED.DLL"]}""");
        Assert.Equal([
            "[Server mods] Dropped.DLL initialized.",
            "[Server mods] package (fixture.package) initialized (version 1.0.0).",
            "ready"
        ], _messages.Where(message => message.EndsWith("initialized.") || message.Contains("initialized (version") || message == "ready"));
        Assert.Contains("[Server mods] Dropped.DLL: fixture stopped", _messages);
        File.Delete(path);
    }

    [Fact]
    public void A_single_file_mod_installs_under_its_embedded_id_and_stays_on_the_server()
    {
        const string file = "Fixture.SingleFileMod.dll";
        CopyFixture(file, _root.FullName);
        var metadata = Assert.Single(ServerModLoader.ListInstalled(_root.FullName));
        Assert.Equal("fixture.single", metadata.Id);
        Assert.Equal("Example Studio", metadata.Author);
        Assert.Equal(file, metadata.ServerFile);

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.single"], _messages.Add);
        Assert.True(mods.ActiveMods()["fixture.single"]);
        Assert.False(mods.ActiveMods().ContainsKey("fixture.absent"));
        Assert.Contains(_messages, message => message.EndsWith("inline default=bonjour"));
        var catalog = new ClientModCatalog(_root.FullName, [file], mods.ClientAssets);
        Assert.Empty(catalog.CreateManifest().Mods);
        Assert.Null(catalog.OpenDownload(file));
        mods.Dispose();
        Assert.Empty(mods.ActiveMods());
    }

    [Fact]
    public void The_dynamic_economy_mod_built_from_source_keeps_its_embedded_manifest()
    {
        const string file = "DynamicEconomy.dll";
        CopyFixture(file, _root.FullName);
        var metadata = Assert.Single(ServerModLoader.ListInstalled(_root.FullName));
        Assert.Equal("dynamic-economy", metadata.Id);
        Assert.Equal("Koalition", metadata.Author);
        Assert.Equal(file, metadata.ServerFile);
    }

    [Fact]
    public void RejectsIdSharedByPackageAndStandaloneDll()
    {
        CreatePackage("package", id: "fixture.servermod.dll");
        CopyFixture(AssemblyFile, _root.FullName);

        Assert.Empty(ServerModLoader.ListInstalled(_root.FullName));
        using var mods = ServerModLoader.Load(_root.FullName, [AssemblyFile], _messages.Add);
        Assert.Contains("Duplicate mod ID", mods.StartupIssues[AssemblyFile].Message);
    }

    [Fact]
    public async Task ClientEndpointsPublishOnlyActiveDeclaredDllsAndConfiguredStandaloneMods()
    {
        File.WriteAllBytes(Path.Combine(_root.FullName, "JondoFix.dll"), [1]);
        File.WriteAllBytes(Path.Combine(_root.FullName, "Shared.dll"), [2]);
        File.WriteAllBytes(Path.Combine(_root.FullName, "Standalone.dll"), [3]);
        InstallFixture("z-first", "client/Shared.dll", [4, 5]);
        InstallFixture("a-second", "client/shared.dll", [6]);
        InstallFixture("extra", "client/Extra.dll", [7]);
        InstallFixture("disabled", "client/Disabled.dll", [8]);
        InstallFixture("server-only");
        var installed = Assert.Single(ServerModLoader.ListInstalled(_root.FullName), mod => mod.Id == "fixture.z-first");
        Assert.Equal("1.0.0", installed.Version);
        Assert.Equal("Shared.dll", installed.ClientAsset);
        string[] standalone = ["JondoFix.dll", "Shared.dll", "Standalone.dll", AssemblyFile];

        using var mods = ServerModLoader.Load(_root.FullName,
            ["fixture.z-first", "fixture.a-second", "fixture.extra", "fixture.server-only"], _messages.Add);
        var catalog = new ClientModCatalog(_root.FullName, standalone, mods.ClientAssets);
        int port;
        using (var probe = new TcpListener(IPAddress.Loopback, 0))
        {
            probe.Start();
            port = ((IPEndPoint)probe.LocalEndpoint).Port;
        }
        using var listener = new HttpListener();
        string address = $"http://localhost:{port}/";
        listener.Prefixes.Add(address);
        listener.Start();
        using var http = new HttpClient { BaseAddress = new Uri(address), Timeout = TimeSpan.FromSeconds(10) };

        async Task<HttpResponseMessage> Get(string path)
        {
            Task<HttpResponseMessage> pending = http.GetAsync(path);
            var request = await listener.GetContextAsync().WaitAsync(http.Timeout);
            await HaapiServer.HandleHaapiRequestAsync(request, catalog).WaitAsync(http.Timeout);
            return await pending;
        }

        string route = ClientModManifest.Route;
        using var response = await Get(route);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        var manifest = (await response.Content.ReadFromJsonAsync<ClientModManifest>())!;
        Assert.Equal(["Shared.dll", "Standalone.dll", "Extra.dll"], manifest.Mods.Select(mod => mod.Name));

        using var download = await Get(route + "/Shared.dll");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.True(download.Headers.CacheControl?.NoStore);
        Assert.Equal("application/octet-stream", download.Content.Headers.ContentType?.MediaType);
        byte[] bytes = await download.Content.ReadAsByteArrayAsync();
        Assert.Equal(new byte[] { 4, 5 }, bytes);
        Assert.Equal(bytes.Length, manifest.Mods[0].Size);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(bytes)), manifest.Mods[0].Sha256);

        using var fix = await Get(route + "/JondoFix.dll");
        Assert.Equal(HttpStatusCode.NotFound, fix.StatusCode);
        using var extra = await Get(route + "/Extra.dll");
        Assert.Equal(HttpStatusCode.OK, extra.StatusCode);
        Assert.Equal(new byte[] { 7 }, await extra.Content.ReadAsByteArrayAsync());

        foreach (string name in new[] { AssemblyFile, DependencyFile, "manifest.json", "client/Extra.dll", "shared.dll", "Disabled.dll" })
        {
            using var rejected = await Get(route + "/" + name);
            Assert.Equal(HttpStatusCode.NotFound, rejected.StatusCode);
        }

        File.Delete(Path.Combine(_root.FullName, "z-first", "client", "Shared.dll"));
        using var unavailable = await Get(route + "/Shared.dll");
        Assert.Equal(HttpStatusCode.NotFound, unavailable.StatusCode);
        Assert.DoesNotContain(catalog.CreateManifest().Mods, mod => mod.Name.Equals("Shared.dll", StringComparison.OrdinalIgnoreCase));

        using var disabled = ServerModLoader.Load(_root.FullName, [], _messages.Add);
        var legacy = new ClientModCatalog(_root.FullName, standalone, disabled.ClientAssets);
        using var fallback = legacy.OpenDownload("Shared.dll");
        Assert.NotNull(fallback);
        Assert.Equal(2, fallback.ReadByte());
    }

    [Fact]
    public void RejectsClientAssetUsedAsPrivateServerDependency()
    {
        string package = CreatePackage("private", clientAsset: DependencyFile);
        CopyFixture(AssemblyFile, package);
        CopyFixture(DependencyFile, package);

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.private"], _messages.Add);
        Assert.Contains("'clientAsset' cannot be a private server dependency", _messages[^1]);
        Assert.False(mods.StartupIssues["fixture.private"].Skipped);
    }

    [Fact]
    public void RejectsAllPackagesWithTheSameIdIgnoringCase()
    {
        CreatePackage("first", id: "fixture.duplicate");
        CreatePackage("second", id: "Fixture.Duplicate");

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.duplicate"], _messages.Add);
        Assert.Contains("Server mod 'fixture.duplicate' failed to start: Duplicate mod ID", Assert.Single(_messages));
        Assert.Contains("first, second", mods.StartupIssues["fixture.duplicate"].Message);
    }

    [Theory]
    [InlineData(ServerModApi.Version - 1, AssemblyFile, null, "Expected 'serverApiVersion'")]
    [InlineData(ServerModApi.Version, "missing.dll", null, "'serverAssembly' file 'missing.dll' was not found")]
    [InlineData(ServerModApi.Version, AssemblyFile, "missing.dat", "'clientAsset' file 'missing.dat' was not found")]
    [InlineData(ServerModApi.Version, "../outside.dll", null, "'serverAssembly' must be a package-relative file path")]
    [InlineData(ServerModApi.Version, "C:\\outside.dll", null, "'serverAssembly' must be a package-relative file path")]
    [InlineData(ServerModApi.Version, AssemblyFile, "..\\outside.dat", "'clientAsset' must be a package-relative file path")]
    [InlineData(ServerModApi.Version, AssemblyFile, AssemblyFile, "'clientAsset' cannot be the server assembly")]
    public void RejectsInvalidPackages(int api, string serverAssembly, string? clientAsset, string error)
    {
        string package = CreatePackage("bad", api: api, serverAssembly: serverAssembly, clientAsset: clientAsset);
        CopyFixture(AssemblyFile, package);

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.bad"], _messages.Add);
        Assert.StartsWith(error, mods.StartupIssues["fixture.bad"].Message);
    }

    [Fact]
    public void ReportsMalformedManifestAndMissingEntryPoint()
    {
        string malformed = Directory.CreateDirectory(Path.Combine(_root.FullName, "bad-json")).FullName;
        File.WriteAllText(Path.Combine(malformed, "manifest.json"), "{");
        string package = CreatePackage("no-entry", serverAssembly: DependencyFile);
        CopyFixture(DependencyFile, package);

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.no-entry"], _messages.Add);
        Assert.StartsWith("[Server mods] bad-json error:", _messages[0]);
        Assert.Contains("Expected exactly one public IServerMod", mods.StartupIssues["fixture.no-entry"].Message);
    }

    [Fact]
    public void ReportsMissingPrivateDependencyWithModId()
    {
        string package = CreatePackage("missing-dependency");
        CopyFixture(AssemblyFile, package);

        using var mods = ServerModLoader.Load(_root.FullName, ["fixture.missing-dependency"], _messages.Add);
        Assert.Contains("Server mod 'fixture.missing-dependency' failed to start:", _messages[^1]);
        Assert.Contains("Fixture.ServerModDependency", mods.StartupIssues["fixture.missing-dependency"].Message);
    }

    [Fact]
    public async Task DefaultSettingsReportMissingPackagesAndStartWithoutModRoutes()
    {
        string missingRoot = Path.Combine(_root.FullName, "mods");
        await Program.RunEmulationAsync(missingRoot, ServerSettings.Read("{}"),
            new TaskCompletionSource().Task, (mods, catalog) =>
            {
                Assert.False(mods.ControlRoutes.TryGet("/api/fixture/status", out _));
                Assert.Empty(mods.ClientAssets);
                Assert.Empty(catalog.CreateManifest().Mods);
                _messages.Add("ready");
                return Task.CompletedTask;
            }, () => _messages.Add("host stopped"), _messages.Add);

        Assert.Equal([
            $"[Server mods] heroes: package not found in '{missingRoot}'; skipped. Stage it with: dotnet build Heroes.Server -p:StageServerMod=true",
            $"[Server mods] headhunters: package not found in '{missingRoot}'; skipped. Stage it with: dotnet build Headhunters.Server -p:StageServerMod=true",
            "ready",
            "host stopped"
        ], _messages);
    }

    [Fact]
    public void DiscoveryIoErrorIsReportedAndOnlyThrowsInFailFastMode()
    {
        string path = Path.Combine(_root.FullName, new string('x', 32_768));
        var settings = new ServerSettings { ServerMods = ["fixture.first", "fixture.second"] };
        using var mods = ServerModLoader.LoadConfigured(path, settings, _messages.Add);

        Assert.Empty(mods.ClientAssets);
        Assert.Equal(2, mods.StartupIssues.Count);
        Assert.All(mods.StartupIssues.Values, issue => Assert.False(issue.Skipped));
        Assert.StartsWith("[Server mods] Could not read mods directory", Assert.Single(_messages));

        settings.FailOnServerModError = true;
        var exception = Assert.ThrowsAny<InvalidOperationException>(() =>
            ServerModLoader.LoadConfigured(path, settings, _ => { }));
        Assert.IsAssignableFrom<IOException>(exception.InnerException);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task MissingConfiguredPackagesDoNotPreventAdmission(bool firstPresent, bool secondPresent)
    {
        var expected = new List<string>();
        if (firstPresent)
        {
            InstallFixture("first", "First.dll", [1]);
            expected.Add("First.dll");
        }
        if (secondPresent)
        {
            InstallFixture("second", "Second.dll", [2]);
            expected.Add("Second.dll");
        }

        await Program.RunEmulationAsync(_root.FullName,
            new ServerSettings { ServerMods = ["fixture.first", "fixture.second"] },
            new TaskCompletionSource().Task, (mods, catalog) =>
            {
                Assert.Equal(expected, mods.ClientAssets.Select(asset => Path.GetFileName(asset.RelativePath)));
                Assert.Equal(expected, catalog.CreateManifest().Mods.Select(mod => mod.Name));
                _messages.Add("ready");
                return Task.CompletedTask;
            }, () => _messages.Add("host stopped"), _messages.Add);

        Assert.Contains("ready", _messages);
        int hostStopped = _messages.IndexOf("host stopped");
        Assert.True(hostStopped > _messages.IndexOf("ready"));
        Assert.DoesNotContain(_messages.Take(hostStopped), message => message.EndsWith("fixture stopped"));
        Assert.Equal(!firstPresent, _messages.Any(message => message.Contains("fixture.first: package not found")));
        Assert.Equal(!secondPresent, _messages.Any(message => message.Contains("fixture.second: package not found")));
    }

    [Fact]
    public async Task EnabledPackagesStartBeforeAdmissionAndStopOnceAfterHostTeardown()
    {
        InstallFixture("z-first");
        InstallFixture("a-second");
        InstallFixture("disabled");
        var settings = ServerSettings.Read("""{"ServerMods":["fixture.z-first","FIXTURE.A-SECOND"]}""");
        var shutdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        Task run = Program.RunEmulationAsync(_root.FullName, settings, shutdown.Task, (_, _) =>
        {
            _messages.Add("ready");
            return shutdown.Task;
        }, () => _messages.Add("host stopped"), _messages.Add);

        Assert.Equal([
            "[Server mods] z-first (fixture.z-first): fixture initialized through its private dependency",
            "[Server mods] z-first (fixture.z-first) initialized (version 1.0.0).",
            "[Server mods] a-second (fixture.a-second): fixture initialized through its private dependency",
            "[Server mods] a-second (fixture.a-second) initialized (version 1.0.0).",
            "ready"
        ], _messages);

        Parallel.For(0, 8, _ => shutdown.TrySetResult());
        await run.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([
            "host stopped",
            "[Server mods] a-second (fixture.a-second): fixture stopped",
            "[Server mods] a-second (fixture.a-second): second resource released",
            "[Server mods] a-second (fixture.a-second): first resource released",
            "[Server mods] z-first (fixture.z-first): fixture stopped",
            "[Server mods] z-first (fixture.z-first): second resource released",
            "[Server mods] z-first (fixture.z-first): first resource released"
        ], _messages.Skip(5));
    }

    [Fact]
    public async Task PartialStartupRollsBackBeforeHostTeardownAndUsesStartupFailureFormat()
    {
        InstallFixture("first");
        string broken = CreatePackage("broken");
        CopyFixture(AssemblyFile, broken);
        InstallFixture("later");

        var exception = await Assert.ThrowsAnyAsync<InvalidOperationException>(() =>
            Program.RunEmulationAsync(_root.FullName,
                new ServerSettings
                {
                    ServerMods = ["fixture.first", "fixture.broken", "fixture.later"], FailOnServerModError = true,
                },
                new TaskCompletionSource().Task, (_, _) => throw new Xunit.Sdk.XunitException("Listeners started"),
                () => _messages.Add("host stopped"), _messages.Add));

        string failure = Program.StartupFailure(exception);
        Assert.Contains("Fatal error while starting Jondo Server", failure);
        Assert.Contains("Server mod 'fixture.broken' failed to start:", failure);
        Assert.Contains("Fixture.ServerModDependency", failure);
        Assert.Equal([
            "[Server mods] first (fixture.first): fixture initialized through its private dependency",
            "[Server mods] first (fixture.first) initialized (version 1.0.0).",
            "[Server mods] broken (fixture.broken): second resource released",
            "[Server mods] broken (fixture.broken): first resource released",
            "[Server mods] first (fixture.first): fixture stopped",
            "[Server mods] first (fixture.first): second resource released",
            "[Server mods] first (fixture.first): first resource released",
            "host stopped"
        ], _messages);
    }

    [Fact]
    public async Task FailedInitializationSkipsDependentsAndStillReachesAdmission()
    {
        InstallFixture("broken");
        File.Delete(Path.Combine(_root.FullName, "broken", DependencyFile));
        InstallFixture("dependent", dependencies: ["Fixture.Broken"]);
        InstallFixture("transitive", dependencies: ["fixture.dependent"]);
        InstallFixture("healthy", "Healthy.dll", [1]);

        await Program.RunEmulationAsync(_root.FullName,
            ServerSettings.Read("""{"ServerMods":["fixture.transitive","fixture.healthy","fixture.broken","fixture.dependent"]}"""),
            new TaskCompletionSource().Task, (mods, catalog) =>
            {
                Assert.False(mods.StartupIssues["fixture.broken"].Skipped);
                Assert.True(mods.StartupIssues["fixture.dependent"].Skipped);
                Assert.True(mods.StartupIssues["fixture.transitive"].Skipped);
                Assert.Equal("Healthy.dll", Assert.Single(catalog.CreateManifest().Mods).Name);
                _messages.Add("ready");
                return Task.CompletedTask;
            }, () => _messages.Add("host stopped"), _messages.Add);

        Assert.Contains("ready", _messages);
        Assert.DoesNotContain(_messages, message => message.Contains("transitive (fixture.transitive)"));
        Assert.Contains("[Server mods] broken (fixture.broken): first resource released", _messages);
    }

    [Fact]
    public void FailedGameplayRemovesDependentRoutesAndAssetsBeforeHealthyGameplayStarts()
    {
        InstallFixture("broken", "Broken.dll", [1]);
        InstallFixture("dependent", "Dependent.dll", [2], dependencies: ["fixture.broken"]);
        InstallFixture("healthy", "Healthy.dll", [3]);
        var settings = new ServerSettings { ServerMods = ["fixture.dependent", "fixture.healthy", "fixture.broken"] };
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, settings, _messages.Add,
            id => new GameplayFixture(id, _messages));

        mods.StartGameplay();

        Assert.False(mods.StartupIssues["fixture.broken"].Skipped);
        Assert.True(mods.StartupIssues["fixture.dependent"].Skipped);
        Assert.False(mods.ControlRoutes.TryGet("/api/fixture.broken", out _));
        Assert.False(mods.ControlRoutes.TryGet("/api/fixture.dependent", out _));
        Assert.True(mods.ControlRoutes.TryGet("/api/fixture.healthy", out _));
        Assert.Equal("Healthy.dll", Assert.Single(mods.ClientAssets).Name);
        Assert.Equal([
            "fixture.broken gameplay", "fixture.dependent stopped", "fixture.broken stopped", "fixture.healthy gameplay",
        ], _messages.Where(message => !message.StartsWith("[Server mods]")));
    }

    [Fact]
    public void A_mod_gets_its_installation_folder_and_a_separate_data_directory()
    {
        string package = CreatePackage("with-files", author: "Example author");
        CreatePackage("CONFIG");
        CreatePackage("data");
        CopyFixture(AssemblyFile, package);
        CopyFixture(DependencyFile, package);
        CopyFixture(AssemblyFile, _root.FullName);
        var installed = ServerModLoader.ListInstalled(_root.FullName);
        Assert.Equal(2, installed.Length);
        Assert.Equal("Example author", Assert.Single(installed, mod => mod.Id == "fixture.with-files").Author);
        Assert.Null(Assert.Single(installed, mod => mod.IsStandalone).Author);
        var folders = new Dictionary<string, (string Package, string Data)>();
        var settings = new ServerSettings { ServerMods = ["fixture.with-files", AssemblyFile] };
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, settings, _messages.Add,
            id => new FolderFixture(host => folders[id] = (host.PackageDirectory, host.DataDirectory)));

        Assert.Equal((package, Path.Combine(_root.FullName, "data", "fixture.with-files")), folders["fixture.with-files"]);
        Assert.Equal((_root.FullName, Path.Combine(_root.FullName, "data", AssemblyFile)), folders[AssemblyFile]);
    }

    private sealed class FolderFixture(Action<IServerModHost> seen) : IServerMod
    {
        public void Initialize(IServerModHost host) => seen(host);
    }

    private sealed class GameplayFixture(string id, List<string> messages) : IServerMod
    {
        public void Initialize(IServerModHost host) =>
            host.RegisterAuthenticatedControlRoute($"/api/{id}", _ => new(200, "{}"));

        public void StartGameplay()
        {
            messages.Add($"{id} gameplay");
            if (id == "fixture.broken") throw new InvalidOperationException("Gameplay failed.");
        }

        public void Shutdown() => messages.Add($"{id} stopped");
    }

    [Fact]
    public async Task ShutdownDuringPluginInitializationSkipsAdmissionAndCleansUp()
    {
        InstallFixture("first");
        var shutdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await Program.RunEmulationAsync(_root.FullName,
            new ServerSettings { ServerMods = ["fixture.first"] }, shutdown.Task,
            (_, _) => throw new Xunit.Sdk.XunitException("Listeners started"), () => _messages.Add("host stopped"),
            message =>
            {
                _messages.Add(message);
                if (message.Contains("private dependency")) shutdown.TrySetResult();
            });

        Assert.Equal("host stopped", _messages[2]);
        Assert.Equal("[Server mods] first (fixture.first): fixture stopped", _messages[3]);
    }

    [Fact]
    public void SettingsCopyAndSavePreserveEnabledIdsAndTrackDifferences()
    {
        Assert.Empty(ServerSettings.Read("""{"ServerMods":null}""").ServerMods);
        var running = ServerSettings.Read("""{"ServerMods":["fixture.running"]}""");
        var edited = running.Copy();
        edited.ServerMods[0] = "fixture.next";
        Assert.Equal(["fixture.running"], running.ServerMods);
        Assert.Equal(["fixture.next"], ServerSettings.Read(JsonSerializer.Serialize(edited)).ServerMods);
        Assert.True(edited.DiffersFrom(running));
    }

    [Fact]
    public void LegacyHeadhuntersSettingsMoveToTheEnglishId()
    {
        var settings = ServerSettings.Read(
            """{"ServerMods":["heroes","cazacabezas"],"ClientMods":["Cazacabezas.dll"],"Cazacabezas":{"Enabled":true}}""");

        Assert.Equal(["heroes", "headhunters"], settings.ServerMods);
        Assert.Equal(["Headhunters.dll"], settings.ClientMods);
        Assert.True(settings.ModSettings["headhunters"].GetProperty("Enabled").GetBoolean());
        Assert.False(settings.ModSettings.ContainsKey("cazacabezas"));
    }

    [Theory]
    [InlineData("""{}""", "heroes", "headhunters")]
    [InlineData("""{"heroMode":true}""", "heroes", "headhunters")]
    [InlineData("""{"heroMode":false}""", "headhunters")]
    [InlineData("""{"HeroMode":true,"ServerMods":["fixture.first"]}""", "fixture.first", "heroes")]
    [InlineData("""{"HeroMode":true,"ServerMods":["HEROES"]}""", "HEROES")]
    [InlineData("""{"serverMods":[],"HeroMode":false}""")]
    [InlineData("""{"ServerMods":[]}""")]
    public void SettingsMigrateLegacyHeroModeAndRespectExplicitSelections(string json, params string[] expected)
    {
        Assert.Equal(["heroes", "headhunters"], new ServerSettings().ServerMods);
        var settings = ServerSettings.Read(json);
        Assert.Equal(expected, settings.ServerMods);
        settings.ServerMods = [];
        Assert.Empty(ServerSettings.Read(JsonSerializer.Serialize(settings)).ServerMods);
    }

    [Theory]
    [InlineData("""{"LegacyActive":true,"LegacyDelay":9}""", null)]
    [InlineData("""{"ServerMods":["fixture.configuration"],"LegacyActive":true,"LegacyDelay":9}""", 9)]
    [InlineData("""{"ServerMods":["fixture.configuration"],"LegacyActive":false,"LegacyDelay":9}""", null)]
    [InlineData("""{"ServerMods":["fixture.configuration"],"LegacyActive":false,"LegacyDelay":9,"Fixture.Configuration":{"Enabled":true,"Delay":12}}""", 12)]
    [InlineData("""{"ServerMods":["fixture.configuration"],"LegacyActive":true,"fixture.configuration":{"Enabled":false,"Delay":12}}""", null)]
    public void PackageSettingsRespectSelectionActivationAndNestedOverrides(string json, int? expectedDelay)
    {
        var schema = new
        {
            activationSetting = "Enabled",
            fields = new object[]
            {
                new { key = "Enabled", legacyKey = "LegacyActive", @default = true },
                new { key = "Delay", legacyKey = "LegacyDelay", @default = 3 },
            }
        };
        var package = CreatePackage("configuration", clientAsset: "Fixture.Client.dll", settings: schema);
        CopyFixture(AssemblyFile, package);
        File.WriteAllBytes(Path.Combine(package, "Fixture.Client.dll"), [1]);
        var settings = ServerSettings.Read(json);
        var fixture = new ConfigurableFixture();
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, settings, _messages.Add, _ => fixture);

        Assert.Equal(expectedDelay, fixture.Delay);
        Assert.Equal(expectedDelay.HasValue, mods.ControlRoutes.TryGet(ConfigurableFixture.StatusRoute, out _));
        Assert.Equal(expectedDelay.HasValue ? 1 : 0, mods.ClientAssets.Length);
        Assert.Equal(expectedDelay.HasValue, mods.ActiveMods().ContainsKey("fixture.configuration"));
    }

    /// <summary>
    /// Saved settings reach a running package at once when it applies them; a refusal, a failure or an activation change
    /// leaves them waiting for a restart, and the package keeps the settings it runs with.
    /// </summary>
    [Fact]
    public void Saved_settings_reach_a_running_package_unless_it_asks_for_a_restart()
    {
        var schema = new
        {
            activationSetting = "Enabled",
            fields = new object[]
            {
                new { key = "Enabled", @default = true },
                new { key = "Delay", @default = 3, minimum = 0, maximum = 10, step = 1 },
            }
        };
        var package = CreatePackage("live", settings: schema);
        CopyFixture(AssemblyFile, package);
        var running = ServerSettings.Read("""{ "ServerMods": ["fixture.live"] }""");
        var fixture = new LiveFixture();
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, running, _messages.Add, _ => fixture);
        var packages = ServerModLoader.ListInstalled(_root.FullName);
        var configuration = packages.Single(mod => mod.Id == "fixture.live").Configuration!;
        ServerSettings Saved(Action<ServerSettings> change) { var saved = running.Copy(); change(saved); return saved; }

        var accepted = Saved(s => ServerModConfiguration.Set(s, configuration, "Delay", 7));
        Assert.Equal(["fixture.live"], ServerModLiveSettings.Apply(accepted, running, mods, packages));
        Assert.Equal(7, fixture.Host!.Settings.GetProperty("Delay").GetInt32());
        Assert.False(accepted.DiffersFrom(running));
        Assert.Contains("[Server mods] live (fixture.live): settings applied without a restart.", _messages);

        fixture.Accept = false;
        var refused = Saved(s => ServerModConfiguration.Set(s, configuration, "Delay", 9));
        Assert.Empty(ServerModLiveSettings.Apply(refused, running, mods, packages));
        Assert.True(refused.DiffersFrom(running));
        Assert.Equal(7, fixture.Host.Settings.GetProperty("Delay").GetInt32());

        fixture.Accept = true;
        fixture.Throw = true;
        Assert.Empty(ServerModLiveSettings.Apply(refused, running, mods, packages));
        Assert.Equal(7, fixture.Host.Settings.GetProperty("Delay").GetInt32());

        fixture.Throw = false;
        int calls = fixture.Calls;
        var deactivated = Saved(s => ServerModConfiguration.Set(s, configuration, "Enabled", false));
        Assert.Empty(ServerModLiveSettings.Apply(deactivated, running, mods, packages));
        Assert.Equal(calls, fixture.Calls);
        Assert.Empty(ServerModLiveSettings.Apply(running.Copy(), running, null, packages));

        // The window's other questions: a verdict before saving, status lines, an action; a failure is reported, not thrown.
        Assert.Null(mods.ValidateSettings("fixture.live", accepted.ModSettings["fixture.live"], "fr"));
        fixture.Refusal = "Délai trop long";
        Assert.Equal("Délai trop long", mods.ValidateSettings("fixture.live", accepted.ModSettings["fixture.live"], "fr"));
        Assert.Equal([new ServerModStatusLine("Delay", "7")], mods.Status("FIXTURE.LIVE", "general", "en"));
        Assert.Equal("ran refresh", mods.RunAction("fixture.live", "refresh", "en"));
        Assert.Equal("item 2469", mods.Label("fixture.live", "items", "2469", "en"));
        Assert.Null(mods.Label("fixture.other", "items", "2469", "en"));
        Assert.Null(mods.RunAction("fixture.other", "refresh", "en"));
        fixture.Throw = true;
        Assert.Equal("broken settings", mods.RunAction("fixture.live", "refresh", "en"));
        Assert.Empty(mods.Status("fixture.live", "general", "en"));
    }

    /// <summary>
    /// A reloadable package and its dependent stop (dependent first) and start again with the saved settings, gameplay
    /// included, without touching another package; a package that does not declare reloadable is never reloaded.
    /// </summary>
    [Fact]
    public void A_reloadable_package_and_its_dependents_reload_with_the_saved_settings()
    {
        var schema = new { fields = new object[] { new { key = "Delay", @default = 3, minimum = 0, maximum = 10, step = 1 } } };
        CopyFixture(AssemblyFile, CreatePackage("base", settings: schema, reloadable: true));
        CopyFixture(AssemblyFile, CreatePackage("child", dependencies: ["fixture.base"], reloadable: true));
        CopyFixture(AssemblyFile, CreatePackage("other"));
        var running = ServerSettings.Read("""{ "ServerMods": ["fixture.base", "fixture.child", "fixture.other"] }""");
        var made = new List<ReloadFixture>();
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, running, _messages.Add, id => { var mod = new ReloadFixture(id); made.Add(mod); return mod; });
        mods.StartGameplay();
        var packages = ServerModLoader.ListInstalled(_root.FullName);
        var configuration = packages.Single(mod => mod.Id == "fixture.base").Configuration!;
        Assert.True(mods.CanReload("fixture.base"));
        Assert.False(mods.CanReload("fixture.other"));
        Assert.Empty(mods.Reload("fixture.other", running));

        var saved = running.Copy();
        ServerModConfiguration.Set(saved, configuration, "Delay", 8);
        // The dependent reloads with the saved settings too: both count as taken.
        Assert.Equal(["fixture.base", "fixture.child"], ServerModLiveSettings.Apply(saved, running, mods, packages));

        Assert.Equal(5, made.Count);   // base, child, other, then base and child again
        Assert.Equal(["fixture.base", "fixture.child"], made.Skip(3).Select(mod => mod.Id));
        Assert.True(made[0].Stopped && made[1].Stopped && !made[2].Stopped);
        Assert.True(made[1].StoppedAt < made[0].StoppedAt);   // the dependent stops first
        Assert.Equal(8, made[3].Host!.Settings.GetProperty("Delay").GetInt32());
        Assert.True(made[3].Playing && made[4].Playing);
        Assert.False(saved.DiffersFrom(running));
        Assert.True(mods.ControlRoutes.TryGet("/api/fixture/fixture.base", out _));
        Assert.Contains("[Server mods] fixture.base, fixture.child reloaded without a server restart.", _messages);
    }

    /// <summary>After a reload, nothing of the old package's assemblies stays loaded.</summary>
    [Fact]
    public void A_reloaded_package_unloads_its_old_assemblies()
    {
        var package = CreatePackage("unload", reloadable: true);
        CopyFixture(AssemblyFile, package);
        CopyFixture(DependencyFile, package);
        var settings = ServerSettings.Read("""{ "ServerMods": ["fixture.unload"] }""");
        using var mods = ServerModLoader.LoadConfigured(_root.FullName, settings, _messages.Add);
        var old = LoadContextOf(mods, "fixture.unload");

        Assert.Equal(["fixture.unload"], mods.Reload("fixture.unload", settings));
        for (int i = 0; i < 20 && old.IsAlive; i++) { GC.Collect(); GC.WaitForPendingFinalizers(); }

        Assert.False(old.IsAlive);
        Assert.True(mods.IsRunning("fixture.unload"));
        Assert.Equal(2, _messages.Count(message => message.Contains("fixture initialized through its private dependency")));
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.NoInlining)]
    private static WeakReference LoadContextOf(ServerModLoader mods, string id)
        => new(AssemblyLoadContext.GetLoadContext(mods.ModOf(id)!.GetType().Assembly));

    private sealed class ReloadFixture(string id) : IServerMod
    {
        private static int _clock;
        internal string Id => id;
        internal IServerModHost? Host { get; private set; }
        internal bool Stopped { get; private set; }
        internal int StoppedAt { get; private set; }
        internal bool Playing { get; private set; }

        public void Initialize(IServerModHost host)
        {
            Host = host;
            host.RegisterAuthenticatedControlRoute("/api/fixture/" + id, _ => new(200, "{}"));
        }

        public void StartGameplay() => Playing = true;

        public void Shutdown() { Stopped = true; StoppedAt = Interlocked.Increment(ref _clock); }
    }

    private sealed class LiveFixture : IServerMod
    {
        internal IServerModHost? Host { get; private set; }
        internal bool Accept { get; set; } = true;
        internal bool Throw { get; set; }
        internal int Calls { get; private set; }

        public void Initialize(IServerModHost host) => Host = host;

        public bool ApplySettings(JsonElement settings)
        {
            Calls++;
            if (Throw) throw new InvalidOperationException("broken settings");
            return Accept;
        }

        internal string? Refusal { get; set; }

        public string? ValidateSettings(JsonElement settings, string language) => Refusal;

        public IReadOnlyList<ServerModStatusLine> Status(string group, string language) => Throw
            ? throw new InvalidOperationException("broken settings")
            : [new("Delay", Host!.Settings.GetProperty("Delay").ToString())];

        public string? RunAction(string action, string language) => Throw ? throw new InvalidOperationException("broken settings") : "ran " + action;

        public string? Label(string kind, string value, string language) => kind == "items" ? "item " + value : null;
    }

    private sealed class ConfigurableFixture : IServerMod
    {
        internal const string StatusRoute = "/api/fixture/status";
        internal int? Delay { get; private set; }

        public void Initialize(IServerModHost host)
        {
            Delay = host.Settings.GetProperty("Delay").GetInt32();
            host.RegisterAuthenticatedControlRoute(StatusRoute, _ => new(200, "{}"));
        }
    }

    private void InstallFixture(string folder, string? clientAsset = null, byte[]? bytes = null, string[]? dependencies = null)
    {
        string package = CreatePackage(folder, clientAsset: clientAsset, dependencies: dependencies);
        CopyFixture(AssemblyFile, package);
        CopyFixture(DependencyFile, package);
        if (clientAsset != null)
        {
            string path = Path.Combine(package, clientAsset);
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes!);
        }
    }

    private string CreatePackage(string name, string? id = null, int api = ServerModApi.Version,
        string serverAssembly = AssemblyFile, string? clientAsset = null, object? settings = null, string[]? dependencies = null,
        bool reloadable = false, string? author = null)
    {
        var package = Directory.CreateDirectory(Path.Combine(_root.FullName, name));
        File.WriteAllText(Path.Combine(package.FullName, "manifest.json"), JsonSerializer.Serialize(new
        {
            id = id ?? $"fixture.{name}",
            version = "1.0.0",
            author,
            serverApiVersion = api,
            serverAssembly,
            clientAsset,
            settings,
            dependencies,
            reloadable
        }));
        return package.FullName;
    }

    private static void CopyFixture(string file, string directory) =>
        File.Copy(Path.Combine(AppContext.BaseDirectory, "ServerModFixture", file), Path.Combine(directory, file));

    public void Dispose() => _root.Delete(recursive: true);
}
