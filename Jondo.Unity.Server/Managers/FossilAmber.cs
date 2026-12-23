using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers;

internal static class FossilAmber
{
    // DPLN clue order. Cells inferred from the five crosses on each map.
    internal static readonly (long Map, int[] Cells)[] Sites =
    {
        (76288008, new[] {215,282,315,333,471}),
        (76286989, new[] {86,109,354,317,473}),
        (76284416, new[] {89,178,338,314,471}),
        (76285958, new[] {185,205,366,396,417}),
        (76283912, new[] {199,106,193,259,422}),
        (76415494, new[] {92,261,381,403,486}),
        (76283906, new[] {142,213,305,398,473}),
        (76283913, new[] {366,202,439,389,445}),
        (76286985, new[] {380,232,277,371,484}),
        (76285959, new[] {120,186,318,424,431})
    };

    // Choose before accepting. The compass keeps the clue across midnight.
    internal static int Site(GameSession session)
        => (int)((session.CharacterId + DateTime.UtcNow.Date.Ticks / TimeSpan.TicksPerDay) % Sites.Length);

    internal static async Task UseAsync(GameSession session, int tool)
    {
        if (session.State.Quests?.Run(2546) is not { Finished: false } run
            || Equipment.HowMany(session, 34467) > 0) return;
        int index = -1;
        for (int i = 0; i < Sites.Length; ++i)
            if (Equipment.HowMany(session, 34450 + i) > 0) { index = i; break; }
        if (index < 0) return;
        var (map, cells) = Sites[index];
        if (session.MapId != map)
        {
            await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(session.State.Language, "amber.map")));
            return;
        }
        if (tool >= 34450)
        {
            foreach (int cell in cells)
                await session.SendAsync(new Game.ShowCellEvent(session.CharacterId, cell));
            await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(session.State.Language, "amber.cells")));
            return;
        }
        int slot = Array.IndexOf(cells, (int)session.State.CellId);
        if (slot < 0)
        {
            await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(session.State.Language, "amber.stand")));
            return;
        }
        if ((uint)run.Seed % cells.Length == slot)
            await Equipment.GiveAsync(session, 34467, 1);
        else
        {
            int residue = index % 2 == 0 ? 34469 : 34479;
            if (Equipment.HowMany(session, residue) == 0)
                await Equipment.GiveAsync(session, residue, 1);
            await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(session.State.Language, "amber.none")));
        }
    }

    internal static async Task FinishAsync(GameSession session)
    {
        for (int id = 34445; id <= 34459; ++id)
        {
            int count = Equipment.HowMany(session, id);
            if (count > 0) await Equipment.TakeAsync(session, id, count);
        }
        var member = GuildStore.MemberOf(session.CharacterId);
        if (member != null && (member.Rank == GuildStore.RankLeader ||
            member.JoinedUtcMs <= DateTimeOffset.UtcNow.AddDays(-1).ToUnixTimeMilliseconds()))
            await Equipment.GiveAsync(session, 34420, 1);
    }
}
