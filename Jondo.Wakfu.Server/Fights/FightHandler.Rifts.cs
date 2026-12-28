using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Fights;

/// <summary>The fights of the rifts, which have no monsters to attack: they come when the players say so.</summary>
public sealed partial class FightHandler
{
    private const int MostInRift = 4;

    internal static Challenger RiftBonus(Challenger member, int teamSize, bool ultimate)
    {
        int stacks = MostInRift - Math.Clamp(teamSize, 1, MostInRift) + (ultimate ? 1 : 0);
        if (stacks == 0)
            return member;
        int Bonus(FighterStat stat) => stat switch
        {
            FighterStat.ElementalResistance => 90 * stacks,
            FighterStat.DamageInflicted or FighterStat.HealsPerformed => 30 * stacks,
            _ => 0,
        };
        return member with
        {
            Health = (int)Math.Min(int.MaxValue, member.Health + 6L * member.Level * stacks),
            ActionPoints = member.ActionPoints + 3 * stacks,
            MovementPoints = member.MovementPoints + (stacks * 3 + 1) / 2,
            Stat = stat => member.Stat(stat) + Bonus(stat),
        };
    }

    /// <summary>Clear of the monsters of the world and of those that are called to a fight.</summary>
    private const long WaveIds = 1L << 42;
    private long _lastOfWaves = WaveIds;

    /// <summary>The rifts, by the worlds they are in.</summary>
    public IReadOnlyDictionary<long, Rift> Rifts { get; set; } = new Dictionary<long, Rift>();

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
        var arena = new Arena(character.Place, walks.Maps, taken: walks.TakenUp(client, character.Place)) { Rooms = walks.Rooms };
        if (side.Count == 0 || arena.Count < LeastGround)
            return false;
        int level = side.Max(each => each.Level);
        var team = side.Select(each => RiftBonus(each, side.Count, rift.Ultimate)).ToArray();
        IReadOnlyList<Challenger> Next(int wave) => challengers.Wave(rift, wave, side.Count, level, character.Place, () => -Interlocked.Increment(ref _lastOfWaves));
        var first = Next(1);
        if (first.Count == 0 || !await pay())
            return false;
        log($"character {character.Id} begins the rift {rift.Id} with {side.Count - 1} more");
        await BeginAsync(new Fight(Interlocked.Increment(ref _lastId), arena, team, first, clock, EndAsync) { Log = log, Elsewhere = Ask, Bonuses = challengers.SpeedBonuses, BonusOf = challengers.SpeedBonus, NextWave = Next, RiftBattle = rift, Artifacts = challengers.Artifacts });
        return true;
    }
}
