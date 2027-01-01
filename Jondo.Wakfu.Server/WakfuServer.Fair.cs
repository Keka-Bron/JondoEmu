using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

public sealed partial class WakfuServer
{
    /// <summary>Opens the digging games of the Trool Fair.</summary>
    private void OpenFair(WorldMaps maps, ResourceFields fields)
    {
        var games = new FairGames(_items, _quests, _world, _scenery, maps, fields, _clock, _log);
        _world.Copies.RoomIn = games.RoomIn;
        fields.IsFull = FairGames.Has;
        var gated = _scenery.Gated;
        _scenery.Gated = (place, element) => games.StateOf(place, element) ?? gated(place, element);
        var returns = _travels.HasStoryReturn;
        _travels.HasStoryReturn = (client, place) => FairGames.Has(place.World) || returns(client, place);
        var back = _world.Back;
        _world.Back = character => games.OutOf(character.Place.World) ?? back(character);
        _world.Arrivals.Add(games.ArriveAsync);
        _crafts.Found = games.FoundAsync;
    }
}
