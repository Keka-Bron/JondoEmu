using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>The government of a nation: who is in it, what is thought of it and how it gets on with the others.</summary>
public sealed partial class NationHandler
{
    private const int Allies = 1;

    /// <summary>Who has been asked to be what, and in which nation.</summary>
    private readonly ConcurrentDictionary<long, (int Nation, long Rank)> _asked = new();

    /// <summary>What the client says of each rank; none without its data.</summary>
    private IReadOnlyDictionary<long, NationRank> _ranks = new Dictionary<long, NationRank>();

    /// <summary>
    /// Somebody has fewer points now. Its client tells it by itself that it has lost its rank when they are not enough for it (bkz.a), so it
    /// has. That the government goes with whoever governs, as when its people put it out, is ours.
    /// </summary>
    private async Task FallAsync(WakfuCharacter character, int nation, int score)
    {
        long rank = RankOf(character);
        if (rank == 0 || !_ranks.TryGetValue(rank, out NationRank? needs) || score >= needs.Points)
            return;
        if (rank == Minister.Governor)
        {
            await EndGovernmentAsync(nation, character.Id, $"{score} points are not enough");
            return;
        }

        store.Appoint(nation, rank, null);
        log($"character {character.Id} is not of rank {rank} in nation {nation} any more: {score} points are not enough");
        await TellAsync(population.Everybody().Where(each => each.Character is { } other && other.Nation == nation && other.Id != character.Id), _ => new MinisterGone(character.Id, character.Name, rank));
        await TellAsync(nation, language => GovernmentOf(nation, language));
        await RankedAsync(character.Id);
    }

    /// <summary>Whether somebody has a rank in the government of its nation, or a higher one.</summary>
    private bool Holds(WakfuCharacter character, long rank) => store.Governor(character.Nation)?.CharacterId == character.Id
        || store.Ministers(character.Nation).Any(each => each.Value == character.Id && each.Key <= rank);

    /// <summary>What somebody is in the government of its nation; 0 for nothing.</summary>
    public long RankOf(WakfuCharacter character) => character.Nation == 0 ? 0 : store.Governor(character.Nation)?.CharacterId == character.Id ? Minister.Governor
        : store.Ministers(character.Nation).FirstOrDefault(each => each.Value == character.Id).Key;

    /// <summary>Somebody has another rank, and everybody around has to see it.</summary>
    private Task RankedAsync(long character) =>
        population.Everybody().FirstOrDefault(each => each.Character?.Id == character) is { } client ? Joined(client) : Task.CompletedTask;

    private GovernmentNow GovernmentOf(int nation, string language) => new(nation,
    [
        .. SheetOf(nation, language).Governor is { } governor ? [governor] : Array.Empty<Minister>(),
        .. store.Ministers(nation).Select(each => CitizenOf(each.Value, nation) is { } who ? new Minister(who, each.Key, nation, Speech: store.SpeechOf(nation, each.Key)) : null).OfType<Minister>(),
    ]);

    /// <summary>Shows a player how the nations are, with the government of its own.</summary>
    private async Task ShowAsync(WakfuConnection client)
    {
        if (_protectors.Count > 0)
            await client.SendAsync(NationsFor(client.Language));
        if (client.Character is { Nation: not 0 and var nation })
            await client.SendAsync(GovernmentOf(nation, client.Language));
    }

    /// <summary>
    /// Whoever governs has something to say to its citizens, or the chief of the guards or the general: the window of the client has a page for
    /// each of the three, and one request for them all.
    /// </summary>
    private async Task SpeakAsync(WakfuConnection client, string speech)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || speech.Length > LongestText)
            return;
        long rank = RankOf(character);
        if (rank == Minister.Governor)
            await GovernAsync(client, (which, governor) => store.Govern(which, governor with { Speech = speech }));
        else if (rank is Minister.Marshal or Minister.General)
        {
            store.Say(nation, rank, speech);
            await TellAsync(nation, language => GovernmentOf(nation, language));
        }
    }

    /// <summary>Whoever governs wants somebody in its government, who has to agree.</summary>
    private async Task NameAsync(WakfuConnection client, NameMinisterRequest asked)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || store.Governor(nation)?.CharacterId != character.Id
            || asked.Rank is <= Minister.Governor or > Minister.Last || !long.IsPow2(asked.Rank))
            return;
        WakfuConnection? chosen = population.Named(asked.Name);
        IReadOnlyDictionary<long, long> ministers = store.Ministers(nation);
        int problem = chosen?.Character is not { } who ? MinisterNamed.Unknown
            : who.Nation != nation ? MinisterNamed.Foreigner
            : who.Id == character.Id || ministers.Values.Contains(who.Id) ? MinisterNamed.HasRank
            : ministers.ContainsKey(asked.Rank) ? MinisterNamed.Occupied
            : store.Suspended(nation, who.Id, ElectionAt(nation)) ? MinisterNamed.Deposed
            : store.ScoresOf(who.Id).GetValueOrDefault(nation) < (_ranks.GetValueOrDefault(asked.Rank)?.Points ?? ToVote) ? MinisterNamed.NotEnough : MinisterNamed.None;
        if (problem != MinisterNamed.None)
        {
            await client.SendAsync(new MinisterNamed(asked.Name, asked.Rank, problem));
            return;
        }

        _asked[chosen!.Character!.Id] = (nation, asked.Rank);
        await chosen.SendAsync(new MinisterAsked(asked.Rank));
    }

    private async Task AnswerAsync(WakfuConnection client, long rank, bool yes)
    {
        if (client.Character is not { } character || !_asked.TryRemove(character.Id, out var asked) || asked != (character.Nation, rank))
            return;
        bool deposed = store.Suspended(asked.Nation, character.Id, ElectionAt(asked.Nation));
        if (!yes || deposed || store.Governor(asked.Nation) is null || store.Ministers(asked.Nation).ContainsKey(rank))
        {
            if (population.Everybody().FirstOrDefault(each => each.Character?.Id == store.Governor(asked.Nation)?.CharacterId) is { } governor)
                await governor.SendAsync(new MinisterNamed(character.Name, rank, !yes ? MinisterNamed.Refuses : deposed ? MinisterNamed.Deposed : MinisterNamed.Occupied));
            return;
        }

        store.Appoint(asked.Nation, rank, character.Id);
        log($"character {character.Id} is of rank {rank} in nation {asked.Nation}");
        await TellAsync(asked.Nation, new MinisterNamed(character.Name, rank));
        await TellAsync(asked.Nation, language => GovernmentOf(asked.Nation, language));
        await RankedAsync(character.Id);
    }

    /// <summary>Whoever governs puts somebody out of its government, or somebody leaves it.</summary>
    private async Task DismissAsync(WakfuConnection client, long rank)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || !store.Ministers(nation).TryGetValue(rank, out long minister)
            || (minister != character.Id && store.Governor(nation)?.CharacterId != character.Id))
            return;
        store.Appoint(nation, rank, null);
        await TellAsync(nation, new MinisterGone(minister, characters.Find(minister)?.Name ?? "", rank));
        await TellAsync(nation, language => GovernmentOf(nation, language));
        await RankedAsync(minister);
    }

    /// <summary>What an account did at the last election of a nation, and what it thinks of whoever governs it.</summary>
    public Ballot BallotOf(WakfuCharacter character) =>
        character.Nation == 0 ? default : store.BallotOf(character.Nation, ElectionAt(character.Nation), character.AccountId);

    /// <summary>Somebody says what it thinks of whoever governs. When too many are against, the government is over and all vote again.</summary>
    private async Task OpineAsync(WakfuConnection client, int opinion)
    {
        if (client is not { Character: { Nation: not 0 and var nation } character, Account: { } account } || client.IsSimulated
            || store.Governor(nation) is not { } governor || VotingNow(nation))
            return;
        IReadOnlyCollection<long> ministers = [.. store.Ministers(nation).Values];
        if (!store.Review(nation, account.Id, opinion, clock.GetUtcNow()))
        {
            await RankedAsync(character.Id);              // its own client only knows of its opinion by this
            await client.SendAsync(GovernmentOf(nation, client.Language));
            await TellAsync(nation, store.Survey(nation));
            return;
        }

        log($"character {governor.CharacterId} does not govern nation {nation} any more: those who voted do not want it");
        foreach (var invitation in _asked.Where(pair => pair.Value.Nation == nation))
            _asked.TryRemove(invitation.Key, out _);
        _begun[nation] = 0;
        await TellAsync(nation, new VoteBegins(ElectionAt(nation), _voting));
        await TellAsync(nation, language => GovernmentOf(nation, language));
        foreach (long member in ministers.Append(governor.CharacterId))
            await RankedAsync(member);
        if (population.Everybody().FirstOrDefault(each => each.Character?.Id == governor.CharacterId) is { } former)
            await former.SendAsync(new CitizenScore(governor.CharacterId, store.ScoresOf(governor.CharacterId)));
    }

    /// <summary>A nation breaks with another at once, but both have to want to be allies; none can be so with more than one.</summary>
    private async Task LinkAsync(WakfuConnection client, int other, int link)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || nation == other || !All.Contains(other) || !Holds(character, Minister.Deputy))
            return;
        bool allies = store.Links(nation, wanted: false).GetValueOrDefault(other, Enemies) == Allies, asked = store.Links(nation, wanted: true).ContainsKey(other);
        if (asked)
            store.Link(nation, other, wanted: true, null);           // it thinks better of it
        else if (link == Allies && !allies)
        {
            if (store.Links(nation, wanted: false).Values.Contains(Allies) || store.Links(nation, wanted: true).Count > 0)
            {
                await client.SendAsync(new NationRefuses(store.Links(nation, wanted: true).Count > 0 ? NationRefuses.HasAsked : NationRefuses.HasAlly, TimeSpan.Zero));
                return;
            }

            if (store.Links(other, wanted: true).GetValueOrDefault(nation) == Allies && !store.Links(other, wanted: false).Values.Contains(Allies))
            {
                store.Link(other, nation, wanted: true, null);
                store.Link(nation, other, wanted: false, Allies);
                store.Link(other, nation, wanted: false, Allies);
                log($"nations {nation} and {other} are allies");
            }
            else
                store.Link(nation, other, wanted: true, Allies);
        }
        else if (link == Enemies && allies)
        {
            store.Link(nation, other, wanted: false, null);
            store.Link(other, nation, wanted: false, null);
            log($"nations {nation} and {other} are allies no more");
        }

        await TellNationsAsync();
    }
}
