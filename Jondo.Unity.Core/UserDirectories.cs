namespace Jondo.Unity.Launcher;

/// <summary>Profile paths must be absolute even before the first launch creates their directories.</summary>
public static class UserDirectories
{
    public const string PortableProfileFile = ".jondo-profile";

    /// <summary>A portable installation can keep its profile beside its binaries, without a shell wrapper.</summary>
    internal static string? ReadPortableProfile(string directory)
    {
        string file = Path.Combine(directory, PortableProfileFile);
        if (!File.Exists(file)) return null;
        string relative = File.ReadAllText(file).Trim();
        if (relative.Length == 0) throw new InvalidDataException("The portable profile path is empty.");
        return Path.GetFullPath(relative, Path.GetFullPath(directory));
    }

    public static void ConfigurePortableProfile()
    {
        if (!string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("JONDO_PROFILE_ROOT"))) return;
        if (ReadPortableProfile(AppContext.BaseDirectory) is { } profile)
            Environment.SetEnvironmentVariable("JONDO_PROFILE_ROOT", profile);
    }

    public static string Configuration => Folder(Environment.SpecialFolder.ApplicationData);
    public static string Data => Folder(Environment.SpecialFolder.LocalApplicationData);

    private static string Folder(Environment.SpecialFolder folder)
    {
        string? profile = Environment.GetEnvironmentVariable("JONDO_PROFILE_ROOT");
        if (!string.IsNullOrWhiteSpace(profile))
        {
            if (!Path.IsPathFullyQualified(profile))
                throw new InvalidOperationException("JONDO_PROFILE_ROOT must be an absolute path.");
            return Path.Combine(profile, folder == Environment.SpecialFolder.ApplicationData ? "Configuration" : "Data");
        }
        string path = Environment.GetFolderPath(folder, Environment.SpecialFolderOption.DoNotVerify);
        if (!Path.IsPathFullyQualified(path))
            throw new InvalidOperationException("Cannot locate the user's profile directory; configure HOME/XDG_CONFIG_HOME/XDG_DATA_HOME.");
        return path;
    }
}
