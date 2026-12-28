using System;
using System.Threading.Tasks;
using Jondo.Unity.Server.Network;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Managers;

internal static class FossilAmber
{
    // 3.6 guild_missions: 508, objective 512, Sc=979&Sc=708, quest 2546.
    // 708 uses the server's content switch policy. The seasonal slot is separate
    // from the twelve rerollable missions, including in an entirely new guild.
    internal const int Mission = 508, Slot = 10000 + Mission;
    internal static GuildMissions.Drawn Offer(long guild, DateTimeOffset now)
    {
        if (guild <= 0 || !SeasonalEvents.IsOn(SeasonalEvents.Vulkania, now.LocalDateTime)
            || !SeasonalEvents.IsOn(708, now.LocalDateTime)
            || GuildMissions.ObjectiveOf(512)?.MissionId != Mission) return null;
        string week = GuildStore.WeekOf(now).Replace("-", "");
        string uuid = Guid.ParseExact($"{guild:x16}{Mission:x8}{week}", "N").ToString();
        return new GuildMissions.Drawn(Slot, Mission, uuid, 512);
    }

    internal static bool Available(long who, DateTimeOffset now)
    {
        var member = GuildStore.MemberOf(who);
        return member != null && Offer(member.GuildId, now) != null &&
            (!GuildMissions.StandingsOf(member.GuildId, who, now).TryGetValue(Slot, out var state) || !state.Done);
    }

    internal static bool Eligible(GuildStore.Member member, DateTimeOffset now)
        => member != null && (member.Rank == GuildStore.RankLeader ||
            member.JoinedUtcMs <= now.AddDays(-1).ToUnixTimeMilliseconds());

    internal static bool Claim(GuildStore.Member member, DateTimeOffset now, out GuildMissions.Drawn offer)
    {
        offer = member == null ? null : Offer(member.GuildId, now);
        return offer != null && Eligible(member, now) &&
            GuildMissions.Advance(member.GuildId, member.CharacterId, offer, 1, now)?.JustDone == true;
    }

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
        var now = new DateTimeOffset(Jondo.Unity.World.Quests.QuestLog.Clock());
        if (!Claim(member, now, out var offer)) return;
        await Equipment.GiveAsync(session, 34420, 1);
        var guild = GuildStore.ById(member.GuildId);
        if (guild != null)
            await Handlers.GuildMissionWatcher.RewardAsync(session, guild, session.CharacterId, offer, now);
    }
}
