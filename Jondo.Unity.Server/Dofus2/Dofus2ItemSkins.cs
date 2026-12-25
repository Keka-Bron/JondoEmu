using System.Text.Json;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The skins of worn items that the measured table does not have, or has with a skin newer than this client
/// (content/dofus2/item_skins.json). A row with "over" goes before the measured table, which is wrong for this client.
/// </summary>
internal static class Dofus2ItemSkins
{
    private static readonly Lazy<IReadOnlyDictionary<int, (int Skin, bool Over)>> All = new(Read);

    private static IReadOnlyDictionary<int, (int, bool)> Read()
    {
        try
        {
            using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/item_skins.json")));
            return file.RootElement.GetProperty("skins").EnumerateArray()
                .ToDictionary(s => s.GetProperty("item").GetInt32(), s => (s.GetProperty("skin").GetInt32(), s.TryGetProperty("over", out var over) && over.GetBoolean()));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn("items", $"the item skins could not be read: {ex.Message}");
            return new Dictionary<int, (int, bool)>();
        }
    }

    /// <summary>The item's skin, or 0 when the table does not have it.</summary>
    public static int Of(int gid) => All.Value.GetValueOrDefault(gid).Skin;

    /// <summary>Whether the item's skin here goes before the measured one.</summary>
    public static bool Over(int gid) => All.Value.GetValueOrDefault(gid).Over;
}
