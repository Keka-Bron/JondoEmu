namespace Jondo.Unity.Launcher;

/// <summary>The client location shared by the launcher, editor and sprite reader.</summary>
public sealed record ClientInstallation(string Executable)
{
    public static string ConfigUrl => ClientPorts.ConfigUrl;
    public static string ExecutableName => OperatingSystem.IsWindows() ? "Dofus.exe" : "Dofus.x64";
    /// <summary>The launcher's settings; JONDO_PREFERENCES stands in for them in tests, so that a trial leaves the player's alone.</summary>
    public static string PreferencesFile => Environment.GetEnvironmentVariable("JONDO_PREFERENCES") is { Length: > 0 } file
        ? file : Path.Combine(UserDirectories.Configuration, "Jondo", "lanzador.cfg");
    public static string DefaultDirectory => OperatingSystem.IsWindows()
        ? Path.Combine(@"C:\Jondo", "DofusClient") : Path.Combine(Paths.Root, "client");
    public static StringComparison PathComparison => OperatingSystem.IsWindows()
        ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    public bool IsWindows => Executable.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);

    public bool HasMelonLoader => IsWindows
        ? HasWindowsMelonLoader(Root)
        : HasLinuxMods && File.Exists(Path.Combine(Root, "MelonLoader", "net6", "MelonLoader.dll"));

    public static bool HasWindowsMelonLoader(string clientRoot)
        => File.Exists(Path.Combine(clientRoot, "version.dll"))
           && File.Exists(Path.Combine(clientRoot, "MelonLoader", "net6", "MelonLoader.dll"));

    /// <summary>MelonLoader's Linux loader, preloaded into the native client to load the mods.</summary>
    public const string LinuxMelonLoader = "MelonLoader.Bootstrap.so";

    /// <summary>
    /// Whether the native Linux client carries MelonLoader, and so the mods: its loader beside
    /// <c>Dofus.x64</c> and its folder.
    /// </summary>
    /// <remarks>
    /// It needs an Il2CppInterop that resolves GetTypeInfoFromTypeDefinitionIndex on ELF builds
    /// (BepInEx/Il2CppInterop#296); with an older one the client dies on its first frames.
    /// </remarks>
    public bool HasLinuxMods => !IsWindows
                                && File.Exists(Path.Combine(Root, LinuxMelonLoader))
                                && Directory.Exists(Path.Combine(Root, "MelonLoader"));

    /// <summary>
    /// The data folder under the name Cpp2IL looks for, <c>Dofus.x64_Data</c>, Unity's
    /// «executable_Data»: the client ships it as <c>Dofus_Data</c>, and MelonLoader's first run
    /// cannot generate its assemblies without it. A link, made once.
    /// </summary>
    public void LinkDataFolderForMelonLoader()
    {
        string link = Path.Combine(Root, Path.GetFileName(Executable) + "_Data");
        if (Path.GetFullPath(link) == Path.GetFullPath(DataDirectory)) return;
        if (Directory.Exists(link) || File.Exists(link) || new FileInfo(link).LinkTarget != null) return;
        Directory.CreateSymbolicLink(link, Path.GetFileName(DataDirectory));
    }
    public string Platform => IsWindows ? "windows" : "linux";
    public string Root => Path.GetDirectoryName(Path.GetFullPath(Executable))!;
    public string DataDirectory => Path.Combine(Root, "Dofus_Data");
    public string VersionFile => Path.Combine(DataDirectory, "StreamingAssets", "version");

    public string Setting(string key)
    {
        foreach (string line in File.ReadLines(VersionFile))
        {
            int equals = line.IndexOf('=');
            if (equals > 0 && line[..equals].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
                return line[(equals + 1)..].Trim();
        }
        return "";
    }

    /// <summary>Checks the client against the version this build speaks.</summary>
    public void ValidateNativeLaunch() => ValidateNativeLaunch(GameVersion.Compiled);

    /// <param name="game">The version of the game it is started for.</param>
    public void ValidateNativeLaunch(GameVersion game)
    {
        if (!File.Exists(Executable)) throw new FileNotFoundException("Client executable not found", Executable);
        // The Windows client on Linux runs through Wine, for the mods the native one cannot load.
        if (WineClient.Runs(this)) WineClient.Validate(this);
        else if (!OperatingSystem.IsWindows() && (File.GetUnixFileMode(Executable) &
            (UnixFileMode.UserExecute | UnixFileMode.GroupExecute | UnixFileMode.OtherExecute)) == 0)
            throw new InvalidOperationException($"The client is not executable. Run chmod +x \"{Executable}\".");
        string version = Setting("Version");
        if (!game.Supports(version))
            throw new InvalidOperationException($"Unsupported client version {version}; expected {string.Join(" or ", game.Clients)}.");
        if (Setting("ConfigUrl") != ConfigUrl)
            throw new InvalidOperationException($"Set ConfigUrl={ConfigUrl} in {VersionFile}, using Settings → Configure client.");
    }

    /// <summary>Preserves the version and unrelated settings, keeping the original for recovery.</summary>
    public void Configure()
    {
        var lines = File.ReadAllLines(VersionFile).ToList();
        int index = lines.FindIndex(line => line.Split('=', 2)[0].Trim()
            .Equals("ConfigUrl", StringComparison.OrdinalIgnoreCase));
        if (index >= 0) lines[index] = "ConfigUrl=" + ConfigUrl;
        else lines.Add("ConfigUrl=" + ConfigUrl);
        if (!File.Exists(VersionFile + ".jondo-backup")) File.Copy(VersionFile, VersionFile + ".jondo-backup");
        string temporary = VersionFile + ".jondo-tmp";
        File.WriteAllLines(temporary, lines);
        File.Move(temporary, VersionFile, overwrite: true);
    }

    public static ClientInstallation? InDirectory(string root, GameVersion? game = null)
    {
        // A Flash client is its game file: AIR, not an executable of its own, runs it.
        if (game is { IsFlash: true })
            return File.Exists(Path.Combine(root, GameVersion.FlashContent)) ? new(Path.GetFullPath(Path.Combine(root, GameVersion.FlashContent))) : null;
        // A Wakfu client is started by the Java it brings; its settings tell its folder from any other.
        if (game is { IsWakfu: true })
            return File.Exists(Path.Combine(root, GameVersion.WakfuContent)) && Directory.Exists(Path.Combine(root, "contents"))
                ? new(Path.GetFullPath(Path.Combine(root, GameVersion.WakfuContent))) : null;
        foreach (string name in new[] { ExecutableName, "Dofus.x64", "Dofus.exe" }.Distinct())
        {
            string executable = Path.Combine(root, name);
            if (File.Exists(executable)) return new(Path.GetFullPath(executable));
        }
        return null;
    }

    /// <param name="game">The version of the game whose client is wanted; the one this build speaks when not given.</param>
    public static ClientInstallation? Find(GameVersion? game = null)
    {
        game ??= GameVersion.Compiled;
        bool own = game == GameVersion.Compiled;
        // The variable and the old fixed folder name one client, the one of the version this was built for.
        string? configured = own ? Environment.GetEnvironmentVariable("JONDO_CLIENT_EXECUTABLE") : null;
        if (string.IsNullOrWhiteSpace(configured))
        {
            try
            {
                if (File.Exists(PreferencesFile))
                    configured = File.ReadLines(PreferencesFile)
                        .Where(line => line.Split('=', 2)[0].Trim().Equals(game.ClientPreference, StringComparison.OrdinalIgnoreCase))
                        .Select(line => line.Split('=', 2).ElementAtOrDefault(1)?.Trim()).LastOrDefault();
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        var parents = ParentsFor(Paths.Root).ToList();
        if (OperatingSystem.IsWindows()) parents.Add(Paths.LegacyRoot);
        return Find(configured, parents, own ? DefaultDirectory : "", game);
    }

    /// <summary>
    /// Where the clients of an emulator are, by the folder a server has its data in: beside it, or inside, which is where
    /// the launcher downloads them to in an installation. The server of another version of the game has a folder of its own
    /// within the emulator's (<see cref="GameVersion.Folder"/>) and looks where the usual one does.
    /// </summary>
    internal static IEnumerable<string> ParentsFor(string root)
    {
        root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(root));
        string? beside = Path.GetDirectoryName(root);
        if (beside != null) yield return beside;
        yield return root;
        if (beside != null && Paths.IsRoot(beside) && Path.GetDirectoryName(beside) is { } besideTheEmulator) yield return besideTheEmulator;
    }

    /// <summary>What a download keeps in the client's folder until it is whole.</summary>
    public const string SetupFolder = ".jondo-setup";

    /// <summary>Whether a client is still being downloaded, or was left halfway.</summary>
    public static bool IsHalfway(string root) => Directory.Exists(Path.Combine(root, SetupFolder));

    internal static ClientInstallation? Find(string? configured, IEnumerable<string> parents, string fallbackDirectory,
                                             GameVersion? game = null)
    {
        game ??= GameVersion.Compiled;
        if (!string.IsNullOrWhiteSpace(configured) && File.Exists(configured))
            return new(Path.GetFullPath(configured));
        foreach (string parent in parents)
            foreach (string version in game.IsFlash ? [game.Client, "2.7.6"] : game.Clients)
            {
                // The launcher downloads the Linux client beside the Windows one, under a name of
                // its own; on Linux it is the one preferred.
                if (!OperatingSystem.IsWindows() && InDirectory(Path.Combine(parent, game.FolderPrefix + version + " Linux"), game) is { } native)
                    return native;
                if (InDirectory(Path.Combine(parent, game.FolderPrefix + version), game) is { } installation) return installation;
            }
        return fallbackDirectory.Length > 0 ? InDirectory(fallbackDirectory, game) : null;
    }
}
