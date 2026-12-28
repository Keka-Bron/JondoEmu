using System.Net;
using System.Net.Sockets;
using Jondo.Wakfu.Protocol;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Protocol.Wire;

namespace Jondo.Wakfu.Server;

/// <summary>One client on the wire.</summary>
public sealed class WakfuConnection
{
    private readonly TcpClient _client;
    private readonly ProtocolProfile _profile;
    private readonly NetworkStream _stream;
    private readonly WakfuConnection? _leader;

    public WakfuConnection(TcpClient client, ProtocolProfile profile)
    {
        (_client, _profile, _stream) = (client, profile, client.GetStream());
        RemoteIp = AddressOf(client.Client.RemoteEndPoint);
        LocalIp = AddressOf(client.Client.LocalEndPoint);
    }

    // A follower has an independent character, inventory and journal. Never swap
    // the leader while a quest awaits a database write or sends a notification.
    internal WakfuConnection(WakfuConnection leader, Characters.WakfuCharacter hero,
        Items.Belongings? bags, Quests.QuestLog journal)
    {
        _leader = leader;
        (_client, _profile, _stream) = (leader._client, leader._profile, leader._stream);
        (RemoteIp, LocalIp) = (leader.RemoteIp, leader.LocalIp);
        (Account, Character, Belongings, Quests, Run) = (leader.Account, hero, bags, journal, leader.Run);
    }

    internal bool IsFollower => _leader is not null;
    internal IReadOnlyList<Characters.WakfuCharacter> BeforeQuest { get; init; } = [];

    private readonly SemaphoreSlim _writing = new(1, 1);
    private readonly System.Collections.Concurrent.ConcurrentDictionary<long, List<Items.OwnedItem>> _waiting = [];

    public string RemoteIp { get; }

    /// <summary>The address the client reached us by, so the world can be told to it as the same one.</summary>
    public string LocalIp { get; }

    public ClientVersion? Version { get; set; }

    /// <summary>The number that went out with the key; a login that does not bring it back is not an answer to it.</summary>
    public long Salt { get; set; }

    public WakfuAccount? Account { get; set; }

    internal bool SkipsStories => IsSimulated && !Bots.SimulatedPlayers.IsAdventurer(Account!.Id);

    /// <summary>Whether the server plays at the other end of it.</summary>
    public bool IsSimulated => Account?.IsSimulated == true;

    /// <summary>Who the player is playing; null at the choice screen.</summary>
    public Characters.WakfuCharacter? Character { get; set; }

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

    /// <summary>Whether it has read what the operator says to those who come to play.</summary>
    internal bool IsWelcome { get; set; }

    /// <summary>What it has accepted from the others for finding more.</summary>
    public Protocol.Messages.Pact Pact { get; set; }

    /// <summary>The states its character has outside of fights.</summary>
    public System.Collections.Concurrent.ConcurrentDictionary<int, World.WorldState> States { get; } = [];

    /// <summary>Where the last one it has talked to is.</summary>
    internal (long Character, World.Place At)? ModuleOffer { get; set; }
    internal (long Character, World.Place At, int Reply)? Boarding { get; set; }
    public World.Place TalksTo { get; set; }

    /// <summary>The emote it is doing; null when none.</summary>
    public int? Emote { get; set; }

    /// <summary>Whether what it is doing is the plain sitting down that everybody can do.</summary>
    public bool Rests { get; set; }

    /// <summary>What its character has done of its quests.</summary>
    public Quests.QuestLog? Quests { get; set; }

    /// <summary>The cells of its last walk, which it may still be on.</summary>
    public IReadOnlyList<World.Place> Walk { get; set; } = [];

    /// <summary>What its character has been given without room for it in its bags.</summary>
    public List<Items.OwnedItem> Waiting => _waiting.GetOrAdd(Character?.Id ?? 0, _ => []);

    /// <summary>Whether its client is still putting another of its characters in the place of the last one.</summary>
    public bool Changes { get; set; }

    /// <summary>Whether it has asked for yet another one meanwhile.</summary>
    public bool AsksAgain { get; set; }

    /// <summary>The dungeon it is in and how it plays it; null outside.</summary>
    public World.DungeonRun? Run { get; set; }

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

    /// <summary>True once the account came in with a world ticket, not only through the login.</summary>
    public bool InWorld { get; set; }
    internal bool AwaitingWorldLoad { get; set; }

    /// <summary>It is at the choice screen again: nothing of the character it was playing stays.</summary>
    public void StepOut()
    {
        (Character, Belongings, Builds, Quests, Run, Emote) = (null, null, null, null, null, null);
        ModuleOffer = null;
        Boarding = null;
        ModeratorId = null;
        StaffMode = false;
        ShopVisit++;
        (Outfit, Guild, Walk, TalksTo) = (OutfitSheet.None, GuildMark.None, [], default);
        (Rides, Rests, Greeted, Changes, AsksAgain, Strength) = (false, false, false, false, false, 100);
        States.Clear();
        _waiting.Clear();
    }

    /// <summary>Its link is gone. Whatever it is told from then on nobody hears; its character may still be in a fight.</summary>
    public bool Lost { get; set; }

    /// <summary>Cuts the link: the same player has come in by another one.</summary>
    public void HangUp() => _client.Close();

    public Task<Frame?> ReadAsync(CancellationToken stop) => Frames.ReadFromClientAsync(_stream, stop);

    private static bool IsForQuests(ItemChange change) => change is QuestItemChange or AccountItemChange;

    public async Task SendAsync(IToClient message, CancellationToken stop = default)
    {
        if (Lost)
            return;
        if (_leader is { } leader)
        {
            // Only account-wide and character-addressed updates belong on the shared
            // transport. The leader alone plays scenes and operates the open windows.
            if (message is InventoryChanges changes)
                await leader.SendAsync(new HeroInventoryChanges(Character!.Id, changes.Changes), stop);
            else if (message is QuestStarted or QuestGoalDone or QuestCount or QuestVariable or QuestDone
                or QuestFailed or QuestAnew or QuestFollowed or ExperienceGain or SpellsLearned
                or CitizenScore or PurseChanged or QuestItemChanges or AccountItemChanged)
                await leader.SendAsync(message, stop);
            return;
        }
        IEnumerable<IToClient>? apart = message switch
        {
            InventoryChanges all when all.Changes.Any(IsForQuests) => InventoryChanges.Apart(Character?.Id ?? 0, all.Changes, own => all with { Changes = own }),
            HeroInventoryChanges all when all.Changes.Any(IsForQuests) => InventoryChanges.Apart(all.CharacterId, all.Changes, own => all with { Changes = own }),
            _ => null,
        };
        if (apart is not null)
        {
            foreach (IToClient each in apart)
                await SendAsync(each, stop);
            return;
        }

        var writer = new WireWriter();
        message.Write(writer);
        byte[] frame = Frames.ToClient(_profile.OpcodeOf(message), writer.ToArray());

        await _writing.WaitAsync(stop);
        try
        {
            await _stream.WriteAsync(frame, stop);
        }
        finally
        {
            _writing.Release();
        }
    }

    private static string AddressOf(EndPoint? point) =>
        point is IPEndPoint ip
            ? (ip.Address.IsIPv4MappedToIPv6 ? ip.Address.MapToIPv4() : ip.Address).ToString()
            : "127.0.0.1";
}
