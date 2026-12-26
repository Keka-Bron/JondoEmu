using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Pets;

namespace Jondo.Wakfu.Tests;

/// <summary>How the pets and the mounts eat, grow, sleep and suffer.</summary>
public sealed class PetTests : IDisposable
{
    private const int Araknomecha = 15819, Dragominus = 20812, Beans = 9805, Candy = 12228, Powder = 12284, Stranger = 1;

    private static readonly DateTimeOffset _monday = new(2026, 1, 5, 12, 0, 0, TimeSpan.Zero);

    private readonly CharacterStore _store = new();

    public void Dispose() => _store.Dispose();

    private static PetKind? Kind(int item) => MapTests.Client is { } client ? PetKind.All(client)[item] : null;

    [Fact]
    public void A_pet_grows_with_one_meal_a_day_and_a_second_one_is_bad_for_it()
    {
        if (Kind(Araknomecha) is not { } kind)
            return;
        Assert.Equal((20, 50, 50, TimeSpan.FromDays(3), false), (kind.Health, kind.LevelExperience, kind.MostLevel, kind.Longest, kind.IsMount));
        PetSheet pet = PetCare.Give(kind, kind.Born, Beans, 1, 0, 0, _monday)!.Value.Pet;
        Assert.Equal((1, 20), (kind.LevelOf(pet), pet.Health));
        PetSheet full = PetCare.Give(kind, pet, Beans, 1, 0, 0, _monday.AddHours(2))!.Value.Pet;
        Assert.Equal((1, 19), (kind.LevelOf(full), full.Health));
        Assert.Equal(2, kind.LevelOf(PetCare.Give(kind, full, Beans, 1, 0, 0, _monday.AddDays(1))!.Value.Pet));
        Assert.Null(PetCare.Give(kind, pet, Stranger, 1, 0, 0, _monday));
    }

    [Fact]
    public void Kibble_gives_levels_and_no_more_is_taken_than_it_needs()
    {
        if (Kind(Araknomecha) is not { } kind)
            return;
        var (pet, taken) = PetCare.Give(kind, kind.Born, 0, 30, 2, 0, _monday)!.Value;
        Assert.Equal((50, 25), (kind.LevelOf(pet), taken));
        Assert.Null(PetCare.Give(kind, pet, 0, 1, 2, 0, _monday));
        (pet, taken) = PetCare.Give(kind, pet with { Health = 17 }, Powder, 9, 0, 0, _monday)!.Value;
        Assert.Equal((20, 3), (pet.Health, taken));
        Assert.Null(PetCare.Give(kind, pet, Powder, 1, 0, 0, _monday));
    }

    [Fact]
    public void Without_meals_it_gets_worse_but_not_while_it_sleeps()
    {
        if (Kind(Araknomecha) is not { } kind)
            return;
        PetSheet pet = PetCare.Give(kind, kind.Born, Beans, 1, 0, 0, _monday)!.Value.Pet;
        Assert.Equal(pet, PetCare.Later(kind, pet, _monday.AddDays(2)));
        PetSheet hungry = PetCare.Later(kind, pet, _monday.AddDays(7));
        Assert.Equal(18, hungry.Health);
        Assert.Equal(hungry, PetCare.Later(kind, hungry, _monday.AddDays(8)));
        PetSheet asleep = PetCare.Give(kind, pet, Candy, 1, 0, 0, _monday)!.Value.Pet;
        Assert.False(PetCare.IsFit(asleep));
        Assert.Null(PetCare.Give(kind, asleep, Beans, 1, 0, 0, _monday.AddDays(1)));
        PetSheet awake = PetCare.Later(kind, asleep, _monday.AddDays(8));
        Assert.Equal((0, 20), (awake.AsleepWith, awake.Health));
    }

    [Fact]
    public void Its_level_is_that_of_its_effects_and_it_is_kept_with_it()
    {
        if (MapTests.Client is not { } client)
            return;
        var book = new ItemBook(client);
        var mine = new Belongings(1, _store.Storage.Items, book);
        mine.Add(Araknomecha, 1, out _);
        mine.Add(Dragominus, 1, out _);
        OwnedItem pet = mine.In(mine.Bags.Single().Uid).Single(item => item.Kind == Araknomecha);
        Assert.True(book.Pets[Dragominus].IsMount);
        Assert.Equal(20, pet.Pet!.Health);
        mine.Change(pet.Uid, item => item with { Pet = item.Pet! with { Name = "Bolt", Experience = 2500 } });
        OwnedItem again = new Belongings(1, _store.Storage.Items, book).Find(pet.Uid)!;
        Assert.Equal(("Bolt", 2500), (again.Pet!.Name, again.Pet.Experience));

        var effects = new ItemEffects(book, new SpellBook(client));
        Bonuses Of(OwnedItem item)
        {
            var all = new Bonuses();
            effects.AddTo(all, [item]);
            return all;
        }

        int[] Stats(OwnedItem item) => [.. Enum.GetValues<FighterStat>().Select(stat => Of(item)[stat])];
        Assert.True(Stats(again).Sum() > Stats(pet).Sum());
        Assert.All(Stats(again with { Pet = again.Pet with { Health = 0 } }), stat => Assert.Equal(0, stat));
    }
}
