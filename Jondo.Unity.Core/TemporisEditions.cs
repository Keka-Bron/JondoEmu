namespace Jondo.Unity.Launcher;

/// <summary>
/// The Temporis editions a classic server can open beside itself: where each lives under the emulator's folder and
/// how far its ports are from the classic ones. The server and the launcher both go by this.
/// </summary>
public static class TemporisEditions
{
    public static IReadOnlyList<int> All { get; } = [7, 8];

    public static string FolderOf(int season) => season switch
    {
        7 => "vii",
        8 => "viii",
        _ => throw new ArgumentOutOfRangeException(nameof(season)),
    };

    public static string HomeOf(string root, int season) => Path.Combine(root, "temporis", FolderOf(season));

    public static string NameOf(int season) => season switch
    {
        7 => "Temporis VII · Osatopia",
        8 => "Temporis VIII · Osatopia 2",
        _ => throw new ArgumentOutOfRangeException(nameof(season)),
    };

    /// <param name="season">Zero for the classic world.</param>
    public static int OffsetOf(int season) => season switch
    {
        0 => 0,
        7 => 1000,
        8 => 2000,
        _ => throw new ArgumentOutOfRangeException(nameof(season)),
    };

    public static PublicServerPorts PortsOf(int season)
    {
        int offset = OffsetOf(season);
        var ports = new PublicServerPorts
        {
            Game = ServerPorts.Game + offset, GameNode = ServerPorts.GameNode + offset,
            Chat = ServerPorts.Chat + offset, Haapi = ServerPorts.Haapi + offset, Zaap = ServerPorts.Zaap + offset,
        };
        ports.Validate();
        return ports;
    }
}
