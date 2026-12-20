using System;
using System.Linq;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Maps;

namespace Jondo.Unity.Server.Managers;

internal static class FleasterCacao
{
    internal const long MarmotMap = 197002244;
    internal const int Marmot = 4805;

    private const int Ring = 20811;
    private const int UndoRing = 20958;
    private const int Disguise = 20903;

    internal static bool Disguised => Equipment.All(SessionContext.Current).Any(item =>
        item.Template == Disguise && BonusSlots.IsBonusSlot(item.Position));

    internal static int Pose(SessionState state)
    {
        if (state.MapId != MarmotMap || state.LastCacaoEmote is not { } pose ||
            state.CellId != pose.Cell || state.Orientation != pose.Direction ||
            DateTime.UtcNow - state.LastEmoteUtc > TimeSpan.FromMinutes(1))
            return 0;

        var marmot = Npcs.Of(MarmotMap).FirstOrDefault(npc => npc.NpcId == Marmot);
        if (marmot == null || MapGeometry.Distance(pose.Cell, marmot.Cell) != 2)
            return 0;

        var (x, y) = MapGeometry.CellToPoint(pose.Cell);
        var (mx, my) = MapGeometry.CellToPoint(marmot.Cell);
        int toward = (Math.Sign(mx - x), Math.Sign(my - y)) switch
        {
            (1, 1) => 0,
            (1, 0) => 1,
            (1, -1) => 2,
            (0, -1) => 3,
            (-1, -1) => 4,
            (-1, 0) => 5,
            (-1, 1) => 6,
            _ => 7
        };
        return pose.Emote switch
        {
            1 when pose.Direction == (toward + 4) % 8 => 1,
            15 when pose.Direction == (toward + 6) % 8 => 2,
            10 when pose.Direction == toward => 3,
            8 when pose.Direction == (toward + 4) % 8 => 4,
            _ => 0
        };
    }

    internal static async Task<bool> TryInvokeEnergyAsync(GameSession session, int template)
    {
        if (template != 20853 || Quests.Log is not { } log || !log.Active(2060))
            return false;

        if (session.MapId != 196608000 || session.State.IsInFight ||
            !log.ObjectiveDone(14856) || log.ObjectiveDone(14859) ||
            Equipment.HowManyWorn(session, 20833) == 0 || Equipment.HowMany(session, 21097) > 0)
            return true;

        if (!await Equipment.TakeAsync(session, template, 1))
            return true;
        if (!await Equipment.GiveAsync(session, 21097, 1))
            await Equipment.GiveAsync(session, template, 1);
        else
            await Handlers.NpcHandler.ComesInAsync(session, 4842);
        return true;
    }

    internal static async Task<bool> TryToggleRingAsync(GameSession session, int template)
    {
        if (template is not (Ring or UndoRing)) return false;
        if (session.State.IsInFight || Quests.Log is not { } log ||
            !(log.Active(2058) || log.Active(2059) || log.Active(2060) || log.Finished(2058)))
            return true;

        var stream = session.Stream;
        if (template == Ring && !Disguised)
        {
            if (Equipment.HowMany(session, Disguise) != 0 ||
                BonusSlots.SlotsFor(BonusSlots.RoleplayBuffType).All(slot => Equipment.All(session).Any(item => item.Position == slot)))
                return true;
            if (!await QuestFollowers.GiveAsync(stream, Disguise, 1)) return true;
            if (!Disguised || !await Equipment.GiveAsync(session, UndoRing, 1))
            {
                await QuestFollowers.TakeAsync(stream, Disguise, 1);
                return true;
            }
            if (!await Equipment.TakeAsync(session, Ring, 1))
            {
                await Equipment.TakeAsync(session, UndoRing, 1);
                await QuestFollowers.TakeAsync(stream, Disguise, 1);
            }
        }
        else if (template == UndoRing && await Equipment.GiveAsync(session, Ring, 1))
        {
            if (await Equipment.TakeAsync(session, UndoRing, 1))
            {
                if (Equipment.HowMany(session, Disguise) > 0)
                    await QuestFollowers.TakeAsync(stream, Disguise, 1);
            }
            else
            {
                await Equipment.TakeAsync(session, Ring, 1);
            }
        }
        return true;
    }
}
