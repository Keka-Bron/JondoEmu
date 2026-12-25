using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the client is told of each house: its door, its sheet inside and in the guild's and agency's lists.</summary>
internal static partial class Dofus2Houses
{
    public const int DoorType = 70, ChestType = 85, ExitType = 129;
    public const int LockSkill = 81, EnterSkill = 84, BuySkill = 97, SellSkill = 98, UnlockSkill = 100, PriceSkill = 108,
        ChestOpenSkill = 104, ChestLockSkill = 105, ChestUnlockSkill = 106, ExitSkill = 187;

    /// <summary>A skill's use id. The estates' own elements carry the skill in it.</summary>
    public static uint SkillUid(int element, int skill) => (uint)(element * 256 + skill);

    public static InteractiveElement Element(int id, int type, params int[] skills) => new()
    {
        ElementId = (uint)id, ElementTypeId = type,
        EnabledSkills = skills.Select(s => new InteractiveElementSkill { SkillId = (uint)s, SkillInstanceUid = SkillUid(id, s) }).ToList(),
        DisabledSkills = [],
    };

    /// <summary>What it costs now; 0 when its owner does not sell it.</summary>
    public static int PriceOf(HouseDoor door, HouseDeed? deed) => deed is null ? door.Price : deed.Price;

    /// <summary>The door's skills: the owner locks and sells, anybody else buys when it is for sale.</summary>
    public static int[] DoorSkills(HouseDoor door, HouseDeed? deed, long accountId)
    {
        if (deed is not null && deed.AccountId == accountId)
            return [EnterSkill, deed.Code == "" ? LockSkill : UnlockSkill, deed.Price > 0 ? PriceSkill : SellSkill];
        return PriceOf(door, deed) > 0 ? [EnterSkill, BuySkill] : [EnterSkill];
    }

    public static InteractiveElement DoorElement(HouseDoor door, HouseDeed? deed, long accountId) =>
        Element(door.Id, DoorType, DoorSkills(door, deed, accountId));

    public static InteractiveElement ChestElement(int element, string code, bool owner) => owner
        ? Element(element, ChestType, ChestOpenSkill, code == "" ? ChestLockSkill : ChestUnlockSkill)
        : Element(element, ChestType, ChestOpenSkill);

    /// <summary>The house on the street, with the guild's emblem when its owner lets this guild see it.</summary>
    public static HouseInformations Outside(HouseDoor door, HouseDeed? deed, EstateGuild? shared, long viewerGuild)
    {
        bool emblem = deed is not null && shared is not null && deed.Rights.HasFlag(HouseRights.Shared) &&
                      deed.Rights.HasFlag(shared.Id == viewerGuild ? HouseRights.EmblemForGuild : HouseRights.EmblemForOthers);
        var house = emblem ? new HouseInformationsExtended { GuildInfo = shared!.Informations } : new HouseInformations();
        house.HouseId = (uint)door.Id;
        house.DoorsOnMap = [(uint)door.Id];
        house.OwnerName = deed?.Owner ?? "";
        house.IsOnSale = PriceOf(door, deed) > 0;
        house.IsSaleLocked = false;
        house.ModelId = (uint)door.Model;
        return house;
    }

    public static HouseInformationsInside Indoors(HouseDoor door, HouseDeed? deed)
    {
        var (x, y) = Dofus2Interactives.PositionOf(door.Map);
        return new HouseInformationsInside
        {
            HouseId = (uint)door.Id, ModelId = (uint)door.Model,
            OwnerId = deed is null ? -1 : Dofus2Ids.Of(deed.CharacterId), OwnerName = deed?.Owner ?? "",
            WorldX = x, WorldY = y, Price = (uint)PriceOf(door, deed), IsLocked = deed is { Code: not "" },
        };
    }

    public static AccountHouseInformations ForAccount(HouseDoor door)
    {
        var (x, y) = Dofus2Interactives.PositionOf(door.Map);
        return new AccountHouseInformations
        {
            HouseId = (uint)door.Id, ModelId = (uint)door.Model, WorldX = x, WorldY = y, MapId = (int)door.Map,
            SubAreaId = (uint)Dofus2Maps.SubAreaOf(door.Map),
        };
    }

    public static HouseInformationsForGuild ForGuild(HouseDoor door, HouseDeed deed)
    {
        var (x, y) = Dofus2Interactives.PositionOf(door.Map);
        return new HouseInformationsForGuild
        {
            HouseId = (uint)door.Id, ModelId = (uint)door.Model, OwnerName = deed.Owner, WorldX = x, WorldY = y,
            SkillListIds = SkillsIn(door.Room), GuildshareParams = (uint)deed.Rights,
        };
    }

    public static HouseInformationsForSell ForSale(HouseDoor door, HouseDeed? deed, bool ownerConnected)
    {
        var (x, y) = Dofus2Interactives.PositionOf(door.Map);
        return new HouseInformationsForSell
        {
            ModelId = (uint)door.Model, OwnerName = deed?.Owner ?? "", OwnerConnected = ownerConnected, WorldX = x, WorldY = y,
            SubAreaId = (uint)Dofus2Maps.SubAreaOf(door.Map), NbRoom = door.Room.Rooms, NbChest = door.Room.Chests,
            SkillListIds = SkillsIn(door.Room), IsLocked = deed is { Code: not "" }, Price = (uint)PriceOf(door, deed),
        };
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<int>> RoomSkills = new();

    /// <summary>The workshops of a house: the skills on its maps the client lists as available in a house.</summary>
    public static List<int> SkillsIn(HouseRoom room) => RoomSkills.GetOrAdd(room.Entrance, _ => room.Maps
        .SelectMany(m => Dofus2Interactives.On(m.Map)).SelectMany(e => e.Skills).Select(s => s.Skill)
        .Where(Dofus2EstateData.HouseSkills.Contains).Distinct().Order().ToList());


    /// <summary>The map message as the client expects it inside a house: with the house it is.</summary>
    public static MapComplementaryInformationsDataMessage Inside(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        if (HouseOf(player) is not { } door) return map;
        return new MapComplementaryInformationsDataInHouseMessage
        {
            SubAreaId = map.SubAreaId, MapId = map.MapId, SubareaAlignmentSide = map.SubareaAlignmentSide, Houses = map.Houses,
            Actors = map.Actors, InteractiveElements = map.InteractiveElements, StatedElements = map.StatedElements,
            Obstacles = map.Obstacles, Fights = map.Fights, CurrentHouse = Indoors(door, Dofus2HouseStore.Of(door.Id)),
        };
    }

    /// <summary>Puts on a map the doors, the chests and the ways out that belong to houses.</summary>
    public static void Furnish(Dofus2Player player, MapComplementaryInformationsDataMessage map)
    {
        long account = player.Connection.AccountId;
        var mine = new List<InteractiveElement>();
        foreach (var door in Dofus2EstateData.DoorsOn(player.MapId))
        {
            mine.Add(DoorElement(door, Dofus2HouseStore.Of(door.Id), account));
            map.Houses.Add(OutsideFor(player, door));
        }
        if (HouseOf(player) is { } house && house.Room.On(player.MapId) is { } room)
        {
            bool owner = Dofus2HouseStore.Of(house.Id)?.AccountId == account;
            mine.AddRange(room.Chests.Select(c => ChestElement(c, owner ? Dofus2HouseStore.ChestOf(house.Id, c).Code : "", owner)));
            mine.AddRange(room.Exits.Select(e => Element(e, ExitType, ExitSkill)));
        }
        var ids = mine.Select(e => e.ElementId).ToHashSet();
        map.InteractiveElements.RemoveAll(e => ids.Contains(e.ElementId));
        map.InteractiveElements.AddRange(mine);
    }

    private static HouseInformations OutsideFor(Dofus2Player viewer, HouseDoor door)
    {
        var deed = Dofus2HouseStore.Of(door.Id);
        return Outside(door, deed, deed is { GuildId: not 0 } ? Dofus2EstateGuilds.ById(deed.GuildId) : null,
            Dofus2EstateGuilds.Of(viewer.Character.Id)?.Id ?? 0);
    }
}
