using System.Collections;
using System.Runtime.CompilerServices;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Whispers, friends, ignored characters, who-is, away, smileys, moods, emotes and the way a character faces.</summary>
internal sealed partial class Dofus2Social : IDofus2System
{
    private const string Tag = "social";

    /// <summary>The friends and enemies of each account in this game: those of the 3.x versions are other lists.</summary>
    internal static readonly ContactBook Friends = new(() => Dofus2Ledger.ConnectionString);

    /// <summary>What lasts as long as the character is connected.</summary>
    internal sealed class Presence
    {
        /// <summary>The lists that go out only once have gone out.</summary>
        public bool Entered { get; set; }

        /// <summary>Its friends were last told that it was fighting.</summary>
        public bool ShownFighting { get; set; }

        /// <summary>Away: whispers do not reach it. Invisible: only its friends know it is connected.</summary>
        public bool Away { get; set; }

        public bool Invisible { get; set; }

        /// <summary>The smiley its friends see beside its name, -1 for none.</summary>
        public int Mood { get; set; } = -1;

        /// <summary>The emote it holds (sitting, an aura), 0 for none, and since when.</summary>
        public int Emote { get; set; }

        public double EmoteSince { get; set; }

        public DateTime LastEmote { get; set; }

        /// <summary>The aura around it, 0 for none.</summary>
        public int Aura { get; set; }
    }

    private static readonly ConditionalWeakTable<Dofus2Player, Presence> Presences = new();

    internal static Presence Of(Dofus2Player player) => Presences.GetOrCreateValue(player);

    private static Dictionary<int, Emoticon> _emoticons = [];
    private static HashSet<int> _smileys = [];
    private static Dictionary<int, int> _superAreas = [];

    /// <summary>An emote of the client's table; <paramref name="Holds"/>: it goes on until something else ends it; <paramref name="Drawn"/>: it has an icon.</summary>
    private sealed record Emoticon(int Id, bool Holds, bool Aura, bool Drawn);

    public static void Open(string clientFolder)
    {
        IEnumerable<IDictionary<string, object?>> Read(string table) =>
            D2oFile.Open(Path.Combine(clientFolder, "data", "common", table + ".d2o")).ReadAll();
        _emoticons = Read("Emoticons").Select(e => new Emoticon(Convert.ToInt32(e["id"]), Convert.ToBoolean(e["persistancy"]), Convert.ToBoolean(e["aura"]),
                File.Exists(Path.Combine(clientFolder, "content", "gfx", "emotes", e["id"] + ".png"))))
            .ToDictionary(e => e.Id);
        _smileys = Read("Smileys").Where(s => Convert.ToBoolean(s["forPlayers"])).Select(s => Convert.ToInt32(s["id"])).ToHashSet();
        _superAreas = Read("Areas").ToDictionary(a => Convert.ToInt32(a["id"]), a => Convert.ToInt32(a["superAreaId"]));
    }

    public bool Handles(Dofus2Player player, NetworkMessage message) => message switch
    {
        // The guild's channel is the guilds' own; the world gives back here what nobody took.
        ChatClientMultiMessage => true,
        ChatClientPrivateMessage or ChatSmileyRequestMessage or MoodSmileyRequestMessage => true,
        FriendsGetListMessage or FriendAddRequestMessage or FriendDeleteRequestMessage or FriendJoinRequestMessage => true,
        FriendSetWarnOnConnectionMessage or FriendSetWarnOnLevelGainMessage => true,
        IgnoredGetListMessage or IgnoredAddRequestMessage or IgnoredDeleteRequestMessage => true,
        ContactLookRequestByIdMessage or BasicWhoIsRequestMessage or BasicWhoAmIRequestMessage or NumericWhoIsRequestMessage => true,
        BasicSetAwayModeRequestMessage or EmotePlayRequestMessage or GameMapChangeOrientationRequestMessage => true,
        _ => false,
    };

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        ChatClientMultiMessage chat => SayAsync(player, chat),
        ChatClientPrivateMessage whisper => WhisperAsync(player, whisper),
        ChatSmileyRequestMessage smiley => SmileAsync(player, smiley.SmileyId),
        MoodSmileyRequestMessage mood => SetMoodAsync(player, mood.SmileyId),
        FriendsGetListMessage => player.Connection.SendAsync(FriendsOf(player)),
        FriendAddRequestMessage add => AddFriendAsync(player, add.Name),
        FriendDeleteRequestMessage delete => DeleteFriendAsync(player, delete.Name),
        FriendJoinRequestMessage join => JoinAsync(player, join.Name),
        FriendSetWarnOnConnectionMessage warn => WarnOnConnectionAsync(player, warn.Enable),
        FriendSetWarnOnLevelGainMessage warn => WarnOnLevelGainAsync(player, warn.Enable),
        IgnoredGetListMessage => player.Connection.SendAsync(EnemiesOf(player)),
        IgnoredAddRequestMessage add => IgnoreAsync(player, add.Name, add.Session),
        IgnoredDeleteRequestMessage delete => UnignoreAsync(player, delete.Name, delete.Session),
        ContactLookRequestByIdMessage look => ShowContactAsync(player, look),
        BasicWhoIsRequestMessage who => WhoIsAsync(player, who.Search),
        BasicWhoAmIRequestMessage => player.Connection.SendAsync(CardOf(player, self: true)),
        NumericWhoIsRequestMessage who => NumericWhoIsAsync(player, who.PlayerId),
        BasicSetAwayModeRequestMessage away => SetAwayAsync(player, away.Enable, away.Invisible),
        EmotePlayRequestMessage emote => PlayEmoteAsync(player, (int)emote.EmoteId),
        GameMapChangeOrientationRequestMessage turn => TurnAsync(player, (int)turn.Direction),
        _ => Task.CompletedTask,
    };

    public async Task EnterAsync(Dofus2Player player)
    {
        var presence = Of(player);
        if (presence.Entered) return;
        presence.Entered = true;
        long account = player.Connection.AccountId;
        await player.Connection.SendAsync(
            new EmoteListMessage { EmoteIds = EmotesOf(player).Select(id => (uint)id).ToList() },
            new FriendWarnOnConnectionStateMessage { Enable = Friends.WarnsOnConnection(account) },
            new FriendWarnOnLevelGainStateMessage { Enable = WarnsOnLevelGain(account) });
        int friends = Friends.ContactsOf(account).Count(other => Playing(other) is { } friend && Visible(friend, account));
        if (friends > 0) await InformAsync(player, Notice, FriendsConnected, friends.ToString());
        await TellConnectionAsync(player);
    }

    public async Task MapShownAsync(Dofus2Player player)
    {
        await RestAsync(player);
        await ShowStateAsync(player, fighting: false);
    }

    public Task LeaveMapAsync(Dofus2Player player)
    {
        Of(player).Emote = 0;
        return Task.CompletedTask;
    }

    /// <summary>A fight takes the player off its map: it gets up, and its life stops coming back.</summary>
    internal static async Task FightBeginsAsync(Dofus2Player player)
    {
        Of(player).Emote = 0;
        await Dofus2World.LeaveForFightAsync(player);
        await EndRestAsync(player);
        await ShowStateAsync(player, fighting: true);
    }

    public async Task ForgetAsync(Dofus2Player player)
    {
        // The same account may be back already, on a newer connection.
        if (!Of(player).Entered || Playing(player.Connection.AccountId) is not null) return;
        await RefreshListsAsync(player.Connection.AccountId);
        Friends.ForgetSession(player.Connection.AccountId);
    }

    /// <summary>The character of an account that is connected with this client, or null.</summary>
    private static Dofus2Player? Playing(long accountId) => accountId <= 0 ? null
        : Dofus2World.Online.FirstOrDefault(p => p.Connection.AccountId == accountId && !p.Connection.Closed && Of(p).Entered);

    /// <summary>An invisible character is there for its friends only.</summary>
    private static bool Visible(Dofus2Player player, long toAccount) =>
        !Of(player).Invisible || player.Connection.AccountId == toAccount || Friends.IsContact(player.Connection.AccountId, toAccount);

    /// <summary>
    /// The account behind what a player types: a connected character, a character that is not, or an account's
    /// nickname (all the social window itself knows somebody by). A "*" before it asks for a nickname. 0 when nobody.
    /// </summary>
    private static long AccountOf(string typed)
    {
        var name = typed.Trim();
        if (name.StartsWith('*')) return DatabaseManager.AccountIdOfNickname(name[1..]);
        if (name.Length == 0) return 0;
        if (Dofus2World.Named(name) is { } online) return online.Connection.AccountId;
        return Dofus2Roster.AccountOfName(name) is > 0 and var account ? account : DatabaseManager.AccountIdOfNickname(name);
    }

    /// <summary>The account of a line of the social window, which is known by its nickname.</summary>
    private static long ListedAccount(string name) =>
        DatabaseManager.AccountIdOfNickname(name.Trim()) is > 0 and var account ? account : AccountOf(name);

    private static string NicknameOf(long accountId) =>
        Playing(accountId)?.Connection.AccountNickname ?? DatabaseManager.GetAccountById(accountId)?.Nickname ?? "";

    private const uint Notice = 0, Error = 1;

    /// <summary>Texts of the client's InfoMessages table, by their id within their type.</summary>
    private const uint AwayOn = 37, AwayOff = 38, InvisibleOn = 50, InvisibleOff = 51, YouAreAway = 72, NotOnThisChannel = 114,
        WaitBeforeWriting = 115, NovicesOnly = 139, FriendConnected = 143, FriendsConnected = 197;

    private const uint WasAway = 14, NotConnected = 211, CannotBeReachedNow = 212, TooFar = 213;

    private static Task InformAsync(Dofus2Player player, uint type, uint id, params string[] parameters) =>
        player.Connection.SendAsync(new TextInformationMessage { MsgType = type, MsgId = id, Parameters = [.. parameters] });

    /// <summary>A line of the server's own, which the client has no text for.</summary>
    private static Task TellAsync(Dofus2Player player, string text) => InformAsync(player, Notice, 0, text);
}
