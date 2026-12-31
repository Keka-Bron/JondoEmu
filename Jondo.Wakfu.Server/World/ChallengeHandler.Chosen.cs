using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.World;

/// <summary>A challenge that whoever runs the server can begin in a territory.</summary>
/// <param name="MaxLevel">0 when it has none.</param>
public sealed record ChallengeChoice(int Id, string Name, int MinLevel, int MaxLevel, bool Running);

/// <summary>Those that a territory can have, for the staff to begin the one it wants there.</summary>
public sealed partial class ChallengeHandler
{
    private ItemNames? _names;

    /// <summary>
    /// What can come up in a territory by itself, whatever it asks of the moment, and its archmonsters: those of the same kind together, and in the same
    /// order for everybody. A name that is not there is said by its number.
    /// </summary>
    internal IReadOnlyList<ChallengeChoice> ChoicesOf(Protector protector, string language)
    {
        int now = _zones.GetValueOrDefault(protector.Id)?.Now?.Id ?? 0;
        return [.. new[] { protector.Challenges, protector.Rares }.SelectMany(list => _lists.GetValueOrDefault(list) ?? []).Select(entry => entry.Challenge).Distinct()
            .Select(id => _all.GetValueOrDefault(id)).OfType<Challenge>().Where(CanBe).OrderBy(each => each.Kind == ChallengeKind.Archmonster).ThenBy(each => each.Rivalry).ThenByDescending(each => each.Id)
            .Select(each => new ChallengeChoice(each.Id, _names?.Of(each.Id, language) is { Length: > 0 } name ? name : $"{each.Id}", each.MinLevel, each.Of("challengeLevelMax"), each.Id == now))];
    }

    /// <summary>The territory that somebody is in, if it has any.</summary>
    internal Protector? LandAt(WakfuConnection client) =>
        client.Character is { Place: var place } && _territories?.At(place) is { } protector && _lists.ContainsKey(protector.Challenges) ? protector : null;

    /// <summary>
    /// Begins one of those of a territory now. The one there was ends as if its time were over, with its prizes for whoever has done enough. With
    /// nobody about it goes on all the same, and its creatures are there as soon as somebody comes.
    /// </summary>
    /// <returns>False when it is none of that territory.</returns>
    internal async Task<bool> BeginAsync(int protector, int challenge)
    {
        if (_territories?.All.FirstOrDefault(each => each.Protector.Id == protector).Protector is not { } land || !_lists.ContainsKey(land.Challenges)
            || !ChoicesOf(land, "en").Any(each => each.Id == challenge))
            return false;
        await _gate.WaitAsync(_stop.Token);
        try
        {
            foreach (WakfuConnection client in population.Everybody())
                await FollowAsync(client);                // whoever has just come is in it too
            Zone zone = ZoneOf(land);
            if (zone.Now is not null)
                await EndAsync(zone);
            await BeginAsync(zone, _all[challenge]);
            return true;
        }
        finally
        {
            _gate.Release();
        }
    }

    /// <summary>Every territory that has some, with those it can have.</summary>
    internal IReadOnlyList<(long World, Protector Protector, IReadOnlyList<ChallengeChoice> Choices)> Lands(string language) =>
        [.. (_territories?.All ?? []).Where(each => _lists.ContainsKey(each.Protector.Challenges)).Select(each => (each.World, each.Protector, ChoicesOf(each.Protector, language)))];
}
