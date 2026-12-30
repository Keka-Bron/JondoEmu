using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The fights of the rifts, which have no monsters to attack: they come when the players say so.</summary>
public sealed partial class FightHandler
{
    private const int MostInRift = 4;

    /// <summary>The level of the state that helps a party in a rift: one for each fighter it lacks, and one for a hard rift.</summary>
    internal static int HelpInRift(int teamSize, bool ultimate) => MostInRift - Math.Clamp(teamSize, 1, MostInRift) + (ultimate ? 1 : 0);

    /// <summary>Clear of the monsters of the world and of those that are called to a fight.</summary>
    private const long WaveIds = 1L << 42;
    private long _lastOfWaves = WaveIds;

    /// <summary>The rifts, by the worlds they are in.</summary>
    public IReadOnlyDictionary<long, Rift> Rifts { get; set; } = new Dictionary<long, Rift>();

    /// <summary>The cells of their grounds, by the worlds they are in; without them the ground is the whole room.</summary>
    internal IReadOnlyDictionary<long, Placement> RiftGrounds { get; set; } = new Dictionary<long, Placement>();

    /// <summary>The ground of the fight of a rift, wherever in the room it is begun, and where each side starts when that is known.</summary>
    internal (Arena Arena, Placement? Placement) RiftGround(Place from, Func<Cell, bool>? taken = null)
    {
        if (RiftGrounds.GetValueOrDefault(from.World) is { Players.Count: > 0 } told && walks.Maps?.Nearest(from.World, told.Players[0].X, told.Players[0].Y) is { } start
            && told with { Start = start with { Copy = from.Copy } } is var placement && Arena.Of(placement, walks.Maps, taken: taken) is var arena && arena.Count >= LeastGround)
            return (arena, placement);
        return (Arena.Fullest(from, walks.Maps, taken), null);
    }

    /// <summary>
    /// Whether somebody may go into a rift. Its entrance says both things in red, and lets the server say no: all that somebody plays
    /// have to be of its level, by the one they have now (bHJ of the client), and there is room for four in all.
    /// </summary>
    public async Task<bool> MayEnterRiftAsync(WakfuConnection client, Rift rift)
    {
        if (client.Character is not { } character || Challengers is not { } challengers)
            return false;
        Challenger[] own = [challengers.Of(character, client, client.Builds), .. FollowersOf(client)];
        int inside = PartyOf(client).Where(each => each != client && each.Character?.Place.World == rift.World).Sum(each => 1 + FollowersOf(each).Count);
        string? why = own.Any(each => (each.IsPlayer || each.Hero is not null) && each.Level < rift.Level) ? Texts.RiftLevel(client.Language, rift.Level)
            : inside + own.Length > MostInRift ? Texts.RiftFull(client.Language, MostInRift) : null;
        if (why is null)
            return true;
        log($"character {character.Id} may not go into rift {rift.Id}: {own.Length} with level {own.Min(each => each.Level)}, {inside} inside");
        await StaffCommands.SayAsync(client, why);
        return false;
    }

    /// <summary>A player begins the fight of the rift it is in, with those who came with it.</summary>
    /// <returns>False when it is in none.</returns>
    public async Task<bool?> EnterRiftAsync(WakfuConnection client, Func<Task<bool>> pay)
    {
        if (client.Character is not { } character || Challengers is not { } challengers || !Rifts.TryGetValue(character.Place.World, out Rift? rift))
            return null;
        if (IsFighting(client) || IsDead(client))
            return false;
        List<Challenger> side = [];
        foreach (WakfuConnection each in PartyOf(client).OrderByDescending(each => each == client))
            if (!IsFighting(each) && !IsDead(each) && each.Character is { } who && who.Place.IsWith(character.Place) && side.Count < MostInRift)
                side.AddRange(new[] { challengers.Of(who, each, each.Builds) }.Concat(FollowersOf(each)).Take(MostInRift - side.Count));
        var (arena, placement) = RiftGround(character.Place, walks.TakenUp(client, character.Place));
        arena.Rooms = walks.Rooms;
        if (side.Count == 0 || arena.Count < LeastGround)
            return false;
        int level = side.Max(each => each.Level);
        var team = side.Select(each => HelpInRift(side.Count, rift.Ultimate) is > 0 and var help ? challengers.With(each, [[Rift.PartyState, help]]) : each).ToArray();
        IReadOnlyList<Challenger> Next(int wave) => challengers.Wave(rift, wave, side.Count, level, character.Place, () => -Interlocked.Increment(ref _lastOfWaves));
        var first = Next(1);
        if (first.Count == 0 || !await pay())
            return false;
        log($"character {character.Id} begins the rift {rift.Id} with {side.Count - 1} more");
        await BeginAsync(new Fight(Interlocked.Increment(ref _lastId), arena, team, first, clock, EndAsync, placement: placement) { Log = log, Border = challengers.EdgeOf(placement), Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus, NextWave = Next, RiftBattle = rift, Artifacts = challengers.Artifacts, LootOfWave = wave => challengers.BeingIn(rift.LootState, wave) });
        return true;
    }
}
