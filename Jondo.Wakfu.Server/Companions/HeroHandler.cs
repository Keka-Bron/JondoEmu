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

    /// <summary>Tells of what is learned.</summary>
    public Learning Learning { get; set; } = new();

    public void AddTo(Dictionary<string, WakfuHandler> handlers) =>
        handlers["HeroFollowRequest"] = (client, body) => FollowAsync(client, body.Long());

    private async Task FollowAsync(WakfuConnection client, long id)
    {
        if (client.Character is not { } character)
            return;
        int error = characters.Of(character.AccountId).FirstOrDefault(each => each.Id == id && id != character.Id) is not { } hero ? FollowerAnswer.Unknown
            : items.IsBusy(client) ? FollowerAnswer.LeaderInFight : FollowerAnswer.Ok;
        if (error == FollowerAnswer.Ok)
        {
            hero = characters.Of(character.AccountId).First(each => each.Id == id);
            await world.ShowHeroAsync(client, hero);
            error = await parties.FollowAsync(client, hero.Id, SheetOf(hero with { Place = character.Place }));
            log($"character {character.Id} is with its hero {hero.Id} now: {error}");
        }

        await client.SendAsync(new FollowerAnswer(error));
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

    /// <summary>The heroes that are with a player, where it is.</summary>
    public IReadOnlyList<WakfuCharacter> With(WakfuConnection client)
    {
        IReadOnlyList<long> following = parties.FollowersOf(client);
        return client.Character is not { } character || following.Count == 0 ? []
            : [.. characters.Of(character.AccountId).Where(each => following.Contains(each.Id)).Select(each => each with { Place = character.Place })];
    }

    /// <summary>Those who go to fight beside a player.</summary>
    public IReadOnlyList<Challenger> FightersOf(WakfuConnection client)
    {
        if (Challengers is not { } challengers)
            return [];
        return [.. With(client).Select(hero =>
        {
            var bag = items.Of(hero);
            return challengers.Of(hero, client, items.BuildsOf(hero, bag)) with
            {
                Hero = hero, HeroItems = bag is null ? null : bag.Count,
            };
        })];
    }

    /// <summary>A hero learns from a fight.</summary>
    /// <returns>What it knew before.</returns>
    public async Task<long> EarnAsync(WakfuConnection client, long id, long earned)
    {
        if (client.Character is not { } character || characters.Of(character.AccountId).FirstOrDefault(each => each.Id == id) is not { } hero)
            return 0;
        if (earned > 0)
        {
            WakfuCharacter wiser = hero with { Experience = hero.Experience + earned };
            characters.Save(wiser);
            await Learning.TellAsync(client, wiser, earned);
        }

        return hero.Experience;
    }
}
