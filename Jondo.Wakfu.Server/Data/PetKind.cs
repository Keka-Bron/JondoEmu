using Jondo.Wakfu.Protocol.Messages;

namespace Jondo.Wakfu.Server.Data;

/// <summary>What costs a pet some of its health, by the client's numbers.</summary>
public enum PetHarm { TooLate = 1, TooSoon = 2, BadFood = 3, MasterFell = 4 }

/// <summary>A pet, or a mount: how it grows, what it eats and what harms it.</summary>
/// <param name="Item">The item it is.</param>
/// <param name="Longest">How long it can be without a meal.</param>
/// <param name="MealExperience">What it learns with each meal.</param>
/// <param name="LevelExperience">What it needs for each level.</param>
public sealed record PetKind(int Id, int Item, bool IsMount, int Health, TimeSpan Longest, int MealExperience, int LevelExperience, int MostLevel)
{
    public IReadOnlyDictionary<PetHarm, int> Harms { get; init; } = new Dictionary<PetHarm, int>();

    /// <summary>What each remedy gives back of its health.</summary>
    public IReadOnlyDictionary<int, int> Remedies { get; init; } = new Dictionary<int, int>();
    public IReadOnlySet<int> Meals { get; init; } = new HashSet<int>();

    /// <summary>How long it sleeps with each thing.</summary>
    public IReadOnlyDictionary<int, TimeSpan> Sleeps { get; init; } = new Dictionary<int, TimeSpan>();

    /// <summary>The dyes for it, the first the one it is born with.</summary>
    public IReadOnlyList<int> Dyes { get; init; } = [];

    public int MostExperience => LevelExperience * MostLevel;

    public int LevelOf(PetSheet pet) => LevelExperience <= 0 ? 0 : Math.Clamp(pet.Experience / LevelExperience, 0, MostLevel);

    /// <summary>One nobody has fed yet.</summary>
    public PetSheet Born => new(Id) { Dye = Dyes.FirstOrDefault(), Health = Health };

    /// <summary>All of them, by their items.</summary>
    public static IReadOnlyDictionary<int, PetKind> All(string clientFolder) =>
        GameTable.Open(clientFolder, TableId.Pet).Rows(ReadPet, whole: true).Concat(GameTable.Open(clientFolder, TableId.Mount).Rows(ReadMount, whole: true))
            .DistinctBy(kind => kind.Item).ToDictionary(kind => kind.Item);

    private static PetKind ReadPet(RowReader row)
    {
        int id = row.Int(), item = row.Int();
        row.Int();                                       // its family
        int dye = row.Int(), health = row.Int();
        row.Long();                                      // from one meal to the next, a day
        long longest = row.Long();
        int meal = row.Byte(), level = row.Short(), most = row.Short();
        var kind = new PetKind(id, item, false, health, TimeSpan.FromSeconds(longest), meal, level, most) { Harms = HarmsOf(row), Remedies = RemediesOf(row), Meals = MealsOf(row) };
        kind = kind with { Sleeps = row.Many(() => (Item: row.Int(), Seconds: row.Long())).DistinctBy(each => each.Item).ToDictionary(each => each.Item, each => TimeSpan.FromSeconds(each.Seconds)) };
        row.Ints();                                      // what it can wear
        int[] dyes = [.. row.Many(() =>
        {
            int one = row.Int();
            row.Int();                                   // which part of it, and its colour
            row.Int();
            return one;
        })];
        return kind with { Dyes = dye == 0 ? [.. dyes.Distinct()] : [dye, .. dyes.Distinct().Where(each => each != dye)] };
    }

    private static PetKind ReadMount(RowReader row)
    {
        int id = row.Int(), item = row.Int();
        row.Int();                                       // how it looks
        int health = row.Int(), level = row.Short(), most = row.Short(), meal = row.Byte();
        row.Long();                                      // from one meal to the next, a day
        long longest = row.Long();
        row.Int();                                       // how fast it is
        return new PetKind(id, item, true, health, TimeSpan.FromSeconds(longest), meal, level, most) { Harms = HarmsOf(row), Remedies = RemediesOf(row), Meals = MealsOf(row) };
    }

    private static Dictionary<PetHarm, int> HarmsOf(RowReader row) =>
        row.Many(() => (Harm: (PetHarm)row.Byte(), Health: (int)row.Byte())).DistinctBy(each => each.Harm).ToDictionary(each => each.Harm, each => each.Health);

    private static Dictionary<int, int> RemediesOf(RowReader row) =>
        row.Many(() => (Item: row.Int(), Health: row.Int())).DistinctBy(each => each.Item).ToDictionary(each => each.Item, each => each.Health);

    private static HashSet<int> MealsOf(RowReader row) => [.. row.Many(() =>
    {
        int item = row.Int();
        row.Bool();                                      // whether its client says so beforehand
        return item;
    })];
}
