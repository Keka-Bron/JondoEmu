using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The 2.07 estates' windows from end to end: what the client asks and what it is sent.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2EstatesFlowTests
{
    private const int Food = 7903, CertificateOfAlmond = 7819;

    private static HouseDoor FreeHouse() => Dofus2EstateData.Doors.Values.OrderBy(d => d.Id)
        .First(d => Dofus2HouseStore.Of(d.Id) is null && d.Room.On(d.Room.Entrance)!.Chests.Count > 0);

    [Fact]
    public async Task A_house_is_bought_locked_shared_with_its_chests_and_sold_again()
    {
        if (!EstateSeat.OpenData()) return;
        var door = FreeHouse();
        int street = Dofus2Interactives.Beside(door.Map, door.Cell);
        var (owner, shown) = await EstateSeat.SitAsync(door.Map, street, door.Price + 1000);
        var (guest, _) = await EstateSeat.SitAsync(door.Map, street, 5_000);
        using var _1 = owner;
        using var _2 = guest;
        try
        {
            var map = shown.One<MapComplementaryInformationsDataMessage>();
            Assert.True(map.Houses.Single(h => h.HouseId == door.Id).IsOnSale);
            Assert.Contains(map.InteractiveElements, e => e.ElementId == door.Id && e.EnabledSkills.Any(s => s.SkillId == Dofus2Houses.BuySkill));

            // Buying.
            var trade = (await owner.UseAsync(door.Id, Dofus2Houses.BuySkill)).One<PurchasableDialogMessage>();
            Assert.Equal((true, (uint)door.Price), (trade.BuyOrSell, trade.Price));
            var bought = await owner.AskAsync(new HouseBuyRequestMessage { ProposedPrice = (uint)door.Price });
            Assert.True(bought.One<HouseBuyResultMessage>().Bought);
            Assert.Equal(1000, bought.One<KamasUpdateMessage>().KamasTotal);
            Assert.Single(bought.One<AccountHouseMessage>().Houses);
            Assert.False(bought.One<HousePropertiesMessage>().Properties.IsOnSale);
            Assert.False((await guest.ReadAsync()).One<HousePropertiesMessage>().Properties.IsOnSale);

            // A second one is too many for an account with one character.
            var other = Dofus2EstateData.Doors.Values.OrderBy(d => d.Id).First(d => d.Id != door.Id && Dofus2HouseStore.Of(d.Id) is null);
            owner.Player.Progress.Kamas += other.Price;
            await owner.GoAsync(other.Map, Dofus2Interactives.Beside(other.Map, other.Cell));
            await owner.UseAsync(other.Id, Dofus2Houses.BuySkill);
            var refused = await owner.AskAsync(new HouseBuyRequestMessage { ProposedPrice = (uint)other.Price });
            Assert.True(refused.Says(1, 32) && !refused.One<HouseBuyResultMessage>().Bought);
            owner.Player.Progress.Kamas = 1000;
            await owner.GoAsync(door.Map, street);

            // The lock.
            Assert.True((await owner.UseAsync(door.Id, Dofus2Houses.LockSkill)).One<LockableShowCodeDialogMessage>().ChangeOrUse);
            var locked = await owner.AskAsync(new LockableChangeCodeMessage { Code = "1234____" });
            Assert.True(locked.One<LockableStateUpdateHouseDoorMessage>().Locked);
            await guest.ReadAsync();
            Assert.False((await guest.UseAsync(door.Id, Dofus2Houses.EnterSkill)).One<LockableShowCodeDialogMessage>().ChangeOrUse);
            Assert.Equal(1u, (await guest.AskAsync(new LockableUseCodeMessage { Code = "9999____" })).One<LockableCodeResultMessage>().Result);
            await guest.UseAsync(door.Id, Dofus2Houses.EnterSkill);
            Assert.Equal((uint)door.Room.Entrance, (await guest.AskAsync(new LockableUseCodeMessage { Code = "1234____" })).One<CurrentMapMessage>().MapId);
            var inside = (await guest.ArriveAsync()).One<MapComplementaryInformationsDataInHouseMessage>();
            Assert.Equal(((uint)door.Id, owner.Connection.AccountNickname), (inside.CurrentHouse.HouseId, inside.CurrentHouse.OwnerName));

            // The owner walks in and sends the guest away.
            Assert.Equal((uint)door.Room.Entrance, (await owner.UseAsync(door.Id, Dofus2Houses.EnterSkill)).One<CurrentMapMessage>().MapId);
            await owner.ArriveAsync();
            await owner.AskAsync(new HouseKickRequestMessage { Id = (uint)guest.Player.ActorId });
            var out_ = await guest.ReadAsync();
            Assert.True(out_.Says(0, 18));
            Assert.Equal((uint)door.Map, out_.One<CurrentMapMessage>().MapId);
            await guest.ArriveAsync();

            // The chest.
            int chest = door.Room.On(door.Room.Entrance)!.Chests[0];
            var opened = await owner.UseAsync(chest, Dofus2Houses.ChestOpenSkill);
            opened.One<ExchangeStartedWithStorageMessage>();
            Assert.Empty(opened.One<StorageInventoryContentMessage>().Objects);
            var food = owner.Give(Food, 5);
            var put = await owner.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)food.Uid, Quantity = 3 });
            var kept = put.One<StorageObjectUpdateMessage>().Object;
            Assert.Equal(3u, kept.Quantity);
            Assert.Equal(2, owner.Player.Inventory.Single(i => i.Gid == Food).Quantity);
            await owner.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = kept.ObjectUID, Quantity = -1 });
            Assert.Equal(3, owner.Player.Inventory.Where(i => i.Gid == Food).Sum(i => i.Quantity));
            Assert.Equal(400, (await owner.AskAsync(new ExchangeObjectMoveKamaMessage { Quantity = 400 })).One<StorageKamasUpdateMessage>().KamasTotal);
            Assert.Equal(600, owner.Player.Progress.Kamas);
            owner.Player.Progress.Kamas = 3_000_000_000; // More than the client counts: nothing fits any more.
            Assert.DoesNotContain(await owner.AskAsync(new ExchangeObjectMoveKamaMessage { Quantity = -100 }), m => m is StorageKamasUpdateMessage);
            owner.Player.Progress.Kamas = 600;
            (await owner.AskAsync(new LeaveDialogRequestMessage())).One<ExchangeLeaveMessage>();
            Assert.Equal(2u, (await owner.UseAsync(chest, Dofus2Houses.ChestOpenSkill)).One<StorageInventoryContentMessage>().Objects.Single().Quantity);
            await owner.AskAsync(new LeaveDialogRequestMessage());

            // For sale from inside, and bought by the guest: the price and the chest's things wait in the seller's bank.
            long account = owner.Connection.AccountId, banked = Banked(account);
            int stored = StoredFood(account);
            await owner.AskAsync(new HouseSellFromInsideRequestMessage { Amount = 2000 });
            Assert.Equal(2000, Dofus2HouseStore.Of(door.Id)!.Price);
            await owner.ReadAsync();
            await guest.ReadAsync();
            Assert.Equal(2000u, (await guest.UseAsync(door.Id, Dofus2Houses.BuySkill)).One<PurchasableDialogMessage>().Price);
            Assert.True((await guest.AskAsync(new HouseBuyRequestMessage { ProposedPrice = 2000 })).One<HouseBuyResultMessage>().Bought);
            var sold = await owner.ReadAsync();
            Assert.True(sold.Says(4, 5));
            Assert.Equal(guest.Connection.AccountNickname, sold.One<HouseSoldMessage>().BuyerName);
            Assert.Equal((600L, 3000L), (owner.Player.Progress.Kamas, guest.Player.Progress.Kamas));
            Assert.Equal(2400, Banked(account) - banked);
            Assert.Equal(3, owner.Player.Inventory.Where(i => i.Gid == Food).Sum(i => i.Quantity));
            Assert.Equal(2, StoredFood(account) - stored);
            Assert.Equal((guest.Connection.AccountId, ""), (Dofus2HouseStore.Of(door.Id)!.AccountId, Dofus2HouseStore.Of(door.Id)!.Code));

            // The old owner still finds the way out.
            Assert.Equal((uint)door.Map, (await LeaveHouseAsync(owner, door)).One<CurrentMapMessage>().MapId);
        }
        finally
        {
            Dofus2HouseStore.Remove(door.Id);
            Dofus2EstateDb.Run("DELETE FROM Dofus2HouseChests WHERE HouseId = $1;", door.Id);
        }
    }

    private static async Task<System.Collections.Generic.List<NetworkMessage>> LeaveHouseAsync(EstateSeat seat, HouseDoor door)
    {
        var room = door.Room.On(seat.Player.MapId)!;
        if (room.Exits.Count > 0) return await seat.UseAsync(room.Exits[0], Dofus2Houses.ExitSkill);
        if (room.ExitCells.Count == 0) return [new CurrentMapMessage { MapId = (uint)door.Map }];
        await Dofus2Houses.LeaveAsync(seat.Player);
        return await seat.ReadAsync();
    }

    [Fact]
    public async Task A_mount_goes_from_its_certificate_to_the_stable_the_paddock_and_under_its_rider()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.First(p => p.Public);
        var (seat, shown) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        using var _ = seat;
        shown.One<PaddockPropertiesMessage>();
        Assert.Equal(6, shown.One<GameDataPaddockObjectListAddMessage>().PaddockItemDescription.Count);

        var paper = seat.Give(CertificateOfAlmond);
        int model = Dofus2EstateData.MountOfCertificate(CertificateOfAlmond);
        Assert.True(model > 0);
        Assert.Contains(paper.ToObjectItem().Effects, e => e is ObjectEffectMount { ModelId: var id } && id == model);

        var stable = (await seat.UseAsync(place.Element, 175)).One<ExchangeStartOkMountMessage>();
        Assert.Empty(stable.StabledMountsDescription);
        Task<System.Collections.Generic.List<NetworkMessage>> Move(int action, long id) =>
            seat.AskAsync(new ExchangeHandleMountStableMessage { ActionType = action, RideId = (uint)id });

        // Certificate to stable: the paper goes, the mount comes.
        var added = await Move(5, paper.Uid);
        var mount = Dofus2MountStore.Get((long)added.One<ExchangeMountStableAddMessage>().MountDescription.Id)!;
        added.One<ObjectDeletedMessage>();
        Assert.Equal((model, MountPlace.Shed), (mount.Model, mount.Place));

        // Stable to paddock, where everybody sees it.
        await Move(6, mount.Id);
        Assert.Equal((MountPlace.Paddock, place.Map), (mount.Place, mount.Map));
        Assert.Contains(Dofus2Paddocks.ActorsOn(place.Map), a => a.ContextualId == Dofus2MountViews.ActorIdOf(mount));
        Assert.Contains(mount.Sheet.Cell, Dofus2EstateData.FarmCells(place.Map));
        int stood = mount.Sheet.Cell;
        await Dofus2Breeding.LiveAsync(place.Map, new Random(1), DateTime.UtcNow);
        Assert.Contains(await seat.ReadAsync(), m => m is GameMapMovementMessage walk && walk.ActorId == Dofus2MountViews.ActorIdOf(mount));
        Assert.Equal(1, Dofus2Maps.Distance(stood, mount.Sheet.Cell));

        // Paddock to rider.
        Assert.Equal((double)mount.Id, (await Move(10, mount.Id)).One<MountSetMessage>().MountData.Id);
        Assert.Equal(MountPlace.Equipped, mount.Place);
        (await seat.AskAsync(new LeaveDialogRequestMessage())).One<ExchangeLeaveMessage>();

        // Too young to be ridden, then grown.
        mount.Sheet.Maturity = 0;
        Assert.True((await seat.AskAsync(new MountToggleRidingRequestMessage())).Says(1, 176));
        mount.Sheet.Maturity = Dofus2MountRules.AdultAt(model);
        mount.Sheet.Experience = Dofus2MountRules.FloorOf(100);
        var mounted = await seat.AskAsync(new MountToggleRidingRequestMessage());
        Assert.True(mounted.One<MountRidingMessage>().IsRiding);
        Assert.Contains(mounted.One<GameContextRefreshEntityLookMessage>().Look.Subentities, s => s.BindingPointCategory == 2);
        Assert.NotEmpty(Dofus2Mounts.Worn(seat.Player));

        // Fed: one meal fills what is missing and no more is eaten.
        mount.Sheet.Energy = Dofus2MountRules.EnergyMax(100) - 1;
        var food = seat.Give(Food, 5);
        var fed = await seat.AskAsync(new MountFeedRequestMessage { MountUid = mount.Id, MountLocation = 1, MountFoodUid = (uint)food.Uid, Quantity = 5 });
        Assert.Equal((4, Dofus2MountRules.EnergyMax(100)), (food.Quantity, mount.Sheet.Energy));
        fed.One<ObjectQuantityMessage>();

        Assert.Equal("Newname", (await seat.AskAsync(new MountRenameRequestMessage { MountId = mount.Id, Name = "Newname" })).One<MountRenamedMessage>().Name);
        Assert.Equal(90u, (await seat.AskAsync(new MountSetXpRatioRequestMessage { XpRatio = 200 })).One<MountXpRatioMessage>().Ratio);
        Assert.Equal((double)mount.Id, (await seat.AskAsync(new MountInformationRequestMessage { Id = mount.Id })).One<MountDataMessage>().MountData.Id);

        // Its back.
        (await seat.AskAsync(new ExchangeRequestOnMountStockMessage())).One<ExchangeStartedMountStockMessage>();
        await seat.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)food.Uid, Quantity = 4 });
        Assert.Equal(4, Dofus2Items.Load(mount.StockKey).Single().Quantity);
        await seat.AskAsync(new LeaveDialogRequestMessage());
        Assert.True((await seat.AskAsync(new MountReleaseRequestMessage())).Says(1, 106));
        await seat.AskAsync(new ExchangeRequestOnMountStockMessage());
        await seat.AskAsync(new ExchangeObjectTransfertAllToInvMessage());
        Assert.Empty(Dofus2Items.Load(mount.StockKey));
        await seat.AskAsync(new LeaveDialogRequestMessage());

        // Into a paper again, out to the rider, sterilized and set free.
        await seat.UseAsync(place.Element, 175);
        await Move(13, mount.Id);
        var again = seat.Player.Inventory.Single(i => i.Gid == CertificateOfAlmond);
        Assert.Equal((MountPlace.Certificate, (int)mount.Id, false), (mount.Place, Dofus2MountItems.MountIdOf(again), Dofus2Mounts.IsRiding(seat.Player)));
        await Move(15, again.Uid);
        Assert.Equal((MountPlace.Equipped, "Newname"), (mount.Place, mount.Sheet.Name));
        await seat.AskAsync(new LeaveDialogRequestMessage());
        (await seat.AskAsync(new MountSterilizeRequestMessage())).One<MountSterilizedMessage>();
        var gone = await seat.AskAsync(new MountReleaseRequestMessage());
        gone.One<MountUnSetMessage>();
        gone.One<MountReleasedMessage>();
        Assert.Null(Dofus2MountStore.Get(mount.Id));
        Assert.Equal(0u, (await seat.AskAsync(new MountToggleRidingRequestMessage())).One<MountEquipedErrorMessage>().ErrorType);
    }

    [Fact]
    public async Task A_certificate_with_no_room_for_its_mount_makes_none()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.First(p => p.Public);
        var (seat, _) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        using var leaves = seat;
        for (int free = place.Places - Dofus2MountStore.InPaddock(place.Map).Count; free > 0; free--)
            Dofus2MountStore.Move(Dofus2MountItems.CreateFor(seat.Id, CertificateOfAlmond), MountPlace.Paddock, place.Map);
        long Kept() => Dofus2EstateDb.Read("SELECT COUNT(*) FROM Dofus2Mounts WHERE OwnerId = $1;", r => r.GetInt64(0), seat.Id).Single();
        // One of a stack: its mount is not made yet.
        var paper = seat.Give(CertificateOfAlmond);
        paper.Effects.RemoveAll(e => e.EffectId == Dofus2MountItems.MountEffect);
        long before = Kept();
        await seat.UseAsync(place.Element, 175);
        var refused = await seat.AskAsync(new ExchangeHandleMountStableMessage { ActionType = 16, RideId = (uint)paper.Uid });
        Assert.True(refused.Says(1, 107));
        Assert.Equal((before, 0), (Kept(), Dofus2MountItems.MountIdOf(paper)));
        Assert.Contains(paper, seat.Player.Inventory);

        // To the shed there is room.
        (await seat.AskAsync(new ExchangeHandleMountStableMessage { ActionType = 5, RideId = (uint)paper.Uid })).One<ExchangeMountStableAddMessage>();
        Assert.Equal(before + 1, Kept());
        Assert.DoesNotContain(paper, seat.Player.Inventory);
    }

    [Fact]
    public async Task A_mount_set_free_with_its_bags_open_takes_nothing_along()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.First(p => p.Public);
        var (seat, _) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        using var leaves = seat;
        var mount = Dofus2MountItems.CreateFor(seat.Id, CertificateOfAlmond);
        Dofus2MountStore.Move(mount, MountPlace.Equipped);
        var food = seat.Give(Food, 5);
        (await seat.AskAsync(new ExchangeRequestOnMountStockMessage())).One<ExchangeStartedMountStockMessage>();
        await seat.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)food.Uid, Quantity = 2 });
        // With something on its back it does not go, and its window is closed.
        var kept = await seat.AskAsync(new MountReleaseRequestMessage());
        Assert.True(kept.Says(1, 106));
        kept.One<ExchangeLeaveMessage>();
        Assert.Equal(MountPlace.Equipped, mount.Place);

        (await seat.AskAsync(new ExchangeRequestOnMountStockMessage())).One<ExchangeStartedMountStockMessage>();
        await seat.AskAsync(new ExchangeObjectTransfertAllToInvMessage());
        var gone = await seat.AskAsync(new MountReleaseRequestMessage());
        gone.One<ExchangeLeaveMessage>();
        gone.One<MountReleasedMessage>();
        // What is put in now stays in the bag.
        long uid = seat.Player.Inventory.Single(i => i.Gid == Food).Uid;
        await seat.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)uid, Quantity = 5 });
        Assert.Equal(5, seat.Player.Inventory.Where(i => i.Gid == Food).Sum(i => i.Quantity));
        Assert.Empty(Dofus2Items.Load(mount.StockKey));
    }

    [Fact]
    public async Task The_owner_finds_the_newborn_on_opening_the_stable()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.First(p => p.Public);
        var (seat, _) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        using var _1 = seat;
        var sheet = Dofus2MountItems.NewSheet(3, "Owner", new Random(1));
        sheet.Female = true;
        sheet.PregnantSince = DateTime.UtcNow - Dofus2MountRules.GestationOf(3) - TimeSpan.FromHours(1);
        sheet.Father = new MountFather(10, 5, [], []);
        var mother = Dofus2MountStore.Create(3, seat.Id, MountPlace.Shed, sheet);
        var born = await seat.UseAsync(place.Element, 175);
        Assert.True(born.Says(1, 110));
        Assert.Contains((int)born.One<ExchangeMountStableBornAddMessage>().MountDescription.Model, new[] { 3, 10, Jondo.Unity.Server.Managers.Mating.TargetOf(3, 10) });
        Assert.Null(mother.Sheet.PregnantSince);
        Assert.Equal(2, Dofus2MountStore.InShed(seat.Id).Count);
        await seat.AskAsync(new LeaveDialogRequestMessage());
        Assert.DoesNotContain(await seat.UseAsync(place.Element, 175), m => m is ExchangeMountStableBornAddMessage);
    }

    [Fact]
    public async Task A_guild_buys_a_paddock_furnishes_it_breeds_in_it_and_puts_it_up_for_sale()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.OrderBy(p => p.Map).First(p => !p.Public && Dofus2PaddockStore.Of(p.Map) is null);
        var (seat, shown) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell), place.Price);
        using var _ = seat;
        var guild = new EstateGuild(8_900_000, "Testers", 20, new GuildEmblem());
        var (of, byId, members, rights) = (Dofus2EstateGuilds.Of, Dofus2EstateGuilds.ById, Dofus2EstateGuilds.Members, Dofus2EstateGuilds.RightsOf);
        Dofus2EstateGuilds.Of = c => c == seat.Id ? guild : null;
        Dofus2EstateGuilds.ById = id => id == guild.Id ? guild : null;
        Dofus2EstateGuilds.Members = id => id == guild.Id ? [seat.Id] : [];
        Dofus2EstateGuilds.RightsOf = c => c == seat.Id ? PaddockRights.Use | PaddockRights.Organize | PaddockRights.TakeOthersMounts | PaddockRights.Leader : PaddockRights.None;
        try
        {
            Assert.Equal((uint)place.Price, Assert.IsAssignableFrom<PaddockBuyableInformations>(shown.One<PaddockPropertiesMessage>().Properties).Price);
            Assert.False((await seat.UseAsync(place.Element, 176)).One<PaddockSellBuyDialogMessage>().Bsell);
            Assert.True((await seat.AskAsync(new PaddockBuyRequestMessage())).Says(1, 119)); // The leader needs a mount.
            Dofus2MountStore.Create(3, seat.Id, MountPlace.Equipped, Dofus2MountItems.NewSheet(3, "Owner", new Random(1)));
            await seat.UseAsync(place.Element, 176);
            // Another price than the one its window showed: nothing is paid, and it is shown again.
            Dofus2Estates.Of(seat.Player).Price--;
            Assert.Equal((uint)place.Price, (await seat.AskAsync(new PaddockBuyRequestMessage())).One<PaddockSellBuyDialogMessage>().Price);
            Assert.Equal(place.Price, seat.Player.Progress.Kamas);
            var bought = await seat.AskAsync(new PaddockBuyRequestMessage());
            Assert.Equal((int)place.Map, bought.One<GuildPaddockBoughtMessage>().PaddockInfo.PaddockId);
            Assert.IsType<PaddockPrivateInformations>(bought.One<PaddockPropertiesMessage>().Properties);
            Assert.Equal(0, seat.Player.Progress.Kamas);

            // A trough in the paddock, moved, used by the mount beside it, and taken away.
            var trough = Dofus2EstateData.Objects.Values.Where(o => o.Kind == BreedingKind.Trough).MinBy(o => o.Size)!;
            var item = seat.Give(trough.Gid);
            var ground = Dofus2EstateData.FarmCells(place.Map);
            int cell = ground.First(c => ground.Any(o => Dofus2Maps.Distance(c, o) == 1)), other = ground.Last(c => c != cell);
            var put = await seat.AskAsync(new ObjectUseOnCellMessage { ObjectUID = (uint)item.Uid, Cells = (uint)cell });
            var set = put.One<GameDataPaddockObjectAddMessage>().PaddockItemDescription;
            Assert.Equal(((uint)cell, (uint)trough.Gid), (set.CellId, set.ObjectGID));
            Assert.DoesNotContain(seat.Player.Inventory, i => i.Gid == trough.Gid);
            var moved = await seat.AskAsync(new PaddockMoveItemRequestMessage { OldCellId = (uint)cell, NewCellId = (uint)other });
            Assert.Equal((uint)cell, moved.One<GameDataPaddockObjectRemoveMessage>().CellId);
            await seat.AskAsync(new PaddockMoveItemRequestMessage { OldCellId = (uint)other, NewCellId = (uint)cell });

            var sheet = Dofus2MountItems.NewSheet(3, "Owner", new Random(1));
            sheet.Cell = ground.First(c => Dofus2Maps.Distance(cell, c) == 1);
            var mount = Dofus2MountStore.Create(3, seat.Id, MountPlace.Paddock, sheet);
            Dofus2MountStore.Move(mount, MountPlace.Paddock, place.Map);
            for (int i = 0; i < 400 && mount.Sheet.Maturity == 0; i++) await Dofus2Breeding.LiveAsync(place.Map, new Random(i), DateTime.UtcNow);
            Assert.True(mount.Sheet.Maturity > 0 && Dofus2PaddockStore.ObjectsOn(place.Map).Single().Durability < Dofus2Paddocks.DurabilityOf(trough));
            await seat.ReadAsync();
            Assert.Equal((uint)cell, (await seat.AskAsync(new PaddockRemoveItemRequestMessage { CellId = (uint)cell })).One<GameDataPaddockObjectRemoveMessage>().CellId);
            Assert.Empty(Dofus2PaddockStore.ObjectsOn(place.Map));

            // For sale.
            Assert.True((await seat.UseAsync(place.Element, 177)).One<PaddockSellBuyDialogMessage>().Bsell);
            var forSale = await seat.AskAsync(new PaddockSellRequestMessage { Price = 123 });
            Assert.Equal(123u, ((PaddockPrivateInformations)forSale.One<PaddockPropertiesMessage>().Properties).Price);
            Assert.Contains(Dofus2EstateAgency.Paddocks(new PaddockToSellFilterMessage { AreaId = -1, MaxPrice = 123 }, 1).PaddockList, p => p.GuildOwner == "Testers");
        }
        finally
        {
            (Dofus2EstateGuilds.Of, Dofus2EstateGuilds.ById, Dofus2EstateGuilds.Members, Dofus2EstateGuilds.RightsOf) = (of, byId, members, rights);
            foreach (var thing in Dofus2PaddockStore.ObjectsOn(place.Map).ToList()) Dofus2PaddockStore.RemoveObject(place.Map, thing.Cell);
            Dofus2PaddockStore.ObjectsOn(place.Map).Clear();
            Dofus2PaddockStore.Remove(place.Map);
        }
    }

    [Fact]
    public async Task The_estate_agent_opens_the_lists_and_turns_their_pages()
    {
        if (!EstateSeat.OpenData()) return;
        const long map = 147768;
        var agent = Dofus2Npcs.On(map).Single(n => n.NpcId == 1287);
        var (seat, _) = await EstateSeat.SitAsync(map, agent.Cell);
        using var _1 = seat;
        var ask = new NpcGenericActionRequestMessage { NpcId = agent.ActorId, NpcActionId = 9, NpcMapId = (int)map };
        await seat.AskAsync(ask);
        var list = (await seat.AskAsync(new HouseToSellListRequestMessage { PageIndex = 2 })).One<HouseToSellListMessage>();
        Assert.Equal((2u, 20), (list.PageIndex, list.HouseList.Count));
        await seat.AskAsync(new HouseToSellFilterMessage { AreaId = -1, AtLeastNbRoom = 3 });
        var large = (await seat.AskAsync(new HouseToSellListRequestMessage { PageIndex = 1 })).One<HouseToSellListMessage>().HouseList;
        Assert.NotEmpty(large);
        Assert.All(large, h => Assert.True(h.NbRoom >= 3));
        (await seat.AskAsync(new LeaveDialogRequestMessage())).One<LeaveDialogMessage>();
        ask.NpcActionId = 10;
        await seat.AskAsync(ask);
        Assert.NotEmpty((await seat.AskAsync(new PaddockToSellListRequestMessage { PageIndex = 1 })).One<PaddockToSellListMessage>().PaddockList);
    }

    private static long Banked(long account) => Dofus2CommerceStore.Read("SELECT Kamas FROM Dofus2BankKamas WHERE AccountId = $0;", r => r.GetInt64(0), account).FirstOrDefault();

    private static int StoredFood(long account) => Dofus2Items.Load(Dofus2CommerceStore.BankOf(account)).Where(i => i.Gid == Food).Sum(i => i.Quantity);
}
