using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Quests;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Tests;

/// <summary>What is only there on the days of a feast.</summary>
public sealed class FeastTests
{
    /// <summary>The fog of the Abomination turns every blow away, and nothing but the flare the player is lent for that fight takes it off.</summary>
    [Fact]
    public void The_fight_of_the_Abomination_lends_what_takes_its_fog_away()
    {
        const int abomination = 2880, attack = 488, fog = 2490;
        if (MapTests.Client is not { } folder)
            return;
        Deed fight = NpcContent.Load(new WakfuSettings().ContentFolder).Npcs.Single(each => each.Kind == abomination).Acts[attack];
        Assert.Contains((short)fog, Monster.All(folder)[abomination].States);
        var book = new SpellBook(folder);
        Spell lent = book.Spell(Assert.Single(fight.Lends))!;
        Assert.Contains(lent.Effects.Select(book.Effect).OfType<SpellEffect>(), effect => effect.Action == EffectAction.TakeState && (int)effect.Values[0].Base == fog);
    }

    /// <summary>The monsters of the spring feast come to Astrub when it begins, with whoever is there looking on, and go when it ends; and its first quest comes by itself.</summary>
    /// <summary>Another story had that goal as only a reply, and Donalangelo made the weapon and gave back what it is made of.</summary>
    [Fact]
    public void Donalangelo_keeps_the_powder_and_the_tube() =>
        Assert.Equal([18020, 18021], QuestContent.Load(new WakfuSettings().ContentFolder).Goals[3303].Items.Keys.Order());

    /// <summary>The slabs of the Märine Pälace go in the order of Sister Kate's scribbles, which the client has as a picture: a fish bone, a ring, a shovel, a shell, a castle and a star.</summary>
    [Fact]
    public void The_slabs_of_the_palace_open_the_way_in_the_order_of_the_scribbles()
    {
        const int palace = 1075, wayDown = 26689;
        long[] order = [26654, 26653, 26657, 26652, 26656, 26655];
        NpcContent content = NpcContent.Load(new WakfuSettings().ContentFolder);
        long trodden = 0;
        bool Holds(string when) => Criterion.Holds(when, (_, given) => trodden);
        bool IsOpen() => Holds(content.Reveals.Single(each => each.Element == wayDown).When);
        void Tread(long slab) => trodden = content.Snares.FirstOrDefault(each => each.World == palace && each.Zone == slab && Holds(each.When))?.Deed.Notes.Values.Single() ?? trodden;

        Assert.Equal(order.Order(), content.Snares.Where(each => each.World == palace && each.Zone != 0).Select(each => each.Zone).Distinct().Order());
        foreach (long slab in order)
        {
            Assert.False(IsOpen());
            Tread(slab);
            Tread(slab);                                                 // staying on one does no harm
        }

        Assert.True(IsOpen());
        foreach (long wrong in order.Skip(3))
        {
            trodden = 0;
            Tread(order[0]);
            Tread(order[1]);
            Tread(wrong);
            Assert.Equal(0, trodden);
        }
    }

    [Fact]
    public async Task The_spring_feast_comes_and_goes_with_its_days()
    {
        if (MapTests.Client is not { } folder)
            return;
        const int firstQuest = 1710, gobball = 2869, cult = 2876;
        using var store = new CharacterStore();
        var clock = new HandClock();
        await using var server = new WakfuServer(new WakfuSettings { Port = 0 }, new FakeAccounts(), store.Storage, _ => { }, clock);
        server.UseClient(folder);
        server.Start();
        MonsterGroups monsters = server.Parts.Population.Monsters!;
        MonsterArea[] areas = [.. MonsterArea.Load(new WakfuSettings().ContentFolder).Where(area => area.During.Length > 0 && area.Monsters.Any(kind => kind is gobball or cult))];
        Assert.Contains(areas, area => area.Monsters.Contains(gobball));
        Assert.Contains(areas, area => area.Monsters.Contains(cult));
        Place here = new WorldMaps(folder).Nearest(areas[0].World, areas[0].X, areas[0].Y, areas[0].Radius)!.Value;
        int There() => monsters.With(here, fighting: true).Count(group => group.Area.During.Length > 0);

        On(2, 1);
        const string login = "meridian", name = "Norwen";
        long id = store.Add(new WakfuCharacter(0, login.Length, name, 8, [], here) { IsNew = false, Experience = Experience.Of(20) })!.Id;
        using (FakeClient client = await EnterAsync())
        {
            await monsters.TurnFeastsAsync();
            Assert.Equal(0, There());
            Assert.False(Player().Quests!.Started.ContainsKey(firstQuest));

            On(2, 20);
            int heard = client.Heard.Count;
            await monsters.TurnFeastsAsync();
            Assert.Equal(areas.Sum(area => area.Groups), There());
            await client.SayAsync("PlayedTimeRequest", 3, []);
            await client.WaitForAsync("PlayedTime");
            Assert.Contains(client.Heard.Skip(heard), each => each.Name == "ActorSpawn");
            await monsters.TurnFeastsAsync();                            // they come once
            Assert.Equal(areas.Sum(area => area.Groups), There());
        }

        for (int tries = 0; tries < 100 && server.Parts.Population.Everybody().Any(); tries++)
            await Task.Delay(50);
        using (await EnterAsync())
        {
            for (int tries = 0; tries < 100 && !Player().Quests!.Started.ContainsKey(firstQuest); tries++)
                await Task.Delay(50);
            Assert.True(Player().Quests!.Started.ContainsKey(firstQuest));
            On(3, 12);
            await monsters.TurnFeastsAsync();
            Assert.Equal(0, There());
        }

        void On(int month, int day)
        {
            DateTime now = DateTime.UtcNow, at = new(now.Year, month, day, 12, 0, 0);
            clock.Ahead = (at < now ? at.AddYears(1) : at) - now;
        }

        WakfuConnection Player() => server.Parts.Population.Everybody().Single(each => each.Character?.Id == id);

        async Task<FakeClient> EnterAsync()
        {
            (FakeClient client, _) = await FakeClient.ArriveAsync(server.Port, login);
            await client.SayAsync("CharacterSelectionRequest", 2, new WireWriter().Long(id).LongText(name).ToArray());
            await client.WaitForAsync("EnterWorld");
            await client.SayAsync("PlayerLanguage", 3, "en"u8.ToArray());
            await client.WaitForAsync("ActorSpawnPhase");
            for (int tries = 0; tries < 100 && server.Parts.Population.Everybody().All(each => each.Character?.Id != id); tries++)
                await Task.Delay(50);
            return client;
        }
    }
}
