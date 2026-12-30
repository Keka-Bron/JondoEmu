using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Battles;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

internal sealed partial class SimulatedPlayer
{
    internal Muster? Duty { get; init; }

    private async Task<TimeSpan> CampaignAsync(BotGround ground, Muster duty)
    {
        var wait = TimeSpan.FromSeconds(2);
        if (all.Battles?.Objective(_me, duty) is not { } order || _me.Character is not { Place: var here }) return wait;
        if (order.Leave || !all.Rules.SimulatedBattles)
        {
            if (all.Battles.IsIn(_me)) await SayAsync("BattleLeaveRequest", new WireWriter());
            LeaveSoon();
            return wait;
        }
        if (order.Door != 0 && all.Travels.AtHand(_me, order.Door) is not null)
            await SayAsync("ElementActionRequest", new WireWriter().Long(order.Door).Short(0));
        else if (order.Rival != 0 && BotGround.Far(here, order.Goal) <= 3)
            await SayAsync("FightAttackRequest", new WireWriter().Long(order.Rival).Int(order.Goal.X).Int(order.Goal.Y).Short(order.Goal.Altitude));
        else if (ground.Towards(here, order.Goal, 1) is { } path)
            return await WalkAsync(path) + TimeSpan.FromMilliseconds(_dice.Next(400, 1100));
        return wait;
    }
}
