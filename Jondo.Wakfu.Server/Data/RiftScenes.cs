using System.Globalization;
using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace Jondo.Wakfu.Server.Data;

/// <summary>
/// The moments of the script that the client has for one of the events with time rifts: they say in the chat and on the map what has just come. Each
/// event has its own numbers, and what each is for is only written over it, in the script.
/// </summary>
/// <param name="Again">Puts the rifts that are open back on the map.</param>
/// <param name="Rifts">One for each of the four that can be open.</param>
public sealed partial record RiftScenes(int Again, IReadOnlyList<int> Rifts, int Horde, int Bosses)
{
    /// <summary>Null when the client has no such script, or not all of them.</summary>
    public static RiftScenes? Of(string clientFolder, int challenge)
    {
        string file = Path.Combine(clientFolder, "contents", "scripts", "scripts.jar");
        if (!File.Exists(file))
            return null;
        using ZipArchive archive = ZipFile.OpenRead(file);
        if (archive.GetEntry($"scenario/{challenge}.lua") is not { } entry)
            return null;
        using var reader = new StreamReader(entry.Open(), Encoding.UTF8);
        return Read(reader.ReadToEnd());
    }

    internal static RiftScenes? Read(string script)
    {
        var all = Moment().Matches(script).Select(each => (Told: each.Groups[1].Value, Number: int.Parse(each.Groups[2].Value, CultureInfo.InvariantCulture))).ToArray();
        int The(string what) => all.FirstOrDefault(each => each.Told.Contains(what, StringComparison.OrdinalIgnoreCase)).Number;
        var scenes = new RiftScenes(The("Reload des landmarks"), [.. Enumerable.Range(1, 4).Select(which => The($"Spawn du portail {which}"))], The("Spawn une horde"), The("- Spawn des "));
        return scenes.Again > 0 && scenes.Horde > 0 && scenes.Bosses > 0 && scenes.Rifts.All(each => each > 0) ? scenes : null;
    }

    [GeneratedRegex(@"^--[ \t]*(\[.+)\r?\n(?:--.*\r?\n)*function event_\w*_(\d+)\(", RegexOptions.Multiline)]
    private static partial Regex Moment();
}
