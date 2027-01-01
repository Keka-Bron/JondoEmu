using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Nations;

/// <summary>The four nations: how they are, and who becomes a citizen of them.</summary>
public sealed partial class NationHandler : IAsyncDisposable
{
    private const int Amakna = 30, Bonta = 31, Brakmar = 32, Sufokia = 33;

    /// <summary>How each one gets on with the others until it says something else; the client knows no way in between.</summary>
    private const int Enemies = -1;

    /// <summary>All of them, by the client's numbers.</summary>
    public static readonly IReadOnlyList<int> All = [Amakna, Bonta, Brakmar, Sufokia];

    /// <summary>The laws every nation begins with, of those it may have: one is no citizen of it who helps its enemies.</summary>
    private static readonly long[] _firstLaws = [7, 8, 9, 15, 17, 18, 21, 22];

    /// <summary>Ours: how long a governor lasts, and how long one votes for the next.</summary>
    private static readonly TimeSpan _mandate = TimeSpan.FromDays(14), _voting = TimeSpan.FromDays(2), _look = TimeSpan.FromSeconds(20);

    /// <summary>What the client asks for to vote and to stand, and what standing costs.</summary>
    private const int ToVote = 100, ToStand = 1000, Fee = 3000, LongestText = 255;

    private readonly IWakfuCharacters characters;
    private readonly IWakfuNations store;
    private readonly ItemHandler items;
    private readonly Population population;
    private readonly TimeProvider clock;
    private readonly Action<string> log;
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _looking;

    public NationHandler(IWakfuCharacters characters, IWakfuNations store, ItemHandler items, Population population, TimeProvider clock, Action<string> log)
    {
        (this.characters, this.store, this.items, this.population, this.clock, this.log) = (characters, store, items, population, clock, log);
        _looking = LookAsync();
    }

    public Func<long, (long Id, string Name)> GuildOf { get; set; } = _ => (0, "");

    /// <summary>How somebody is between stasis and wakfu, from -1 to 1.</summary>
    public Func<long, double> GaugeOf { get; set; } = _ => 0;

    /// <summary>When the last election of a nation began: they go by a date of ours, or by when its last governor was put out.</summary>
    private DateTimeOffset ElectionAt(int nation)
    {
        DateTimeOffset anchor = FirstOf(nation);
        return anchor + _mandate * Math.Floor((clock.GetUtcNow() - anchor) / _mandate);
    }

    private DateTimeOffset FirstOf(int nation) => store.Recall(nation) ?? new DateTimeOffset(2026, 12, 24, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// The last election that is over, had somebody standing and has not been counted: with the server off, whole mandates may have gone by since
    /// then. Nobody stands in the one that is told when there is none.
    /// </summary>
    private (DateTimeOffset Began, IReadOnlyList<Standing> Candidates) LastOver(int nation, InOffice? old)
    {
        DateTimeOffset now = ElectionAt(nation), first = FirstOf(nation);
        for (DateTimeOffset each = VotingNow(nation) ? now - _mandate : now; each >= first && (each == now || !(each <= old?.Since)); each -= _mandate)
            if (each != old?.Since && store.Candidates(nation, each) is { Count: > 0 } standing)
                return (each, standing);
        return (now, []);
    }

    private bool VotingNow(int nation) => clock.GetUtcNow() < ElectionAt(nation) + _voting;

    /// <summary>The nations that have been told that they vote.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _begun = new();

    private async Task LookAsync()
    {
        using var timer = new PeriodicTimer(_look, clock);
        try
        {
            async Task OneAsync()
            {
                await SettleAsync();
                await TellEconomyAsync();
                foreach (int nation in All)
                {
                    if (!VotingNow(nation))
                        _begun.TryRemove(nation, out _);
                    else if (_begun.TryAdd(nation, 0))
                        await TellAsync(nation, new VoteBegins(ElectionAt(nation), _voting));
                }
            }

            await OneAsync();
            await timer.EachAsync(OneAsync, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    private Task TellAsync(int nation, IToClient what) => TellAsync(nation, _ => what);

    private Task TellAsync(int nation, Func<string, IToClient> what) =>
        TellAsync(population.Everybody().Where(client => client.Character?.Nation == nation), what);

    /// <summary>Tells some of them the same, each in its own language.</summary>
    private static Task TellAsync(IEnumerable<WakfuConnection> to, Func<string, IToClient> what)
    {
        Dictionary<string, IToClient> said = [];
        return Population.TellAsync(to.Select(client => (client, said.TryGetValue(client.Language, out var known) ? known : said[client.Language] = what(client.Language))));
    }

    private Task TellNationsAsync() => TellAsync(population.Everybody(), NationsFor);

    /// <summary>Counts the votes of the elections that are over.</summary>
    public async Task SettleAsync()
    {
        foreach (int nation in All)
        {
            await VacateAsync(nation);
            InOffice? old = store.Governor(nation);
            var (election, candidates) = LastOver(nation, old);
            if (WinnerOf(candidates, old) is not { } winner)
                continue;
            store.Govern(nation, old?.CharacterId == winner.CharacterId ? old with { Since = election } : new InOffice(winner.CharacterId, election, "", InOffice.NoTitle));
            if (old?.CharacterId != winner.CharacterId)
                store.Dissolve(nation);
            log($"character {winner.CharacterId} governs nation {nation} with {winner.Votes} votes");
            await TellAsync(nation, new VoteEnds(election, ElectionAt(nation) + _mandate, _voting, candidates.Count > 1 || old?.CharacterId != winner.CharacterId,
                characters.Find(winner.CharacterId)?.Name, old is null ? null : characters.Find(old.CharacterId)?.Name));
            await TellNationsAsync();
            // Whoever governs now, and whoever did, have other rights from this moment.
            await TellAsync(nation, language => GovernmentOf(nation, language));
            foreach (long who in new[] { winner.CharacterId, old?.CharacterId ?? 0 }.Distinct())
                await RankedAsync(who);
        }
    }

    /// <summary>One of the characters of a player has served a nation: it counts when it is its own.</summary>
    public async Task ServeAsync(WakfuConnection client, WakfuCharacter character, int nation, int points)
    {
        if (nation == 0 || character.Nation != nation || points <= 0)
            return;
        store.AddScore(character.Id, nation, points);
        await client.SendAsync(new CitizenScore(character.Id, store.ScoresOf(character.Id)));
    }

    /// <summary>What a player has done for a nation is worth something else, which those around see: an outlaw wears a mask.</summary>
    internal async Task ScoreAsync(WakfuConnection client, int nation, int change)
    {
        if (client.Character is not { } character)
            return;
        store.AddScore(character.Id, nation, change);
        var now = new CitizenScore(character.Id, store.ScoresOf(character.Id));
        await client.SendAsync(now);
        await population.TellAroundAsync(client, now);
        if (change < 0 && character.Nation == nation)
            await FallAsync(character, nation, now.Scores.GetValueOrDefault(nation));
    }

    private Citizen? CitizenOf(long id, int nation)
    {
        if (characters.Find(id) is not { } character)
            return null;
        var (guild, name) = GuildOf(id);
        return new Citizen(id, character.Name, character.Breed, character.Sex, character.Appearance) { Guild = guild, GuildName = name, Score = store.ScoresOf(id).GetValueOrDefault(nation), Gauge = (float)GaugeOf(id) };
    }

    private Candidate[] CandidatesOf(int nation, string language) =>
        [.. store.Candidates(nation, ElectionAt(nation)).Select(each => CitizenOf(each.CharacterId, nation) is { } who ? new Candidate(who, SaidBy(each.CharacterId, each.Slogan, language), each.Votes) : null).OfType<Candidate>()];

    private async Task ListAsync(WakfuConnection client, int from)
    {
        if (client.Character is not { Nation: not 0 and var nation })
            return;
        Candidate[] all = CandidatesOf(nation, client.Language);
        await client.SendAsync(new CandidateList(all.Length, all.Sum(each => each.Votes), [.. all.Skip(Math.Max(0, from)).Take(CandidateList.Size)]));
    }

    private async Task CommandAsync(WakfuConnection client, NationCommand asked, bool autonomous = false)
    {
        if (client.IsSimulated != autonomous || client is not { Character: { } character, Account: { } account } || character.Nation == 0 || character.Nation != asked.Nation)
            return;
        if (asked.Kind == NationCommand.Dismiss)
            await DismissAsync(client, asked.Other);
        else if (asked.Kind == NationCommand.Answer)
            await AnswerAsync(client, asked.Other, asked.Reply == NationCommand.Yes);
        if (asked.Subject != character.Id || !VotingNow(character.Nation))
            return;
        int nation = character.Nation, score = store.ScoresOf(character.Id).GetValueOrDefault(nation);
        switch (asked.Kind)
        {
            case NationCommand.Stand:
                bool deposed = store.Suspended(nation, character.Id, ElectionAt(nation));
                if (deposed)
                    await client.SendAsync(new NationRefuses(NationRefuses.Deposed, TimeSpan.Zero));
                bool taken = score >= ToStand && !deposed && asked.Text.Length is > 0 and <= LongestText && store.Candidates(nation, ElectionAt(nation)).All(each => each.CharacterId != character.Id)
                    && await items.PayAsync(client, -Fee) && store.Stand(nation, ElectionAt(nation), character.Id, asked.Text);
                await client.SendAsync(new CandidateAnswer(taken));
                log($"character {character.Id} stands for governor of {nation}: {taken}");
                if (taken)
                {
                    if (ElectionLaw(store.Governor(nation)?.CharacterId, character.Id, true) is { } standing)
                        await BreakAsync(client, nation, standing);
                    await ShowAsync(client, nation, character.Id);
                }
                break;
            case NationCommand.Vote when score >= ToVote && store.Vote(nation, ElectionAt(nation), account.Id, asked.Other):
                log($"character {character.Id} votes in nation {nation}");
                if (ElectionLaw(store.Governor(nation)?.CharacterId, asked.Other, false) is { } vote)
                    await BreakAsync(client, nation, vote);
                await ShowAsync(client, nation, asked.Other);
                break;
        }
    }

    /// <summary>Tells the others; the client of whoever has done it asks for all of them, and stumbles over anything that comes before.</summary>
    private Task ShowAsync(WakfuConnection client, int nation, long candidate) =>
        characters.Find(candidate) is null ? Task.CompletedTask
            : TellAsync(population.Everybody().Where(other => other != client && other.Character?.Nation == nation), language =>
            {
                Candidate[] all = CandidatesOf(nation, language);
                return new CandidateNow(all.First(each => each.Who.Id == candidate), all.Length, all.Sum(each => each.Votes));
            });

    /// <summary>Whoever governs changes something of its nation, for all to see.</summary>
    private async Task GovernAsync(WakfuConnection client, Action<int, InOffice> change)
    {
        if (client.Character is not { Nation: not 0 } character || store.Governor(character.Nation) is not { } governor || governor.CharacterId != character.Id)
            return;
        change(character.Nation, governor);
        await TellNationsAsync();
    }

    private IReadOnlyList<Protector> _protectors = [];

    /// <summary>Where a nation shuts up its outlaws.</summary>
    public Func<int, Place?> CellOf { get; set; } = _ => null;

    /// <summary>How a territory is, for its nation to see among its others.</summary>
    public Func<Protector, HeldTerritory> HoldingOf { get; set; } = protector => new(protector.Id, protector.Nation, protector.Zone);

    /// <summary>Who looks after a territory, by its number.</summary>
    /// <summary>What has to happen for a territory to be of another nation.</summary>
    public Func<int, int, Task> GiveTerritoryAsync { get; set; } = (_, _) => Task.CompletedTask;

    public IEnumerable<Protector> ProtectorsOf(int nation) => _protectors.Where(each => each.Nation == nation);

    public Protector? ProtectorOf(int id) => _protectors.FirstOrDefault(each => each.Id == id);

    /// <summary>A nation has taken or spent something. Ours: the report is of the time since the last election, whoever governs.</summary>
    public void Book(int nation, NationAccount what, long kamas)
    {
        if (nation == 0 || kamas <= 0)
            return;
        store.Book(nation, ElectionAt(nation), what, kamas);
        _booked[nation] = 0;
    }

    /// <summary>The nations whose accounts have changed since their citizens were last told.</summary>
    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, byte> _booked = new();

    private NationEconomy EconomyOf(int nation) => new(nation, store.Accounts(nation, ElectionAt(nation)));

    /// <summary>Tells the citizens what their nation has taken and spent, when it has changed.</summary>
    internal async Task TellEconomyAsync()
    {
        foreach (int nation in _booked.Keys)
            if (_booked.TryRemove(nation, out _))
            {
                await TellAsync(nation, EconomyOf(nation));
                await TellAsync(nation, NationsFor);     // with the funds of each territory, which it has forgotten
            }
    }

    /// <summary>What there is around somebody of the nation it has just joined.</summary>
    public Func<WakfuConnection, Task> Joined { get; set; } = _ => Task.CompletedTask;

    public void UseClient(string folder)
    {
        _protectors = Protector.All(folder);
        _penalties = NationLaw.All(folder);
        _ranks = NationRank.All(folder);
        foreach (var (id, nation) in store.Conquests())
            if (_protectors.FirstOrDefault(each => each.Id == id) is { } taken)
                taken.Nation = nation;
    }

    /// <summary>A territory is of another nation from now on, for all to know.</summary>
    public async Task ConquerAsync(int protector, int nation)
    {
        if (_protectors.FirstOrDefault(each => each.Id == protector) is not { } taken)
            return;
        taken.Nation = nation;
        await TellAsync(population.Everybody(), _ => new ProtectorTaken(protector, nation));
        await TellNationsAsync();
    }

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["NationJoinRequest"] = (client, body) => JoinAsync(client, body.Int());

        handlers["CandidateListRequest"] = (client, body) => ListAsync(client, body.Int());
        handlers["NationCommand"] = (client, body) => CommandAsync(client, NationCommand.Read(body));
        handlers["GovernorSpeechRequest"] = (client, body) => SpeakAsync(client, body.Text());
        handlers["GovernorTitleRequest"] = (client, body) =>
        {
            int title = body.Short();
            return GovernAsync(client, (nation, governor) => store.Govern(nation, governor with { Title = title }));
        };
        handlers["NationLawsChangeRequest"] = (client, body) => RuleAsync(client, [.. Enumerable.Range(0, Math.Clamp((int)body.Short(), 0, MostLaws)).Select(_ => body.Long())]);

        handlers["NameMinisterRequest"] = (client, body) => NameAsync(client, NameMinisterRequest.Read(body));
        handlers["TerritoryGiftRequest"] = async (client, body) =>
        {
            (int protector, int other) = (body.Int(), body.Int());
            if (client.Character is not { Nation: not 0 and var nation } character || other == nation || !All.Contains(other) || !Holds(character, Minister.Governor) || ProtectorOf(protector)?.Nation != nation)
                return;
            log($"nation {nation} gives the territory of {protector} to {other}");
            await GiveTerritoryAsync(protector, other);
        };
        handlers["DiplomacyChangeRequest"] = (client, body) => LinkAsync(client, body.Int(), (sbyte)body.Byte());
        handlers["OpinionRequest"] = (client, body) => OpineAsync(client, (sbyte)body.Byte());

        // The pages of the window on politics: what they show goes with the nations.
        // The report on the economy is no exception: a client that is given it with the window open writes the funds of the nation as nothing, and does not
        // look at them again until it is opened anew. So it has it from before, and again when it changes.
        foreach (string page in new[] { "ElectionRequest", "NationLawsRequest", "TerritoriesRequest", "DiplomacyRequest", "EconomyRequest" })
            handlers[page] = (client, _) => ShowAsync(client);
        handlers["PopularityRequest"] = async (client, _) =>
        {
            await ShowAsync(client);
            if (client.Character is { Nation: not 0 and var nation })
                await client.SendAsync(store.Survey(nation));
        };
    }

    /// <summary>Shows the nations to somebody at their board.</summary>
    public Task ReadAsync(WakfuConnection client)
    {
        IReadOnlyDictionary<int, int> citizens = characters.Citizens();
        float all = Math.Max(1, All.Sum(nation => citizens.GetValueOrDefault(nation)));
        return client.SendAsync(new NationOffers([.. All.Select(nation => new NationOffer(
            nation, 0, citizens.GetValueOrDefault(nation) / all, store.Governor(nation) is { } governor ? characters.Find(governor.CharacterId)?.Name ?? "" : "", _protectors.Count(protector => protector.Nation == nation), LinksOf(nation)))]));
    }

    private async Task JoinAsync(WakfuConnection client, int nation)
    {
        if (client.Character is not { Nation: 0 } character || !All.Contains(nation))
            return;
        if (client.Change(was => was.Id == character.Id && was.Nation == 0 ? was with { Nation = nation } : null, characters.Keep) is null)
            return;
        log($"character {character.Id} is a citizen of {nation} now");
        await ArriveAsync(client);
        await Joined(client);
    }

    /// <summary>What else somebody loses with its nation.</summary>
    public Func<WakfuConnection, Task> Lost { get; set; } = _ => Task.CompletedTask;

    /// <summary>
    /// Somebody is neutral again, to stay so or to choose another nation at the board. As who does the papers says in the client, it loses all
    /// that it has done for the nations. Ours: whoever governs leaves that too, and who had the most votes after it, if anybody, follows it.
    /// </summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        if (client.Character is not { Nation: not 0 and var nation } character)
            return;
        if (client.Change(was => was.Id == character.Id && was.Nation == nation ? was with { Nation = 0 } : null, characters.Keep) is null)
            return;
        await LeftAsync(client, nation);
    }

    /// <summary>What comes with it for whoever has left a nation already.</summary>
    public async Task LeftAsync(WakfuConnection client, int nation)
    {
        if (client.Character is not { } character)
            return;
        long rank = RankOf(character with { Nation = nation });
        store.Leave(nation, character.Id);
        log($"character {character.Id} leaves nation {nation}");
        await Lost(client);
        var now = new CitizenScore(character.Id, store.ScoresOf(character.Id));
        await client.SendAsync(now);
        await population.TellAroundAsync(client, now);
        await Joined(client);                            // first, or its client takes what the nations are to one another for news of its own
        await ArriveAsync(client);
        if (rank == 0)
            return;
        if (rank != Minister.Governor)
            await TellAsync(nation, new MinisterGone(character.Id, character.Name, rank));
        await TellAsync(nation, NationsFor);
        await TellAsync(nation, language => GovernmentOf(nation, language));
    }

    /// <summary>Tells a player how the nations are.</summary>
    public async Task ArriveAsync(WakfuConnection client)
    {
        if (_protectors.Count == 0)
            return;
        if (client.Character is { Nation: not 0 and var nation })
            await client.SendAsync(EconomyOf(nation));
        await client.SendAsync(NationsFor(client.Language));
    }

    /// <summary>Tells who comes to play while its nation votes, once.</summary>
    public Task TellVoteAsync(WakfuConnection client) => !client.IsWelcome && client.Character is { Nation: not 0 and var nation } && _begun.ContainsKey(nation)
        ? client.SendAsync(new VoteBegins(ElectionAt(nation), _voting)) : Task.CompletedTask;

    private NationsNow NationsFor(string language) => new([.. All.Select(nation => SheetOf(nation, language))]);

    private IReadOnlyDictionary<int, int> LinksOf(int nation)
    {
        IReadOnlyDictionary<int, int> links = store.Links(nation, wanted: false);
        return All.Where(other => other != nation).ToDictionary(other => other, other => links.GetValueOrDefault(other, Enemies));
    }

    private NationSheet SheetOf(int nation, string language)
    {
        InOffice? governor = store.Governor(nation);
        return new NationSheet(nation)
        {
            Voting = _voting, Between = _mandate, VotesSince = VotingNow(nation) ? ElectionAt(nation) : ElectionAt(nation) + _mandate, IsVoting = VotingNow(nation),
            Prison = CellOf(nation) is { } cell ? ((short)cell.World, cell.X, cell.Y, cell.Altitude) : default,
            Laws = LawsOf(nation), MayChangeLaws = governor is not null && IsFirstChange(nation, governor),
            Governor = governor is not null && CitizenOf(governor.CharacterId, nation) is { } who ? new Minister(who, Minister.Governor, nation, governor.Title, SaidBy(governor.CharacterId, governor.Speech, language)) : null,
            Links = LinksOf(nation), Asked = store.Links(nation, wanted: true),
            Territories = [.. _protectors.Where(protector => protector.Nation == nation).Select(protector => HoldingOf(protector))],
        };
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _looking;
        _stop.Dispose();
    }
}
