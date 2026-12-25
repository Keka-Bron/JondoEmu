using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The home potion, certificates that run out, mounts called with emotes, wild mounts caught in the net, the guard
/// who trades certificates for scrolls, and the arenas where souls are called.
/// </summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2LifeEstatesTests
{
    private const int HomePotion = 2542, CertificateOfAlmond = 7819, CertificateOfWildAlmond = 7807, AlmondModel = 20, WildAlmond = 171, Tofu = 98;

    private static int Certificate(int model) => Dofus2EstateData.Mounts[model].Certificate;

    // ----- the home potion ------------------------------------------------------------------------------------

    [Fact]
    public async Task The_home_potion_takes_its_owner_into_the_house_and_only_then_is_spent()
    {
        if (!EstateSeat.OpenData()) return;
        var door = Dofus2EstateData.Doors.Values.OrderBy(d => d.Id).Last(d => Dofus2HouseStore.Of(d.Id) is null);
        var (map, cell) = Dofus2Maps.Start;
        var (seat, _) = await EstateSeat.SitAsync(map, cell);
        using var _1 = seat;
        var potion = seat.Give(HomePotion, 3);

        Assert.True((await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)potion.Uid })).Says(1, 61)); // No house.
        Assert.Equal((3, map), (potion.Quantity, seat.Player.MapId));

        Dofus2HouseStore.Save(new HouseDeed { HouseId = door.Id, AccountId = seat.Connection.AccountId, CharacterId = seat.Id, Owner = "Owner" });
        try
        {
            var home = await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
            Assert.Equal(2u, home.One<ObjectQuantityMessage>().Quantity);
            await seat.ArriveAsync();
            Assert.NotEqual(map, seat.Player.MapId);
            Assert.Equal(door, Dofus2Houses.HouseOf(seat.Player));
            // At home already: nothing is spent, however many are drunk at once.
            Assert.True((await seat.AskAsync(new ObjectUseMultipleMessage { ObjectUID = (uint)potion.Uid, Quantity = 2 })).Says(1, 259));
            Assert.Equal(2, potion.Quantity);
        }
        finally
        {
            Dofus2HouseStore.Remove(door.Id);
        }
    }

    // ----- certificates ---------------------------------------------------------------------------------------

    [Fact]
    public async Task A_certificate_tells_the_time_it_has_left_and_then_the_mount_is_gone()
    {
        if (!EstateSeat.OpenData()) return;
        var place = Dofus2EstateData.Paddocks.Values.First(p => p.Public);
        var (seat, _) = await EstateSeat.SitAsync(place.Map, Dofus2Interactives.Beside(place.Map, place.Cell));
        using var _1 = seat;
        var paper = seat.Give(CertificateOfAlmond);
        var mount = Dofus2MountStore.Get(Dofus2MountItems.MountIdOf(paper))!;
        mount.Sheet.CertifiedAt = DateTime.UtcNow - Dofus2MountRules.CertificateLife + new TimeSpan(3, 2, 30, 30);
        var valid = paper.ToObjectItem().Effects.OfType<ObjectEffectDuration>().Single(e => e.ActionId == 998);
        Assert.Equal((3u, 2u, 30u), (valid.Days, valid.Hours, valid.Minutes));

        mount.Sheet.CertifiedAt = DateTime.UtcNow - Dofus2MountRules.CertificateLife;
        Assert.Contains(paper.ToObjectItem().Effects, e => e.ActionId == 994);
        Assert.DoesNotContain(paper.ToObjectItem().Effects, e => e is ObjectEffectMount);
        await seat.UseAsync(place.Element, 175);
        var refused = await seat.AskAsync(new ExchangeHandleMountStableMessage { ActionType = 5, RideId = (uint)paper.Uid });
        Assert.True(refused.Says(1, 108));
        Assert.Equal((MountPlace.Certificate, 1), (mount.Place, paper.Quantity));

        // Out of the paper the count stops, and one from before the count never runs out.
        Dofus2MountStore.Move(mount, MountPlace.Shed);
        Assert.Null(mount.Sheet.CertifiedAt);
        Dofus2MountStore.Move(mount, MountPlace.Certificate);
        Assert.False(Dofus2MountRules.HasEscaped(mount, DateTime.UtcNow));
        Assert.True(Dofus2MountRules.HasEscaped(mount, DateTime.UtcNow + Dofus2MountRules.CertificateLife));
        mount.Sheet.CertifiedAt = null;
        Assert.False(Dofus2MountRules.HasEscaped(mount, DateTime.MaxValue));
    }

    // ----- emotes in a paddock --------------------------------------------------------------------------------

    /// <summary>Eleven cells of a public paddock in a straight line, without objects or mounts.</summary>
    private static (PaddockPlace Place, List<int> Line)? Lane(int length = 11)
    {
        foreach (var place in Dofus2EstateData.Paddocks.Values.OrderBy(p => p.Map).Where(p => p.Public))
        {
            var farm = Dofus2EstateData.FarmCells(place.Map).ToHashSet();
            farm.ExceptWith(Dofus2PaddockStore.ObjectsOn(place.Map).Select(o => o.Cell));
            foreach (int start in farm)
            {
                var (x, y) = Dofus2Maps.Point(start);
                var line = Enumerable.Range(0, length).Select(i => Dofus2Maps.CellAt(x + i, y)).ToList();
                if (line.All(farm.Contains)) return (place, line);
            }
        }
        return null;
    }

    [Fact]
    public async Task Emotes_call_a_mount_in_a_straight_line_or_send_it_away()
    {
        if (!EstateSeat.OpenData()) return;
        var (place, line) = Lane()!.Value;
        var (seat, _) = await EstateSeat.SitAsync(place.Map, line[0]);
        using var _1 = seat;
        seat.Player.CellId = line[0];
        var sheet = Dofus2MountItems.NewSheet(AlmondModel, "Owner", new Random(1));
        var mount = Dofus2MountStore.Create(AlmondModel, seat.Id, MountPlace.Paddock, sheet);
        Dofus2MountStore.Move(mount, MountPlace.Paddock, place.Map);

        async Task<int> After(int emote, int from)
        {
            mount.Sheet.Cell = from;
            await seat.ReadAsync();
            await Dofus2MountCalls.PlayedAsync(seat.Player, emote, new Random(3));
            var walked = (await seat.ReadAsync()).OfType<GameMapMovementMessage>().Where(m => m.ActorId == Dofus2MountViews.ActorIdOf(mount)).ToList();
            Assert.Equal(mount.Sheet.Cell == from ? 0 : 1, walked.Count);
            if (walked.Count > 0) Assert.Equal((uint)mount.Sheet.Cell, walked[0].KeyMovements[^1] & 0xFFF);
            return line.IndexOf(mount.Sheet.Cell);
        }

        Assert.Equal(4, await After(2, line[5]));
        Assert.InRange(await After(3, line[5]), 2, 3);
        Assert.InRange(await After(10, line[9]), 2, 5);
        Assert.Equal(6, await After(4, line[5]));
        Assert.InRange(await After(8, line[5]), 7, 8);
        Assert.InRange(await After(6, line[3]), 7, 10);
        Assert.Equal(1, await After(10, line[3])); // It stops beside its owner.
        Assert.Equal(5, await After(7, line[5])); // No emote of theirs.

        // Off the line, or of another owner, it does not mind.
        var (x, y) = Dofus2Maps.Point(line[5]);
        int off = Dofus2EstateData.FarmCells(place.Map).First(c => !Dofus2MountCalls.InLine(c, line[0]) && c != line[0]);
        await After(2, off);
        Assert.Equal(off, mount.Sheet.Cell);
        mount.OwnerId = seat.Id + 1_000_000;
        Assert.Equal(5, await After(2, line[5]));
        mount.OwnerId = seat.Id;

        // What stands in its way stops it and is used.
        var trough = Dofus2EstateData.Objects.Values.First(o => o.Kind == BreedingKind.Trough);
        var thing = new PaddockObject { Map = place.Map, Cell = line[3], Gid = trough.Gid, Durability = 10, DurabilityMax = 10, Permanent = true };
        var objects = Dofus2PaddockStore.ObjectsOn(place.Map);
        lock (objects) objects.Add(thing);
        try
        {
            (mount.Sheet.Maturity, mount.Sheet.Serenity) = (0, 0);
            mount.Sheet.Cell = line[5];
            await Dofus2MountCalls.PlayedAsync(seat.Player, 10, new Random(3));
            Assert.Equal(line[4], mount.Sheet.Cell);
            Assert.Equal([(uint)line[3]], (await seat.ReadAsync()).One<GameDataPlayFarmObjectAnimationMessage>().CellId);
            Assert.True(mount.Sheet.Maturity > 0);
        }
        finally
        {
            lock (objects) objects.Remove(thing);
        }
    }

    // ----- wild mounts ----------------------------------------------------------------------------------------

    [Fact]
    public async Task The_net_catches_a_wild_mount_and_is_spent_by_it()
    {
        if (!EstateSeat.OpenData()) return;
        var (map, cell) = Dofus2Maps.Start;
        var (seat, _) = await EstateSeat.SitAsync(map, cell);
        using var _1 = seat;
        var net = seat.Give(Dofus2Captures.Net, 1);
        net.Position = 1;
        var loot = new Dictionary<int, int>();
        Task Try(int monster, Random dice, bool tames = true, bool called = false) => Dofus2Captures.SettleAsync(map,
            [new Dofus2Captures.Hunter(seat.Player, false, tames, loot)], [(Tofu, 1), (monster, 1)], called, dice);

        await Try(WildAlmond, new Rolls(0), tames: false); // Without the state of the spell.
        await Try(WildAlmond, new Rolls(0), called: true);
        await Try(Tofu, new Rolls(0));
        await Try(WildAlmond, new Rolls(Dofus2Captures.NetChance));
        Assert.Empty(loot);
        Assert.Equal(1, net.Quantity);

        await seat.ReadAsync();
        await Try(WildAlmond, new Rolls(Dofus2Captures.NetChance - 1));
        Assert.Equal((CertificateOfWildAlmond, 1), (loot.Single().Key, loot.Single().Value));
        (await seat.ReadAsync()).One<ObjectDeletedMessage>();

        // The certificate the loot gives is the one of the mount that was caught: wild and grown up.
        var paper = seat.Give(CertificateOfWildAlmond);
        var mount = Dofus2MountStore.Get(Dofus2MountItems.MountIdOf(paper))!;
        Assert.True(mount.Sheet.Wild);
        Assert.Equal((AlmondModel, Dofus2MountRules.AdultAt(AlmondModel)), (mount.Model, mount.Sheet.Maturity));
        Assert.Single(paper.Effects, e => e.EffectId == Dofus2MountItems.MountEffect);
        Assert.False(Dofus2MountStore.Get(Dofus2MountItems.MountIdOf(seat.Give(CertificateOfAlmond)))!.Sheet.Wild);

        // Who has a mount already catches none.
        loot.Clear();
        seat.Give(Dofus2Captures.Net).Position = 1;
        Dofus2MountStore.Create(AlmondModel, seat.Id, MountPlace.Equipped, Dofus2MountItems.NewSheet(AlmondModel, "Owner", new Random(1)));
        await Try(WildAlmond, new Rolls(0));
        Assert.Empty(loot);
    }

    [Fact]
    public void Wild_mounts_live_on_the_dragoturkey_lands()
    {
        if (!EstateSeat.OpenData()) return;
        var spawns = System.Text.Json.JsonDocument.Parse(System.IO.File.ReadAllText(Jondo.Unity.Launcher.Paths.ContentFile("dofus2/monster_spawns.json")))
            .RootElement.GetProperty("subareas").EnumerateObject().SelectMany(s => s.Value.EnumerateArray().Select(m => m.GetProperty("monster").GetInt32())).ToHashSet();
        Assert.Superset(new HashSet<int> { 171, 200, 666 }, spawns);
    }

    /// <summary>Always rolls the same.</summary>
    internal sealed class Rolls(int always) : Random
    {
        public override int Next(int max) => Math.Min(always, max - 1);
        public override int Next(int min, int max) => Math.Clamp(always, min, max - 1);
    }

    // ----- the guard of the mounts ----------------------------------------------------------------------------

    [Fact]
    public async Task The_guard_gives_a_scroll_for_each_certificate()
    {
        if (!EstateSeat.OpenData()) return;
        const long Map = 68552193;
        const int Ebony = 3, Plum = 23, Armoured = 88, SmallAgility = 798, PotentIntelligence = 817;
        Assert.Equal((SmallAgility, PotentIntelligence, 0),
            (Dofus2MountGuard.ScrollFor(Certificate(Ebony)), Dofus2MountGuard.ScrollFor(Certificate(Plum)), Dofus2MountGuard.ScrollFor(Certificate(Armoured))));

        var (seat, shown) = await EstateSeat.SitAsync(Map, Dofus2Maps.NearestWalkable(Map, 450));
        using var _1 = seat;
        var guard = shown.One<MapComplementaryInformationsDataMessage>().Actors.OfType<GameRolePlayNpcInformations>().Single(n => n.NpcId == Dofus2MountGuard.Npc);
        Task<List<NetworkMessage>> Act(uint action) => seat.AskAsync(new NpcGenericActionRequestMessage
            { NpcId = guard.ContextualId, NpcActionId = action, NpcMapId = (int)Map });

        // What it says.
        Assert.Equal(4055u, (await Act(3)).One<NpcDialogQuestionMessage>().MessageIdValue);
        Assert.Equal(4056u, (await seat.AskAsync(new NpcDialogReplyMessage { ReplyId = 3531 })).One<NpcDialogQuestionMessage>().MessageIdValue);
        await seat.AskAsync(new LeaveDialogRequestMessage());

        var ebony = seat.Give(Certificate(Ebony));
        var plum = seat.Give(Certificate(Plum));
        var armoured = seat.Give(Certificate(Armoured));
        var escaped = Dofus2MountStore.Get(Dofus2MountItems.MountIdOf(ebony))!;
        escaped.Sheet.CertifiedAt = DateTime.UtcNow - Dofus2MountRules.CertificateLife; // It takes these too.

        Assert.Equal(guard.ContextualId, (await Act(8)).One<ExchangeStartOkNpcTradeMessage>().NpcId);
        Task<List<NetworkMessage>> Lay(Dofus2Item item, int quantity) =>
            seat.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = quantity });
        var laid = (await Lay(ebony, 1)).OfType<ExchangeObjectAddedMessage>().ToList();
        Assert.Equal([(false, (uint)Certificate(Ebony)), (true, (uint)SmallAgility)], laid.Select(m => (m.Remote, m.Object.ObjectGID)));
        Assert.Empty(await Lay(armoured, 1));
        await Lay(plum, 1);
        var back = (await Lay(plum, -1)).OfType<ExchangeObjectRemovedMessage>().ToList();
        Assert.Equal([false, true], back.Select(m => m.Remote));
        await Lay(plum, 1);

        // Four changes of two messages: a "ready" for an older table is not taken.
        var early = await seat.AskAsync(new ExchangeReadyMessage { Ready = true, Step = 2 });
        Assert.False(early.One<ExchangeIsReadyMessage>().Ready);
        var done = await seat.AskAsync(new ExchangeReadyMessage { Ready = true, Step = 8 });
        var left = done.One<ExchangeLeaveMessage>();
        Assert.Equal((5, true), ((int)left.DialogType, left.Success));
        Assert.Equal(2, done.OfType<ObjectDeletedMessage>().Count());
        Assert.Equal([(uint)SmallAgility, (uint)PotentIntelligence], done.OfType<ObjectAddedMessage>().Select(m => m.Object.ObjectGID).Order());
        Assert.True(done.Says(0, 21));
        Assert.Equal([armoured.Gid], seat.Player.Inventory.Where(i => Dofus2EstateData.MountOfCertificate(i.Gid) > 0).Select(i => i.Gid));
        Assert.Null(Dofus2MountStore.Get(escaped.Id));

        // Nothing laid, nothing traded; and leaving is no success.
        await Act(8);
        Assert.False((await seat.AskAsync(new ExchangeReadyMessage { Ready = true, Step = 0 })).One<ExchangeIsReadyMessage>().Ready);
        Assert.False((await seat.AskAsync(new LeaveDialogRequestMessage())).One<ExchangeLeaveMessage>().Success);
        Assert.Equal(0u, (uint)seat.Player.Dialog);
    }

    // ----- the soul arenas ------------------------------------------------------------------------------------

    [Theory]
    [InlineData(147769, 415073, 2884110, 462052, 4981250, 694)]
    [InlineData(144934, 419011, 8912922, 455083, 11796994, 695)]
    public async Task The_arenas_open_from_the_street_and_let_souls_out(long street, int door, long hall, int gate, long arena, int keeper)
    {
        if (!EstateSeat.OpenData()) return;
        Assert.False(Dofus2Captures.MayCall(street));
        Assert.True(Dofus2Captures.MayCall(arena));
        var (seat, _) = await EstateSeat.SitAsync(street, Dofus2Maps.NearestWalkable(street, 280));
        using var _1 = seat;
        Task PassAsync(int element) => seat.AskAsync(new InteractiveUseRequestMessage
        {
            ElemId = (uint)element,
            SkillInstanceUid = Dofus2Interactives.InteractivesOf(seat.Player.MapId).Single(e => e.ElementId == element).EnabledSkills.Single(s => s.SkillId == 84).SkillInstanceUid,
        });
        static int CellOf(long map, int element) => Dofus2Interactives.On(map).Single(e => e.Id == element).Cell;
        await seat.GoAsync(street, Dofus2Interactives.Beside(street, CellOf(street, door)));
        await PassAsync(door);
        Assert.Equal(hall, seat.Player.MapId);
        await seat.ArriveAsync();
        Assert.Contains(Dofus2Npcs.On(hall), n => n.NpcId == keeper);
        await seat.GoAsync(hall, Dofus2Interactives.Beside(hall, CellOf(hall, gate)));
        await PassAsync(gate);
        Assert.Equal(arena, seat.Player.MapId);
    }
}
