using System;
using System.Collections.Generic;
using System.Linq;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The rules of the 2.07 houses, paddocks and mounts, and their content against the client's own data.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2EstatesTests
{
    private static readonly DateTime Now = new(2024, 1, 10, 12, 0, 0, DateTimeKind.Utc);

    /// <summary>A mount that is nobody's and in no table.</summary>
    private static Dofus2Mount Mount(int model = 3, bool female = false, int level = 1) => new()
    {
        Id = 1, Model = model, Sheet = new MountSheet
        {
            Name = "Mount", Female = female, Experience = Dofus2MountRules.FloorOf(level), RestedAt = Now,
            Energy = Dofus2MountRules.EnergyMax(level), Maturity = Dofus2MountRules.AdultAt(model),
        },
    };

    private static HouseDoor Door(int price = 1000) =>
        new(7, 1, 100, 5, price, new HouseRoom(2, 200, [new HouseMap(2, [11, 12], [], []), new HouseMap(3, [13], [], [])]));

    // ----- content --------------------------------------------------------------------------------------------

    [Fact]
    public void Every_door_opens_on_a_room_one_can_stand_in_and_leave()
    {
        if (!EstateSeat.OpenData()) return;
        Assert.True(Dofus2EstateData.Doors.Count > 500);
        foreach (var door in Dofus2EstateData.Doors.Values)
        {
            Assert.True(Dofus2Maps.Exists(door.Map) && Dofus2Maps.IsWalkable(door.Room.Entrance, door.Room.Cell), $"door {door.Id}");
            Assert.True(door.Room.Maps.Any(m => m.ExitCells.Count + m.Exits.Count > 0), $"no way out of {door.Id}");
            Assert.NotNull(door.Room.On(door.Room.Entrance));
            Assert.True(door.Price > 0, $"door {door.Id} has no price");
            Assert.Contains(door, Dofus2EstateData.DoorsOn(door.Map));
            Assert.False(door.Room.Maps.Any(m => m.ExitCells.Contains(door.Room.Cell)), $"one comes in on the way out of {door.Id}");
        }
    }

    [Fact]
    public void Every_paddock_has_its_ground_and_every_certificate_its_mount()
    {
        if (!EstateSeat.OpenData()) return;
        Assert.True(Dofus2EstateData.Paddocks.Count > 400);
        Assert.Equal(9, Dofus2EstateData.Paddocks.Values.Count(p => p.Public));
        foreach (var place in Dofus2EstateData.Paddocks.Values)
            Assert.True(Dofus2EstateData.FarmCells(place.Map).Count >= place.Places, $"paddock {place.Map}");
        foreach (var kind in Enum.GetValues<BreedingKind>()) Assert.Contains(Dofus2EstateData.Objects.Values, o => o.Kind == kind);
        foreach (int gid in Dofus2EstateData.Objects.Keys.Concat(Dofus2PaddockStore.PublicObjects)) Assert.NotNull(Dofus2Items.Template(gid));
        foreach (var mount in Dofus2EstateData.Mounts.Values.Where(m => m.Certificate > 0))
        {
            Assert.Equal(mount.Id, Dofus2EstateData.MountOfCertificate(mount.Certificate));
            Assert.Equal(Dofus2EstateData.CertificateType, Dofus2Items.Template(mount.Certificate)!.TypeId);
            if (mount.Id is not (1 or 6 or 74 or 75)) Assert.NotEmpty(Dofus2MountViews.EffectsOf(mount.Id, 100)); // Wild ones give nothing.
        }
        Assert.Equal(7807, Dofus2EstateData.Mounts[1].Certificate);
    }

    [Theory]
    [InlineData(147768, 1287)]
    [InlineData(144419, 1289)]
    public void The_estate_agents_stand_in_their_cities(long map, int npc)
    {
        if (!EstateSeat.OpenData()) return;
        var agent = Assert.Single(Dofus2Npcs.On(map), n => n.NpcId == npc);
        Assert.True(Dofus2Maps.IsWalkable(map, agent.Cell));
        Assert.False(Dofus2Maps.IsMapChange(map, agent.Cell));
    }

    // ----- houses ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_door_offers_what_each_one_may_do()
    {
        var door = Door();
        Assert.Equal([84, 97], Dofus2Houses.DoorSkills(door, null, 1));
        var deed = new HouseDeed { HouseId = 7, AccountId = 1 };
        Assert.Equal([84, 81, 98], Dofus2Houses.DoorSkills(door, deed, 1));
        Assert.Equal([84], Dofus2Houses.DoorSkills(door, deed, 2));
        (deed.Price, deed.Code) = (500, "1");
        Assert.Equal([84, 100, 108], Dofus2Houses.DoorSkills(door, deed, 1));
        Assert.Equal([84, 97], Dofus2Houses.DoorSkills(door, deed, 2));
        var element = Dofus2Houses.DoorElement(door, deed, 2);
        Assert.Equal(Dofus2Houses.DoorType, element.ElementTypeId);
        Assert.All(element.EnabledSkills, s => Assert.Equal(Dofus2Houses.SkillUid(7, (int)s.SkillId), s.SkillInstanceUid));
        Assert.Single(Dofus2Houses.ChestElement(11, "", false).EnabledSkills);
        Assert.Equal(2, Dofus2Houses.ChestElement(11, "", true).EnabledSkills.Count);
    }

    [Fact]
    public void Locks_let_in_the_owner_then_the_guild_then_who_knows_the_code()
    {
        Assert.Equal(Dofus2Houses.Entry.Free, Dofus2Houses.DoorFor(null, 1, 0));
        var deed = new HouseDeed { HouseId = 7, AccountId = 1, Code = "12" };
        Assert.Equal(Dofus2Houses.Entry.Free, Dofus2Houses.DoorFor(deed, 1, 0));
        Assert.Equal(Dofus2Houses.Entry.Code, Dofus2Houses.DoorFor(deed, 2, 9));
        // Rights without the share itself count for nothing.
        (deed.GuildId, deed.Rights) = (9, HouseRights.GuildEnters | HouseRights.OthersKeptOut | HouseRights.ChestsClosedToOthers);
        Assert.Equal(Dofus2Houses.Entry.Code, Dofus2Houses.DoorFor(deed, 2, 9));
        deed.Rights |= HouseRights.Shared;
        Assert.Equal(Dofus2Houses.Entry.Free, Dofus2Houses.DoorFor(deed, 2, 9));
        Assert.Equal(Dofus2Houses.Entry.Never, Dofus2Houses.DoorFor(deed, 2, 8));
        Assert.Equal(Dofus2Houses.Entry.Never, Dofus2Houses.DoorFor(deed, 2, 0));
        // The chests have locks and rights of their own.
        Assert.Equal(Dofus2Houses.Entry.Free, Dofus2Houses.ChestFor(deed, "", 2, 9));
        Assert.Equal(Dofus2Houses.Entry.Code, Dofus2Houses.ChestFor(deed, "5", 2, 9));
        Assert.Equal(Dofus2Houses.Entry.Never, Dofus2Houses.ChestFor(deed, "", 2, 8));
    }

    [Fact]
    public void The_emblem_on_the_door_is_shown_to_whom_the_owner_lets()
    {
        var guild = new EstateGuild(9, "Guild", 40, new GuildEmblem());
        var deed = new HouseDeed { HouseId = 7, AccountId = 1, Owner = "Owner", GuildId = 9, Rights = HouseRights.Shared | HouseRights.EmblemForGuild };
        Assert.IsType<HouseInformationsExtended>(Dofus2Houses.Outside(Door(), deed, guild, 9));
        var plain = Dofus2Houses.Outside(Door(), deed, guild, 0);
        Assert.IsType<HouseInformations>(plain);
        Assert.Equal("Owner", plain.OwnerName);
        Assert.False(plain.IsOnSale);
        Assert.True(Dofus2Houses.Outside(Door(), null, null, 0).IsOnSale);
        Assert.Equal((3, 0), (Dofus2Houses.MostShared(39), Dofus2Houses.MostShared(9)));
    }

    [Fact]
    public void The_agency_filters_and_gives_its_houses_and_paddocks_by_pages()
    {
        var numbers = Enumerable.Range(1, 45).ToList();
        Assert.Equal((1u, 3u, 20), (Dofus2EstateAgency.Page(numbers, 0).Index, Dofus2EstateAgency.Page(numbers, 0).Pages, Dofus2EstateAgency.Page(numbers, 0).Shown.Count));
        Assert.Equal([41, 42, 43, 44, 45], Dofus2EstateAgency.Page(numbers, 9).Shown);
        Assert.Equal((1u, 1u), (Dofus2EstateAgency.Page(new List<int>(), 1).Index, Dofus2EstateAgency.Page(new List<int>(), 1).Pages));
        if (!EstateSeat.OpenData()) return;

        var all = Dofus2EstateAgency.Houses(new HouseToSellFilterMessage { AreaId = -1 }, 1);
        Assert.Equal(20, all.HouseList.Count);
        Assert.Equal(all.HouseList.Select(h => h.Price).Order(), all.HouseList.Select(h => h.Price));
        uint price = all.HouseList[0].Price;
        Assert.All(Dofus2EstateAgency.Houses(new HouseToSellFilterMessage { AreaId = -1, MaxPrice = price }, 1).HouseList, h => Assert.Equal(price, h.Price));
        Assert.All(Dofus2EstateAgency.Houses(new HouseToSellFilterMessage { AreaId = -1, AtLeastNbRoom = 3, AtLeastNbChest = 2 }, 1).HouseList,
            h => Assert.True(h.NbRoom >= 3 && h.NbChest >= 2));
        int area = Dofus2Interactives.AreaOf(Dofus2EstateData.Doors.Values.First().Map);
        Assert.True(Dofus2EstateAgency.Houses(new HouseToSellFilterMessage { AreaId = area }, 1).TotalPage < all.TotalPage);

        var paddocks = Dofus2EstateAgency.Paddocks(new PaddockToSellFilterMessage { AreaId = -1, AtLeastNbMount = 10, AtLeastNbMachine = 10 }, 1);
        Assert.NotEmpty(paddocks.PaddockList);
        Assert.All(paddocks.PaddockList, p => Assert.True(p.NbMount >= 10 && p.NbObject >= 10 && p.Price > 0));
        Assert.Empty(Dofus2EstateAgency.Paddocks(new PaddockToSellFilterMessage { AreaId = -1, MaxPrice = 1 }, 1).PaddockList);
    }

    // ----- paddocks -------------------------------------------------------------------------------------------

    [Fact]
    public void Only_a_guild_leader_with_a_mount_and_the_kamas_buys_a_paddock()
    {
        var place = new PaddockPlace(1, 2, 3, 5, 1000, false);
        var guild = new EstateGuild(9, "Guild", 20, new GuildEmblem());
        int Try(PaddockPlace? at = null, int price = 1000, EstateGuild? who = null, bool leader = true, bool own = false, int held = 0, bool mount = true, long kamas = 1000) =>
            Dofus2Paddocks.Refusal(at ?? place, price, who ?? guild, leader, own, held, mount, kamas);
        Assert.Equal(0, Try());
        Assert.Equal(96, Try(place with { Public = true }));
        Assert.Equal(97, Try(price: 0));
        Assert.Equal(97, Try(own: true));
        Assert.Equal(98, Dofus2Paddocks.Refusal(place, 1000, null, true, false, 0, true, 1000));
        Assert.Equal(98, Try(leader: false));
        Assert.Equal(103, Try(held: 2));
        Assert.Equal(119, Try(mount: false));
        Assert.Equal(82, Try(kamas: 999));
    }

    [Fact]
    public void A_paddock_says_whose_it_is_and_what_it_costs()
    {
        var place = new PaddockPlace(1, 2, 3, 5, 1000, false);
        var guild = new EstateGuild(9, "Guild", 20, new GuildEmblem());
        var free = Assert.IsAssignableFrom<PaddockBuyableInformations>(Dofus2Paddocks.Describe(place, null, null));
        Assert.Equal((1000u, 5u), (free.Price, free.MaxOutdoorMount));
        var owned = Assert.IsType<PaddockPrivateInformations>(Dofus2Paddocks.Describe(place, new PaddockDeed { Map = 1, GuildId = 9, Price = 7 }, guild));
        Assert.Equal((7u, 9, "Guild"), (owned.Price, owned.GuildId, owned.GuildInfo.GuildName));
        Assert.IsType<PaddockInformations>(Dofus2Paddocks.Describe(place with { Public = true }, null, null));
    }

    // ----- mounts ---------------------------------------------------------------------------------------------

    [Fact]
    public void A_mount_is_ridden_grown_and_fed_by_who_may()
    {
        var mount = Mount();
        Assert.Equal(0, Dofus2Mounts.Refusal(mount, 60, false));
        Assert.Equal(117, Dofus2Mounts.Refusal(mount, 60, true));
        Assert.Equal(227, Dofus2Mounts.Refusal(mount, 59, false));
        mount.Sheet.Energy = 0;
        Assert.Equal(113, Dofus2Mounts.Refusal(mount, 60, false));
        mount.Sheet.Maturity = 0;
        Assert.Equal(176, Dofus2Mounts.Refusal(mount, 60, false));

        Assert.True(Dofus2Mounts.IsName("Two-Words"));
        Assert.False(Dofus2Mounts.IsName("") || Dofus2Mounts.IsName("Name2") || Dofus2Mounts.IsName(new string('a', 17)));
        Assert.Equal([0, 1, 3, 2], new[] { Dofus2Mounts.Eats(0, 10, 5), Dofus2Mounts.Eats(1, 10, 5), Dofus2Mounts.Eats(25, 10, 5), Dofus2Mounts.Eats(500, 10, 2) });
        Assert.Equal((10, 200), (Dofus2Mounts.EnergyOf(1) , Dofus2Mounts.EnergyOf(20)));

        for (int level = 1; level <= 100; level++) Assert.Equal(level, Dofus2MountRules.LevelFor(Dofus2MountRules.FloorOf(level)));
        Assert.Equal(100, Dofus2MountRules.LevelFor(long.MaxValue / 4));
    }

    [Fact]
    public void The_rider_sits_on_the_mount_and_wears_its_effects()
    {
        if (!EstateSeat.OpenData()) return;
        var rider = new EntityLook { BonesId = 1, Skins = [10], IndexedColors = [], Scales = [100], Subentities = [] };
        var look = Dofus2MountViews.Riding(Mount(), rider);
        Assert.Equal(Dofus2MountViews.LookOf(3).BonesId, look.BonesId);
        var seat = Assert.Single(look.Subentities, s => s.BindingPointCategory == 2);
        Assert.Equal((0u, 2u, 10u), (seat.BindingPointIndex, seat.SubEntityLook.BonesId, seat.SubEntityLook.Skins[0]));

        var sheet = Dofus2MountViews.Describe(Mount(level: 50), Now);
        Assert.Equal((50u, 3u, true), (sheet.Level, sheet.Model, sheet.IsRideable));
        Assert.True(sheet.ExperienceForLevel <= sheet.Experience && sheet.Experience < sheet.ExperienceForNextLevel);
        Assert.Empty(sheet.Ancestor); // Bought, so of no known family.
        var carrier = Mount(level: 50);
        carrier.Sheet.Behaviours.Add(Dofus2MountRules.Carrier);
        Assert.Equal(2 * Dofus2MountViews.PodsOf(Mount(level: 50)), Dofus2MountViews.PodsOf(carrier));
    }

    [Fact]
    public void Each_button_of_the_stable_moves_from_one_place_to_another()
    {
        Assert.Equal(Enumerable.Range(1, 16), Dofus2MountStable.Moves.Keys.Order());
        Assert.All(Dofus2MountStable.Moves.Values, m => Assert.NotEqual(m.From, m.To));
        Assert.Equal((MountPlace.Certificate, MountPlace.Shed), Dofus2MountStable.Moves[5]);
        Assert.Equal((105, 0), (Dofus2MountStable.NoRoom(MountPlace.Shed, 100, 0, 5), Dofus2MountStable.NoRoom(MountPlace.Shed, 99, 0, 5)));
        Assert.Equal((107, 0), (Dofus2MountStable.NoRoom(MountPlace.Paddock, 0, 5, 5), Dofus2MountStable.NoRoom(MountPlace.Paddock, 0, 4, 5)));
        Assert.Equal(0, Dofus2MountStable.NoRoom(MountPlace.Certificate, 100, 5, 5));
    }

    // ----- breeding -------------------------------------------------------------------------------------------

    [Fact]
    public void A_breeding_object_helps_only_in_the_right_mood()
    {
        var mount = Mount();
        mount.Sheet.Maturity = 0;
        int Gain(BreedingKind kind) => Dofus2Breeding.Use(mount, new BreedingObject(1, kind, 1), Now) is [var first, ..] ? first.Boost : 0;

        Assert.Equal([4, 3, 5], new[] { Gain(BreedingKind.Dragobutt), Gain(BreedingKind.Lightning), Gain(BreedingKind.Trough) });
        Assert.Equal(0, Gain(BreedingKind.Manger)); // Its energy is full.
        Assert.Equal(3, mount.Sheet.Tiredness);
        mount.Sheet.Serenity = 5000;
        Assert.Equal([4, 0, 0], new[] { Gain(BreedingKind.Dragobutt), Gain(BreedingKind.Lightning), Gain(BreedingKind.Trough) });
        mount.Sheet.Serenity = -5000;
        Assert.Equal([0, 3, 0], new[] { Gain(BreedingKind.Dragobutt), Gain(BreedingKind.Lightning), Gain(BreedingKind.Trough) });
        int tired = mount.Sheet.Tiredness;
        Assert.Equal([(2, -4900)], Dofus2Breeding.Use(mount, new BreedingObject(1, BreedingKind.Patter, 1), Now));
        Assert.Equal(tired, mount.Sheet.Tiredness);

        mount.Sheet.Tiredness = Dofus2MountRules.TirednessMax;
        Assert.Equal(0, Gain(BreedingKind.Lightning));
        Assert.Equal(Dofus2MountRules.TirednessMax - 6, Dofus2MountRules.TirednessOf(mount.Sheet, Now.AddHours(1)));
        mount.Sheet.Tiredness = 0;
        mount.Sheet.Behaviours.Add(Dofus2MountRules.Tough);
        int before = mount.Sheet.Stamina;
        Dofus2Breeding.Use(mount, new BreedingObject(1, BreedingKind.Lightning, 2), Now);
        Assert.Equal(400, mount.Sheet.Stamina - before);
    }

    [Fact]
    public void A_fecund_pair_mates_and_the_mother_carries()
    {
        var mother = Mount(female: true, level: 5);
        var father = Mount(model: 10, level: 5);
        foreach (var one in new[] { mother, father }) (one.Sheet.Love, one.Sheet.Stamina) = (8000, 8000);
        Assert.True(Dofus2Breeding.CanMate(mother, father, false, Now));
        father.OwnerId = 5;
        Assert.False(Dofus2Breeding.CanMate(mother, father, true, Now));
        Assert.True(Dofus2Breeding.CanMate(mother, father, false, Now));
        father.Sheet.Sterile = true;
        Assert.False(Dofus2Breeding.CanMate(mother, father, false, Now));
        father.Sheet.Sterile = false;

        Dofus2Breeding.Mate(mother, father, Now);
        Assert.Equal((Now, 10, 1, 1), (mother.Sheet.PregnantSince, mother.Sheet.Father!.Model, mother.Sheet.Matings, father.Sheet.Matings));
        Assert.True(mother.Sheet.Love < 7500 && father.Sheet.Stamina < 7500);
        Assert.Null(father.Sheet.PregnantSince);
        (mother.Sheet.Love, mother.Sheet.Stamina, father.Sheet.Love, father.Sheet.Stamina) = (8000, 8000, 8000, 8000);
        Assert.False(Dofus2Breeding.CanMate(mother, father, false, Now)); // She is already with child.
    }

    [Fact]
    public void A_child_comes_of_its_family()
    {
        if (!EstateSeat.OpenData()) return;
        var mother = Mount(female: true, level: 50);
        var father = new MountFather(10, 50, [], []);
        var dice = new Random(5);
        var colours = Enumerable.Range(0, 300).Select(_ => Dofus2Breeding.ColourOf(mother, father, dice)).ToHashSet();
        Assert.Contains(3, colours);
        Assert.Contains(10, colours);
        Assert.True(colours.Count is 2 or 3 && colours.All(Dofus2EstateData.Mounts.ContainsKey));

        var child = Dofus2Breeding.ChildOf(mother, father, 3, dice);
        Assert.Equal(14, child.Ancestors.Count);
        Assert.Equal((0, 0L, 0), (child.Maturity, child.Experience, child.Love));
        Assert.Contains(3, child.Ancestors);
        Assert.Contains(10, child.Ancestors);
    }

    [Theory]
    [InlineData(2621448)]
    [InlineData(83886088)]
    [InlineData(82842626)]
    [InlineData(82841602)]
    public void The_second_room_of_a_house_is_of_the_house_too(long map)
    {
        if (!EstateSeat.OpenData()) return;
        var room = Dofus2EstateData.RoomOn(map);
        Assert.NotNull(room);
        Assert.NotEqual(map, room.Entrance);
        Assert.Contains(Dofus2EstateData.Doors.Values, d => d.Room.Entrance == room.Entrance);
    }
}
