using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Social;

namespace Jondo.Wakfu.Server.Companions;

/// <summary>The heroes: other characters of the same account that go along with the one it plays.</summary>
public sealed class HeroHandler(IWakfuCharacters characters, ItemHandler items, PartyHandler parties, WorldEntry world, Action<string> log)
{
    public Challengers? Challengers { get; set; }

    /// <summary>A player has a hero with it from now on.</summary>
    public Func<WakfuConnection, Task> Joined { get; set; } = _ => Task.CompletedTask;

    /// <summary>Whether somebody lies dead: nobody can be added then.</summary>
    public Func<WakfuConnection, bool> IsDead { get; set; } = _ => false;

    /// <summary>What the others see of the guild of a character.</summary>
    public Func<long, GuildMark> GuildOf { get; set; } = _ => GuildMark.None;

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["HeroFollowRequest"] = (client, body) => FollowAsync(client, body.Long());

    private async Task FollowAsync(WakfuConnection client, long id)
    {
        if (client.Character is not { } character)
            return;
        int error = characters.Of(character.AccountId).FirstOrDefault(each => each.Id == id && id != character.Id) is not { } hero ? FollowerAnswer.Unknown
            : items.IsBusy(client) ? FollowerAnswer.LeaderInFight : IsDead(client) ? FollowerAnswer.Dead : FollowerAnswer.Ok;
        if (error == FollowerAnswer.Ok)
        {
            hero = characters.Of(character.AccountId).First(each => each.Id == id);
            client.HeroQuests.TryRemove(id, out _);
            error = await JoinAsync(client, character, hero);
            log($"character {character.Id} is with its hero {hero.Id} now: {error}");
        }

        await client.SendAsync(new FollowerAnswer(error));
        if (error == FollowerAnswer.Ok)
            await Joined(client);
    }

    /// <summary>
    /// A hero that a player had in the fight it comes back to is with it again. A new client knows nothing of it, and without it has no
    /// spell to show in its turns: it has to be told before it is told of the fight.
    /// </summary>
    public async Task ComeBackAsync(WakfuConnection client, long id)
    {
        if (client.Character is not { } character || parties.FollowersOf(client).Contains(id)
            || characters.Of(character.AccountId).FirstOrDefault(each => each.Id == id && id != character.Id) is not { } hero)
            return;
        int error = await JoinAsync(client, character, hero);
        log($"character {character.Id} has its hero {id} back: {error}");
    }

    /// <summary>
    /// A hero is in the party first and known by the client afterwards. The client gives the first three of a player their places,
    /// for good, when the party hears of them, and puts the characters of the bags and of the builds in order of place when it hears
    /// all about a new one: told the other way round, the new one had no place yet and they stood in the order of a hash of their ids.
    /// The party told again takes the health and the level of the hero that is known now.
    /// </summary>
    private async Task<int> JoinAsync(WakfuConnection client, WakfuCharacter character, WakfuCharacter hero)
    {
        int error = await parties.FollowAsync(client, hero.Id, SheetOf(hero with { Place = character.Place }));
        if (error == FollowerAnswer.Ok)
        {
            await world.ShowHeroAsync(client, hero);
            await parties.TellAsync(client);
        }

        return error;
    }

    /// <summary>What a party sees of a hero.</summary>
    public byte[] SheetOf(WakfuCharacter hero)
    {
        var builds = items.BuildsOf(hero, items.Of(hero));
        int health = Challengers?.HealthOf(hero, builds) ?? 1;
        int level = Experience.LevelAt(hero.Experience);
        return new PartyMember(hero.AccountId, hero.Id, hero.Name, (short)hero.Breed)
        {
            IsHero = true, Sex = hero.Sex, Level = level, EffectiveLevel = builds.Current.LevelAt(level),
            World = hero.Place.World, X = hero.Place.X, Y = hero.Place.Y, Altitude = hero.Place.Altitude, Health = health, MostHealth = health,
        }.Pack();
    }

    /// <summary>The heroes that are with a player, where it is, in the order in which it took them.</summary>
    public IReadOnlyList<WakfuCharacter> With(WakfuConnection client)
    {
        List<long> following = [.. parties.FollowersOf(client)];
        return client.Character is not { } character || following.Count == 0 ? []
            : [.. characters.Of(character.AccountId).Where(each => following.Contains(each.Id)).OrderBy(each => following.IndexOf(each.Id)).Select(each => each with { Place = character.Place })];
    }

    /// <summary>Those who go to fight beside a player.</summary>
    public IReadOnlyList<Challenger> FightersOf(WakfuConnection client)
    {
        if (Challengers is not { } challengers)
            return [];
        return [.. With(client).Select(hero =>
        {
            var bag = items.Of(hero);
            var builds = items.BuildsOf(hero, bag);
            return challengers.Of(hero, client, builds) with
            {
                Hero = hero, HeroItems = bag is null ? null : bag.Count, Look = world.LookOf(hero, builds) with { Guild = GuildOf(hero.Id), IsHero = true },
            };
        })];
    }

    /// <summary>
    /// Out of a fight they are whole, as whoever leads them. Its client leaves each as the fight left it, at nothing if it fell, until it is told:
    /// a defeat, that teaches nothing, said it of none.
    /// </summary>
    public async Task HealAsync(WakfuConnection client)
    {
        foreach (WakfuCharacter hero in With(client))
            if (Challengers?.HealthOf(hero, items.BuildsOf(hero, items.Of(hero))) is { } health)
                await client.SendAsync(new HealthNow(hero.Id, health, health));
    }

    /// <summary>A hero has gone up: its client, and those of its party, see it as it is now.</summary>
    public async Task RiseAsync(WakfuConnection client, WakfuCharacter hero)
    {
        if (Challengers?.HealthOf(hero, items.BuildsOf(hero, items.Of(hero))) is { } health)
            await client.SendAsync(new HealthNow(hero.Id, health, health));
        await parties.ChangeAsync(client, hero.Id, hero.Id, SheetOf(hero with { Place = client.Character?.Place ?? hero.Place }));
    }

    /// <summary>A hero learns from a fight.</summary>
    /// <returns>What it knew before.</returns>
    public long Earn(WakfuConnection client, long id, long earned)
    {
        if (client.Character is not { } character || characters.Of(character.AccountId).FirstOrDefault(each => each.Id == id) is not { } hero)
            return 0;
        if (earned <= 0 || characters.Earn(id, earned) is not { } knows)
            return hero.Experience;
        client.Change(was => was.Id == id && was.Experience < knows ? was with { Experience = knows } : null);       // its player has just begun to lead it
        return knows - earned;
    }
}
