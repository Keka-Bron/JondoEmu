using System.Collections.Concurrent;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>The government of a nation: who is in it, what is thought of it and how it gets on with the others.</summary>
public sealed partial class NationHandler
{
    private const int Allies = 1;

    /// <summary>Who has been asked to be what, and in which nation.</summary>
    private readonly ConcurrentDictionary<long, (int Nation, long Rank)> _asked = new();

    /// <summary>Whether somebody has a rank in the government of its nation, or a higher one.</summary>
    private bool Holds(WakfuCharacter character, long rank) => store.Governor(character.Nation)?.CharacterId == character.Id
        || store.Ministers(character.Nation).Any(each => each.Value == character.Id && each.Key <= rank);

    /// <summary>What somebody is in the government of its nation; 0 for nothing.</summary>
    public long RankOf(WakfuCharacter character) => character.Nation == 0 ? 0 : store.Governor(character.Nation)?.CharacterId == character.Id ? Minister.Governor
        : store.Ministers(character.Nation).FirstOrDefault(each => each.Value == character.Id).Key;

    /// <summary>Somebody has another rank, and everybody around has to see it.</summary>
    private Task RankedAsync(long character) =>
        population.Everybody().FirstOrDefault(each => each.Character?.Id == character) is { } client ? Joined(client) : Task.CompletedTask;

    private GovernmentNow GovernmentOf(int nation) => new(nation,
    [
        .. SheetOf(nation).Governor is { } governor ? [governor] : Array.Empty<Minister>(),
        .. store.Ministers(nation).Select(each => CitizenOf(each.Value, nation) is { } who ? new Minister(who, each.Key) : null).OfType<Minister>(),
    ]);

    /// <summary>Shows a player how the nations are, with the government of its own.</summary>
    private async Task ShowAsync(WakfuConnection client)
    {
        await ArriveAsync(client);
        if (client.Character is { Nation: not 0 and var nation })
            await client.SendAsync(GovernmentOf(nation));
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
            : store.Suspended(nation, who.Id, ElectionAt(nation)) || store.ScoresOf(who.Id).GetValueOrDefault(nation) < ToVote ? MinisterNamed.NotEnough : MinisterNamed.None;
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
        if (!yes || store.Governor(asked.Nation) == null || store.Suspended(asked.Nation, character.Id, ElectionAt(asked.Nation))
            || store.Ministers(asked.Nation).ContainsKey(rank))
        {
            if (population.Everybody().FirstOrDefault(each => each.Character?.Id == store.Governor(asked.Nation)?.CharacterId) is { } governor)
                await governor.SendAsync(new MinisterNamed(character.Name, rank, yes ? MinisterNamed.Occupied : MinisterNamed.Refuses));
            return;
        }

        store.Appoint(asked.Nation, rank, character.Id);
        log($"character {character.Id} is of rank {rank} in nation {asked.Nation}");
        await TellAsync(asked.Nation, new MinisterNamed(character.Name, rank));
        await TellAsync(asked.Nation, GovernmentOf(asked.Nation));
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
        await TellAsync(nation, GovernmentOf(nation));
        await RankedAsync(minister);
    }

    private async Task OpineAsync(WakfuConnection client, int opinion)
    {
        if (client.Character is not { Nation: not 0 and var nation } character || store.Governor(nation) is null)
            return;
        if (client.Account is { } account && !client.IsSimulated && !VotingNow(nation)
            && store.Review(nation, account.Id, opinion, clock.GetUtcNow()))
        {
            foreach (var invitation in _asked.Where(pair => pair.Value.Nation == nation))
                _asked.TryRemove(invitation.Key, out _);
            await TellAsync(nation, new VoteBegins(ElectionAt(nation), _voting));
            await TellAsync(nation, GovernmentOf(nation));
            return;
        }
        await client.SendAsync(GovernmentOf(nation));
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

        foreach (WakfuConnection each in population.Everybody())
            await each.SendAsync(NationsNow);
    }
}
