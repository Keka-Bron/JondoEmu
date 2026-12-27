using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The fights of the rifts, which have no monsters to attack: they come when the players say so.</summary>
public sealed partial class FightHandler
{
    private const int MostInRift = 4;

    /// <summary>Clear of the monsters of the world and of those that are called to a fight.</summary>
    private const long WaveIds = 1L << 42;
    private long _lastOfWaves = WaveIds;

    /// <summary>The rifts, by the worlds they are in.</summary>
    public IReadOnlyDictionary<long, Rift> Rifts { get; set; } = new Dictionary<long, Rift>();

    /// <summary>A player begins the fight of the rift it is in, with those who came with it.</summary>
    /// <returns>False when it is in none.</returns>
    public async Task<bool> EnterRiftAsync(WakfuConnection client)
    {
        if (client.Character is not { } character || Challengers is not { } challengers || !Rifts.TryGetValue(character.Place.World, out Rift? rift))
            return false;
        List<Challenger> side = [];
        foreach (WakfuConnection each in PartyOf(client).OrderByDescending(each => each == client))
            if (!IsFighting(each) && each.Character is { } who && who.Place.IsWith(character.Place) && side.Count < MostInRift)
                side.AddRange(new[] { challengers.Of(who, each, each.Builds) }.Concat(FollowersOf(each)).Take(MostInRift - side.Count));
        var arena = new Arena(character.Place, walks.Maps);
        if (side.Count == 0 || arena.Count < LeastGround)
            return true;
        int level = (int)side.Average(each => each.Level);
        IReadOnlyList<Challenger> Next(int wave) => challengers.Wave(rift, wave, side.Count, level, character.Place, () => -Interlocked.Increment(ref _lastOfWaves));
        log($"character {character.Id} begins the rift {rift.Id} with {side.Count - 1} more");
        await BeginAsync(new Fight(Interlocked.Increment(ref _lastId), arena, side, Next(1), clock, EndAsync) { Log = log, Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus, NextWave = Next });
        return true;
    }
}
