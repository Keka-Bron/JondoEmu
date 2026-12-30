using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Server.World;

/// <summary>
/// Who the protectors of the territories are. The client's tables give each one a name of its own and its place, and among the people of
/// the world there is somebody of that very name: Bettie Phenix, who looks after the fields of Astrub, or Croesus Scruge its mines.
/// </summary>
internal static class Keepers
{
    /// <summary>The kind of an action that is talking.</summary>
    private const int Talks = 4;

    /// <summary>The kind of people that each protector is, for those that the client has.</summary>
    public static IReadOnlyDictionary<int, int> Of(string clientFolder, IReadOnlyList<int> protectors, IReadOnlyDictionary<int, Monster> kinds)
    {
        var names = new ItemNames(clientFolder, ItemNames.Protectors);
        var people = new ItemNames(clientFolder, ItemNames.Monsters);
        ILookup<string, Monster> byName = kinds.Values.ToLookup(kind => people.Of(kind.Id, "en"), StringComparer.Ordinal);
        Dictionary<int, Monster[]> same = protectors.Distinct().Select(id => (Id: id, Name: names.Of(id, "en"))).Where(each => each.Name.Length > 0 && byName.Contains(each.Name))
            .ToDictionary(each => each.Id, each => byName[each.Name].OrderByDescending(kind => kind.Actions.Any(action => action.Kind == Talks)).ThenBy(kind => kind.Id).ToArray());
        // Some have several bodies, one for each story they are in: the one that looks after a land is of the family most of them are of.
        Dictionary<int, int> families = same.Values.Where(each => each.Length == 1).GroupBy(each => each[0].Family).ToDictionary(each => each.Key, each => each.Count());
        return same.ToDictionary(each => each.Key, each => each.Value.OrderByDescending(kind => kind.Actions.Any(action => action.Kind == Talks))
            .ThenByDescending(kind => families.GetValueOrDefault(kind.Family)).ThenBy(kind => kind.Id).First().Id);
    }
}
