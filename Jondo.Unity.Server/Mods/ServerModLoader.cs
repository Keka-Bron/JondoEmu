using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Runtime.Loader;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.ServerMods;

namespace Jondo.Unity.Server.Mods;

internal sealed class ServerModLoader(Action<string> log, bool failFast,
    Action<ImmutableDictionary<string, ServerModStartupIssue>>? publishIssues) : IDisposable
{
    private const string ManifestFile = "manifest.json";
    private static readonly Regex ModId = new(@"\A[A-Za-z0-9][A-Za-z0-9._-]*\z", RegexOptions.CultureInvariant);
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private readonly List<Host> _started = [];
    private int _stopped;
    private string? _directory;
    private Func<string, IServerMod>? _createMod;
    private bool _gameplayStarted;

    internal ServerModControlRoutes ControlRoutes { get; } = new();
    internal ImmutableDictionary<string, ServerModStartupIssue> StartupIssues { get; private set; } =
        ImmutableDictionary.Create<string, ServerModStartupIssue>(Ids);

    public ClientModCatalog.Asset[] ClientAssets => _started.Select(host => host.ClientAsset)
        .OfType<ClientModCatalog.Asset>().ToArray();

    internal static ServerModLoader LoadConfigured(string directory, ServerSettings settings, Action<string> log,
        Func<string, IServerMod>? createMod = null,
        Action<ImmutableDictionary<string, ServerModStartupIssue>>? publishIssues = null)
        => Load(directory, settings, log, createMod, publishIssues);

    public static ServerModLoader Load(string directory, string[] enabledIds, Action<string> log)
        => LoadConfigured(directory, new ServerSettings { ServerMods = enabledIds }, log);

    private static ServerModLoader Load(string directory, ServerSettings settings, Action<string> log,
        Func<string, IServerMod>? createMod, Action<ImmutableDictionary<string, ServerModStartupIssue>>? publishIssues)
    {
        var loader = new ServerModLoader(log, settings.FailOnServerModError, publishIssues) { _directory = directory, _createMod = createMod };
        var enabledIds = settings.ServerMods.Distinct(Ids).ToArray();
        if (enabledIds.Length == 0) return loader;

        try
        {
            ILookup<string, InstalledMod> installed;
            try { installed = Discover(directory, log); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                string message = $"Could not read mods directory '{directory}': {ex.Message}";
                log($"[Server mods] {message}");
                foreach (string id in enabledIds)
                    loader.RecordIssue(id, skipped: false, message);
                if (settings.FailOnServerModError) throw StartupError(enabledIds[0], ex);
                return loader;
            }

            var pending = enabledIds.ToHashSet(Ids);
            var initialized = new HashSet<string>(Ids);
            foreach (string id in enabledIds) Start(id);
            return loader;

            bool Start(string id)
            {
                if (pending.Remove(id) && loader.StartMod(directory, installed, id, settings, createMod, Start))
                    initialized.Add(id);
                return initialized.Contains(id);
            }
        }
        catch
        {
            loader.Dispose();
            throw;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _stopped, 1) != 0) return;
        lock (_started)
        {
            for (int i = _started.Count - 1; i >= 0; i--) _started[i].Stop();
            _started.Clear();
        }
    }

    /// <summary>The loader of this run, for the server window to hand freshly saved settings to running packages.</summary>
    internal static ServerModLoader? Running { get; set; }

    /// <summary>For the tests: the running instance of a package.</summary>
    internal IServerMod? ModOf(string id)
    {
        lock (_started) return _started.FirstOrDefault(host => Ids.Equals(host.Id, id))?.Mod;
    }

    internal bool IsRunning(string id)
    {
        lock (_started) return _started.Any(host => Ids.Equals(host.Id, id) && host.Mod != null);
    }

    internal Dictionary<string, bool> ActiveMods()
    {
        lock (_started)
            return _started.Where(host => host.Mod != null).ToDictionary(host => host.Id, _ => true, Ids);
    }

    /// <summary>
    /// Hands saved settings to a running package. True when it applied them all: its <see cref="IServerModHost.Settings"/>
    /// then returns them. False when it is not running, wants a restart, or failed (the failure is logged).
    /// </summary>
    /// <summary>
    /// The running package and the running packages that depend on it, in startup order; null when it does not run.
    /// </summary>
    private List<Host>? Chain(string id)
    {
        var root = _started.FirstOrDefault(host => Ids.Equals(host.Id, id) && host.Mod != null);
        if (root == null) return null;
        var chain = new List<Host> { root };
        var ids = new HashSet<string>(Ids) { root.Id };
        foreach (var host in _started)
            if (!ids.Contains(host.Id) && host.Dependencies.Any(ids.Contains)) { chain.Add(host); ids.Add(host.Id); }
        return chain;
    }

    /// <summary>Whether the package runs and it, and every running package that depends on it, declares <c>reloadable</c>.</summary>
    internal bool CanReload(string id)
    {
        lock (_started) return _directory != null && Chain(id) is { } chain && chain.All(host => host.Reloadable);
    }

    /// <summary>
    /// Reloads a running package without restarting the server: its dependents stop first, then the package (each runs its
    /// shutdown and cleanup, and its assemblies unload), and they start again from the files on disk with
    /// <paramref name="settings"/>, gameplay included once the server runs. Returns the IDs that run again; a package that
    /// fails to start stays off with its startup issue, as at server start.
    /// </summary>
    internal string[] Reload(string id, ServerSettings settings)
    {
        lock (_started)
        {
            if (_directory == null || Volatile.Read(ref _stopped) != 0 || Chain(id) is not { } chain || !chain.All(host => host.Reloadable))
                return [];
            var ids = chain.Select(host => host.Id).ToArray();
            for (int i = chain.Count - 1; i >= 0; i--)
            {
                chain[i].Stop();
                _started.Remove(chain[i]);
            }
            StartupIssues = StartupIssues.RemoveRange(ids);
            publishIssues?.Invoke(StartupIssues);

            ILookup<string, InstalledMod> installed;
            try { installed = Discover(_directory, log); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                foreach (string stopped in ids) RecordIssue(stopped, skipped: false, $"Could not read mods directory '{_directory}': {ex.Message}");
                log($"[Server mods] Reload of {id} failed: {ex.Message}");
                return [];
            }
            var pending = ids.ToHashSet(Ids);
            bool Running(string other) => _started.Any(host => Ids.Equals(host.Id, other));
            bool Start(string other)
            {
                if (Running(other)) return true;
                if (!pending.Remove(other)) return false;
                try { return StartMod(_directory, installed, other, settings, _createMod, Start); }
                catch (ModStartupException) { return false; }
            }
            foreach (string other in ids) Start(other);

            if (_gameplayStarted)
                foreach (var host in _started.Where(host => ids.Contains(host.Id, Ids)).ToArray())
                {
                    try { host.Mod.StartGameplay(); }
                    catch (Exception ex)
                    {
                        try { HandleFailure(host.Id, ex); } catch (ModStartupException) { }
                        host.Stop();
                        _started.Remove(host);
                    }
                }
            var back = ids.Where(Running).ToArray();
            log(back.Length == ids.Length
                ? $"[Server mods] {string.Join(", ", ids)} reloaded without a server restart."
                : $"[Server mods] Reload of {id}: {string.Join(", ", ids.Except(back, Ids))} did not start again; see its startup issue.");
            return back;
        }
    }

    /// <summary>The package's verdict on settings about to be saved: null when it accepts them or does not run.</summary>
    internal string? ValidateSettings(string id, JsonElement settings, string language)
        => Call(id, mod => mod.ValidateSettings(settings, language), null, failure: ex => ex.Message);

    internal IReadOnlyList<ServerModStatusLine> Status(string id, string group, string language)
        => Call(id, mod => mod.Status(group, language), [], failure: _ => []);

    internal string? RunAction(string id, string action, string language)
        => Call(id, mod => mod.RunAction(action, language), null, failure: ex => ex.Message);

    internal string? Label(string id, string kind, string value, string language)
        => Call(id, mod => mod.Label(kind, value, language), null, failure: _ => null);

    private T Call<T>(string id, Func<IServerMod, T> call, T notRunning, Func<Exception, T> failure)
    {
        lock (_started)
        {
            var host = _started.FirstOrDefault(host => Ids.Equals(host.Id, id));
            if (host?.Mod is not { } mod) return notRunning;
            try { return call(mod); }
            catch (Exception ex)
            {
                ReportError(log, host.Label, ex);
                return failure(ex);
            }
        }
    }

    internal bool ApplySettings(string id, JsonElement settings)
    {
        lock (_started)
        {
            var host = _started.FirstOrDefault(host => Ids.Equals(host.Id, id));
            if (host?.Mod is not { } mod) return false;
            try
            {
                if (!mod.ApplySettings(settings)) return false;
            }
            catch (Exception ex)
            {
                ReportError(log, host.Label, ex);
                return false;
            }
            host.UpdateSettings(settings);
            log($"[Server mods] {host.Label}: settings applied without a restart.");
            return true;
        }
    }

    internal void StartGameplay()
    {
        _gameplayStarted = true;
        for (int i = 0; i < _started.Count; i++)
        {
            var host = _started[i];
            try { host.Mod.StartGameplay(); }
            catch (Exception ex)
            {
                HandleFailure(host.Id, ex);
                var stopped = new HashSet<string>(Ids) { host.Id };
                for (int j = i + 1; j < _started.Count; j++)
                {
                    var dependent = _started[j];
                    if (dependent.Dependencies.FirstOrDefault(stopped.Contains) is not { } dependency) continue;
                    stopped.Add(dependent.Id);
                    SkipDependency(dependent.Id, dependency, "start gameplay");
                }
                for (int j = _started.Count - 1; j >= i; j--)
                {
                    if (!stopped.Contains(_started[j].Id)) continue;
                    _started[j].Stop();
                    _started.RemoveAt(j);
                }
                i--;
            }
        }
    }

    /// <param name="server">The version that the server of that folder is built for; this one when it does not say.</param>
    internal static ServerModDescription[] ListInstalled(string directory, GameVersion? server = null)
    {
        try
        {
            return Discover(directory, _ => { }).Where(group => group.Count() == 1)
                .Select(group =>
                {
                    var entry = group.Single();
                    if (entry.Manifest is not { } manifest)
                        return ReferencesServerMod(entry.Path)
                            ? new ServerModDescription(group.Key, null, null, null, null, IsStandalone: true, ServerFile: Path.GetFileName(entry.Path))
                            : null;
                    var schema = ServerModConfiguration.Read(manifest, entry.IsLoose ? null : entry.Path);
                    string? name = manifest.TryGetProperty("settings", out var settings) ? ReadString(settings, "name") : null;
                    string? asset = Path.GetFileName(ReadString(manifest, "clientAsset"));
                    return new ServerModDescription(group.Key, name, ReadString(manifest, "version"),
                        ClientModManifest.IsDllName(asset) ? asset : null, schema, Author: ReadString(manifest, "author")?.Trim(),
                        ServerFile: entry.IsLoose ? Path.GetFileName(entry.Path) : null,
                        ForClient: ReadString(manifest, "clientAsset") is { } client && !entry.IsLoose
                            ? ClientModCatalog.OtherClientOf(Path.Combine(entry.Path, client), server) : null, Games: ModGames.Read(manifest));
                }).OfType<ServerModDescription>().ToArray();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    // Identify loose server DLLs for the desktop without loading them into the process.
    private static bool ReferencesServerMod(string path)
    {
        try
        {
            RejectLink(path);
            using var file = File.OpenRead(path);
            using var assembly = new PEReader(file);
            if (!assembly.HasMetadata) return false;

            var metadata = assembly.GetMetadataReader();
            var strings = metadata.StringComparer;
            return metadata.TypeReferences.Select(metadata.GetTypeReference).Any(type =>
                strings.Equals(type.Name, nameof(IServerMod)) && strings.Equals(type.Namespace, typeof(IServerMod).Namespace));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or BadImageFormatException)
        {
            return false;
        }
    }

    private static string? ReadString(JsonElement element, string key) =>
        element.ValueKind == JsonValueKind.Object && element.TryGetProperty(key, out var value) &&
        value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private Dictionary<string, string>? ReadLocalizedMetadata(JsonElement metadata, string key)
    {
        if (!metadata.TryGetProperty(key, out var value)) return null;
        try { return value.Deserialize<Dictionary<string, string>>(); }
        catch (JsonException ex)
        {
            log($"[Server mods] Could not read localized {key}: {ex.Message}");
            return null;
        }
    }

    private sealed record InstalledMod(string Path, JsonElement? Manifest, bool IsLoose = false);

    private static string ReadId(JsonElement manifest)
    {
        string? id = ReadString(manifest, "id");
        return id != null && ModId.IsMatch(id) ? id : throw new InvalidDataException("Invalid or missing 'id'.");
    }

    private static ILookup<string, InstalledMod> Discover(string directory, Action<string> log)
    {
        string[] packages;
        string[] standaloneAssemblies;
        try
        {
            directory = Path.GetFullPath(directory);
            packages = Directory.GetDirectories(directory);
            standaloneAssemblies = Directory.GetFiles(directory, "*.dll",
                new EnumerationOptions { MatchCasing = MatchCasing.CaseInsensitive, AttributesToSkip = 0 });
        }
        catch (DirectoryNotFoundException)
        {
            packages = [];
            standaloneAssemblies = [];
        }

        var installed = new List<(string Id, InstalledMod Mod)>();
        foreach (string package in packages.Order(StringComparer.Ordinal))
        {
            string folder = Path.GetFileName(package);
            if (folder.Equals(Paths.ModConfigFolder, StringComparison.OrdinalIgnoreCase) ||
                folder.Equals(Paths.ModDataFolder, StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                RejectLink(package);
                using var file = File.OpenRead(RequirePackageFile(package, ManifestFile, ManifestFile));
                using var document = JsonDocument.Parse(file);
                var manifest = document.RootElement;
                installed.Add((ReadId(manifest), new InstalledMod(package, manifest.Clone())));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                ReportError(log, Path.GetFileName(package), ex);
            }
        }

        foreach (string assembly in standaloneAssemblies.Order(StringComparer.Ordinal))
        {
            string name = Path.GetFileName(assembly);
            if (!name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase)) continue;
            try
            {
                RejectLink(assembly);
                using var file = File.OpenRead(assembly);
                byte[]? embedded;
                try { embedded = EmbeddedServerModManifest.Read(file); }
                catch (BadImageFormatException) { embedded = null; }
                if (embedded == null)
                {
                    if (ModId.IsMatch(name)) installed.Add((name, new InstalledMod(assembly, null, IsLoose: true)));
                    continue;
                }
                using var document = JsonDocument.Parse(embedded);
                var manifest = document.RootElement;
                string id = ReadId(manifest);
                if (manifest.TryGetProperty("serverAssembly", out _) || manifest.TryGetProperty("clientAsset", out _) ||
                    (manifest.TryGetProperty("settings", out var settings) && settings.ValueKind == JsonValueKind.Object &&
                     settings.TryGetProperty("defaultsFile", out _)))
                    throw new InvalidDataException("A single-file server mod uses its own assembly and inline defaults.");
                installed.Add((id, new InstalledMod(assembly, manifest.Clone(), IsLoose: true)));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or JsonException)
            {
                ReportError(log, name, ex);
            }
        }

        return installed.ToLookup(entry => entry.Id, entry => entry.Mod, StringComparer.OrdinalIgnoreCase);
    }

    // A plain dev build does not stage the first-party packages; say how to get them.
    private static string StagingHint(string id) => id.ToLowerInvariant() switch
    {
        "heroes" => " Stage it with: dotnet build Heroes.Server -p:StageServerMod=true",
        "headhunters" => " Stage it with: dotnet build Headhunters.Server -p:StageServerMod=true",
        "stuffhelper" => " Stage it with: dotnet build ModSources/StuffHelper.Server -p:StageServerMod=true",
        _ => "",
    };

    private bool StartMod(string directory, ILookup<string, InstalledMod> installedMods,
        string id, ServerSettings settings, Func<string, IServerMod>? createMod, Func<string, bool> startDependency)
    {
        Host host = null;
        try
        {
            if (id == null || !ModId.IsMatch(id))
                throw new InvalidDataException("Invalid ID in the ServerMods setting.");
            var matches = installedMods[id].ToArray();
            // The seed shares the world's inventory transaction and is shipped in the server assembly.
            bool seed = Ids.Equals(id, AscensionMod.Id);
            if (seed)
            {
                if (matches.Length != 0) throw new InvalidDataException("ascension is a built-in mod ID.");
                matches = [new InstalledMod(Path.Combine(directory, AscensionMod.Id), null)];
            }
            if (matches.Length == 0)
            {
                log($"[Server mods] {id}: package not found in '{directory}'; skipped.{StagingHint(id)}");
                return false;
            }
            if (matches.Length > 1)
                throw new InvalidDataException($"Duplicate mod ID in packages or standalone DLLs: {string.Join(", ", matches.Select(match => Path.GetFileName(match.Path)))}.");

            var installed = matches[0];
            var manifest = installed.Manifest?.Deserialize<Manifest>();
            string modId = manifest?.Id ?? Path.GetFileName(installed.Path);
            string label = manifest == null ? modId : $"{Path.GetFileName(installed.Path)} ({modId})";
            string packageDirectory = installed.IsLoose ? Path.GetDirectoryName(installed.Path)! : installed.Path;
            var schema = installed.Manifest is { } metadata ? ServerModConfiguration.Read(metadata, installed.IsLoose ? null : installed.Path) : null;
            var configuration = ServerModConfiguration.Resolve(settings, modId, schema);
            if (!ServerModConfiguration.IsActive(schema, configuration))
                return false;
            string[] dependencies = manifest?.Dependencies ?? [];
            if (dependencies.Any(dependency => dependency == null || !ModId.IsMatch(dependency)))
                throw new InvalidDataException("Invalid mod ID in 'dependencies'.");
            if (dependencies.FirstOrDefault(dependency => !startDependency(dependency)) is { } unavailable)
            {
                SkipDependency(id, unavailable, "initialize");
                return false;
            }
            // A package is its own folder; a standalone DLL lives in mods/ itself.
            host = new Host(log, label, ControlRoutes, configuration, modId, dependencies,
                packageDirectory,
                Path.GetFullPath(Path.Combine(directory, Paths.ModDataFolder, modId)))
            { Reloadable = manifest?.Reloadable == true };
            string? clientPath = null;
            if (manifest != null) ValidateManifestVersion(manifest);
            IServerMod mod = seed ? new AscensionMod() : installed.IsLoose
                ? LoadAssembly(packageDirectory, installed.Path, null, host, modId, createMod)
                : LoadPackage(installed.Path, manifest, host, createMod, out clientPath);
            mod.Initialize(host);
            host.Mod = mod;
            // Clients already hold the package's client DLL: such a package never reloads.
            if (clientPath != null) host.Reloadable = false;
            if (ClientModManifest.IsDllName(Path.GetFileName(clientPath)))
            {
                string root = Path.GetDirectoryName(installed.Path);
                var clientManifest = installed.Manifest.GetValueOrDefault();
                host.ClientAsset = new ClientModCatalog.Asset(root, Path.GetRelativePath(root, clientPath))
                {
                    Id = modId,
                    Description = ReadLocalizedMetadata(clientManifest, "description"),
                    Title = clientManifest.TryGetProperty("settings", out var clientSettings)
                        && clientSettings.ValueKind == JsonValueKind.Object ? ReadLocalizedMetadata(clientSettings, "title") : null,
                };
            }
            string version = manifest == null ? "" : $" (version {manifest.Version})";
            log($"[Server mods] {label} initialized{version}.");
            _started.Add(host);
            return true;
        }
        catch (Exception ex) when (ex is not ModStartupException)
        {
            host?.Stop();
            HandleFailure(id, ex);
            return false;
        }
    }

    private void HandleFailure(string id, Exception error)
    {
        var failure = StartupError(id, error);
        RecordIssue(id, skipped: false, failure.InnerException!.Message);
        if (failFast) throw failure;
        log($"[Server mods] {failure}");
    }

    private void SkipDependency(string id, string dependency, string phase)
    {
        string message = $"Required mod '{dependency}' did not {phase}.";
        RecordIssue(id, skipped: true, message);
        log($"[Server mods] {id}: {message} Skipped.");
    }

    private void RecordIssue(string id, bool skipped, string message)
    {
        if (id == null) return;
        StartupIssues = StartupIssues.SetItem(id, new(skipped, message));
        publishIssues?.Invoke(StartupIssues);
    }

    private static void ValidateManifestVersion(Manifest manifest)
    {
        if (string.IsNullOrWhiteSpace(manifest.Version))
            throw new InvalidDataException("Missing 'version'.");
        if (manifest.ServerApiVersion != ServerModApi.Version)
            throw new InvalidDataException($"Expected 'serverApiVersion' {ServerModApi.Version}, got {manifest.ServerApiVersion}.");
    }

    private static IServerMod LoadPackage(string package, Manifest manifest, Host host,
        Func<string, IServerMod>? createMod, out string? clientPath)
    {
        string assemblyPath = RequirePackageFile(package, manifest.ServerAssembly, "serverAssembly");
        clientPath = manifest.ClientAsset == null ? null : RequirePackageFile(package, manifest.ClientAsset, "clientAsset");
        if (string.Equals(clientPath, assemblyPath, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("'clientAsset' cannot be the server assembly.");

        return LoadAssembly(package, assemblyPath, clientPath, host, manifest.Id, createMod);
    }

    private static IServerMod LoadAssembly(string directory, string assemblyPath, string? clientPath, Host host,
        string id, Func<string, IServerMod>? createMod)
    {
        RejectLink(assemblyPath);
        if (createMod != null) return createMod(id);

        RejectLink(Path.ChangeExtension(assemblyPath, ".deps.json"));
        var context = new PackageLoadContext(directory, assemblyPath, clientPath);
        host.RegisterCleanup(context.Unload);
        return CreateMod(context.LoadPackageAssembly(assemblyPath));
    }

    private static IServerMod CreateMod(Assembly assembly)
    {
        var entryPoints = assembly.GetExportedTypes()
            .Where(type => type.IsClass && !type.IsAbstract && !type.ContainsGenericParameters &&
                           typeof(IServerMod).IsAssignableFrom(type) && type.GetConstructor(Type.EmptyTypes) != null)
            .ToArray();
        if (entryPoints.Length != 1)
            throw new InvalidDataException("Expected exactly one public IServerMod implementation with a public parameterless constructor.");

        return (IServerMod)Activator.CreateInstance(entryPoints[0]);
    }

    private static string RequirePackageFile(string package, string relativePath, string field)
    {
        if (string.IsNullOrWhiteSpace(relativePath))
            throw new InvalidDataException($"Missing '{field}'.");

        string path = package;
        foreach (string part in relativePath.Split('/', '\\'))
        {
            if (part.Length == 0 || part.EndsWith('.') || part.EndsWith(' ') ||
                part.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 || part.Contains(':'))
                throw new InvalidDataException($"'{field}' must be a package-relative file path: '{relativePath}'.");
            path = Path.Combine(path, part);
            RejectLink(path);
        }

        if (!File.Exists(path))
            throw new FileNotFoundException($"'{field}' file '{relativePath}' was not found.", path);
        return path;
    }

    private static void RejectLink(string path)
    {
        try
        {
            if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException($"Links are not supported in server mod packages: '{path}'.");
        }
        catch (FileNotFoundException) { }
        catch (DirectoryNotFoundException) { }
    }

    private static ModStartupException StartupError(string id, Exception error)
    {
        if (error is TargetInvocationException { InnerException: { } cause })
            error = cause;
        return new ModStartupException($"Server mod '{id ?? "(null)"}' failed to start: {error.Message}", error);
    }

    private sealed class ModStartupException(string message, Exception cause) : InvalidOperationException(message, cause);

    private static void ReportError(Action<string> log, string package, Exception error)
        => log($"[Server mods] {package} error: {error.Message}");

    private sealed record Manifest(
        [property: JsonPropertyName("id")] string Id,
        [property: JsonPropertyName("version")] string Version,
        [property: JsonPropertyName("serverApiVersion")] int ServerApiVersion,
        [property: JsonPropertyName("serverAssembly")] string ServerAssembly,
        [property: JsonPropertyName("clientAsset")] string ClientAsset,
        [property: JsonPropertyName("dependencies")] string[]? Dependencies,
        [property: JsonPropertyName("reloadable")] bool Reloadable = false);

    private sealed class Host(Action<string> log, string label, ServerModControlRoutes controlRoutes, JsonElement settings,
        string id, string[] dependencies, string packageDirectory, string dataDirectory)
        : IServerModHost
    {
        private readonly Stack<Action> _cleanup = new();
        private bool _stopping;
        internal IServerMod Mod { get; set; }
        internal ClientModCatalog.Asset? ClientAsset { get; set; }
        internal bool Reloadable { get; set; }
        internal string Id => id;
        internal string[] Dependencies => dependencies;

        public void Log(string message) => log($"[Server mods] {label}: {message}");

        public void RegisterAuthenticatedControlRoute(string path, Func<AuthenticatedControlRequest, ServerModControlResponse> handler)
        {
            lock (_cleanup)
            {
                if (_stopping) throw new InvalidOperationException("The server mod is stopping.");
                controlRoutes.Add(path, handler);
                _cleanup.Push(() => controlRoutes.Remove(path));
            }
        }

        public void RegisterCommand(string command, int minimumRole, Func<ModCommandRequest, string?> handler)
        {
            lock (_cleanup)
            {
                if (_stopping) throw new InvalidOperationException("The server mod is stopping.");
                _cleanup.Push(CommandHandler.RegisterModCommand(command, minimumRole, handler));
            }
        }

        public void RegisterCommandAlias(string alias, string command)
        {
            lock (_cleanup)
            {
                if (_stopping) throw new InvalidOperationException("The server mod is stopping.");
                _cleanup.Push(CommandHandler.RegisterAlias(alias, command));
            }
        }

        private static readonly CharacterWorld Characters = new();
        private static readonly AlignmentWorld Alignment = new();
        private static readonly MarketplaceWorld Marketplace = new();
        private static readonly ItemWorld Items = new();
        private static readonly Dictionary<Type, object> Services = new()
        {
            [typeof(ICharacterWorld)] = Characters,
            [typeof(ICompanionWorld)] = Characters,
            [typeof(ICompanionFightAutomation)] = Characters,
            [typeof(IPartyWorld)] = Characters,
            [typeof(IMovementWorld)] = Characters,
            [typeof(IHarvestWorld)] = Characters,
            [typeof(IQuestWorld)] = Characters,
            [typeof(IAlignmentWorld)] = Alignment,
            [typeof(IWorldStorage)] = Alignment,
            [typeof(ISimulatedPlayerWorld)] = Alignment,
            [typeof(IPlayerbotsWorld)] = new PlayerbotsWorld(),
            [typeof(IMarketplaceWorld)] = Marketplace,
            [typeof(IItemWorld)] = Items,
            [typeof(IStorageWorld)] = new StorageWorld(),
        };

        private readonly object _settingsLock = new();
        private JsonElement _settings = settings;

        public JsonElement Settings { get { lock (_settingsLock) return _settings; } }

        internal string Label => label;

        internal void UpdateSettings(JsonElement applied) { lock (_settingsLock) _settings = applied; }

        public string PackageDirectory => packageDirectory;
        public string DataDirectory => dataDirectory;

        public T GetService<T>() where T : class => Services.TryGetValue(typeof(T), out var service)
            ? (T)service
            : throw new InvalidOperationException($"Unknown server mod service '{typeof(T).FullName}'.");

        public void RegisterHook<T>(T hook) where T : class
        {
            if (!typeof(T).IsInterface || typeof(T).Assembly != typeof(IServerMod).Assembly)
                throw new ArgumentException("Hooks must implement a shared server mod contract interface.", nameof(hook));

            lock (_cleanup)
            {
                if (_stopping) throw new InvalidOperationException("The server mod is stopping.");
                _cleanup.Push(ServerModHooks.Register(hook));
            }
        }

        public void RegisterCleanup(Action cleanup)
        {
            ArgumentNullException.ThrowIfNull(cleanup);
            lock (_cleanup)
            {
                if (_stopping) throw new InvalidOperationException("The server mod is stopping.");
                _cleanup.Push(cleanup);
            }
        }

        internal void Stop()
        {
            lock (_cleanup) _stopping = true;
            if (Mod is { } mod) RunCleanup(mod.Shutdown);
            Mod = null;
            while (_cleanup.TryPop(out var cleanup))
                RunCleanup(cleanup);
        }

        private void RunCleanup(Action cleanup)
        {
            try { cleanup(); }
            catch (Exception ex) { ReportError(log, label, ex); }
        }
    }

    private sealed class PackageLoadContext(string package, string assemblyPath, string? clientPath) : AssemblyLoadContext(isCollectible: true)
    {
        private static readonly Assembly ContractAssembly = typeof(IServerMod).Assembly;
        private readonly AssemblyDependencyResolver _resolver = new(assemblyPath);

        public Assembly LoadPackageAssembly(string path)
        {
            // Path-based loading holds the package DLL open on Windows.
            using var stream = File.OpenRead(path);
            return LoadFromStream(stream);
        }

        protected override Assembly Load(AssemblyName name)
        {
            if (string.Equals(name.Name, ContractAssembly.GetName().Name, StringComparison.OrdinalIgnoreCase))
                return ContractAssembly;

            string path = _resolver.ResolveAssemblyToPath(name);
            if (path == null && string.IsNullOrEmpty(name.CultureName))
            {
                string adjacent = Path.Combine(Path.GetDirectoryName(assemblyPath), name.Name + ".dll");
                if (Path.Exists(adjacent))
                    path = adjacent;
            }

            if (path == null) return null;
            path = RequirePackageFile(package, Path.GetRelativePath(package, path), $"dependency {name.Name}");
            if (string.Equals(path, clientPath, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("'clientAsset' cannot be a private server dependency.");
            return LoadPackageAssembly(path);
        }
    }
}

/// <param name="ForClient">The client its client mod was built for, when it is not this server's: the game is not given it.</param>
/// <param name="Games">The games it says it is for; see <see cref="ModGames"/>.</param>
internal sealed record ServerModDescription(string Id, string? Name, string? Version, string? ClientAsset,
    ServerModConfiguration? Configuration, bool IsStandalone = false, string? Author = null, string? ServerFile = null,
    string? ForClient = null, string[]? Games = null);

internal sealed record ServerModStartupIssue(bool Skipped, string Message);
