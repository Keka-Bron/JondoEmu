using System.Security.Cryptography;
using System.Text;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// One simulated player of the 2.x world: a client without a screen. All it does goes through its socket as the 2.07
/// client's own messages; what it decides by it reads from the server's state, as a client reads its screen. It is one
/// task that sleeps until something is said to it or it is time for the next thing.
/// </summary>
internal sealed partial class Dofus2Bot(int number)
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(20);

    /// <summary>FightOutcomeEnum: the side that won.</summary>
    private const uint Won = 2;

    private readonly Random _dice = new();
    private readonly string _name = Dofus2Bots.NameOf(number);
    private readonly List<(long At, Func<Task> Do)> _errands = [];
    private Dofus2BotWire _wire = null!;
    private CancellationToken _stop;
    private long _characterId;
    private Dofus2BotKit.Element _element = null!;
    private DateTime _leaveAt;
    private volatile bool _leaving;

    // What the server last told it.
    private long _map;
    private int _arrivals;
    private bool _fighting, _myTurn, _blocked, _refused, _grown;
    private int _duel;

    /// <summary>On its way out: it goes once it is free.</summary>
    public bool Leaving => _leaving;

    public void LeaveSoon() => _leaving = true;

    /// <summary>Its character in the world, null while it is not there.</summary>
    internal Dofus2Player? Me => _characterId == 0 ? null : Dofus2World.Playing(_characterId);

    /// <summary>How many fights it has seen the end of.</summary>
    internal int Fights { get; private set; }

    /// <summary>Its visit, from the login port to the last save. False when it could not get in.</summary>
    public async Task<bool> LiveAsync(CancellationToken stop)
    {
        _stop = stop;
        Dofus2Player? me = null;
        try
        {
            long account = Dofus2Bots.AccountOf(number);
            if (account == 0) return false;
            if (await TicketAsync(account) is not { } pass) return false;
            using (_wire = await Dofus2BotWire.DialAsync(pass.Address, (int)pass.Port, stop))
            {
                try
                {
                    if (!await EnterAsync(pass.Ticket)) return false;
                    me = Me;
                    // A visit as players' are: from a quarter of an hour to an hour and a half.
                    _leaveAt = DateTime.UtcNow + TimeSpan.FromMinutes(_dice.Next(15, 91));
                    await PlayAsync();
                }
                catch (OperationCanceledException) { await WithdrawAsync(); }
            }
        }
        catch (OperationCanceledException) { }
        // Hung up on: another login of the account, a kick, or the server going down.
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or ObjectDisposedException) { return me is not null; }
        // The next visit waits until the server has saved this one.
        finally { if (me is not null) await Task.WhenAny(me.Gone, Task.Delay(TimeSpan.FromSeconds(5), CancellationToken.None)); }
        return true;
    }

    // ----- the way in -----------------------------------------------------------------------------------------

    /// <summary>The login port: identified with a token, as a client the launcher starts, and on to the server's ticket.</summary>
    private async Task<SelectedServerDataMessage?> TicketAsync(long account)
    {
        string token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
        ClientLaunchRegistry.RegisterToken(account, token);
        using (_wire = await Dofus2BotWire.DialAsync("127.0.0.1", Dofus2Settings.AuthPort, _stop))
        {
            if (await ExpectAsync<HelloConnectMessage>() is not { } hello) return null;
            using var key = RSA.Create();
            key.ImportSubjectPublicKeyInfo(hello.Key.Select(b => (byte)b).ToArray(), out _);
            var secret = key.Encrypt(Encoding.UTF8.GetBytes(hello.Salt + token), RSAEncryptionPadding.Pkcs1);
            await _wire.SendAsync(new IdentificationMessage
            {
                Version = new VersionExtended { Major = Dofus2Auth.ClientVersion.Major, Minor = Dofus2Auth.ClientVersion.Minor, Release = Dofus2Auth.ClientVersion.Release },
                Lang = "es", Credentials = [.. secret.Select(b => (int)(sbyte)b)], UseLoginToken = true,
            });
            if (await ExpectAsync<ServersListMessage>() is not { Servers: [var server, ..] }) return null;
            await _wire.SendAsync(new ServerSelectionMessage { ServerId = (int)server.Id });
            return await ExpectAsync<SelectedServerDataMessage>();
        }
    }

    /// <summary>The game port: its character, made the first time, and its first map.</summary>
    private async Task<bool> EnterAsync(string ticket)
    {
        await _wire.SendAsync(new AuthenticationTicketMessage { Lang = "es", Ticket = ticket });
        if (await ExpectAsync<AuthenticationTicketAcceptedMessage>() is null) return false;
        await _wire.SendAsync(new CharactersListRequestMessage());
        var answer = await ExpectAsync(m => m is CharactersListMessage or CharacterSelectedForceMessage);
        if (answer is CharacterSelectedForceMessage waiting)
        {
            // It was cut off in a fight that still goes on: straight back into it.
            Choose(Dofus2Ids.CharacterOf(waiting.Id));
            await _wire.SendAsync(new CharacterSelectedForceReadyMessage());
        }
        else
        {
            var list = answer as CharactersListMessage;
            bool born = list is { Characters.Count: 0 };
            if (born) list = await CreateAsync();
            if (list is not { Characters: [var mine, ..] }) return false;
            uint id = mine.Id;
            long character = Dofus2Ids.CharacterOf(id);
            if (character == 0) return false;
            Prepare(character, born);
            await _wire.SendAsync(new CharacterSelectionMessage { Id = (int)id });
        }
        if (await ExpectAsync<CharacterSelectedSuccessMessage>() is null) return false;
        await _wire.SendAsync(new GameContextCreateRequestMessage());
        return await PauseAsync(Patience, () => _arrivals > 0) && Me is not null;
    }

    private async Task<CharactersListMessage?> CreateAsync()
    {
        for (int attempt = 0; attempt < 4; attempt++)
        {
            // Somebody may have its name already: then it goes by another of the same kind.
            string name = attempt == 0 ? _name : Dofus2Bots.NamePrefix + (char)_dice.Next('A', 'Z' + 1)
                + string.Concat(Enumerable.Range(0, 5).Select(_ => (char)_dice.Next('a', 'z' + 1)));
            await _wire.SendAsync(Dofus2BotKit.Creation(name, _dice));
            var result = await ExpectAsync<CharacterCreationResultMessage>();
            if (result?.Result == CharacterCreationResultEnum.OK) return await ExpectAsync<CharactersListMessage>();
            if (result?.Result != CharacterCreationResultEnum.ERR_NAME_ALREADY_EXISTS)
            {
                Dofus2Bots.Journal($"{name} could not be created (reason {result?.Result})");
                return null;
            }
        }
        return null;
    }

    private DbCharacter? Choose(long character)
    {
        var row = DatabaseManager.GetCharactersByAccountId(Dofus2Bots.AccountOf(number), Dofus2Settings.CharacterServerId).FirstOrDefault(c => c.Id == character);
        _characterId = character;
        _element = Dofus2BotKit.ElementOf(row?.Breed ?? 8, number);
        return row;
    }

    /// <summary>Before it comes in: a level the first time, a place to appear, and what it wears and eats.</summary>
    private void Prepare(long character, bool born)
    {
        // Of every level, so that there is somebody for everybody; the points it brings are spent in the world.
        int level = _dice.Next(1, Dofus2Experience.MaxLevel + 1);
        if (born) DatabaseManager.SetLevelOffline(character, level);
        if (Choose(character) is { } row) level = Math.Max(1, row.Level);
        if (Dofus2BotKit.PlaceFor(level, _dice) is { } place) DatabaseManager.SetPlaceOffline(character, place.Map, place.Cell);
        Dofus2BotKit.Pack(character, level, _element, _dice);
        _grown = true;
    }

    // ----- hearing --------------------------------------------------------------------------------------------

    private async Task<T?> ExpectAsync<T>() where T : NetworkMessage => await ExpectAsync(m => m is T) as T;

    /// <summary>The first message like that, on the way in; null when none comes, or when the server says no.</summary>
    private async Task<NetworkMessage?> ExpectAsync(Func<NetworkMessage, bool> like)
    {
        while (await _wire.NextAsync(Patience, _stop) is { } message)
        {
            if (like(message)) return message;
            if (message is IdentificationFailedMessage or SelectedServerRefusedMessage or AuthenticationTicketRefusedMessage or CharacterSelectedErrorMessage)
            {
                Dofus2Bots.Journal($"{_name} was not let in: {message.GetType().Name}");
                return null;
            }
        }
        return null;
    }

    /// <summary>
    /// Lets time go by, answering what is said to it meanwhile. With something to wait for it comes back as soon as that
    /// is so, and tells whether it was.
    /// </summary>
    private async Task<bool> PauseAsync(TimeSpan time, Func<bool>? until = null)
    {
        long end = Environment.TickCount64 + (long)time.TotalMilliseconds;
        while (true)
        {
            if (until?.Invoke() == true) return true;
            long now = Environment.TickCount64;
            if (_errands.FindIndex(e => e.At <= now) is >= 0 and var due)
            {
                var errand = _errands[due];
                _errands.RemoveAt(due);
                await errand.Do();
                continue;
            }
            if (now >= end) return until is null;
            long next = _errands.Count == 0 ? end : Math.Min(end, _errands.Min(e => e.At));
            if (await _wire.NextAsync(TimeSpan.FromMilliseconds(Math.Max(1, next - now)), _stop) is { } message) await HearAsync(message);
        }
    }

    private Task PauseAsync(int least, int most) => PauseAsync(TimeSpan.FromMilliseconds(_dice.Next(least, most)));

    /// <summary>Something to do in a moment, as somebody does who has to read a window first.</summary>
    private void Soon(int least, int most, Func<Task> what) => _errands.Add((Environment.TickCount64 + _dice.Next(least, most), what));

    private async Task HearAsync(NetworkMessage message)
    {
        int me = Me?.ActorId ?? 0;
        switch (message)
        {
            case GameContextCreateMessage context:
                _fighting = context.Context == GameContextEnum.FIGHT;
                _myTurn = false;
                break;
            case CurrentMapMessage map:
                _map = map.MapId;
                await _wire.SendAsync(_fighting ? new GameContextReadyMessage { MapId = map.MapId } : new MapInformationsRequestMessage { MapId = map.MapId });
                _arrivals++;
                break;
            case GameMapNoMovementMessage:
                _blocked = true;
                break;
            case CharacterLevelUpMessage:
                _grown = true;
                break;

            case GameRolePlayPlayerFightFriendlyRequestedMessage asked when asked.TargetId == me:
                _duel = (int)asked.FightId;
                break;
            case GameRolePlayFightRequestCanceledMessage taken when taken.FightId == _duel:
                _duel = 0;
                break;
            case PartyInvitationMessage party:
                Soon(1200, 3500, async () =>
                {
                    await _wire.SendAsync(new PartyRefuseInvitationMessage { PartyId = party.PartyId });
                    await ExcuseAsync(party.FromName, "party");
                });
                break;
            case GuildInvitedMessage guild:
                Soon(1200, 3500, async () =>
                {
                    await _wire.SendAsync(new GuildInvitationAnswerMessage { Accept = false });
                    await ExcuseAsync(guild.RecruterName, "guild");
                });
                break;
            case ExchangeRequestedTradeMessage trade when trade.Target == me:
                Soon(1200, 3500, () => LeaveDialogAsync(trade.Source, "trade"));
                break;
            case ExchangeOkMultiCraftMessage craft:
                Soon(1200, 3500, () => LeaveDialogAsync(craft.OtherId, "craft"));
                break;

            case GameFightJoinMessage { IsFightStarted: false, IsSpectator: false }:
                Soon(2500, 7000, () => _fighting ? _wire.SendAsync(new GameFightReadyMessage { IsReady = true }) : Task.CompletedTask);
                break;
            case GameFightTurnStartMessage turn:
                _myTurn = turn.Id == me;
                break;
            case GameFightTurnEndMessage turn when turn.Id == me:
                _myTurn = false;
                break;
            case GameFightTurnReadyRequestMessage:
                await _wire.SendAsync(new GameFightTurnReadyMessage { IsReady = true });
                break;
            case GameActionFightNoSpellCastMessage:
                _refused = true;
                break;
            case GameFightEndMessage end:
                Fights++;
                Dofus2Bots.Fought(end.Results.Any(r => r is FightResultFighterListEntry { Outcome: Won } mine && mine.Id == me));
                break;
        }
    }

    // ----- being asked ----------------------------------------------------------------------------------------

    /// <summary>When it last explained itself to each: once is polite, at every invitation it is not.</summary>
    private readonly Dictionary<string, DateTime> _excused = [];

    /// <summary>A whisper with why not, in the other one's language.</summary>
    private async Task ExcuseAsync(string name, string why)
    {
        if (Dofus2World.Named(name) is not { Connection.Simulated: false } other || _excused.GetValueOrDefault(name) > DateTime.UtcNow.AddMinutes(-5)) return;
        _excused[name] = DateTime.UtcNow;
        await _wire.SendAsync(new ChatClientPrivateMessage { Receiver = other.Character.Name, Content = Dofus2BotTexts.Get(other.Connection.Language, why) });
    }

    private async Task LeaveDialogAsync(uint from, string why)
    {
        await _wire.SendAsync(new LeaveDialogRequestMessage());
        if (Dofus2World.OnMap(_map, from) is { } other) await ExcuseAsync(other.Character.Name, why);
    }

    // ----- the way out ----------------------------------------------------------------------------------------

    /// <summary>
    /// Called away in the middle of something: a fight is given up first, so that whoever is in it is not left waiting for
    /// somebody who will not come back.
    /// </summary>
    private async Task WithdrawAsync()
    {
        if (Me is not { Fight: not null } me) return;
        try
        {
            await _wire.SendAsync(new GameContextQuitMessage());
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (me.Fight is not null) await _wire.NextAsync(TimeSpan.FromSeconds(1), limit.Token);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or ObjectDisposedException) { }
    }
}
