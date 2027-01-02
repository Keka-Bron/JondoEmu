using System.Text.RegularExpressions;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Crafts;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>The doors inside the dungeons that only open for a thing: that they are the client's, that they shut the way to the boss, and that nobody is left before one that cannot be opened.</summary>
public sealed class KeyedDoorsTests : IAsyncLifetime
{
    private const int Handyman = 81, Powder = 27093, Astrub = 527;
    private readonly CharacterStore _store = new();
    private WakfuServer _server = null!;

    public Task InitializeAsync()
    {
        _server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), _store.Storage, _ => { }, new HandClock());
        if (MapTests.Client is { } client)
            _server.UseClient(client);
        _server.Start();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        await _server.DisposeAsync();
        _store.Dispose();
    }

    private static IReadOnlyCollection<KeyedDoor> All => [.. KeyedDoor.Load(new WakfuSettings().ContentFolder).Values];

    [Fact]
    public void They_are_those_of_the_client_and_shut_the_way_to_the_boss()
    {
        if (MapTests.Client is not { } folder)
            return;
        var elements = new WorldElements(folder);
        var looks = new ElementLooks(folder);
        var does = Activable.All(folder);
        var dungeons = new Dungeons(folder, new WorldMaps(folder), Monster.All(folder), new WakfuSettings().ContentFolder);
        using var scripts = System.IO.Compression.ZipFile.OpenRead(Path.Combine(folder, "contents", "scripts", "scripts.jar"));
        Assert.Equal(16, All.Count);
        List<string> wrong = [];
        foreach (KeyedDoor door in All)
        {
            void Say(bool right, string what) { if (!right) wrong.Add($"world {door.World}: {what}"); }
            var things = elements.Of(door.World);
            Say(door.Locks.Concat(door.Doors).All(things.ContainsKey), "something that is not in the map");
            Say(door.Locks.Select(each => does[int.Parse(things[each].Parameter)].Actions[0].Item).Distinct().Count() == 1, "its locks ask for different things");
            Say(door.After is not { } after || door.Locks.All(each => looks.HasItsOwn(things[each], after)), "the client has no drawing of it open");
            using var reader = new StreamReader(scripts.GetEntry($"scenario/{door.Scene}.lua")!.Open());
            string scene = reader.ReadToEnd();
            foreach (var (moment, given) in new[] { (door.Shown, door.ShownTells.Count), (door.Entered, 0), (door.Opened, door.OpenedTells.Count) }.Where(each => each.Item1 != 0))
                Say(Regex.Match(scene, $@"function event_{door.Scene}_{moment}\(([^)]*)\)") is { Success: true } found && found.Groups[1].Value.Split(',', StringSplitOptions.RemoveEmptyEntries).Length == given, $"moment {moment}");
            DungeonPlan plan = dungeons.PlanOf(door.World)!;
            Say(plan is { Last: 1, Rooms.Count: 2 } && Assert.Single(plan.Gates, gate => gate.From != gate.To && gate.To >= 0) is var way && way.Elements.Select(each => each.Id).Order().SequenceEqual(door.Doors.Order()),
                "the boss is not behind it");
        }

        Assert.True(wrong.Count == 0, string.Join(Environment.NewLine, wrong));
    }

    /// <summary>Each thing is made by a Handyman, on the bench of Astrub, of what somebody leaves who can be met here; and the craft can be learnt up to that level in the same way.</summary>
    [Fact]
    public void Each_can_be_opened_with_what_can_be_had_here()
    {
        if (MapTests.Client is not { } folder)
            return;
        string content = new WakfuSettings().ContentFolder;
        var (maps, kinds, elements, items) = (new WorldMaps(folder), Monster.All(folder), new WorldElements(folder), new ItemBook(folder).Items);
        var dungeons = new Dungeons(folder, maps, kinds, content);
        var territories = new Territories(folder, maps, kinds, dungeons);
        HashSet<int> met = [.. dungeons.All.SelectMany(each => dungeons.AreasOf(each.World)).Concat(territories.Kept.Select(each => each.Land.World).Distinct().SelectMany(territories.AreasOf))
            .Concat(MonsterArea.Load(content)).SelectMany(area => area.Monsters)];
        HashSet<int> had = [.. _server.Crafts.FoundWith(met.Select(each => kinds[each]))];
        Assert.Contains(had, each => items.TryGetValue(each, out Item? item) && item is { Level: <= 36, BreaksInto: Powder, Worth: > 1 });
        had.Add(Powder);
        CraftTable bench = CraftTable.All(folder).Values.Single(table => table.Craft == Handyman && elements.Of(Astrub).Values.Any(each => each.Kind == ElementKind.CraftTable && each.Parameter == $"{table.Id}"));
        Recipe[] made = [.. Recipe.All(folder).Values.Where(recipe => recipe.Craft == Handyman && bench.Recipes.Contains(recipe.Id) && recipe.Ingredients.All(each => had.Contains(each.Item)))];
        int learnt = 1;
        while (made.Where(recipe => recipe.Level <= learnt && CraftExperience.Gain(learnt, recipe.Level, 1) > 0).Any())
            learnt++;
        List<string> shut = [];
        foreach (KeyedDoor door in All)
        {
            int asks = Activable.All(folder)[int.Parse(elements.Of(door.World)[door.Locks[0]].Parameter)].Actions[0].Item;
            if (!made.Any(recipe => recipe.Level <= learnt && recipe.Products.Any(each => each.Item == asks)))
                shut.Add($"world {door.World}: nobody can have item {asks} (the craft can be learnt up to {learnt})");
        }

        Assert.True(shut.Count == 0, string.Join(Environment.NewLine, shut));
    }

    /// <summary>The Tormentor Pit, whose door is drawn by the map: it is used from the antechamber, it stands open then, and who comes later is shown so.</summary>
    [Fact]
    public async Task One_that_the_map_draws_opens_and_stays_open()
    {
        if (MapTests.Client is not { } folder)
            return;
        const long pit = 795, door = 33343;
        const int incantation = 29716;
        long id = _store.Add(new WakfuCharacter(0, FakeAccounts.Staff.Length, "Belnador", 8, [1, 2], new Place(546, -49, 18, -1)) { IsNew = false, Experience = Experience.Of(115) })!.Id;
        (FakeClient arrived, _) = await FakeClient.ArriveAsync(_server.Port, FakeAccounts.Staff);
        using FakeClient client = arrived;
        await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText("Belnador").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        await client.SayAsync("VicinityChatRequest", 3, new WireWriter().Text($".goto {pit} 0 -5").ToArray());
        await client.WaitForAsync("EnterWorld");
        await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
        WakfuConnection me = null!;
        MonsterGroups monsters = _server.Parts.Population.Monsters!;
        for (int left = 400; left > 0 && ((me = _server.Parts.Population.Everybody().SingleOrDefault()!)?.Character?.Place is not { World: pit, Copy: not 0 } place || monsters.OfBoss(place) is null); left--)
            await Task.Delay(25);
        MonsterGroup group = monsters.OfBoss(me.Character!.Place)!;
        KeyedDoors keyed = _server.Keyed;
        WorldElement thing = new WorldElements(folder).Of(pit)[door];
        int action = Activable.All(folder)[int.Parse(thing.Parameter)].Actions[0].Id;
        Assert.Equal("This door is shut. What opens it: Durable Feca Incantation.", keyed.Asks(me));
        Assert.False(_server.Parts.Fights.MayHunt(me, group));
        Assert.True(await keyed.UseAsync(me, thing, action));
        Assert.True(keyed.StateOf(me.Character.Place, thing) is { State: 1, Blocks: true, Usable: true });

        await _server.Items.GiveAsync(me, incantation, 1);
        Assert.True(await keyed.UseAsync(me, thing, action));
        Assert.Equal(0, me.Belongings!.Count(incantation));
        Assert.Null(keyed.Asks(me));
        Assert.True(_server.Parts.Fights.MayHunt(me, group));
        Assert.True(keyed.StateOf(me.Character.Place, thing) is { State: 0, Visible: true, Blocks: false, Usable: false });
        async Task<int> MomentAsync()
        {
            WireReader body = await client.WaitForAsync("SceneMoment");
            body.Bool();
            return body.Int();
        }

        Assert.Equal(21769, await MomentAsync());
        await keyed.ArriveAsync(me);
        Assert.Equal(21768, await MomentAsync());
    }
}
