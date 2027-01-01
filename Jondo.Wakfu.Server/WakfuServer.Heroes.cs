using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Homes;
using Jondo.Wakfu.Server.Ladders;
using Jondo.Wakfu.Server.Pets;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>A player plays one of its heroes from now on, and the one it was playing goes along as a hero.</summary>
public sealed partial class WakfuServer
{
    private Func<WakfuConnection, long, Task> _lead = (_, _) => Task.CompletedTask;

    /// <summary>The chests that the last runs of an account have given it, for each of its characters that is here; the rest wait for theirs.</summary>
    private async Task ChestsAsync(WakfuConnection client, Prizes.PrizeHandler prizes, DateTimeOffset now)
    {
        if (client is not { IsSimulated: false, Character: { } own })
            return;
        HashSet<long> here = [own.Id, .. _heroes.With(client).Select(each => each.Id)];
        foreach (var (dungeon, gains, won) in _seasons.Open(own.AccountId))
        {
            _log($"account {own.AccountId} gets {string.Join(", ", won.Select(prize => $"{prize.Items[0].Quantity} of {prize.Items[0].Item} for {prize.CharacterId}"))} in dungeon {dungeon}");
            await prizes.DeliverAsync(client, won.Where(prize => here.Contains(prize.CharacterId)));
            if (gains.Where(gain => here.Contains(gain.CharacterId)).ToArray() is { Length: > 0 } seen)
                await _fights.TellAfterwardsAsync(client, new DungeonChestsWon(dungeon, seen));
        }

        DateOnly month = GameCalendar.Month(now);
        await client.SendAsync(new KnownDungeonChests(month, _seasons.PlacesOf(own.AccountId, month)));
    }

    /// <summary>
    /// Whoever comes into the game has with it those it had when it left. The client asks for nothing and keeps nothing of it: it has a party
    /// when it is told of one, as when a hero is taken along (cMn.addHeroToParty is only of its buttons).
    /// </summary>
    private async Task RejoinAsync(WakfuConnection client, IWakfuTraits traits, Companions.CompanionHandler companions)
    {
        if (client is not { IsSimulated: false, Greeted: false, Character: { } character })
            return;
        foreach (long member in traits.Starting(character.Id, Trait.With).OrderBy(each => each.Key, StringComparer.Ordinal).Select(each => each.Value).ToList())
            if (!await companions.ComeBackAsync(client, member))
                await _heroes.ComeBackAsync(client, member);
        await TellHowToLeadAsync(client);
    }

    /// <summary>The heroes that go with a player, in the order in which it took them.</summary>
    internal IReadOnlyList<WakfuCharacter> HeroesOf(WakfuConnection client) => _heroes.With(client);

    private static void Remember(WakfuConnection client, IReadOnlyList<long> with, IWakfuTraits traits)
    {
        if (client is not { IsSimulated: false, Character: { } character })
            return;
        foreach (string old in traits.Starting(character.Id, Trait.With).Keys)
            traits.Forget(character.Id, old);
        for (int place = 0; place < with.Count; place++)
            traits.Set(character.Id, $"{Trait.With}{place}", with[place]);
    }

    private void AddHeroes(IWakfuCharacters characters, PetHandler pets, LadderHandler ladders)
    {
        _lead = async (client, id) =>
        {
            if (client.Changes)
                client.AsksAgain = true;
            else if (client.Character is { } last)
            {
                WakfuCharacter? hero = _heroes.With(client).FirstOrDefault(each => each.Id == id);
                int error = hero is null ? HeroLeadAnswer.AlreadyLeads : ErrorOf(client, last);     // what the client says too of one that is not with it
                if (error == HeroLeadAnswer.Ok)
                    await LeadAsync(client, hero!, characters, pets);
                await client.SendAsync(new HeroLeadAnswer(error, id));
            }
        };
        _handlers["HeroLeadRequest"] = (client, body) => _lead(client, body.Long());

        // The client asks for it as soon as it has the new one on screen, and never else.
        WakfuHandler challenge = _handlers["ChallengeRequest"];
        _handlers["ChallengeRequest"] = async (client, body) =>
        {
            await challenge(client, body);
            if (client.Changes)
                await LedAsync(client, pets, ladders);
        };
    }

    /// <summary>
    /// <c>.hero NAME</c>, or <c>.hero</c> and the place it has at the top, leads a hero from the chat. The client changes to three characters
    /// only, by clicking them in the window of the party or with its keys: the first three that it hears of have a place (bzG.jHp, jHq and jHr)
    /// and a click on any other does nothing (cOY.onPlayerClick). The server may let more than three go along.
    /// </summary>
    /// <returns>Whether what was written is this command.</returns>
    private async Task<bool> HeroCommandAsync(WakfuConnection client, string said)
    {
        string[] words = said.Trim().Split(' ', 2, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0 || !words[0].Equals(".hero", StringComparison.OrdinalIgnoreCase) || client.Character is null)
            return false;
        IReadOnlyList<WakfuCharacter> with = _heroes.With(client);
        if (words.Length == 2 && Pick(AtTheTop(with), words[1]) is { } hero)
        {
            await _lead(client, hero.Id);
            // Its own buttons note the new one as the leader before they ask (SwitchHeroCommand.ix), and until then it does not hear of the
            // guild of another, which its screen waits for (bmW.a, dcS): led from the chat it stayed dark. It notes it when it is on screen.
            client.AsksAgain |= client.Changes;
        }
        else
            await StaffCommands.SayAsync(client, with.Count == 0 ? Texts.NoHeroes(client.Language)
                : Texts.HeroUsage(client.Language, Places(with)));
        return true;
    }

    /// <summary>
    /// The heroes as the client has them at the top of the screen, whatever order it is told them in: after the one that leads, those with the
    /// highest number, which are the newest characters, go first (bzH.compareTo).
    /// </summary>
    internal static IReadOnlyList<WakfuCharacter> AtTheTop(IEnumerable<WakfuCharacter> heroes) => [.. heroes.OrderByDescending(each => each.Id)];

    /// <summary>The place of the first of them; the one that leads has the first.</summary>
    private const int FirstPlace = 2;

    private static string Places(IEnumerable<WakfuCharacter> heroes) => string.Join(", ", AtTheTop(heroes).Select((each, at) => $"{at + FirstPlace} {each.Name}"));

    /// <summary>The one that is meant by its name, the beginning of it if it is of no other, or its place.</summary>
    internal static WakfuCharacter? Pick(IReadOnlyList<WakfuCharacter> heroes, string said)
    {
        if (heroes.FirstOrDefault(each => each.Name.Equals(said, StringComparison.OrdinalIgnoreCase)) is { } named)
            return named;
        if (int.TryParse(said, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out int place))
            return heroes.ElementAtOrDefault(place - FirstPlace);
        WakfuCharacter[] alike = [.. heroes.Where(each => each.Name.StartsWith(said, StringComparison.OrdinalIgnoreCase))];
        return alike.Length == 1 ? alike[0] : null;
    }

    /// <summary>How many characters its client lets a player lead with a click.</summary>
    private const int WithAClick = 3;

    /// <summary>Tells whoever takes more heroes along than its client can change to how to lead the others.</summary>
    private Task TellHowToLeadAsync(WakfuConnection client) => _heroes.With(client) is { Count: >= WithAClick } with
        ? StaffCommands.SayAsync(client, Texts.HeroUsage(client.Language, Places(with))) : Task.CompletedTask;

    /// <summary>Why a player cannot change now of character, by the numbers of <see cref="HeroLeadAnswer"/>.</summary>
    private int ErrorOf(WakfuConnection client, WakfuCharacter last) =>
        _fights.IsFighting(client) || _fights.IsWatching(client) ? HeroLeadAnswer.InFight
        : _deaths.IsDead(client) ? HeroLeadAnswer.Dead
        : last.Place.World == HavenBag.World ? HeroLeadAnswer.InHavenBag
        : client.Run is not null || last.Place.Copy != 0 || HavenWorld.GuildOf(last.Place.World) is not null ? HeroLeadAnswer.WrongPlace : HeroLeadAnswer.Ok;

    /// <summary>Ends whatever the last one was doing, and puts the hero in its place.</summary>
    private async Task LeadAsync(WakfuConnection client, WakfuCharacter hero, IWakfuCharacters characters, PetHandler pets)
    {
        await _looks.StopEmoteAsync(client);
        await _crafts.LeaveAsync(client);
        await _machines.StandAsync(client);
        await _exchanges.LeaveAsync(client);
        await pets.GetOffAsync(client);
        await _states.ShedAsync(client, [.. client.States.Keys]);
        await _guilds.LeaveAsync(client);
        await _friends.LeaveAsync(client);
        _guildChests.Close(client);
        _fights.ForgetQuestions(client);
        _quests.Forget(client);
        _residents.Forget(client);
        IReadOnlyList<WorldElement> secrets = _scenery.SecretsOf(client);
        if (secrets.Count > 0)
            await client.SendAsync(new ElementsGone([.. secrets.Select(each => each.Id)]));

        WakfuCharacter last = client.Character!;
        characters.Keep(last);
        // It may have been paid for a fight since it was picked.
        hero = (characters.Find(hero.Id) ?? hero) with { Place = last.Place, Direction = last.Direction, IsNew = false };
        characters.Keep(hero);
        client.Changes = true;
        await _population.ChangeAsync(client, _world.Becoming(client, hero, _guilds.Of(hero.Id)?.Mark ?? GuildMark.None));
        await _manners.ArriveAsync(client);
        await _states.ArriveAsync(client);
        await _states.RelicsAgainAsync(client);
        await _guilds.GiveAsync(client);                 // the screen of its client stays dark until it hears of it
        await _parties.ChangeAsync(client, hero.Id, last.Id, _heroes.SheetOf(last));
        _log($"character {hero.Id} leads instead of {last.Id}");
    }

    /// <summary>The client of a player has the new one on screen: whatever is told of the one on screen is told now.</summary>
    private async Task LedAsync(WakfuConnection client, PetHandler pets, LadderHandler ladders)
    {
        client.Changes = false;
        if (client.AsksAgain)
        {
            client.AsksAgain = false;                    // it has noted the other one as its leader: this puts it right
            await client.SendAsync(new HeroLeadAnswer(HeroLeadAnswer.AlreadyLeads, client.Character!.Id));
            await _guilds.GiveAsync(client);
        }

        await _companions.ArriveAsync(client);
        await ladders.ArriveAsync(client);
        await _scenery.RevealAsync(client, _scenery.SecretsOf(client));
        await _scenery.RefreshAsync(client);
        await _guilds.ShowMemberAsync(client);
        await _friends.ShowAsync(client);
        await _residents.WelcomeAsync(client);
        await _quests.ArrivedAsync(client);
        await _ecosystems.LookAsync(client);
        await pets.ArriveAsync(client);
        await pets.RideAgainAsync(client);
    }
}
