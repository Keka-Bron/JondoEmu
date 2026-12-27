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

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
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

    private (DateTimeOffset From, DateTimeOffset Until) SpanOf(LadderTime time)
    {
        DateTimeOffset now = clock.GetUtcNow(), month = new(now.Year, now.Month, 1, 0, 0, 0, TimeSpan.Zero);
        return time switch
        {
            LadderTime.ThisMonth => (month, month.AddMonths(1)),
            LadderTime.LastMonth => (month.AddMonths(-1), month),
            _ => (DateTimeOffset.UnixEpoch, month.AddMonths(1)),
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
            LadderMember[] members = [.. feat.Members.Select(member => new LadderMember(member.Character, member.Breed, member.Sex, member.Name, seen.Add(member.Character))
            {
                Guild = guilds.Of(member.Character)?.Name ?? "", Blazon = guilds.Of(member.Character)?.Blazon ?? 0,
            })];
            if (members.Any(member => member.Best))
                teams.Add(new LadderTeam(feat.Id, teams.Count, dungeon, time, feat.Stasis, feat.At, feat.Turns, feat.BossTurns, members));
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

    private static LadderPart OwnOf(WakfuConnection client, IReadOnlyList<LadderTeam> teams)
    {
        LadderTeam[] own = [.. teams.Where(team => team.Members.Any(member => member.Best && member.Id == client.Character?.Id))];
        return new LadderPart(0, own.Length, 0, own);
    }

    /// <summary>Some players have beaten the boss of a dungeon together.</summary>
    private static bool AboveCap(WakfuConnection player, int cap)
    {
        int level = Data.Experience.LevelAt(player.Character!.Experience);
        return (player.Builds?.Current.LevelAt(level) ?? level) > cap;
    }

    public async Task DoneAsync(IReadOnlyList<WakfuConnection> players, DungeonRun run, int bossTurns)
    {
        WakfuCharacter[] characters = [.. players.Select(client => client.Character).OfType<WakfuCharacter>()];
        if (characters.Length == 0 || characters.Length != players.Count || !run.Competitive || !run.Dungeon.HasStasis
            || players.Any(player => player.IsSimulated || AboveCap(player, run.Dungeon.HighestLevel))
            || run.Register(characters.Select(each => each.Id)).Unranked)
            return;
        DungeonFeat feat = store.Add(new DungeonFeat(0, run.Dungeon.Id, run.Level, clock.GetUtcNow(), run.Turns, bossTurns,
            [.. characters.Select(each => new FeatMember(each.Id, each.AccountId, guilds.Of(each.Id)?.Id ?? 0, each.Breed, each.Sex, each.Name))]));
        log($"dungeon {feat.Dungeon} is done at stasis {feat.Stasis} in {feat.Turns} turns");
        if (TeamsOf(feat.Dungeon, LadderTime.ThisMonth).FirstOrDefault(team => team.Id == feat.Id) is { } team)
            await Population.TellAsync(players.Where(client => team.Members.Any(member => member.Best && member.Id == client.Character?.Id))
                .Select(client => (client, (IToClient)new LadderEntered(team))));
    }

    /// <summary>Tells a player the dungeons it has already done this month.</summary>
    internal Func<WakfuConnection, DateTimeOffset, Task> SettleAsync { get; set; } = (_, _) => Task.CompletedTask;

    public async Task ArriveAsync(WakfuConnection client)
    {
        if (client.Character is not { } character)
            return;
        var start = SpanOf(LadderTime.ThisMonth).From;
        if (!client.Greeted)
            await SettleAsync(client, start);
        if (store.DoneBy(character.Id, start) is { Count: > 0 } done)
            await client.SendAsync(new DungeonsDone(character.Id, done));
    }
}
