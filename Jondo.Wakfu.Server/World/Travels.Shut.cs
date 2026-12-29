using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>Whether whoever comes into the game where it had left it could go anywhere from there.</summary>
public sealed partial class Travels
{
    /// <summary>How far from where somebody was one looks for ground that players walk on.</summary>
    private const int Beside = 6;

    /// <summary>Whether a quest somebody is at goes on in a world, and so takes it out of there.</summary>
    public Func<WakfuConnection, long, bool> HasStoryIn { get; set; } = (_, _) => false;

    /// <summary>What takes somebody out of a world by using it.</summary>
    private bool LeadsOut(WakfuConnection client, WorldElement element, long world) => Scenery.IsShown(element) && element.Kind switch
    {
        ElementKind.Zaap or ElementKind.ZaapOutOnly or ElementKind.Drago or ElementKind.Boat => true,
        ElementKind.Teleporter => int.TryParse(element.Parameter, out int id) && _teleporters.TryGetValue(id, out Teleporter? teleporter)
            && teleporter.Exits.Any(exit => exit.World != world && (exit.Criterion.Length == 0 || MayTakeExit(client, exit.Criterion))),
        _ => false,
    };

    /// <summary>
    /// Where somebody comes in who was in a place: there, or the nearest ground when it was on none that players get to. Null when it would
    /// be shut in: in a world whose story is over and that nothing leads out of, or in a piece of one that nobody gets to.
    /// </summary>
    internal Place? WayIn(WakfuConnection client, Place place)
    {
        // What is of somebody's own has its way out, and those who keep it say where one comes back to.
        if (place.World < 0 || place.Copy < 0 || walks.Maps is not { } maps || scenery.Elements is not { } elements)
            return place;
        if (!maps.Exists(place.World))
            return null;
        bool goesOn = HasStoryIn(client, place.World);
        List<WorldElement> ways = [.. elements.Of(place.World).Values.Where(element => LeadsOut(client, element, place.World))];
        if (ways.Count == 0 && !goesOn)
            return null;
        if (!maps.At(place.World, place.X, place.Y).Any(ground => ground.Walkable) || maps.IsNook(place))
            return maps.Nearest(place.World, place.X, place.Y, Beside, maps.IsReached) is { } near ? near with { Copy = place.Copy } : goesOn ? place : null;
        // A room by itself, that only a story takes to, is left by a door of its own.
        return maps.IsReached(place) || goesOn || ways.Any(element => maps.Nearest(place.World, element.X, element.Y, 2) is { } beside && maps.AreTogether(beside, place)) ? place : null;
    }
}
