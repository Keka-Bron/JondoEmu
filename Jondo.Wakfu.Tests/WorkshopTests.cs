using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;

namespace Jondo.Wakfu.Tests;

public sealed class WorkshopTests
{
    private const int Straw = 4278, Grain = 1889, Flour = 2279;
    private static void Fill(Belongings bags, ItemBook book)
    {
        var single = book.Items.Values.First(i => i.Stack == 1 && i.CanBeTraded && !i.IsForQuests && !i.IsForAccountQuests);
        bags.Add(single.Id, bags.FreePlaces, out int left);
        Assert.Equal(0, left);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_flour_recipe_reuses_a_slot_or_keeps_the_result_for_later(bool space)
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var bags = new Belongings(1, db, book);
        var recipe = Recipe.All(folder)[2050];
        Assert.Equal((Flour, 1), Assert.Single(recipe.Products));
        bags.Add(Straw, space ? 5 : 6, out _);
        bags.Add(Grain, 6, out _);
        Fill(bags, book);
        Assert.True(bags.Manufacture(CraftHandler.Ingredients(recipe)!, recipe.Products, out _, out var pending));
        var reloaded = new Belongings(1, db, book);
        Assert.Equal(space ? 0 : 1, reloaded.Count(Straw));
        Assert.Equal(1, reloaded.Count(Grain));
        Assert.Equal(space ? 1 : 0, reloaded.Count(Flour));
        Assert.Equal(space ? 0 : 1, pending.Count);
        if (space)
            return;
        var result = Assert.Single(reloaded.Pending());
        Assert.False(reloaded.Claim(result, 1, null, out _, out _));
        reloaded.Take(Grain, 1);
        Assert.True(reloaded.Claim(result, 1, null, out int left, out _));
        Assert.Equal(0, left);
        Assert.False(reloaded.Claim(result, 1, null, out _, out _));
        Assert.Empty(db.Waiting(1));
        Assert.Equal(1, new Belongings(1, db, book).Count(Flour));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_locked_ingredient_is_used_and_an_outdated_one_preserves_the_other_stacks(bool locked)
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var bags = new Belongings(1, db, new ItemBook(folder));
        bags.Add(Straw, 5, out _);
        bags.Add(Grain, 5, out _);
        var grain = db.Of(1).Single(i => i.Kind == Grain);
        if (locked)
            bags.Lock([grain.Uid], true);
        else
            db.Save([grain with { Quantity = 4 }], []);
        Assert.Equal(locked, bags.Manufacture(new Dictionary<int, int> { [Straw] = 5, [Grain] = 5 }, [(Flour, 1)], out _, out _));
        if (locked)                                      // the client says that machines may take them
        {
            Assert.Equal((0, 0, 1), (bags.Count(Straw), bags.Count(Grain), bags.Count(Flour)));
            return;
        }

        Assert.Equal(5, db.Of(1).Single(i => i.Kind == Straw).Quantity);
        Assert.Equal(5, bags.Count(Straw));
        Assert.Empty(db.Waiting(1));
        Assert.Equal(0, bags.Count(Flour));
    }

    [Fact]
    public void What_is_locked_is_used_after_the_rest()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var book = new ItemBook(folder);
        var bags = new Belongings(1, store.Storage.Items, book);
        int stack = book.Items[Straw].Stack;
        bags.Add(Straw, stack + 5, out _);
        var few = bags.In(bags.Bags.First().Uid).Single(i => i.Kind == Straw && i.Quantity == 5);
        bags.Lock([few.Uid], true);
        Assert.True(bags.Manufacture(new Dictionary<int, int> { [Straw] = 5 }, [(Flour, 1)], out _, out _));
        Assert.Equal((5, stack), (bags.Find(few.Uid)!.Quantity, bags.Count(Straw)));
    }

    /// <summary>What improves an item asks for one like it, and says not for which: not the one that somebody has worked on while there is another.</summary>
    [Fact]
    public void What_has_been_enchanted_is_used_after_what_has_not()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var book = new ItemBook(folder);
        Recipe better = Recipe.All(folder).Values.First(recipe => recipe.When.Length == 0 && recipe.Ingredients.Any(part => part.Quantity == 1 && book.Items[part.Item] is { MostSockets: 4, Stack: > 2 }));
        int worn = better.Ingredients.First(part => book.Items[part.Item].MostSockets == 4).Item;
        var bags = new Belongings(1, store.Storage.Items, book);
        bags.Add(worn, 3, out _);
        OwnedItem pile = store.Storage.Items.Of(1).Single(each => each.Kind == worn);
        var mine = pile with { Uid = pile.Uid + 1_000_000, Quantity = 1, Place = pile.Place + 1, Sockets = [new Socket(1, 0, 0)] };
        var best = mine with { Uid = pile.Uid + 2_000_000, Place = pile.Place + 2, SpecialSublimation = 24130 };
        store.Storage.Items.Save([mine, best], []);
        bags = new Belongings(1, store.Storage.Items, book);
        int[] LeftAfter(int many)
        {
            Assert.True(bags.Manufacture(new Dictionary<int, int> { [worn] = many }, [(Flour, 1)], out _, out _));
            return [.. new[] { pile, mine, best }.Select(each => bags.Find(each.Uid)?.Quantity ?? 0)];
        }

        Assert.Equal([2, 1, 1], LeftAfter(1));
        Assert.Equal([0, 0, 1], LeftAfter(3));
        Assert.Equal([0, 0, 0], LeftAfter(1));
    }

    [Fact]
    public void Quest_ingredients_stay_on_the_account_when_a_later_product_is_invalid()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var bags = new Belongings(1, db, book, 10);
        var other = new Belongings(2, db, book, 10);
        int shared = book.Items.Values.First(i => i.IsForAccountQuests).Id;
        bags.Add(shared, 2, out _);
        bags.Add(Straw, 5, out _);
        var input = new Dictionary<int, int> { [shared] = 1, [Straw] = 5 };
        Assert.False(bags.Manufacture(input, [(Flour, 1), (-1, 1)], out _, out _));
        Assert.Equal(2, other.Count(shared));
        Assert.Equal(5, bags.Count(Straw));
        Assert.True(bags.Manufacture(input, [(Flour, 1)], out _, out _));
        Assert.Equal(1, other.Count(shared));
        Assert.Equal(1, bags.Count(Flour));
    }

    [Fact]
    public void Only_unidentified_equipment_gets_twenty_percent_more_shards()
    {
        var gear = new Item(9, 1, 50) { BreaksInto = Item.Shard, Worth = 10, MostSockets = 4 };
        var stack = new OwnedItem(1, 1, gear.Id) { Quantity = 2 };
        Assert.Equal(24, MachineHandler.RecycledValue(gear, stack));
        Assert.Equal(20, MachineHandler.RecycledValue(gear, stack with { Sockets = [new Socket(1)] }));
        Assert.Equal(20, MachineHandler.RecycledValue(gear, stack with { Sockets = [new Socket(1), new Socket(2), new Socket(1), new Socket(1)] }));
        Assert.Equal(20, MachineHandler.RecycledValue(gear with { BreaksInto = Item.Powder }, stack));
        Assert.Equal(20, MachineHandler.RecycledValue(gear with { MostSockets = 0 }, stack));
    }

    [Fact]
    public void A_machine_checks_the_full_price_before_crediting_its_output()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var bags = new Belongings(1, db, new ItemBook(folder), 5);
        bags.Add(Straw, 5, out _);
        db.Pay(5, 90);
        bool Purchase() => bags.Manufacture(new Dictionary<int, int> { [Straw] = 5 }, [(Flour, 1)], out _, out _, 5, 100, 30);
        Assert.False(Purchase());
        Assert.Equal(90, db.Kamas(5));
        Assert.Equal(5, bags.Count(Straw));
        db.Pay(5, 10);
        Assert.True(Purchase());
        Assert.Equal(30, db.Kamas(5));
        Assert.Equal(1, bags.Count(Flour));
        Assert.Equal(0, bags.Count(Straw));
        Assert.False(Purchase());
    }

    [Fact]
    public void A_recycle_batch_checks_all_items_before_destroying_any()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var bags = new Belongings(1, db, book);
        int gear = book.Items.Values.First(i => i.BreaksInto == Item.Shard && i.Stack == 1 && i.Worth > 1).Id;
        bags.Add(gear, 1, out _);
        var first = db.Of(1).Single(i => i.Kind == gear);
        var second = Assert.Single(bags.Apart(gear, 1)) with { Bag = OwnedItem.Pending };
        Assert.True(bags.Queue([second]));
        bool Recycle(OwnedItem extra) => bags.Manufacture(new Dictionary<int, int>(), [(Item.Shard, 2)], out _, out _, recycled: [first, extra]);
        Assert.False(Recycle(second with { Quantity = 2 }));
        Assert.Equal(1, bags.Count(gear));
        Assert.Single(bags.Pending());
        Assert.True(Recycle(second));
        Assert.Empty(bags.Pending());
        Assert.Equal(0, bags.Count(gear));
        Assert.Equal(2, bags.Count(Item.Shard));
        Assert.False(Recycle(second));
    }

    [Fact]
    public void Partial_claims_survive_reopening_and_cannot_be_replayed_by_another_character()
    {
        if (MapTests.Client is not { } folder)
            return;
        using var store = new CharacterStore();
        var db = store.Storage.Items;
        var book = new ItemBook(folder);
        var mine = new Belongings(1, db, book);
        var other = new Belongings(2, db, book);
        var stack = Assert.Single(mine.Apart(Straw, 7)) with { Bag = OwnedItem.Pending };
        Assert.True(mine.Queue([stack]));
        Assert.False(other.Claim(stack, 2, null, out _, out _));
        Assert.False(other.Discard([stack]));
        Assert.True(mine.Claim(stack, 2, (mine.Bags.First().Uid, 0), out int left, out _));
        Assert.Equal(5, left);
        var again = new Belongings(1, db, book);
        Assert.False(again.Claim(stack, 7, null, out _, out _));
        var remaining = Assert.Single(again.Pending());
        Assert.Equal(5, remaining.Quantity);
        Assert.True(again.Claim(remaining, 5, null, out _, out _));
        Assert.Equal(7, again.Count(Straw));
        Assert.Empty(again.Pending());
    }
}
