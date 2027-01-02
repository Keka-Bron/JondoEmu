using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server;

/// <summary>One client on the wire.</summary>
public sealed class WakfuConnection(TcpClient client, ProtocolProfile profile)
{
    private readonly NetworkStream _stream = client.GetStream();
    private volatile bool _broken;
    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<Items.OwnedItem>> _waiting = [];

    public string RemoteIp { get; } = AddressOf(client.Client.RemoteEndPoint);

    /// <summary>The address the client reached us by, so the world can be told to it as the same one.</summary>
    public string LocalIp { get; } = AddressOf(client.Client.LocalEndPoint);

    public ClientVersion? Version { get; set; }

    /// <summary>The number that went out with the key; a login that does not bring it back is not an answer to it.</summary>
    public long Salt { get; set; }

    public WakfuAccount? Account { get; set; }

    internal bool SkipsStories => IsSimulated && !Bots.SimulatedPlayers.IsAdventurer(Account!.Id);

    /// <summary>Whether the server plays at the other end of it.</summary>
    public bool IsSimulated => Account?.IsSimulated == true;

    /// <summary>
    /// Who the player is playing; null at the choice screen. It is set only to play another, or nobody: what changes of the one that is played goes by <see cref="Change"/>,
    /// for its player moves it on one thread while the end of a fight, or the clock, pays it on another.
    /// </summary>
    public Characters.WakfuCharacter? Character
    {
        get => _character;
        set
        {
            using var turn = _changing.EnterScope();
            _character = value;
        }
    }

    private readonly Lock _changing = new();
    private Characters.WakfuCharacter? _character;
    private World.DungeonRun? _run;

    /// <summary>Changes the character that is played from what it is at this moment, with nobody in between. Whoever waits for anything does it before or after, never within.</summary>
    /// <param name="how">What it becomes; null leaves it as it is, as when it is no longer the one that was meant.</param>
    /// <param name="keep">Writes it down in the same turn, so that an older one is not written after it.</param>
    /// <returns>What it is now; null when nothing has changed.</returns>
    internal Characters.WakfuCharacter? Change(Func<Characters.WakfuCharacter, Characters.WakfuCharacter?> how, Action<Characters.WakfuCharacter>? keep = null)
    {
        using var turn = _changing.EnterScope();
        if (_character is not { } was || how(was) is not { } now)
            return null;
        _character = now;
        keep?.Invoke(now);
        return now;
    }

    /// <summary>Changes how the dungeon is played, if it is still in one: who has left it is not put back.</summary>
    /// <param name="how">What it becomes; null leaves it as it is, as when it is another dungeon.</param>
    internal void ChangeRun(Func<World.DungeonRun, World.DungeonRun?> how)
    {
        using var turn = _changing.EnterScope();
        if (_run is { } was && how(was) is { } now)
            _run = now;
    }

    /// <summary>What its character has; null until the client's tables say what the items are.</summary>
    public Items.Belongings? Belongings { get; set; }

    /// <summary>The ways it is played, and which of them now.</summary>
    public Builds.CharacterBuilds? Builds { get; set; }

    /// <summary>What its character is seen with besides what it wears.</summary>
    public OutfitSheet Outfit
    {
        get => ModeratorId is long id && Character?.Id == id && Account is { Staff: true, IsSimulated: false }
            ? _outfit with { Costume = 27345, Title = 138, ShowsHat = true }
            : _outfit;
        set => _outfit = value;
    }
    private OutfitSheet _outfit = OutfitSheet.None;
    internal bool StaffMode { get; set; }
    internal long ShopVisit { get; private set; }
    internal long? ModeratorId { get; set; }

    /// <summary>Whether its character is on its mount.</summary>
    public bool Rides { get; set; }

    /// <summary>Whether its player got on a mount and has not got off since: then it rides again after whatever makes it get off.</summary>
    public bool LikesToRide { get; set; }

    /// <summary>Whether it has read what the operator says to those who come to play.</summary>
    internal bool IsWelcome { get; set; }

    /// <summary>What it has accepted from the others for finding more.</summary>
    public Protocol.Messages.Pact Pact { get; set; }

    /// <summary>The things that let its character go where others cannot, of those its client has been told.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<int, byte> Relics { get; } = [];

    /// <summary>The effects of their guilds on each of its characters that its client has been told of.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<long, IReadOnlyList<int>> FromGuild { get; } = [];

    /// <summary>The states its character has outside of fights.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<int, World.WorldState> States { get; } = [];

    internal (long Character, World.Place At, int Page)? TowerConversation { get; set; }
    internal (long Character, World.Place At, int Page)? NeutralityOffer { get; set; }

    /// <summary>The open page of Mod'Ule in this haven bag.</summary>
    internal (long Character, World.Place At, int Page)? ModuleOffer { get; set; }

    /// <summary>Who is about to take a ship, where, and by which reply: its client asks again before it leaves.</summary>
    internal (long Character, World.Place At, int Reply)? Boarding { get; set; }

    /// <summary>Where the last one it has talked to is.</summary>
    public World.Place TalksTo { get; set; }

    /// <summary>The states of whom it talks to, by their levels.</summary>
    public IReadOnlyDictionary<int, int> TargetStates { get; set; } = new Dictionary<int, int>();

    /// <summary>The emote it is doing; null when none.</summary>
    public int? Emote { get; set; }

    /// <summary>Whether what it is doing is the plain sitting down that everybody can do.</summary>
    public bool Rests { get; set; }

    internal Quests.DigSite? DigSite { get; set; }

    /// <summary>What its character has done of its quests.</summary>
    public Quests.QuestLog? Quests { get; set; }

    /// <summary>And those of the heroes that are with it, since they are.</summary>
    internal System.Collections.Concurrent.ConcurrentDictionary<long, Quests.QuestLog> HeroQuests { get; } = [];

    /// <summary>The cells of its last walk, which it may still be on.</summary>
    public IReadOnlyList<World.Place> Walk { get; set; } = [];

    /// <summary>How long each cell of that walk takes it.</summary>
    public TimeSpan WalkPace { get; set; }

    /// <summary>What its character has been given without room for it in its bags.</summary>
    public List<Items.OwnedItem> Waiting => _waiting.GetOrAdd(Character?.Id ?? 0, _ => []);

    /// <summary>Whether its client is still putting another of its characters in the place of the last one.</summary>
    public bool Changes { get; set; }

    /// <summary>Whether it has asked for yet another one meanwhile.</summary>
    public bool AsksAgain { get; set; }

    /// <summary>The dungeon it is in and how it plays it; null outside.</summary>
    public World.DungeonRun? Run
    {
        get => _run;
        set
        {
            using var turn = _changing.EnterScope();
            _run = value;
        }
    }

    /// <summary>What its blows are of what they would be, in hundredths; only the staff changes its own.</summary>
    public int Strength { get; set; } = 100;

    /// <summary>What the others see of its guild.</summary>
    public GuildMark Guild { get; set; } = GuildMark.None;

    /// <summary>Whether its friends have been told that it is here.</summary>
    public bool Greeted { get; set; }

    /// <summary>What it speaks, for the others to see beside its words.</summary>
    public SpokenLanguages Spoken { get; set; } = new(0, 2);

    /// <summary>The accounts whose words it does not want: its client only keeps the list, and shows all that reaches it.</summary>
    public IReadOnlySet<long> Ignored { get; set; } = new HashSet<long>();

    public string Language { get; set; } = "en";

    /// <summary>Another one each time it leaves a world: what was seen in the one before is seen no more.</summary>
    internal int Visit { get; set; }

    /// <summary>True once the account came in with a world ticket, not only through the login.</summary>
    public bool InWorld { get; set; }
    internal bool AwaitingWorldLoad { get; set; }

    /// <summary>Whether it has been taken somewhere else of the world that its client is still loading.</summary>
    internal bool MovedMeanwhile { get; set; }

    /// <summary>The world its character was in before this one.</summary>
    internal long? CameFrom { get; set; }

    /// <summary>Whether its client has been told that it is of the staff: it shows its tools then, with the number of everything beside its name.</summary>
    public bool Moderates { get; set; }

    /// <summary>
    /// Whoever is left in a fight when the player goes back to choose a character: all that it was, with nobody at the other
    /// end. The player finds it there when it comes in with it again, by this link or by another.
    /// </summary>
    internal WakfuConnection LeftBehind()
    {
        var left = new WakfuConnection(client, profile)
        {
            Lost = true, InWorld = true, Account = Account, Character = Character, Belongings = Belongings, Builds = Builds, Quests = Quests, Run = Run, Outfit = _outfit, Guild = Guild,
            Pact = Pact, Strength = Strength, Language = Language, Spoken = Spoken, Ignored = Ignored, Version = Version, Walk = Walk,
        };
        foreach (var (id, state) in States)
            left.States[id] = state;
        foreach (var (id, log) in HeroQuests)
            left.HeroQuests[id] = log;
        return left;
    }

    /// <summary>It is at the choice screen again: nothing of the character it was playing stays.</summary>
    public void StepOut()
    {
        (Character, Belongings, Builds, Quests, Run, Emote) = (null, null, null, null, null, null);
        NeutralityOffer = null;
        TowerConversation = null;
        ModuleOffer = null;
        Boarding = null;
        ModeratorId = null;
        StaffMode = false;
        ShopVisit++;
        (Outfit, Guild, Walk, TalksTo) = (OutfitSheet.None, GuildMark.None, [], default);
        (Rides, LikesToRide, Rests, Greeted, Changes, AsksAgain, Strength) = (false, false, false, false, false, false, 100);
        States.Clear();
        HeroQuests.Clear();
        _waiting.Clear();
    }

    /// <summary>Its link is gone. Whatever it is told from then on nobody hears; its character may still be in a fight.</summary>
    public bool Lost { get; set; }

    /// <summary>Cuts the link: the same player has come in by another one.</summary>
    public void HangUp() => client.Close();

    /// <summary>How many milliseconds the clock that this client was given is ahead of the real one: all the dates it is told go by it.</summary>
    internal long Ahead { get; private set; }

    /// <summary>The clock that this client is given, or is about to be.</summary>
    internal void GoBy(WorldClock clock) => (Ahead, _clockFrom) = (clock.Ahead, clock.Now.AddMilliseconds(-clock.Ahead));

    /// <summary>The real time when it was given that clock.</summary>
    private DateTimeOffset _clockFrom;

    /// <summary>Whoever looks over all that is sent, in the tests: the message, its bytes, how far ahead the clock of its client is and the real time when it got it.</summary>
    internal static Action<IToClient, byte[], long, DateTimeOffset>? Watch { get; set; }

    public Task<Frame?> ReadAsync(CancellationToken stop) => Frames.ReadFromClientAsync(_stream, stop);

    private static bool IsForQuests(ItemChange change) => change is QuestItemChange or AccountItemChange;

    private readonly List<(IToClient What, byte[] Frame)> _together = [];
    private int _gathering;

    /// <summary>
    /// Does something and has the client hear of all of it at once. It turns its music down for the sound of each goal and of each quest that is done, and afterwards
    /// puts it back to what it was when that sound began (cJk.a, cJn): with two of them a few milliseconds apart, as those of a quest and of its last goal are, or those of
    /// a party of heroes, the second one takes the lowered music for the real one. Each quest left it at less than half, until nothing was heard. For
    /// the same reason the ends of quests go first, then the rest of what happens with them, and then all that comes of it.
    /// </summary>
    public async Task TogetherAsync(Func<Task> what)
    {
        Interlocked.Increment(ref _gathering);
        try
        {
            await what();
        }
        finally
        {
            await _writing.WaitAsync();
            try
            {
                if (Interlocked.Decrement(ref _gathering) == 0 && _together.Count > 0)
                {
                    byte[] all = [.. _together.OrderBy(each => each.What switch
                    {
                        QuestDone done => _together.Exists(other => other.What is QuestStarted began && (began.CharacterId, began.Quest) == (done.CharacterId, done.Quest)) ? 1 : 0,
                        QuestStarted or QuestAnew or QuestFailed or QuestCount or QuestGoalDone => 1,
                        _ => 2,
                    }).SelectMany(each => each.Frame)];
                    _together.Clear();
                    await WriteAsync(all, CancellationToken.None);
                }
            }
            finally
            {
                _writing.Release();
            }
        }
    }

    private async Task WriteAsync(byte[] frames, CancellationToken stop)
    {
        if (Lost || _broken)
            return;
        try
        {
            await _stream.WriteAsync(frames, stop);
        }
        catch (Exception e) when (e is IOException or ObjectDisposedException)
        {
            _broken = true;
            client.Close();
        }
    }

    /// <summary>
    /// Tells the client something. A line that breaks here stops nothing: what was being done is done to its end, and not left with the
    /// potion drunk and without its effect; whoever reads from the line sees that it is over.
    /// </summary>
    public async Task SendAsync(IToClient message, CancellationToken stop = default)
    {
        if (Lost || _broken)
            return;
        IEnumerable<IToClient>? apart = message switch
        {
            InventoryChanges all when all.Changes.Any(IsForQuests) => InventoryChanges.Apart(all.CharacterId != 0 ? all.CharacterId : Character?.Id ?? 0, all.Changes, own => all with { Changes = own }),
            _ => null,
        };
        if (apart is not null)
        {
            foreach (IToClient each in apart)
                await SendAsync(each, stop);
            return;
        }

        if (message is WorldClock clock)
            GoBy(clock);
        var writer = new WireWriter();
        ClientTime.For(Ahead, () => message.Write(writer));
        byte[] body = writer.ToArray();
        Watch?.Invoke(message, body, Ahead, _clockFrom);
        byte[] frame = Frames.ToClient(profile.OpcodeOf(message), body);

        await _writing.WaitAsync(stop);
        try
        {
            if (Volatile.Read(ref _gathering) > 0)
                _together.Add((message, frame));
            else
                await WriteAsync(frame, stop);
        }
        finally
        {
            _writing.Release();
        }
        if (message is AccountItemChanged { Change.Kind: SwimmingAbility.Amulet } && Character is { } player && Belongings is { } bags)
            await SendAsync(new SwimmingAbility(player.Id, bags.Count(SwimmingAbility.Amulet) > 0), stop);
    }

    private static string AddressOf(EndPoint? point) =>
        point is IPEndPoint ip
            ? (ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address).ToString()
            : "127.0.0.1";
}
