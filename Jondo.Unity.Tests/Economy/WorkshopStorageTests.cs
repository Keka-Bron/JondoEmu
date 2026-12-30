using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Microsoft.Data.Sqlite;
using Xunit;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// The bank and the haven bag at a workshop: the window's two switches, the counts they give, and
/// what a craft takes from where -- the bag, then the bank, then the haven bag, as the client counts.
/// </summary>
[Collection("MapManager")]
public sealed class WorkshopStorageTests
{
    private const long Map = 54530069;
    private static readonly ObjectStorage[] Both = [ObjectStorage.Bank, ObjectStorage.HavenBag];

    /// <summary>A character with a row of his own, so that his bank and his chest are his account's.</summary>
    private sealed class Crafter : IAsyncDisposable
    {
        public required ClientPipe Pipe { get; init; }
        public required GameEntryService Entry { get; init; }
        public GameSession Session => Pipe.Session;
        public long Id => Session.CharacterId;
        public AccountOnServer Owner => AccountOnServer.Of(Session);

        public static async Task<Crafter> OpenAsync(long account, long id)
        {
            var pipe = await ClientPipe.OpenAsync(account, id, Map, "Maker");
            Run("DELETE FROM Characters WHERE Id=$a", id);
            Run("INSERT INTO Characters (Id, AccountId, Name, Breed, Sex, ServerId) VALUES ($a, $b, 'Maker' || $a, 8, 0, $c)",
                id, account, pipe.Session.ServerId);
            var crafter = new Crafter { Pipe = pipe, Entry = new(pipe.Session, new GameEntryBackend()) };
            crafter.Clean();
            pipe.Session.State.CharacterLevel = 200;
            pipe.Session.State.ForgeGod = true;
            return crafter;
        }

        public void Give(int gid, int quantity) => Assert.NotNull(Equipment.Create(Session, gid, quantity, []));

        public async Task BankAsync(int gid, int quantity) => Assert.True(await Bank.AddItemAsync(Owner, gid, quantity, ""));

        public void Chest(int gid, int quantity)
        {
            var item = Equipment.Create(Session, gid, quantity, [])!;
            Assert.NotNull(StorageStacks.Put(StorageStacks.HavenBag(Id), Id, item.Uid, quantity));
            Equipment.Remove(Session, item.Uid, quantity);
        }

        public (int Bag, int Bank, int Chest) Holds(int gid)
            => (DatabaseManager.LoadInventory(Id).Where(i => i.ItemId == gid).Sum(i => i.Quantity),
                Bank.ItemsOf(Owner).Where(i => i.Gid == gid).Sum(i => i.Quantity),
                HavenBagStore.ChestOf(Id).Where(i => i.Gid == gid).Sum(i => i.Quantity));

        /// <summary>The window's switches, and the inventory they bring.</summary>
        public async Task<InventoryContentEvent> SwitchAsync(params ObjectStorage[] on)
        {
            await Pipe.DispatchAsync(new InventorySourceSelectionRequest(on, InventorySourceContext.Craft), Entry);
            return await Pipe.Until<InventoryContentEvent>();
        }

        /// <summary>The recipe on the bench, how many times, and the button: what the craft says.</summary>
        public async Task<ExchangeCraftResultEvent> CraftAsync(int result, int times)
        {
            await Pipe.DispatchAsync(new ExchangeSetCraftRecipeRequest(result), Entry);
            await Pipe.DispatchAsync(new ExchangeCraftCountRequest(times), Entry);
            await Pipe.DispatchAsync(new ExchangeReadyRequest(true), Entry);
            return await Pipe.Until<ExchangeCraftResultEvent>();
        }

        private void Clean()
        {
            Run("DELETE FROM CharacterItems WHERE CharacterId=$a", Id);
            Run("DELETE FROM BankItems WHERE AccountId=$a", Session.AccountId);
            Run("DELETE FROM StorageItems WHERE Storage LIKE 'havenbag:' || $a || ':%'", Session.AccountId);
        }

        public async ValueTask DisposeAsync()
        {
            Clean();
            Run("DELETE FROM Characters WHERE Id=$a", Id);
            await Pipe.DisposeAsync();
        }

        private static void Run(string sql, params object[] values)
        {
            Bank.EnsureTables();
            StorageStacks.EnsureTables();
            using var db = new SqliteConnection(DatabaseManager.WorldConnectionString);
            db.Open();
            using var command = db.CreateCommand();
            command.CommandText = sql;
            for (int i = 0; i < values.Length; i++) command.Parameters.AddWithValue("$" + (char)('a' + i), values[i]);
            command.ExecuteNonQuery();
        }
    }

    /// <summary>A recipe of two ingredients at least that asks nothing of who makes it.</summary>
    private static (int Skill, RecipeDefinition Recipe) Recipe()
    {
        if (SkillManager.Count == 0) SkillManager.Initialize();
        if (RecipeManager.Count == 0) RecipeManager.Initialize();
        return Enumerable.Range(1, 600).SelectMany(skill => RecipeManager.ForSkill(skill).Select(recipe => (skill, recipe)))
            .Where(r => r.recipe.JobId != WorkshopHandler.BaseJob && r.recipe.Ingredients.Count is >= 2 and <= 4
                        && r.recipe.Ingredients.All(i => i.ItemId != Forgemagic.SignatureRune && !InvisibleItems.Conceal(i.ItemId, 0))
                        && Forgemagic.TemplateOf(r.recipe.ResultId) != null
                        && string.IsNullOrEmpty(DatabaseManager.GetItemTemplateCriterion(r.recipe.ResultId, "craftFeasibleCriterion")))
            .OrderBy(r => r.recipe.ResultId).First();
    }

    private static void Open(Crafter crafter, int skill) => crafter.Session.State.Workshop = new() { SkillId = skill };

    [Fact]
    public async Task The_switches_show_one_entry_an_item_with_what_each_place_holds()
    {
        await using var him = await Crafter.OpenAsync(8_810_200_101, 8_810_200_101);
        var (skill, recipe) = Recipe();
        int first = recipe.Ingredients[0].ItemId, second = recipe.Ingredients[1].ItemId;
        him.Give(first, 3);
        await him.BankAsync(first, 5);
        him.Chest(first, 7);
        him.Chest(second, 11);
        Open(him, skill);

        var bag = await him.SwitchAsync();
        Assert.Equal((first, 3), Assert.Single(bag.Objects.Select(o => (o.Item.Gid, o.Item.Quantity))));

        var all = (await him.SwitchAsync(Both)).Objects.Select(o => o.Item).ToList();
        Assert.Equal(2, all.Count);
        var mixed = Assert.Single(all, i => i.Gid == first);
        Assert.Equal(15, mixed.Quantity);
        Assert.Equal([new(3, ObjectStorage.Inventory), new(5, ObjectStorage.Bank), new(7, ObjectStorage.HavenBag)], mixed.StorageQuantities);
        var stored = Assert.Single(all, i => i.Gid == second);
        Assert.Equal([new(11, ObjectStorage.HavenBag)], stored.StorageQuantities);

        var banked = (await him.SwitchAsync(ObjectStorage.Bank)).Objects.Select(o => o.Item).ToList();
        Assert.Equal((first, 8), Assert.Single(banked.Select(i => (i.Gid, i.Quantity))));

        // Under the level the banker serves from, there is no bank to show.
        him.Session.State.CharacterLevel = Bankers.MinimumLevel - 1;
        Assert.Equal(3, Assert.Single((await him.SwitchAsync(ObjectStorage.Bank)).Objects).Item.Quantity);
    }

    [Fact]
    public async Task A_craft_of_many_takes_the_bag_s_then_the_bank_s_then_the_haven_bag_s()
    {
        await using var him = await Crafter.OpenAsync(8_810_200_102, 8_810_200_102);
        var (skill, recipe) = Recipe();
        foreach (var i in recipe.Ingredients)
        {
            him.Give(i.ItemId, i.Quantity);
            await him.BankAsync(i.ItemId, 2 * i.Quantity);
            him.Chest(i.ItemId, 3 * i.Quantity);
        }
        Open(him, skill);
        await him.SwitchAsync(Both);

        var made = await him.CraftAsync(recipe.ResultId, 4);

        Assert.Equal(CraftResult.Success, made.Result);
        Assert.Equal(4, him.Holds(recipe.ResultId).Bag);
        Assert.All(recipe.Ingredients, i => Assert.Equal((0, 0, 2 * i.Quantity), him.Holds(i.ItemId)));
        // And the window is told what is left, where it is.
        var after = (await him.Pipe.Until<InventoryContentEvent>()).Objects.Select(o => o.Item).ToList();
        Assert.All(recipe.Ingredients, i => Assert.Equal(
            [new(2 * i.Quantity, ObjectStorage.HavenBag)], Assert.Single(after, x => x.Gid == i.ItemId).StorageQuantities));

        // Asked for more than there is, it makes what there is.
        await him.CraftAsync(recipe.ResultId, 50);
        Assert.Equal(6, him.Holds(recipe.ResultId).Bag);
        Assert.All(recipe.Ingredients, i => Assert.Equal((0, 0, 0), him.Holds(i.ItemId)));
    }

    [Theory]
    [InlineData(false, false)]   // the switches off: what the storages hold is not his to use here
    [InlineData(true, true)]     // on, and one ingredient nowhere
    public async Task Short_of_an_ingredient_nothing_is_made_nor_spent(bool on, bool missing)
    {
        await using var him = await Crafter.OpenAsync(8_810_200_103, 8_810_200_103);
        var (skill, recipe) = Recipe();
        foreach (var i in recipe.Ingredients.Skip(missing ? 1 : 0)) await him.BankAsync(i.ItemId, 2 * i.Quantity);
        Open(him, skill);
        await him.SwitchAsync(on ? Both : []);

        Assert.Equal(CraftResult.Impossible, (await him.CraftAsync(recipe.ResultId, 1)).Result);

        Assert.Equal((0, 0, 0), him.Holds(recipe.ResultId));
        Assert.All(recipe.Ingredients.Skip(missing ? 1 : 0), i => Assert.Equal((0, 2 * i.Quantity, 0), him.Holds(i.ItemId)));
    }

    /// <summary>
    /// Two characters of an account over the same bank, at the same time: what is made and what is left
    /// add up to what there was, whoever is faster.
    /// </summary>
    [Fact]
    public async Task Two_characters_of_an_account_share_the_bank_and_nothing_is_made_twice()
    {
        const int Crafts = 12;
        await using var one = await Crafter.OpenAsync(8_810_200_104, 8_810_200_104);
        await using var two = await Crafter.OpenAsync(8_810_200_104, 8_810_200_105);
        var (skill, recipe) = Recipe();
        foreach (var i in recipe.Ingredients) await one.BankAsync(i.ItemId, Crafts * i.Quantity);
        Open(one, skill);
        Open(two, skill);
        await one.SwitchAsync(ObjectStorage.Bank);
        await two.SwitchAsync(ObjectStorage.Bank);

        await Task.WhenAll(new[] { one, two }.Select(c => Task.Run(async () =>
        {
            for (int n = 0; n < Crafts; n++) await c.CraftAsync(recipe.ResultId, 1);
        })));

        int made = one.Holds(recipe.ResultId).Bag + two.Holds(recipe.ResultId).Bag;
        Assert.InRange(made, 1, Crafts);
        Assert.All(recipe.Ingredients, i => Assert.Equal((Crafts - made) * i.Quantity,
            one.Holds(i.ItemId).Bag + two.Holds(i.ItemId).Bag + one.Holds(i.ItemId).Bank));
    }

    /// <summary>A rune the bank alone holds goes onto the item on the magus table, and one leaves the bank.</summary>
    [Fact]
    public async Task A_rune_of_the_bank_goes_onto_the_item()
    {
        await using var him = await Crafter.OpenAsync(8_810_200_106, 8_810_200_106);
        using var actor = SessionContext.Push(him.Session);
        var boots = Equipment.Create(him.Session, 8229, 1, [])!;
        await him.BankAsync(Forgemagic.SignatureRune, 3);
        him.Session.State.Workshop = new() { Magus = true, Item = boots.Uid };
        var rune = Assert.Single((await him.SwitchAsync(Both)).Objects, o => o.Item.Gid == Forgemagic.SignatureRune).Item;

        await him.Pipe.DispatchAsync(new ExchangeSmithMagicRuneRequest(rune.Uid), him.Entry, -731);

        Assert.Equal(CraftResult.Success, (await him.Pipe.Until<ExchangeCraftResultEvent>()).Result);
        Assert.Equal((0, 2, 0), him.Holds(Forgemagic.SignatureRune));
        var left = Assert.Single((await him.Pipe.Until<InventoryContentEvent>()).Objects, o => o.Item.Gid == Forgemagic.SignatureRune);
        Assert.Equal([new(2, ObjectStorage.Bank)], left.Item.StorageQuantities);
    }

    /// <summary>At a commission's table the storages stay out of it: what is on it is somebody else's business too.</summary>
    [Fact]
    public async Task A_commission_works_with_the_bag_alone()
    {
        await using var him = await Crafter.OpenAsync(8_810_200_107, 8_810_200_107);
        await him.BankAsync(Forgemagic.SignatureRune, 3);
        him.Session.State.Workshop = new() { Magus = true, Commission = new Commission { CustomerId = 1, CrafterId = him.Id } };

        Assert.Empty((await him.SwitchAsync(Both)).Objects);
    }
}
