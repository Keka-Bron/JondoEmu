using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Social;

/// <summary>Some players who go together.</summary>
public sealed class Party(long id, WakfuConnection leader)
{
    public long Id { get; } = id;
    public WakfuConnection Leader { get; set; } = leader;
    public List<WakfuConnection> Members { get; } = [leader];

    /// <summary>The companions some of them bring, as the others see them.</summary>
    public List<(WakfuConnection Owner, long Id, byte[] Sheet)> Followers { get; } = [];

    public int Count => Members.Count + Followers.Count;

    /// <summary>What they were last told of each other, and when.</summary>
    internal byte[] Told { get; set; } = [];
    internal DateTimeOffset ToldAt { get; set; }
}

/// <summary>The parties: who asks whom, who leads and where each one is.</summary>
public sealed class PartyHandler : IAsyncDisposable
{
    /// <summary>As many as fight together.</summary>
    public const int Most = 6;

    public Func<WakfuRules> Rules { get; init; } = () => new WakfuRules();

    private static readonly TimeSpan BetweenNews = TimeSpan.FromSeconds(2);

    /// <summary>What has not changed is only said again so often, for a client that was not ready for it.</summary>
    private static readonly TimeSpan Again = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private readonly Population _population;
    private readonly Action<string> _log;
    private readonly Dictionary<WakfuConnection, Party> _parties = [];
    private readonly Dictionary<WakfuConnection, WakfuConnection> _asked = [];

    /// <summary>The dungeons with somebody of its party in them that each one has been told of.</summary>
    private readonly Dictionary<WakfuConnection, Dictionary<long, PlaceDifficulty>> _dungeons = [];
    private readonly CancellationTokenSource _stop = new();
    private readonly Task _news;
    private long _lastId;

    public PartyHandler(Population population, Action<string> log, TimeProvider? clock = null)
    {
        (_population, _log) = (population, log);
        _news = TellNewsAsync(clock ?? TimeProvider.System);
    }

    /// <summary>All the health of a character, and what it has of it.</summary>
    public Func<WakfuConnection, int> HealthOf { get; set; } = _ => 0;

    /// <summary>The health somebody has in its fight, and the most it can have there; nothing when it is in none.</summary>
    public Func<WakfuConnection, (int Now, int Most)?> FightHealthOf { get; set; } = _ => null;

    public Func<WakfuConnection, bool> IsFighting { get; set; } = _ => false;

    public void AddTo(Dictionary<string, WakfuHandler> handlers)
    {
        handlers["PartyInviteRequest"] = (client, body) => InviteAsync(client, PartyInviteRequest.Read(body));
        handlers["PartyAnswerRequest"] = (client, body) => AnswerAsync(client, PartyAnswerRequest.Read(body));
        handlers["PartyExcludeRequest"] = (client, body) => ExcludeAsync(client, PartyMemberRequest.Read(body).Member);
        handlers["PartyLeadRequest"] = (client, body) => LeadAsync(client, PartyMemberRequest.Read(body).Member);
        handlers["PartyChatRequest"] = (client, body) =>
        {
            body.Long();                                 // its party
            return ChatHandler.SayAsync(client, ChatRequest.Read(body), (from, text) => new PartyChat(from, text), With(client));
        };
    }

    /// <summary>Whoever goes with somebody, itself among them; alone, only itself.</summary>
    public IReadOnlyList<WakfuConnection> With(WakfuConnection client)
    {
        lock (_gate)
            return _parties.TryGetValue(client, out Party? party) ? [.. party.Members] : [client];
    }

    private PartyMember SheetOf(WakfuConnection client)
    {
        WakfuCharacter character = client.Character!;
        var (health, most) = FightHealthOf(client) ?? (HealthOf(client), HealthOf(client));
        int level = Experience.LevelAt(character.Experience);
        return new PartyMember(character.AccountId, character.Id, character.Name, (short)character.Breed)
        {
            Sex = character.Sex, Fights = IsFighting(client), Level = level, EffectiveLevel = client.Builds?.Current.LevelAt(level),
            World = character.Place.World, X = character.Place.X, Y = character.Place.Y, Altitude = character.Place.Altitude, Health = health, MostHealth = most,
        };
    }

    internal int Seats(WakfuConnection client)
    {
        lock (_gate)
            return Most - (_parties.GetValueOrDefault(client)?.Count ?? 1);
    }

    internal async Task InviteAsync(WakfuConnection client, PartyInviteRequest asked)
    {
        WakfuConnection? other = asked.Name is { } name ? _population.Named(name) : _population.Everybody().FirstOrDefault(each => each.Character?.Id == asked.CharacterId);
        int error = 0;
        lock (_gate)
        {
            Party? party = _parties.GetValueOrDefault(client);
            error = other is null ? PartyError.NotThere : other == client ? PartyError.Oneself : other.StaffMode ? PartyError.Refused : _parties.GetValueOrDefault(other)?.Members.Count > 1 ? PartyError.AlreadyInParty
                : party is not null && party.Leader != client ? PartyError.NoRights : party?.Count >= Most ? PartyError.Full
                : _asked.ContainsKey(other) ? PartyError.Waiting : 0;
            if (error == 0)
                _asked[other!] = client;
        }

        await (error != 0 ? client.SendAsync(new PartyError(error)) : other!.SendAsync(new PartyInvitation(client.Character!.Name, client.Character.Id)));
    }

    private async Task AnswerAsync(WakfuConnection client, PartyAnswerRequest answer)
    {
        Party? party;
        WakfuConnection? from;
        int error = 0;
        lock (_gate)
        {
            if (!_asked.Remove(client, out from))
                return;
            party = _parties.GetValueOrDefault(from);
            if (!answer.Accepted)
                error = PartyError.Refused;
            else if (from.Character is null || client.Character is null || _parties.GetValueOrDefault(client)?.Members.Count > 1)
                error = PartyError.NotThere;
            else if ((party?.Count ?? 1) + (_parties.GetValueOrDefault(client)?.Count ?? 1) > Most)
                error = PartyError.Full;
            else
            {
                party ??= Open(from);
                party.Members.Add(client);
                // Its client is not told that it leaves the party it had with its heroes: it would send them away
                // and put the window of the party away. It takes the one it hears of next instead of its own.
                if (_parties.GetValueOrDefault(client) is { } alone)
                    party.Followers.AddRange(alone.Followers);
                _parties[client] = party;
                CompositionChanged(party);
            }
        }

        if (error != 0)
        {
            await from.SendAsync(new PartyError(error));
            return;
        }

        _log($"character {client.Character!.Id} joins party {party!.Id & uint.MaxValue}");
        await TellAllAsync(party);
        if (from!.Character is { } there && client.Character?.Place.IsWith(there.Place) != true)
            await GoOutAsync(client);
    }

    private static void CompositionChanged(Party party)
    {
        foreach (var member in party.Members)
            if (member.Run is { Competitive: true } run)
                member.Run = run with { Unranked = true };
    }

    private Party Open(WakfuConnection leader) =>
        _parties[leader] = new Party(((long)PartyUpdate.Party << 56) | (uint)Interlocked.Increment(ref _lastId), leader);

    /// <summary>Told when a player takes one along or leaves one, and so not when it leaves the game, with those that are with it now.</summary>
    public Action<WakfuConnection, IReadOnlyList<long>> Followed { get; set; } = (_, _) => { };

    /// <summary>The companions that go with somebody now.</summary>
    public IReadOnlyList<long> FollowersOf(WakfuConnection client)
    {
        lock (_gate)
            return _parties.TryGetValue(client, out Party? party) ? [.. party.Followers.Where(each => each.Owner == client).Select(each => each.Id)] : [];
    }

    /// <summary>A companion goes with its player from now on, who is in a party with it if it was in none.</summary>
    /// <returns>One of the errors of <see cref="FollowerAnswer"/>.</returns>
    public async Task<int> FollowAsync(WakfuConnection client, long id, byte[] sheet)
    {
        Party party;
        lock (_gate)
        {
            party = _parties.GetValueOrDefault(client) ?? Open(client);
            if (party.Count >= Most || party.Followers.Count(each => each.Owner == client) >= Rules().HeroesTogether || party.Followers.Exists(each => each.Id == id))
                return FollowerAnswer.FullParty;
            party.Followers.Add((client, id, sheet));
            CompositionChanged(party);
        }

        Followed(client, FollowersOf(client));
        await TellAllAsync(party);
        return FollowerAnswer.Ok;
    }

    /// <summary>A player is one of its followers now, and the one it was goes along instead.</summary>
    public async Task ChangeAsync(WakfuConnection client, long follower, long id, byte[] sheet)
    {
        Party? party;
        lock (_gate)
        {
            if (!_parties.TryGetValue(client, out party))
                return;
            int at = party.Followers.FindIndex(each => each.Owner == client && each.Id == follower);
            if (at < 0)
                return;
            party.Followers[at] = (client, id, sheet);
            if (id != follower)                          // the same one with another build or level is the same party
                CompositionChanged(party);
        }

        if (id != follower)
            Followed(client, FollowersOf(client));
        await TellAllAsync(party);
    }

    /// <summary>A companion no longer goes with its player.</summary>
    public async Task StayAsync(WakfuConnection client, long id)
    {
        List<(WakfuConnection, IToClient)> news = [];
        WakfuConnection owner;
        lock (_gate)
        {
            if (!_parties.TryGetValue(client, out Party? party) || party.Followers.FindIndex(each => each.Id == id && (each.Owner == client || party.Leader == client)) is not (>= 0 and var at))
                return;
            owner = party.Followers[at].Owner;
            party.Followers.RemoveAt(at);
            CompositionChanged(party);
            news.AddRange(party.Members.Select(member => (member, (IToClient)new PartyMembersLeft(party.Id, [id]))));
            if (party.Count == 1)
            {
                _parties.Remove(party.Members[0]);
                news.Add((party.Members[0], new PartyMembersLeft(party.Id, [party.Members[0].Character?.Id ?? 0])));
            }
        }

        Followed(owner, FollowersOf(owner));
        await Population.TellAsync(news);
    }

    /// <summary>Tells somebody again who is in its party.</summary>
    public Task TellAsync(WakfuConnection client)
    {
        Party? party;
        lock (_gate)
            _parties.TryGetValue(client, out party);
        return party is null ? Task.CompletedTask : TellAllAsync(party, client);
    }

    private Task TellAllAsync(Party party, WakfuConnection? only = null)
    {
        List<WakfuConnection> members;
        PartyUpdate update;
        lock (_gate)
        {
            members = [.. party.Members.Where(member => member.Character is not null)];
            update = new PartyUpdate(party.Id, party.Leader.Character?.Id ?? 0, [.. members.Select(member => (member.Character!.Id, SheetOf(member).Pack())), .. party.Followers.Select(each => (each.Id, each.Sheet))]);
        }

        return Population.TellAsync(members.Where(member => only is null || member == only).Select(member => (member, (IToClient)update)));
    }

    private async Task ExcludeAsync(WakfuConnection client, long member)
    {
        bool follows;
        lock (_gate)
            follows = _parties.TryGetValue(client, out Party? own) && own.Followers.Exists(each => each.Id == member);
        if (follows)
        {
            await StayAsync(client, member);
            return;
        }

        WakfuConnection? out_;
        lock (_gate)
        {
            if (!_parties.TryGetValue(client, out Party? party))
                return;
            out_ = party.Members.FirstOrDefault(each => each.Character?.Id == member);
            if (out_ is not null && out_ != client && party.Leader != client)
                out_ = null;
        }

        if (out_ is null)
            await client.SendAsync(new PartyError(PartyError.NoRights));
        else
        {
            await LeaveAsync(out_);
            Followed(out_, []);
            await GoOutAsync(out_);
        }
    }

    /// <summary>What a party is in together, such as a dungeon, is only for it: whoever goes to another or stays alone goes home.</summary>
    public Func<WakfuConnection, bool> IsInTheirs { get; set; } = _ => false;
    public Func<WakfuConnection, Task> GoHome { get; set; } = _ => Task.CompletedTask;

    private Task GoOutAsync(WakfuConnection client) => IsInTheirs(client) && !IsFighting(client) ? GoHome(client) : Task.CompletedTask;

    /// <summary>Whether somebody is alone or the one its party follows.</summary>
    public bool Leads(WakfuConnection client)
    {
        lock (_gate)
            return !_parties.TryGetValue(client, out Party? party) || party.Leader == client;
    }

    /// <summary>Somebody goes out of its party, or out of the game.</summary>
    public async Task LeaveAsync(WakfuConnection client)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            _asked.Remove(client);
            foreach (WakfuConnection asked in _asked.Where(each => each.Value == client).Select(each => each.Key).ToList())
                _asked.Remove(asked);
            _dungeons.Remove(client);                    // its client forgets them with the party
            if (!_parties.Remove(client, out Party? party))
                return;
            CompositionChanged(party);
            party.Members.Remove(client);
            long[] gone = [client.Character?.Id ?? 0, .. party.Followers.Where(each => each.Owner == client).Select(each => each.Id)];
            party.Followers.RemoveAll(each => each.Owner == client);
            news.Add((client, new PartyMembersLeft(party.Id, [gone[0]]))); // its client only puts the party away when it hears of itself
            news.AddRange(party.Members.Select(member => (member, (IToClient)new PartyMembersLeft(party.Id, gone))));
            if (party.Count == 1)
            {
                _parties.Remove(party.Members[0]);
                _dungeons.Remove(party.Members[0]);
                news.Add((party.Members[0], new PartyMembersLeft(party.Id, [party.Members[0].Character?.Id ?? 0])));
                party.Members.Clear();
            }
            else if (party.Leader == client && party.Members.Count > 0)
            {
                party.Leader = party.Members[0];
                news.AddRange(party.Members.Select(member => (member, (IToClient)new PartyLeader(party.Leader.Character!.Id, gone[0]))));
            }
        }

        await Population.TellAsync(news);
    }

    private async Task LeadAsync(WakfuConnection client, long member)
    {
        Party? led = null;
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (_parties.TryGetValue(client, out Party? party) && party.Leader == client && party.Members.FirstOrDefault(each => each.Character?.Id == member) is { } next)
            {
                led = party;
                party.Leader = next;
                news.AddRange(party.Members.Select(each => (each, (IToClient)new PartyLeader(member, client.Character!.Id))));
            }
        }

        await (news.Count > 0 ? Population.TellAsync(news) : client.SendAsync(new PartyError(PartyError.NoRights)));
        if (led is not null)
            await TellAllAsync(led);                     // the crown is only drawn again with the whole of it
    }

    /// <summary>What each of a party has not heard yet of the dungeons the others are in.</summary>
    private List<(WakfuConnection, IToClient)> DungeonNews(Party party, List<WakfuConnection> members)
    {
        Dictionary<long, PlaceDifficulty> open = [];
        foreach (WakfuConnection member in members.OrderBy(each => each != party.Leader))
            if (member.Run is { } run)
                open.TryAdd(member.Character!.Place.World, run.Sheet);
        List<(WakfuConnection, IToClient)> news = [];
        foreach (WakfuConnection member in members)
        {
            if (!_dungeons.TryGetValue(member, out var told))
                _dungeons[member] = told = [];
            news.AddRange(told.Keys.Where(world => !open.ContainsKey(world)).Select(world => (member, (IToClient)new PartyDungeonOver(world))));
            news.AddRange(open.Where(each => told.GetValueOrDefault(each.Key) != each.Value).Select(each => (member, (IToClient)new PartyDungeon(each.Key, each.Value))));
            _dungeons[member] = new(open);
        }

        return news;
    }

    /// <summary>Tells each party where its members are.</summary>
    private async Task TellNewsAsync(TimeProvider clock)
    {
        using var timer = new PeriodicTimer(BetweenNews, clock);
        try
        {
            await timer.EachAsync(async () =>
            {
                List<(WakfuConnection, IToClient)> news = [];
                lock (_gate)
                    foreach (Party party in _parties.Values.Distinct())
                    {
                        List<WakfuConnection> members = [.. party.Members.Where(member => member.Character is not null)];
                        var update = new PartyUpdate(party.Id, 0, [.. members.Select(member => (member.Character!.Id, SheetOf(member).PackNews())),
                            .. party.Followers.Where(each => each.Id > 0 && members.Contains(each.Owner)).Select(each => (each.Id, SheetOf(each.Owner).PackPlace()))]);
                        var said = new WireWriter();
                        update.Write(said);
                        byte[] bytes = said.ToArray();
                        DateTimeOffset now = clock.GetUtcNow();
                        if (now - party.ToldAt >= Again || !bytes.AsSpan().SequenceEqual(party.Told))
                        {
                            (party.Told, party.ToldAt) = (bytes, now);
                            news.AddRange(members.Select(member => (member, (IToClient)update)));
                        }

                        news.AddRange(DungeonNews(party, members));
                    }

                await Population.TellAsync(news);
            }, _stop.Token);
        }
        catch (OperationCanceledException)
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        await _stop.CancelAsync();
        await _news;
        _stop.Dispose();
    }
}
