using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server.World;

/// <summary>Walking: the client goes on its own, and the server follows it while the ground allows it.</summary>
public sealed class WalkHandler(
    IWakfuCharacters characters, Population population, Scenery scenery, Action<string> log)
{
    /// <summary>The ground; without it (no client folder at hand) every walk is believed.</summary>
    public WorldMaps? Maps { get; set; }

    /// <summary>Whoever has something to do when somebody has walked.</summary>
    /// <summary>Whether a cell has floor where the client's own maps do not say; null where they do.</summary>
    public Func<WakfuConnection, Place, bool?> HasFloor { get; set; } = (_, _) => null;

    /// <summary>Whether nothing that is shut stands in the way.</summary>
    public Func<WakfuConnection, IReadOnlyList<Place>, bool> IsOpen { get; set; } = (_, _) => true;

    /// <summary>Why a way is shut, where it is not for the monsters of the room.</summary>
    public Func<WakfuConnection, string?> WhyShut { get; set; } = _ => null;

    public Func<WakfuConnection, Task> Walked { get; set; } = _ => Task.CompletedTask;

    /// <summary>What the client draws together; without its folder everything is.</summary>
    public WorldRooms? Rooms { get; set; }

    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["WalkRequest"] = WalkAsync;

    internal HashSet<Cell>? Barriers(WakfuConnection client, long world) => scenery.Barriers(client, world);

    /// <summary>
    /// What there is in the way of whoever walks around a place, besides the ground itself. As in the client, a resource takes
    /// up its whole cell, and a thing only the floor it stands on when there are others (VJ.a).
    /// </summary>
    internal Func<Cell, bool> TakenUp(WakfuConnection client, Place place)
    {
        HashSet<(int, int)> whole = [.. Growing(place)];
        HashSet<Cell> floors = [];
        foreach (Cell cell in scenery.TakenUp(client, place))
            if (Maps?.At(place.World, cell.X, cell.Y).Skip(1).Any() == true)
                floors.Add(cell);
            else
                whole.Add((cell.X, cell.Y));
        return cell => whole.Contains((cell.X, cell.Y)) || floors.Contains(cell) || HasFloor(client, place with { X = cell.X, Y = cell.Y, Altitude = cell.Altitude }) == false;
    }

    /// <summary>The cells of the resources that nobody goes through.</summary>
    public Func<Place, IEnumerable<(int X, int Y)>> Growing { get; set; } = _ => [];

    private async Task WalkAsync(WakfuConnection client, WireReader body)
    {
        WalkRequest request = WalkRequest.Read(body);
        WalkPath path = request.Path;
        if (client.Character is not { } character || path.Steps.Count == 0)
            return;

        List<Place> cells =
            [.. path.Cells().Select(cell => character.Place with { X = cell.X, Y = cell.Y, Altitude = cell.Altitude })];
        var barriers = Barriers(client, character.Place.World);
        bool open = IsOpen(client, cells) && !cells.Skip(1).Any(cell => barriers?.Contains(new Cell(cell.X, cell.Y, cell.Altitude)) == true);
        if (!open || !IsOnItsWay(client, character, cells[0]) || !cells.Skip(1).All(cell => HasFloor(client, cell) ?? CanStand(cell)))
        {
            log($"character {character.Id} cannot walk from {cells[0]} to {cells[^1]}: back to {character.Place}");
            client.Walk = [];
            await client.SendAsync(
                new ActorTeleport(character.Id, character.Place.X, character.Place.Y, character.Place.Altitude));
            if (!open)
                await StaffCommands.SayAsync(client, WhyShut(client) ?? Texts.RoomNotDone(client.Language));
            return;
        }

        if (await scenery.FallsAsync(client, cells, request.PerCell))
            return;

        (client.Walk, client.WalkPace) = (cells, request.PerCell);
        // Where those of the server go is kept as they leave: a hundred of them never stop.
        Place stood = character.Place;
        if (client.Change(was => was.Id == character.Id && was.Place == stood ? was with { Place = cells[^1], Direction = path.Steps[^1].Direction } : null,
            client.IsSimulated ? null : characters.Keep) is not { } walked)
        {
            client.Walk = [];
            if (client.Character is { } now && now.Id == character.Id && now.Place.IsWith(stood))
                await client.SendAsync(new ActorTeleport(now.Id, now.Place.X, now.Place.Y, now.Place.Altitude));
            return;                                      // it has been taken somewhere else meanwhile
        }

        character = walked;
        await population.MoveAsync(client, new ActorWalk(character.Id, path));
        await scenery.WalkAsync(client, cells, request.PerCell);
        await Walked(client);
    }

    /// <summary>A walk starts where the last one ended, or anywhere along it when the player changes its mind midway.</summary>
    private static bool IsOnItsWay(WakfuConnection client, WakfuCharacter character, Place start) =>
        start == character.Place || client.Walk.Contains(start);

    private bool CanStand(Place place) => Maps is not { } maps || maps.CanStand(place);
}
