using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Battles;

internal sealed record Muster(int BattleId, int Nation, int Level, long Entrance, Place Start, long Account);
internal readonly record struct Orders(Place Goal, long Door = 0, long Rival = 0, bool Leave = false);

public sealed partial class BattleHandler
{
    /// <summary>Ours: how many places of a field they always leave to people, on each side.</summary>
    private const int Kept = 2;

    // At most two volunteers per side per simultaneous field. An alliance may
    // remove all opponents. In that case do not manufacture a war.
    internal Muster? Volunteer(int seat)
    {
        if (seat is < 0 or >= 8 || _maps is null || scenery.Elements is null) return null;
        var fields = _battles.Values.Where(b => b.Stage == BattleStage.Going).OrderBy(b => b.Id).Take(2).ToArray();
        if (fields.Length == 0) return null;
        int which = seat / 2 % fields.Length, rank = seat / (2 * fields.Length);
        if (rank > 1) return null;
        var battle = fields[which];
        bool defending = seat % 2 == 0;
        var allies = Nations.Where(n => IsDefender(battle, n) == defending).OrderByDescending(n => n == battle.Owner).ToArray();
        if (allies.Length == 0 || allies.Length == Nations.Count) return null;
        int nation = allies[rank % allies.Length];
        foreach (var (id, gate) in _entrances.Where(e => e.Value.Protector.Id == battle.Protector.Id))
        {
            if (scenery.Elements.Of(gate.World).GetValueOrDefault(id) is not { } door ||
                _maps.Nearest(gate.World, door.X + (seat % 2 == 0 ? 1 : -1), door.Y + rank, 2) is not { } start) continue;
            // Each bracket has its own persistent characters. Never rescale a
            // resident or move a real character to make up the numbers.
            long account = Bots.SimulatedAccounts.First + 9000 + (battle.Level / 10) * 32 + seat * 4 + nation - 30;
            return new(battle.Id, nation, battle.Level, id, start, account);
        }
        return null;
    }

    internal Orders? Objective(WakfuConnection client, Muster duty)
    {
        if (!client.IsSimulated || client.Character is not { } who || client.Changes) return null;
        if (!_battles.TryGetValue(duty.BattleId, out var battle) || battle.Stage != BattleStage.Going)
            return new(who.Place, Leave: true);
        if (!battle.Inside.TryGetValue(client, out var player))
            return who.Place.IsWith(duty.Start) ? new(duty.Start, duty.Entrance) : null;
        if (_beaten.ContainsKey(who.Id) || who.Place.Copy != battle.Copy) return null;
        var roads = RoadsOf(battle.Field);
        if (roads.CampOf(who.Place) is not null)
        {
            var code = player.Side == Battle.Attackers ? AttackersDoor : DefendersDoor;
            var door = scenery.Elements!.Of(who.Place.World).Values.Where(e => e.Parameter == code)
                .MinBy(e => Math.Abs(e.X - who.Place.X) + Math.Abs(e.Y - who.Place.Y));
            if (door == null || InField(battle, player.Side) >= Most - Kept) return null;
            return new(who.Place with { X = door.X, Y = door.Y }, door.Id);
        }
        // Opponents may attack these volunteers. Automated initiations are
        // restricted to other volunteers. Do not select spectators or humans.
        var rival = battle.Inside.Keys.Where(c => c.IsSimulated && c.Account?.Id - Bots.SimulatedAccounts.First is >= 9000 and < 10000 &&
                !IsFighting(c) && !c.Changes && MayAttack(client, c))
            .Select(c => c.Character).OfType<Characters.WakfuCharacter>()
            .Where(c => c.Place.IsWith(who.Place)).MinBy(c => Bots.BotGround.Far(c.Place, who.Place));
        if (rival != null && Bots.BotGround.Far(rival.Place, who.Place) <= 18)
            return new(rival.Place, Rival: rival.Id);
        var road = roads.Roads[player.Side];
        return new(road[^1] with { Copy = battle.Copy });
    }
}
