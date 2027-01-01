using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;
using Change = Jondo.Unity.Server.Dofus2.Dofus2CharacterChanges.Change;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>Potions that forget and remodel, eggs, runes, slopes, boss rooms, and presents from the label to the opening.</summary>
[Collection("Dofus2Estates")]
public sealed class Dofus2LifePotionTests
{
    private static bool Open()
    {
        if (!EstateSeat.OpenData()) return false;
        if (Dofus2JobData.Skills.Count == 0) Dofus2JobData.Open(Dofus2Maps.FindClient()!);
        return true;
    }

    private static async Task<EstateSeat> SitAsync()
    {
        var (map, cell) = Dofus2Maps.Start;
        var (seat, _) = await EstateSeat.SitAsync(map, cell);
        await Dofus2Alignment.SwearAsync(seat.Player, Dofus2Alignment.Neutral);
        await seat.ReadAsync();
        return seat;
    }

    private static Task<List<NetworkMessage>> UseAsync(EstateSeat seat, Dofus2Item item) =>
        seat.AskAsync(new ObjectUseMessage { ObjectUID = (uint)item.Uid });

    // ----- forgetting -----------------------------------------------------------------------------------------

    [Fact]
    public async Task A_forget_potion_takes_a_level_of_its_own_spell_and_gives_the_points_back()
    {
        if (!Open()) return;
        const int potion = 1223;
        using var seat = await SitAsync();
        int spell = Dofus2Belongings.SpellsOf(seat.Player).First(s => Dofus2ItemNames.IsSpell(s, potion));
        var bottle = seat.Give(potion, 2);
        seat.Player.Progress.SpellLevels[spell] = 1;
        await UseAsync(seat, bottle);
        Assert.Equal(2, bottle.Quantity); // Nothing to forget.

        seat.Player.Progress.SpellLevels[spell] = 4;
        int points = seat.Player.Progress.SpellsPoints;
        var told = await UseAsync(seat, bottle);
        Assert.Equal((3, points + 3, 1), (seat.Player.Progress.SpellLevel(spell), seat.Player.Progress.SpellsPoints, bottle.Quantity));
        Assert.True(told.Says(0, 366));
        Assert.Equal(3, told.One<SpellListMessage>().Spells.Single(s => s.SpellId == spell).SpellLevel);
    }

    [Theory]
    [InlineData(1198)]
    [InlineData(1191)]
    [InlineData(1194)]
    [InlineData(1223)]
    [InlineData(1389)]
    [InlineData(1397)]
    [InlineData(12213)]
    [InlineData(12222)]
    [InlineData(1603)]
    [InlineData(1609)]
    [InlineData(7388)]
    public void Every_forget_potion_finds_the_spell_it_names(int potion)
    {
        if (!Open()) return;
        Assert.Contains(Enumerable.Range(1, 4000), s => Dofus2ItemNames.IsSpell(s, potion));
    }

    // ----- name, colours and sex ------------------------------------------------------------------------------

    [Theory]
    [InlineData(10860, 41, 43)]
    [InlineData(10861, 42, 43)]
    [InlineData(10862, 44, 45)]
    public async Task A_remodelling_potion_waits_for_the_next_choice_of_character(int potion, int done, int already)
    {
        if (!Open()) return;
        using var seat = await SitAsync();
        Clear(seat.Id);
        var bottle = seat.Give(potion, 2);
        Assert.True((await UseAsync(seat, bottle)).Says(4, (uint)done));
        Assert.True((await UseAsync(seat, bottle)).Says(4, (uint)already));
        Assert.Equal(1, bottle.Quantity);
        Assert.Equal((potion == 10860, potion == 10861, potion == 10862), Flags(seat.Id));
        Clear(seat.Id);
    }

    private static (bool, bool, bool) Flags(long character) => Dofus2CharacterChanges.Of(character) is var c
        ? (c.HasFlag(Change.Name), c.HasFlag(Change.Colors), c.HasFlag(Change.Sex)) : default;

    private static void Clear(long character) => Dofus2CharacterChanges.Done(character, Change.Name | Change.Colors | Change.Sex);

    [Fact]
    public void The_sex_changes_once_and_the_list_asks_for_the_rest()
    {
        if (!Open()) return;
        string tail = string.Concat(RandomNumberGenerator.GetBytes(9).Select(b => (char)('a' + b % 26)));
        Assert.True(DatabaseManager.RegisterNewAccount("s" + tail, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)), "n" + tail, "127.0.0.1", out var error), error);
        long account = DatabaseManager.AccountIdOfNickname("n" + tail);
        string name = char.ToUpperInvariant(tail[0]) + tail[1..];
        var start = Dofus2World.StartPosition;
        long id = Dofus2Roster.Create(account, name, 8, 0, [-1, -1, -1, -1, -1], start);
        try
        {
            DbCharacter Now() => Dofus2Roster.Get(id)!;
            Assert.Equal(typeof(CharactersListMessage), Dofus2Game.ListOf([Now()], false).GetType());
            Assert.True(Dofus2CharacterChanges.Ask(id, Change.Sex));
            Assert.Equal(typeof(CharactersListMessage), Dofus2Game.ListOf([Now()], false).GetType());
            Assert.True(Dofus2CharacterChanges.Ask(id, Change.Name));
            Assert.True(Dofus2CharacterChanges.Ask(id, Change.Colors));

            Assert.True(Dofus2Remodel.ChangeSexes([Now()]));
            Assert.False(Dofus2Remodel.ChangeSexes([Now()]));
            Assert.Equal(1, Now().Sex);

            var list = Assert.IsType<CharactersListWithModificationsMessage>(Dofus2Game.ListOf([Now()], false));
            Assert.Equal((uint)Dofus2Ids.Of(id), Assert.Single(list.CharactersToRecolor).Id);
            Assert.Equal(Dofus2Ids.Of(id), Assert.Single(list.CharactersToRename));
        }
        finally
        {
            Clear(id);
            Dofus2Roster.Delete(id, account);
        }
    }

    // ----- eggs, runes and journeys ---------------------------------------------------------------------------

    [Theory]
    [InlineData(1515, 2074)]
    [InlineData(1518, 2075)]
    [InlineData(10659, 10657)]
    public async Task An_egg_gives_its_pet(int egg, int pet)
    {
        if (!Open()) return;
        using var seat = await SitAsync();
        var item = seat.Give(egg);
        (await UseAsync(seat, item)).One<ObjectAddedMessage>();
        Assert.DoesNotContain(item, seat.Player.Inventory);
        Assert.Single(seat.Player.Inventory, i => i.Gid == pet);
    }

    [Fact]
    public async Task An_artisan_s_rune_announces_who_works_for_others()
    {
        if (!Open()) return;
        const int rune = 8377, handyman = 65;
        using var seat = await SitAsync();
        await Dofus2Jobs.ForgetAsync(seat.Player, handyman);
        await seat.AskAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = false });
        var stone = seat.Give(rune);
        Assert.True((await UseAsync(seat, stone)).Says(1, 1));
        await Dofus2Jobs.LearnAsync(seat.Player, handyman);
        Assert.True((await UseAsync(seat, stone)).Says(1, 1));
        await seat.AskAsync(new JobAllowMultiCraftRequestSetMessage { Enabled = true });
        await UseAsync(seat, stone);
        Assert.DoesNotContain(stone, seat.Player.Inventory);
        await Dofus2Jobs.ForgetAsync(seat.Player, handyman);
    }

    [Theory]
    [InlineData(11994, 54167842)]
    [InlineData(11995, 54176049)]
    [InlineData(11996, 54165815)]
    [InlineData(11997, 54171950)]
    [InlineData(12844, 66062340)]
    public void A_slope_ends_on_a_map_of_its_own(int item, long map)
    {
        if (!Open()) return;
        var template = Dofus2Items.Template(item)!;
        var line = Dofus2ItemUse.LinesOf(template).First(l => l.Id == Dofus2ItemUseMore.Slope);
        Assert.Equal(map, Dofus2ItemUseMore.SlopeOf(line, template.Criteria).Map);
        Assert.True(Dofus2Maps.Exists(map));
    }

    [Fact]
    public async Task A_boss_potion_opens_the_room_of_its_boss()
    {
        if (!Open()) return;
        var potions = Dofus2Items.All.Select(i => (Item: i, Line: Dofus2ItemUse.LinesOf(i).FirstOrDefault(l => l.Id == Dofus2ItemUseMore.BossRoom)))
            .Where(p => p.Line.Value > 0 && Dofus2ItemUseMore.RoomWith(p.Line.Value) is not null).ToList();
        Assert.NotEmpty(potions);
        using var seat = await SitAsync();
        var (item, line) = potions[0];
        var potion = seat.Give(item.Id);
        await UseAsync(seat, potion);
        Assert.Equal(Dofus2ItemUseMore.RoomWith(line.Value)!.Map, seat.Player.MapId);
        Assert.DoesNotContain(potion, seat.Player.Inventory);
    }

    [Theory]
    [InlineData(10461, 182)]
    [InlineData(10476, 107)]
    [InlineData(10486, 226)]
    public async Task A_potion_of_a_boss_without_a_room_leads_to_where_it_wanders(int item, int boss)
    {
        if (!Open()) return;
        using var seat = await SitAsync();
        // Another test may have beaten it just now, and it takes two minutes to be somewhere again.
        long haunt = Dofus2ItemUseMore.PlaceOf(boss)!.Value.Map;
        if (!Dofus2Monsters.On(haunt).Any(g => g.Monsters.Any(m => m.Kind.Id == boss))) Dofus2Monsters.Wander(Dofus2Maps.SubAreaOf(haunt), Dofus2Monsters.Kind(boss)!);
        await UseAsync(seat, seat.Give(item));
        var place = Dofus2ItemUseMore.PlaceOf(boss);
        Assert.NotNull(place);
        Assert.Equal(place.Value.Map, seat.Player.MapId);
        Assert.Contains(Dofus2Monsters.On(seat.Player.MapId), g => g.Monsters.Any(m => m.Kind.Id == boss));
        Assert.True(Dofus2ItemCriteria.Meets(seat.Player, Dofus2Items.Template(item)!));
    }

    /// <summary>The gifts of the orders, as the client lists them: rank 7 gives the first level of the potions' (23).</summary>
    [Fact]
    public void A_rank_gives_its_gifts_at_their_level()
    {
        if (!Open()) return;
        Assert.Equal(1, Dofus2AlignmentGifts.LevelOf(7, 23));
        Assert.Equal(5, Dofus2AlignmentGifts.LevelOf(11, 23));
        Assert.Equal(0, Dofus2AlignmentGifts.LevelOf(0, 23));
        Assert.Equal(0, Dofus2AlignmentGifts.LevelOf(7, 99));
    }

    [Fact]
    public async Task A_potion_of_the_orders_is_only_for_who_has_the_gift()
    {
        if (!Open()) return;
        using var seat = await SitAsync();
        bool May(int item) => Dofus2ItemCriteria.Meets(seat.Player, Dofus2Items.Template(item)!);
        const int small = 9038, medium = 9040, strongest = 9043; // The first level of the gift, more than one, more than four.
        await Dofus2Alignment.SwearAsync(seat.Player, Dofus2Alignment.Bonta);
        Assert.False(May(small));
        seat.Learn(21, 1);
        Assert.True(May(small));
        Assert.False(May(medium));
        seat.Learn(21);
        Assert.True(May(medium));
        Assert.True(May(strongest));
    }

    // ----- presents -------------------------------------------------------------------------------------------

    [Fact]
    public async Task A_present_is_labelled_wrapped_and_opened_by_whom_it_is_for()
    {
        if (!Open()) return;
        const long workshop = 50331650;
        const int bench = 470242, blankLabel = 13013, paper = 12898, box = 13007, thing = 1748, bread = 468;
        using var giver = await SitAsync();
        using var friend = await SitAsync();

        var label = giver.Give(blankLabel);
        await giver.AskAsync(new ObjectUseOnCharacterMessage { ObjectUID = (uint)label.Uid, CharacterId = (uint)friend.Player.ActorId });
        var written = Assert.Single(giver.Player.Inventory, i => i.Gid == Dofus2Wraps.WrittenLabel);
        Assert.DoesNotContain(label, giver.Player.Inventory);

        await giver.GoAsync(workshop, 385);
        var skill = Dofus2Interactives.InteractivesOf(workshop).Single(e => e.ElementId == bench).EnabledSkills.Single(s => s.SkillId == 209);
        (await giver.AskAsync(new InteractiveUseRequestMessage { ElemId = bench, SkillInstanceUid = skill.SkillInstanceUid }))
            .One<ExchangeStartOkCraftWithInformationMessage>();
        var pet = giver.Give(thing);
        pet.Effects.Clear();
        pet.Effects.Add((125, 7));
        var loaves = giver.Give(bread, 101);
        async Task PutAsync(Dofus2Item item, int quantity) =>
            await giver.AskAsync(new ExchangeObjectMoveMessage { ObjectUID = (uint)item.Uid, Quantity = quantity });
        await PutAsync(giver.Give(paper), 1);
        await PutAsync(written, 1);
        await PutAsync(pet, 1);
        await PutAsync(loaves, 101);
        Assert.True((await giver.AskAsync(new ExchangeReadyMessage { Ready = true })).Says(1, 341)); // Too much for one box.
        Assert.Contains(pet, giver.Player.Inventory);
        await PutAsync(loaves, -99);
        var made = (await giver.AskAsync(new ExchangeReadyMessage { Ready = true })).One<ExchangeCraftResultWithObjectDescMessage>();
        Assert.Equal((uint)box, made.ObjectInfo.ObjectGID);
        await giver.AskAsync(new LeaveDialogRequestMessage());
        Assert.Equal(99, loaves.Quantity);
        Assert.DoesNotContain(giver.Player.Inventory, i => i.Gid is paper or Dofus2Wraps.WrittenLabel || i == pet);

        var present = giver.Player.Inventory.Single(i => i.Gid == box);
        var said = present.ToObjectItem().Effects.OfType<ObjectEffectString>().ToDictionary(e => (int)e.ActionId, e => e.Value);
        Assert.Equal((giver.Player.Character.Name, friend.Player.Character.Name), (said[Dofus2Wraps.WrappedBy], said[Dofus2Wraps.For]));
        Assert.True((await UseAsync(giver, present)).Says(1, 340)); // Not for the one who wrapped it.
        Assert.Contains(present, giver.Player.Inventory);

        var received = friend.Give(box);
        received.Effects.Clear();
        received.Effects.AddRange(present.Effects);
        Assert.True((await UseAsync(friend, received)).Says(0, 21));
        Assert.DoesNotContain(received, friend.Player.Inventory);
        Assert.Contains((125, 7), friend.Player.Inventory.Single(i => i.Gid == thing).Effects);
        Assert.Equal(2, friend.Player.Inventory.Single(i => i.Gid == bread).Quantity);
    }
}
