using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Social;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Ladders;

/// <summary>The ladders of the dungeons: who has done each one harder and faster, this month, the last one and ever.</summary>
public sealed class LadderHandler(IWakfuFeats store, GuildHandler guilds, TimeProvider clock, Action<string> log)
{
    /// <summary>The lines of a page, by the client.</summary>
    private const int Lines = 12;

    public Func<WakfuRules> Rules { get; set; } = () => new WakfuRules();

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["ProgrestRequest"] = (client, body) =>
        {
            var request = ProgrestRequest.Read(body);
            if (request.Dungeon is not (131 or 219) || !Enum.IsDefined(request.Time) || client.Character == null)
                return Task.CompletedTask;
            // Do not mix the separate Neo ladder into the standard world.
            long value = request.Dungeon == 131 && store is SqliteFeats scores ? scores.Progrest(clock.GetUtcNow()) : 0;
            return client.SendAsync(new ProgrestBar(request.Dungeon, request.Dungeon == 131 && Rules().OgrestCalm ? Math.Max(value, SqliteFeats.Target) : value));
        };
        handlers["LadderPageRequest"] = (client, body) =>
        {
            LadderPageRequest asked = LadderPageRequest.Read(body);
            IReadOnlyList<LadderTeam> teams = TeamsOf(asked.Dungeon, asked.Time);
            return client.SendAsync(new LadderPage(PageOf(teams, asked.Start), OwnOf(client, teams)));
        };
        handlers["GuildLadderRequest"] = (client, body) =>
        {
            GuildLadderRequest asked = GuildLadderRequest.Read(body);
            IReadOnlyList<LadderTeam> all = TeamsOf(asked.Dungeon, asked.Time);
            string? name = guilds.Of(client) is { } guild && guild.Id == asked.GuildId ? guild.Name : null;
            LadderTeam[] ours = [.. all.Where(team => name is not null && team.Members.Any(member => member.Best && member.Guild == name))];
            return client.SendAsync(new GuildLadder(new LadderPart(0, ours.Sum(LinesOf), 0, ours), OwnOf(client, all)));
        };
        handlers["LadderSearchRequest"] = (client, body) =>
        {
            LadderSearchRequest asked = LadderSearchRequest.Read(body);
            IReadOnlyList<LadderTeam> all = TeamsOf(asked.Dungeon, asked.Time);
            var found = (from team in all from member in team.Members
                         where member.Best && member.Name.Equals(asked.Name.Trim(), StringComparison.OrdinalIgnoreCase) select (Team: team, member.Id)).FirstOrDefault();
            return client.SendAsync(new PlayerLadder(found.Id, found.Team is null ? LadderPart.Empty : new LadderPart(0, 1, 0, [found.Team]), OwnOf(client, all)));
        };
    }

    /// <summary>The months of the ladders begin at midnight in Paris.</summary>
    private (DateTimeOffset From, DateTimeOffset Until) SpanOf(LadderTime time)
    {
        DateOnly month = GameCalendar.Month(clock.GetUtcNow());
        DateTimeOffset now = GameCalendar.StartOf(month), next = GameCalendar.StartOf(month.AddMonths(1));
        return time switch
        {
            LadderTime.ThisMonth => (now, next),
            LadderTime.LastMonth => (GameCalendar.StartOf(month.AddMonths(-1)), now),
            _ => (DateTimeOffset.UnixEpoch, next),
        };
    }

    /// <summary>The teams of a ladder in their order; those in which nobody has done its best are left out.</summary>
    private IReadOnlyList<LadderTeam> TeamsOf(int dungeon, LadderTime time)
    {
        (DateTimeOffset from, DateTimeOffset until) = SpanOf(time);
        HashSet<long> seen = [];
        List<LadderTeam> teams = [];
        foreach (DungeonFeat feat in store.Of(dungeon, from, until))
        {
            int before = seen.Count;
            LadderMember[] members = [.. feat.Members.Select(member => new LadderMember(member.Character, member.Breed, member.Sex, member.Name, seen.Add(member.Character))
            {
                Guild = guilds.Of(member.Character)?.Name ?? "", Blazon = guilds.Of(member.Character)?.Blazon ?? 0, Account = member.Account,
            })];
            if (members.Any(member => member.Best))
                teams.Add(new LadderTeam(feat.Id, before, dungeon, time, feat.Stasis, feat.At, feat.Turns, feat.BossTurns, members) { Score = feat.Score });
        }

        return teams;
    }

    private static int LinesOf(LadderTeam team) => team.Members.Count(member => member.Best);

    private static LadderPart PageOf(IReadOnlyList<LadderTeam> teams, int start)
    {
        int total = teams.Sum(LinesOf), line = 0, skipped = 0;
        start = Math.Clamp(start, 0, Math.Max(0, total - 1)) / Lines * Lines;
        List<LadderTeam> page = [];
        foreach (LadderTeam team in teams)
        {
            int lines = LinesOf(team);
            if (line + lines > start && line < start + Lines)
            {
                if (page.Count == 0)
                    skipped = start - line;
                page.Add(team);
            }

            line += lines;
        }

        return new LadderPart(start, total, Math.Max(0, skipped), page);
    }

    /// <summary>The lines of all the characters of the player: its window goes through those that are with it.</summary>
    private static LadderPart OwnOf(WakfuConnection client, IReadOnlyList<LadderTeam> teams)
    {
        LadderTeam[] own = [.. teams.Where(team => HasBestOf(client, team))];
        return new LadderPart(0, own.Length, 0, own);
    }

    private static bool HasBestOf(WakfuConnection client, LadderTeam team) =>
        client.Character is { } character && team.Members.Any(member => member.Best && (member.Id == character.Id || member.Account == character.AccountId));

    /// <summary>What a team has done to a boss that is only scored, as a feat of the ladder; nothing when it is no team.</summary>
    internal static DungeonFeat? Scored(FeatMember[] members, long damage, int stasis, int rounds, DateTimeOffset at, int dungeon = 131)
    {
        if (members.Length is < 1 or > 6 || members.Any(m => m.Character <= 0) || damage < members.Length ||
            members.Select(m => m.Character).Distinct().Count() != members.Length) return null;
        return new DungeonFeat(0, dungeon, stasis, at, rounds, rounds, members) { Score = damage / members.Length };
    }

    internal async Task ScoredAsync(Fights.Challenger[] players, DungeonRun run, int rounds, long damage)
    {
        if (players.Any(p => p.Client is not { IsSimulated: false, Character: not null })) return;
        var members = players.Select(p => p.Hero ?? p.Client!.Character!).Select(c => new FeatMember(c.Id, c.AccountId,
            guilds.Of(c.Id)?.Id ?? 0, c.Breed, c.Sex, c.Name)).ToArray();
        if (Scored(members, damage, run.Level, rounds, clock.GetUtcNow(), run.Dungeon.Id) is { } feat)
            await AnnounceAsync([.. players.Select(p => p.Client!).Distinct()], store.Add(feat));
    }

    /// <summary>Some characters have beaten the boss of a dungeon together: those that the players lead and the heroes with them.</summary>
    public async Task DoneAsync(IReadOnlyList<Fights.Challenger> party, DungeonRun run, int bossTurns)
    {
        if (Fights.Contest.Of(run.Dungeon.Id) is not null) return; // its place goes by the score
        if (party.Count == 0 || !run.Competitive || !run.Dungeon.HasStasis || party.Any(each => each.Client is not { IsSimulated: false, Character: not null }))
            return;
        WakfuConnection[] players = [.. party.Select(each => each.Client!).Distinct()];
        if (run.Register(players.Select(each => each.Character!.Id)).Unranked)
            return;
        await AnnounceAsync(players, store.Add(new DungeonFeat(0, run.Dungeon.Id, run.Level, clock.GetUtcNow(), run.Turns, bossTurns,
            [.. party.Select(each => each.Hero ?? each.Client!.Character!).DistinctBy(each => each.Id)
                .Select(each => new FeatMember(each.Id, each.AccountId, guilds.Of(each.Id)?.Id ?? 0, each.Breed, each.Sex, each.Name))])));
    }

    private async Task AnnounceAsync(IReadOnlyList<WakfuConnection> players, DungeonFeat feat)
    {
        log($"dungeon {feat.Dungeon} is done at stasis {feat.Stasis} in {feat.Turns} turns");
        if (TeamsOf(feat.Dungeon, LadderTime.ThisMonth).FirstOrDefault(team => team.Id == feat.Id) is { } team)
            foreach (WakfuConnection client in players.Where(client => HasBestOf(client, team)))
                await NoticeAsync(client, new LadderEntered(team));
        DateTimeOffset start = SpanOf(LadderTime.ThisMonth).From;
        foreach (WakfuConnection client in players)
        {
            foreach (FeatMember member in feat.Members.Where(member => member.Account == client.Character?.AccountId))
            {
                await client.SendAsync(new DungeonsDone(member.Character, store.DoneBy(member.Character, start)));
                await client.SendAsync(new DungeonRecord(member.Character, feat.Dungeon, store.RecordsOf(member.Character).GetValueOrDefault(feat.Dungeon)));
            }

            await ChestsAsync(client);
        }
    }

    /// <summary>Tells a player something that its client shows on the screen of the world.</summary>
    internal Func<WakfuConnection, IToClient, Task> NoticeAsync { get; set; } = (client, notice) => client.SendAsync(notice);

    /// <summary>Gives a player the chests of the runs that have not been counted yet, and tells it the places they have taken.</summary>
    internal Func<WakfuConnection, Task> ChestsAsync { get; set; } = _ => Task.CompletedTask;

    /// <summary>Gives a player what it has got in the months before the one that begins then.</summary>
    internal Func<WakfuConnection, DateTimeOffset, Task> SettleAsync { get; set; } = (_, _) => Task.CompletedTask;

    /// <summary>Tells a player the dungeons it has already done this month.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        var start = SpanOf(LadderTime.ThisMonth).From;
        if (!client.Greeted)
        {
            await ChestsAsync(client);                   // before the shards: a month with its shards given has no chests left
            await SettleAsync(client, start);
        }

        if (store.DoneBy(character.Id, start) is { Count: > 0 } done)
            await client.SendAsync(new DungeonsDone(character.Id, done));
    }
}
