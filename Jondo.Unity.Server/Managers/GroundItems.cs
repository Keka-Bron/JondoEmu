using System.Text.Json;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

/// <summary>
/// The items lying on the maps, one to a cell, until somebody stops there. They live as long as the
/// server runs, as the ones on Ankama's maps are gone after a restart.
/// </summary>
internal static class GroundItems
{
    internal sealed record Lying(int Gid, int Quantity, string Effects, int CellId);

    /// <summary>The client's item category of quest objects, which it does not let go of either.</summary>
    private const int QuestCategory = 3;
    private const int CellCount = 560;

    // By instance: one owner's haven bag is not another's, though both are the same map.
    private static readonly Dictionary<Ground, List<Lying>> Maps = [];
    private static readonly object Gate = new();

    private static readonly Lazy<HashSet<int>> QuestTypes = new(() =>
    {
        using var file = JsonDocument.Parse(File.ReadAllBytes(Jondo.Unity.Launcher.Paths.ItemTypesJson));
        return file.RootElement.GetProperty("types").EnumerateArray()
            .Where(t => t.GetProperty("categoryId").GetInt32() == QuestCategory)
            .Select(t => t.GetProperty("id").GetInt32()).ToHashSet();
    });

    /// <summary>Whether an item may leave its owner for the ground: not worn, not linked, not a quest's.</summary>
    internal static bool MayDrop(Equipment.Item item)
        => item.Position == Equipment.Bag && !BoundItems.Holds(item.Template)
           && !ItemBinding.BlocksTransfer(item.Effects, DateTimeOffset.UtcNow)
           && !QuestTypes.Value.Contains(DatabaseManager.GetItemTemplateType(item.Template));

    /// <summary>
    /// A ground: a map and, in a haven bag, whose. There it is the account's on its server, as its chest is: what
    /// one of its characters laid, the others find.
    /// </summary>
    internal readonly record struct Ground(MapAudienceScope Map, AccountOnServer? Bag)
    {
        public long MapId => Map.MapId;
    }

    /// <summary>The ground somebody stands on.</summary>
    internal static Ground Under(SessionState state)
    {
        var map = MapAudienceScope.Capture(state);
        return map.BagOwner is { } owner && AccountOnServer.OfCharacter(owner) is { AccountId: > 0 } account
            ? new(map with { BagOwner = null }, account) : new(map, null);
    }

    internal static IReadOnlyList<Lying> On(Ground map)
    {
        lock (Gate) return Maps.TryGetValue(map, out var lying) ? lying.ToArray() : [];
    }

    /// <summary>Lays an item on the nearest free cell around one, or gives null when there is none.</summary>
    internal static Lying? Lay(Ground map, int around, int gid, int quantity, string effects)
    {
        lock (Gate)
        {
            if (!Maps.TryGetValue(map, out var lying)) Maps[map] = lying = [];
            int cell = Enumerable.Range(0, CellCount)
                .Where(c => c != around && MapGeometry.Distance(c, around) <= 2 && MapManager.IsCellWalkable(map.MapId, c)
                            && !TeleportManager.TryGetCellTrigger(map.MapId, c, out _) && lying.All(i => i.CellId != c))
                .OrderBy(c => MapGeometry.Distance(c, around)).ThenBy(c => c).FirstOrDefault(-1);
            if (cell < 0) return null;
            var laid = new Lying(gid, quantity, effects, cell);
            lying.Add(laid);
            return laid;
        }
    }

    /// <summary>Takes what lies on a cell, once: of two characters stopping there, one gets it.</summary>
    internal static bool Take(Ground map, Lying item)
    {
        lock (Gate)
        {
            if (!Maps.TryGetValue(map, out var lying) || !lying.Remove(item)) return false;
            if (lying.Count == 0) Maps.Remove(map);
            return true;
        }
    }

    internal static void PutBack(Ground map, Lying item)
    {
        lock (Gate)
        {
            if (!Maps.TryGetValue(map, out var lying)) Maps[map] = lying = [];
            lying.Add(item);
        }
    }
}
