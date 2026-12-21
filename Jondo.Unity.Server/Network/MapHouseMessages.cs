using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Network;

internal static class MapHouseMessages
{
    /// <summary>
    /// Show a street's available copy only to a visitor who does not already own
    /// a copy of that building. Otherwise the tooltip combines "My house"
    /// with the next unsold copy ("abandoned – for sale") as if both described
    /// the same door. The database and the other visitors' offers are unchanged.
    /// </summary>
    internal static House[] OnMap(long mapId, long viewerAccountId = 0)
        => Houses.On(mapId).Where(door => door.IsOwnable).Select(door => new House(
            Houses.HouseIdOf(mapId, door.ElementId), door.Model,
            new HouseInformationCaseHouseOnMap(new([door.ElementId],
                ViewableCopies(HouseStore.CopiesOf(mapId, door.ElementId, door.Copies), viewerAccountId)
                    .Select(house => Instance(house, door)).ToArray())))).ToArray();

    internal static IReadOnlyList<HouseStore.House> ViewableCopies(
        IReadOnlyList<HouseStore.House> copies, long viewerAccountId)
    {
        if (viewerAccountId <= 0 || !copies.Any(h => h.Owned && h.AccountId == viewerAccountId))
            return copies;
        // Keep other real owners visible, but never present an unowned offer
        // as part of an owner's own house. His own copy is shown first.
        return copies.Where(h => h.Owned)
            .OrderByDescending(h => h.AccountId == viewerAccountId)
            .ThenBy(h => h.Instance).ToArray();
    }

    internal static MapComplementaryInHouseInformation? Inside(GameSession session)
    {
        if (!Houses.IsInterior(session.MapId)) return null;
        var (mapId, elementId, instance) = HouseHandler.HouseOf(session.State);
        if (mapId == 0 || !Houses.TryGetDoor(mapId, elementId, out var door) || !door.IsOwnable) return null;
        var house = HouseStore.Of(mapId, elementId, instance);
        if (!house.Owned) return null;
        // «MI CASA» > «Vender» reads this: the house where its lists place it, with its rooms and
        // chests, the same as the door's sale window and the account list (jaa) say.
        var street = MapManager.GetMapInfo(house.Street);
        return new(new(Houses.HouseIdOf(mapId, elementId), door.Model,
            new HouseInformationCaseHouseInside(new(new(street?.PosX ?? 0, street?.PosY ?? 0), Instance(house, door, full: true)))));
    }

    internal static GuildInformation? GuildOf(HouseStore.House house)
    {
        // Match the existing plaque's optional social lookup failure policy.
        if (!house.SharedWithGuild) return null;
        try { return GuildStore.ById(house.GuildId) is { } shared ? GuildStateMessages.Information(shared) : null; }
        catch { return null; }
    }

    internal static HouseInstance Instance(HouseStore.House house, Houses.Door door, bool full = false, bool withGuild = true)
    {
        var (name, tag) = house.Owned ? HouseHandler.AccountTagOf(house.AccountId) : ("", "");
        var result = Instance(house.Instance, name, tag, HouseStore.AskingPrice(house, door.Price),
            house.Owned && house.Locked, withGuild ? GuildOf(house) : null);
        return !full ? result : result with
        {
            RoomsCount = door.Rooms,
            ChestsCount = Houses.ChestCountOf(door.InteriorMapId),
            SkillsId = Houses.PlaqueSkillsOf(door.InteriorMapId).Select(value => checked((int)value)).ToArray(),
        };
    }

    internal static HouseInstance Instance(int instance, string ownerName, string ownerTag, long price, bool adminLocked, GuildInformation? guild)
        // Preserve the short-plaque policy: tag 5 is the admin lock, separately
        // from tag 9's historical has-owner door-lock policy. Full room/skill data
        // belongs to the account/guild lists, not these map plaques.
        => new(false, guild, ownerName.Length > 0, adminLocked, 0, price == 0 ? null : price,
            new(ownerName, ownerTag), ownerName.Length > 0, 0, [], instance);
}
