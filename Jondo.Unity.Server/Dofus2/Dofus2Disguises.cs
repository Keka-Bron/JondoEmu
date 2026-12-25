using System.Text.Json;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The body each transformation gives (content/dofus2/disguises.json). The value of the "changes the appearance"
/// effect names no body of the client: sent as one, the character is a flash of light or nothing at all.
/// </summary>
internal static class Dofus2Disguises
{
    private sealed record Disguise(int Monster, int Bones, bool EndsOnStep);

    private static readonly Lazy<IReadOnlyDictionary<int, Disguise>> All = new(Read);

    private static IReadOnlyDictionary<int, Disguise> Read()
    {
        try
        {
            var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/disguises.json"))).RootElement;
            return root.GetProperty("disguises").EnumerateArray().ToDictionary(d => d.GetProperty("item").GetInt32(), d => new Disguise(
                d.TryGetProperty("monster", out var monster) ? monster.GetInt32() : 0,
                d.TryGetProperty("bones", out var bones) ? bones.GetInt32() : 0,
                d.TryGetProperty("step", out var step) && step.GetBoolean()));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("looks", $"the disguises could not be read: {ex.Message}");
            return new Dictionary<int, Disguise>();
        }
    }

    internal static IEnumerable<int> Items => All.Value.Keys;

    /// <summary>The body an item gives, or null when nothing says which: the character keeps its own.</summary>
    public static EntityLook? LookOf(int gid)
    {
        if (!All.Value.TryGetValue(gid, out var disguise)) return null;
        return disguise.Bones > 0 ? new EntityLook { BonesId = (uint)disguise.Bones, Scales = [100] } : Dofus2Monsters.Kind(disguise.Monster)?.Look;
    }

    public static bool EndsOnStep(int gid) => All.Value.TryGetValue(gid, out var disguise) && disguise.EndsOnStep;
}
