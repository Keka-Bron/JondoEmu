using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Gear that comes off when its conditions stop being met, pets drawn beside their owner, transformations.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2LifeWearTests
{
    private const int Boots = 5, Shield = 15, Hand = 1;
    /// <summary>CI>49, level 42.</summary>
    private const int BootsOfIntelligence = 1719;
    /// <summary>PP>2: an alignment's third grade.</summary>
    private const int ShieldOfHonour = 9016;
    /// <summary>PJ=16,100: a jeweller of level 100.</summary>
    private const int ShieldOfTheJeweller = 10927, Jeweller = 16;

    private static async Task<EstateSeat> SitAsync(int side = Dofus2Alignment.Neutral)
    {
        var (map, cell) = Dofus2Maps.Start;
        var seat = (await EstateSeat.SitAsync(map, cell)).Seat;
        await Dofus2Alignment.SwearAsync(seat.Player, side);
        Dofus2Souls.Set(seat.Player, Dofus2Souls.Most);
        await seat.ReadAsync();
        return seat;
    }

    private static Task<List<NetworkMessage>> WearAsync(EstateSeat seat, Dofus2Item item, int slot) =>
        seat.AskAsync(new ObjectSetPositionMessage { ObjectUID = (uint)item.Uid, Position = (uint)slot, Quantity = 1 });

    private static void AssertTakenOff(List<NetworkMessage> told, Dofus2Item item)
    {
        Assert.Equal(Dofus2Items.Bag, item.Position);
        var moved = told.OfType<ObjectMovementMessage>().Last(m => m.ObjectUID == item.Uid);
        Assert.Equal((uint)Dofus2Items.Bag, moved.Position);
        Assert.True(told.Says(1, 1));
        told.One<CharacterStatsListMessage>();
    }

    [Fact]
    public async Task Boots_come_off_when_the_characteristic_they_ask_for_is_gone()
    {
        if (!EstateSeat.OpenData()) return;
        using var seat = await SitAsync();
        seat.Player.Progress.Intelligence = 60;
        var boots = seat.Give(BootsOfIntelligence);
        await WearAsync(seat, boots, Boots);
        Assert.Equal(Boots, boots.Position);
        await Dofus2Wearing.CheckAsync(seat.Player);
        Assert.Equal(Boots, boots.Position);

        seat.Player.Progress.Intelligence = 0;
        await Dofus2Wearing.CheckAsync(seat.Player);
        AssertTakenOff(await seat.ReadAsync(), boots);
    }

    [Fact]
    public async Task What_a_level_opened_comes_off_below_it()
    {
        if (!EstateSeat.OpenData()) return;
        using var seat = await SitAsync();
        seat.Player.Progress.Intelligence = 60;
        var boots = seat.Give(BootsOfIntelligence);
        await WearAsync(seat, boots, Boots);
        int level = seat.Player.Character.Level;
        seat.Player.Character.Level = Dofus2Items.Template(BootsOfIntelligence)!.Level - 1;
        Assert.False(Dofus2Wearing.Stays(seat.Player, boots));
        seat.Player.Character.Level = level;
        Assert.True(Dofus2Wearing.Stays(seat.Player, boots));
    }

    [Fact]
    public async Task A_shield_of_honour_comes_off_on_leaving_the_city()
    {
        if (!EstateSeat.OpenData()) return;
        using var seat = await SitAsync();
        var shield = seat.Give(ShieldOfHonour);
        Assert.True((await WearAsync(seat, shield, Shield)).Says(1, 1));
        await Dofus2Alignment.SwearAsync(seat.Player, Dofus2Alignment.Bonta);
        Dofus2Alignment.Oaths.AddHonour(seat.Id, Honour.Most);
        Dofus2Alignment.Oaths.SetPvp(seat.Id, true);
        await WearAsync(seat, shield, Shield);
        Assert.Equal(Shield, shield.Position);

        await seat.ReadAsync();
        await Dofus2Alignment.SwearAsync(seat.Player, Dofus2Alignment.Neutral);
        AssertTakenOff(await seat.ReadAsync(), shield);
    }

    [Fact]
    public async Task A_shield_of_a_trade_comes_off_when_the_trade_is_forgotten()
    {
        if (!EstateSeat.OpenData()) return;
        Dofus2JobData.Open(Dofus2Maps.FindClient()!);
        using var seat = await SitAsync();
        await Dofus2Jobs.ForgetAsync(seat.Player, Jeweller);
        await Dofus2Jobs.LearnAsync(seat.Player, Jeweller);
        await Dofus2Jobs.GainAsync(seat.Player, Jeweller, Dofus2JobData.FloorOf(100));
        var shield = seat.Give(ShieldOfTheJeweller);
        await WearAsync(seat, shield, Shield);
        Assert.Equal(Shield, shield.Position);
        await Dofus2Jobs.ForgetAsync(seat.Player, Jeweller);
        AssertTakenOff(await seat.ReadAsync(), shield);
    }

    // ----- pets -----------------------------------------------------------------------------------------------

    private static EntityLook LookIn(IEnumerable<NetworkMessage> told, EstateSeat seat) =>
        told.OfType<GameContextRefreshEntityLookMessage>().Last(m => m.Id == seat.Player.ActorId).Look;

    [Fact]
    public async Task A_pet_goes_beside_its_owner_and_a_pet_mount_under_it()
    {
        if (!EstateSeat.OpenData()) return;
        const int pet = 1748, petBones = 243, petMount = 12963, mountBones = 1834, beside = 1, onBack = 2, rider = 2;
        using var seat = await SitAsync();
        var worn = seat.Give(pet);
        var look = LookIn(await WearAsync(seat, worn, Dofus2Mounts.PetPosition), seat);
        var drawn = Assert.Single(look.Subentities);
        Assert.Equal((beside, petBones), ((int)drawn.BindingPointCategory, (int)drawn.SubEntityLook.BonesId));

        look = LookIn(await WearAsync(seat, worn, Dofus2Items.Bag), seat);
        Assert.Empty(look.Subentities);

        look = LookIn(await WearAsync(seat, seat.Give(petMount), Dofus2Mounts.PetPosition), seat);
        Assert.Equal(mountBones, (int)look.BonesId);
        drawn = Assert.Single(look.Subentities);
        Assert.Equal((onBack, rider), ((int)drawn.BindingPointCategory, (int)drawn.SubEntityLook.BonesId));
    }

    [Fact]
    public void Every_pet_of_the_client_has_a_look()
    {
        if (!EstateSeat.OpenData()) return;
        const int petType = 18;
        int[] unknown = [6894, 6895]; // The game masters' cats: no known sprite.
        Assert.Empty(Dofus2Items.All.Where(i => i.TypeId == petType && !Dofus2PetLooks.Has(i.Id)).Select(i => i.Id).Except(unknown));
    }

    // ----- transformations ------------------------------------------------------------------------------------

    [Fact]
    public async Task A_disguise_changes_the_look_until_a_fight()
    {
        if (!EstateSeat.OpenData()) return;
        const int disguise = 2227, transformation = 2228;
        using var seat = await SitAsync(Dofus2Alignment.Bonta);
        seat.Learn(10);
        var own = Dofus2World.LookOf(seat.Player).BonesId;
        await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)seat.Give(disguise).Uid });
        var worn = Assert.Single(seat.Player.Inventory, i => i.Gid == transformation);
        Assert.True(Dofus2Boosts.IsSlot(worn.Position));
        Assert.DoesNotContain(seat.Player.Inventory, i => i.Gid == disguise);
        Assert.NotEqual(own, Dofus2World.LookOf(seat.Player).BonesId);

        await Dofus2Transformations.WalkedAsync(seat.Player);
        Assert.Contains(worn, seat.Player.Inventory);
        Dofus2Transformations.FightStarts(seat.Player);
        Assert.DoesNotContain(worn, seat.Player.Inventory);
        Assert.Equal((uint)worn.Uid, (await seat.ReadAsync()).One<ObjectDeletedMessage>().ObjectUID);
        Assert.Equal(own, Dofus2World.LookOf(seat.Player).BonesId);
    }

    [Fact]
    public async Task The_Clint_disguises_while_it_is_worn()
    {
        if (!EstateSeat.OpenData()) return;
        using var seat = await SitAsync();
        var own = Dofus2World.LookOf(seat.Player).BonesId;
        var hat = seat.Give(6971);
        Assert.Equal(own, Dofus2World.LookOf(seat.Player).BonesId);
        hat.Position = 6;
        Assert.Equal(1006u, Dofus2World.LookOf(seat.Player).BonesId);
        hat.Position = Dofus2Items.Bag;
        Assert.Equal(own, Dofus2World.LookOf(seat.Player).BonesId);
    }

    [Fact]
    public async Task A_camouflage_ends_at_the_first_step_and_a_vision_potion_ends_everybodys()
    {
        if (!EstateSeat.OpenData()) return;
        const int camouflage = 9904, hidden = 9911, vision = 9558;
        using var seat = await SitAsync(Dofus2Alignment.Bonta);
        seat.Learn(23);
        await Dofus2Boosts.GiveAsync(seat.Player, camouflage);
        await seat.ReadAsync();
        int next = Enumerable.Range(0, 560).First(c => c != seat.Player.CellId && Dofus2Maps.IsWalkable(seat.Player.MapId, c)
            && Dofus2Maps.Distance(c, seat.Player.CellId) == 1);
        await seat.AskAsync(new GameMapMovementRequestMessage
            { MapId = (uint)seat.Player.MapId, KeyMovements = [(uint)seat.Player.CellId, (uint)next] });
        await seat.AskAsync(new GameMapMovementConfirmMessage());
        Assert.DoesNotContain(seat.Player.Inventory, i => i.Gid == camouflage);

        using var other = await SitAsync();
        await Dofus2Boosts.GiveAsync(other.Player, hidden);
        await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)seat.Give(vision).Uid });
        Assert.DoesNotContain(other.Player.Inventory, i => i.Gid == hidden);
        Assert.DoesNotContain(seat.Player.Inventory, i => i.Gid == vision);
    }

    [Fact]
    public async Task A_horn_stays_and_the_endless_potion_too()
    {
        if (!EstateSeat.OpenData()) return;
        const int horn = 7651, endless = 13189, shape = 13188;
        using var seat = await SitAsync();
        var called = seat.Give(horn);
        await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)called.Uid });
        Assert.Contains(called, seat.Player.Inventory);
        var potion = seat.Give(endless);
        await seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)potion.Uid });
        Assert.Contains(potion, seat.Player.Inventory);
        Assert.Contains(seat.Player.Inventory, i => i.Gid == shape && Dofus2Boosts.IsSlot(i.Position));
    }

    // ----- fragments of souls ---------------------------------------------------------------------------------

    [Fact]
    public async Task A_weapon_takes_fragments_until_it_holds_too_much()
    {
        if (!EstateSeat.OpenData()) return;
        const int dagger = 9711, fragment = 9714, strength = 118;
        Forgemagic.Initialize();
        using var seat = await SitAsync();
        var fragments = seat.Give(fragment, 10);
        Task<List<NetworkMessage>> SetAsync() => seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)fragments.Uid });
        Assert.True((await SetAsync()).Says(1, 1)); // No such weapon in hand.
        Assert.Equal(10, fragments.Quantity);

        var weapon = seat.Give(dagger);
        weapon.Position = Hand;
        int before = Dofus2ItemEffects.Get(weapon, strength), set = 0;
        while (set < 10)
        {
            var told = await SetAsync();
            Assert.Equal((uint)weapon.Uid, told.One<ObjectModifiedMessage>().Object.ObjectUID);
            if (weapon.Effects.All(e => e.EffectId != Dofus2SoulFragments.Holds)) break;
            Assert.Equal(before + 10 * ++set, Dofus2ItemEffects.Get(weapon, strength));
        }
        Assert.InRange(set, 1, 9);
        // All out again, none lost.
        Assert.Equal(before, Dofus2ItemEffects.Get(weapon, strength));
        Assert.Equal(10, seat.Player.Inventory.Where(i => i.Gid == fragment).Sum(i => i.Quantity));
    }

    [Fact]
    public void A_magic_fragment_gives_from_none_to_four_small_runes()
    {
        if (!EstateSeat.OpenData()) return;
        Forgemagic.Initialize();
        Assert.Empty(Dofus2SoulFragments.RunesOf(new Dofus2LifeEstatesTests.Rolls(0)));
        var most = Dofus2SoulFragments.RunesOf(new Dofus2LifeEstatesTests.Rolls(99));
        Assert.Equal(4, most.Count);
        Assert.All(most, rune => Assert.NotNull(Dofus2Jobs.RuneOf(Dofus2Items.Template(rune)!)));
    }

    [Fact]
    public async Task A_resistance_stops_at_half_for_a_player_and_not_for_a_monster()
    {
        if (!EstateSeat.OpenData()) return;
        const int magicArrow = 161;
        using var seat = await SitAsync();
        int Beside(int dx) => Dofus2Maps.CellAt(Dofus2Maps.Point(seat.Player.CellId).X + dx, Dofus2Maps.Point(seat.Player.CellId).Y);
        Dofus2Fighter Fighter(int id, int dx) => new()
        {
            Id = id, Team = id == 1 ? 0 : 1, Look = new EntityLook(), Level = 100, Cell = Beside(dx), Life = 5000, MaxLife = 5000,
            Ap = 12, MaxAp = 12, Mp = 6, MaxMp = 6, Resist = id == 1 ? default : (100, 100, 100, 100, 100),
        };
        var (archer, player, monster) = (Fighter(1, 0), Fighter(2, 2), Fighter(3, 3));
        player.Player = seat.Player;
        var fight = Dofus2Fight.Of(seat.Player.MapId, archer, player, monster);
        archer.StartTurn();
        var arrow = Dofus2Spells.Level(magicArrow, 1)! with { CriticalFailure = 0, CriticalHit = 0 };
        await fight.CastAsync(archer, arrow, player.Cell);
        await fight.CastAsync(archer, arrow, monster.Cell);
        Assert.True(player.Life < 5000);
        Assert.Equal(5000, monster.Life);
    }
}
