using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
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
}

/// <summary>The parties: who asks whom, who leads and where each one is.</summary>
public sealed class PartyHandler : IAsyncDisposable
{
    /// <summary>As many as fight together.</summary>
    public const int Most = 6;

    private static readonly TimeSpan BetweenNews = TimeSpan.FromSeconds(2);

    private readonly Lock _gate = new();
    private readonly Population _population;
    private readonly Action<string> _log;
    private readonly Dictionary<WakfuConnection, Party> _parties = [];
    private readonly Dictionary<WakfuConnection, WakfuConnection> _asked = [];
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

    private PartyMember SheetOf(WakfuConnection client, bool leads)
    {
        WakfuCharacter character = client.Character!;
        int health = HealthOf(client);
        return new PartyMember(character.AccountId, character.Id, character.Name, (short)character.Breed)
        {
            Leads = leads, Fights = IsFighting(client), Level = Experience.LevelAt(character.Experience),
            World = character.Place.World, X = character.Place.X, Y = character.Place.Y, Altitude = character.Place.Altitude, Health = health, MostHealth = health,
        };
    }

    private async Task InviteAsync(WakfuConnection client, PartyInviteRequest asked)
    {
        WakfuConnection? other = asked.Name is { } name ? _population.Named(name) : _population.Everybody().FirstOrDefault(each => each.Character?.Id == asked.CharacterId);
        int error = 0;
        lock (_gate)
        {
            Party? party = _parties.GetValueOrDefault(client);
            error = other is null ? PartyError.NotThere : other == client ? PartyError.Oneself : _parties.ContainsKey(other) ? PartyError.AlreadyInParty
                : party is not null && party.Leader != client ? PartyError.NoRights : party?.Members.Count >= Most ? PartyError.Full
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
            else if (from.Character is null || client.Character is null || _parties.ContainsKey(client))
                error = PartyError.NotThere;
            else if (party?.Members.Count >= Most)
                error = PartyError.Full;
            else
            {
                party ??= _parties[from] = new Party(((long)PartyUpdate.Party << 56) | (uint)Interlocked.Increment(ref _lastId), from);
                party.Members.Add(client);
                _parties[client] = party;
            }
        }

        if (error != 0)
        {
            await from.SendAsync(new PartyError(error));
            return;
        }

        _log($"character {client.Character!.Id} joins party {party!.Id & uint.MaxValue}");
        await TellAllAsync(party);
    }

    private Task TellAllAsync(Party party)
    {
        List<WakfuConnection> members;
        PartyUpdate update;
        lock (_gate)
        {
            members = [.. party.Members.Where(member => member.Character is not null)];
            update = new PartyUpdate(party.Id, party.Leader.Character?.Id ?? 0, [.. members.Select(member => (member.Character!.Id, SheetOf(member, member == party.Leader).Pack()))]);
        }

        return Population.TellAsync(members.Select(member => (member, (IToClient)update)));
    }

    private async Task ExcludeAsync(WakfuConnection client, long member)
    {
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
            await LeaveAsync(out_);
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
            if (!_parties.Remove(client, out Party? party))
                return;
            party.Members.Remove(client);
            long gone = client.Character?.Id ?? 0;
            news.Add((client, new PartyOver(party.Id)));
            news.AddRange(party.Members.Select(member => (member, (IToClient)new PartyMembersLeft(party.Id, [gone]))));
            if (party.Members.Count == 1)
            {
                _parties.Remove(party.Members[0]);
                news.Add((party.Members[0], new PartyOver(party.Id)));
                party.Members.Clear();
            }
            else if (party.Leader == client)
            {
                party.Leader = party.Members[0];
                news.AddRange(party.Members.Select(member => (member, (IToClient)new PartyLeader(party.Leader.Character!.Id, gone))));
            }
        }

        await Population.TellAsync(news);
    }

    private async Task LeadAsync(WakfuConnection client, long member)
    {
        List<(WakfuConnection, IToClient)> news = [];
        lock (_gate)
        {
            if (_parties.TryGetValue(client, out Party? party) && party.Leader == client && party.Members.FirstOrDefault(each => each.Character?.Id == member) is { } next)
            {
                party.Leader = next;
                news.AddRange(party.Members.Select(each => (each, (IToClient)new PartyLeader(member, client.Character!.Id))));
            }
        }

        await (news.Count > 0 ? Population.TellAsync(news) : client.SendAsync(new PartyError(PartyError.NoRights)));
    }

    /// <summary>Tells each party where its members are.</summary>
    private async Task TellNewsAsync(TimeProvider clock)
    {
        using var timer = new PeriodicTimer(BetweenNews, clock);
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                List<(WakfuConnection, IToClient)> news = [];
                lock (_gate)
                    foreach (Party party in _parties.Values.Distinct())
                    {
                        List<WakfuConnection> members = [.. party.Members.Where(member => member.Character is not null)];
                        var update = new PartyUpdate(party.Id, 0, [.. members.Select(member => (member.Character!.Id, SheetOf(member, false).PackNews()))]);
                        news.AddRange(members.Select(member => (member, (IToClient)update)));
                    }

                await Population.TellAsync(news);
            }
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
