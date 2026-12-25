using System.Runtime.CompilerServices;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Marriage: the ceremony before the priest, the spouse's line and window, following and joining the spouse, and the
/// divorce. The conversations are the priest's dialog tree, which asks this class for the parts that are the server's.
/// </summary>
internal sealed class Dofus2Marriage : IDofus2System
{
    private const string Tag = "marriage";

    /// <summary>The wedding ring, which both must wear, and where rings go.</summary>
    public const int Ring = 1501;
    private static readonly int[] RingSlots = [2, 4];

    /// <summary>The priest's question to each of the two, and his answers.</summary>
    public const int Question = 7582;

    /// <summary>How many maps away one may still go to one's spouse.</summary>
    public const int Reach = 10;

    /// <summary>How long without a sign of life ends a marriage.</summary>
    public static readonly TimeSpan Patience = TimeSpan.FromDays(183);

    private const uint Declares = 1, DoesNotDeclare = 2, Asks = 3;
    private const uint Compass = CompassTypeEnum.COMPASS_TYPE_SPOUSE;

    private sealed class Wedding(Dofus2Player first, Dofus2Player second, Dofus2Npcs.Npc priest)
    {
        public Dofus2Player First { get; } = first;
        public Dofus2Player Second { get; } = second;
        public Dofus2Npcs.Npc Priest { get; } = priest;
        public long Map { get; } = first.MapId;
        /// <summary>The one who has the question on screen.</summary>
        public Dofus2Player Asked { get; set; } = first;
    }

    private static readonly object Gate = new();
    private static readonly List<Wedding> Weddings = [];
    private static readonly ConditionalWeakTable<Dofus2Player, object> Following = new(), Entered = new();

    private static Wedding? Of(Dofus2Player player)
    {
        lock (Gate) return Weddings.FirstOrDefault(w => w.First == player || w.Second == player);
    }

    // ----- who may marry ---------------------------------------------------------------------------------------

    public static bool IsMarried(Dofus2Player player) => Dofus2MarriageStore.SpouseOf(player.Character.Id) is not null;

    /// <summary>The sex of the character's spouse: 0 a man, 1 a woman, -1 without one.</summary>
    public static int SpouseSex(Dofus2Player player) => Dofus2MarriageStore.SpouseOf(player.Character.Id)?.Sex ?? -1;

    private static bool IsReady(Dofus2Player player) =>
        !IsMarried(player) && player.Fight is null && player.InWorld && player.PendingCell < 0 && !Dofus2Souls.IsGhost(player)
        && player.Inventory.Any(i => i.Gid == Ring && RingSlots.Contains(i.Position));

    /// <summary>The one who stands beside the character with a ring on, single as well.</summary>
    private static Dofus2Player? Intended(Dofus2Player player) => !IsReady(player) ? null : Dofus2World.Online
        .Where(p => p != player && p.MapId == player.MapId && p.Dialog == 0 && Beside(p, player) && Of(p) is null && !Dofus2Trades.Busy(p) && IsReady(p))
        .OrderBy(p => Dofus2Maps.Distance(p.CellId, player.CellId)).FirstOrDefault();

    /// <summary>One of the eight cells around.</summary>
    private static bool Beside(Dofus2Player one, Dofus2Player other)
    {
        var (ax, ay) = Dofus2Maps.Point(one.CellId);
        var (bx, by) = Dofus2Maps.Point(other.CellId);
        return Math.Max(Math.Abs(ax - bx), Math.Abs(ay - by)) == 1;
    }

    public static bool MayMarry(Dofus2Player player) => Intended(player) is not null;

    // ----- the ceremony ----------------------------------------------------------------------------------------

    /// <summary>"We want to marry": the priest asks the one who spoke, and then the other.</summary>
    public static async Task BeginAsync(Dofus2Player player, Dofus2Npcs.Npc priest)
    {
        if (Of(player) is not null || Intended(player) is not { } other) return;
        var wedding = new Wedding(player, other, priest);
        lock (Gate)
        {
            // Somebody else's wedding may have begun with one of them meanwhile.
            if (Of(player) is not null || Of(other) is not null) return;
            Weddings.Add(wedding);
        }
        await AskAsync(wedding, player, other);
    }

    private static async Task AskAsync(Wedding wedding, Dofus2Player asked, Dofus2Player other)
    {
        wedding.Asked = asked;
        await SayAsync(wedding, Asks, asked, other);
        await Dofus2Npcs.OpenAsync(asked, wedding.Priest, Question);
    }

    public static async Task AnswerAsync(Dofus2Player player, bool yes)
    {
        if (Of(player) is not { } wedding || wedding.Asked != player) return;
        if (!yes || !StillThere(wedding)) await CallOffAsync(wedding);
        else if (player == wedding.First) await AskAsync(wedding, wedding.Second, wedding.First);
        else
        {
            lock (Gate)
            {
                // Called off meanwhile, by whoever left.
                if (!Weddings.Remove(wedding)) return;
                Dofus2MarriageStore.Marry(wedding.First, wedding.Second);
            }
            Dofus2Log.Info(Tag, $"characters {wedding.First.Character.Id} and {wedding.Second.Character.Id} are married");
            await SayAsync(wedding, Declares, wedding.First, wedding.Second);
            await ShowAsync(wedding.First);
            await ShowAsync(wedding.Second);
        }
    }

    private static bool StillThere(Wedding w) =>
        w.First.MapId == w.Map && w.Second.MapId == w.Map && Beside(w.First, w.Second) && IsReady(w.First) && IsReady(w.Second);

    private static Task SayAsync(Wedding wedding, uint line, Dofus2Player one, Dofus2Player other) => Dofus2World.BroadcastAsync(wedding.Map,
        new EntityTalkMessage { EntityId = wedding.Priest.ActorId, TextId = line, Parameters = [one.Character.Name, other.Character.Name] });

    /// <summary>One said no, or went: the priest says so, and the question leaves the other's screen.</summary>
    private static async Task CallOffAsync(Wedding wedding)
    {
        lock (Gate)
            if (!Weddings.Remove(wedding)) return;
        await SayAsync(wedding, DoesNotDeclare, wedding.First, wedding.Second);
        if (wedding.Asked.Dialog != 0 && wedding.Asked.DialogMessage == Question) await Dofus2Npcs.CloseAsync(wedding.Asked);
    }

    // ----- the divorce -----------------------------------------------------------------------------------------

    /// <summary>Ends the character's marriage; the spouse hears of it now, or on coming back.</summary>
    public static async Task DivorceAsync(Dofus2Player player)
    {
        if (Dofus2MarriageStore.SpouseOf(player.Character.Id) is not { } spouse) return;
        var other = Online(spouse);
        Dofus2MarriageStore.End(player.Character.Id);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} divorces");
        await player.Connection.SendAsync(Dofus2Belongings.Line(0, 47, spouse.Name));
        await ShowAsync(player);
        if (other is null) Dofus2MarriageStore.TellLater(spouse.CharacterId, player.Character.Name);
        else
        {
            await other.Connection.SendAsync(Dofus2Belongings.Line(0, 47, player.Character.Name));
            await ShowAsync(other);
        }
    }

    // ----- the spouse in the social window -----------------------------------------------------------------------

    private static Dofus2Player? Online(Dofus2Spouse spouse) =>
        Dofus2World.Online.FirstOrDefault(p => p.Character.Id == spouse.CharacterId && !p.Connection.Closed);

    /// <summary>The friends' list, with the spouse for who has one: the client forgets the spouse at a list without.</summary>
    public static FriendsListMessage WithSpouse(Dofus2Player player, FriendsListMessage list) =>
        Dofus2MarriageStore.SpouseOf(player.Character.Id) is { } spouse
            ? new FriendsListWithSpouseMessage { FriendsList = list.FriendsList, Spouse = LineOf(player, spouse) } : list;

    private static FriendSpouseInformations LineOf(Dofus2Player player, Dofus2Spouse spouse)
    {
        var online = Online(spouse);
        var line = online is null ? new FriendSpouseInformations() : new FriendSpouseOnlineInformations
        {
            MapId = (uint)online.MapId, SubAreaId = (uint)Dofus2Maps.SubAreaOf(online.MapId), InFight = online.Fight is not null,
            FollowSpouse = Following.TryGetValue(player, out _), PvpEnabled = Alignments.Of(online.Character.Id).PvpOn,
        };
        var guild = Dofus2GuildStore.GuildOf(spouse.CharacterId);
        line.SpouseAccountId = (uint)spouse.AccountId;
        line.SpouseId = (uint)Dofus2Ids.Of(spouse.CharacterId);
        line.SpouseName = online?.Character.Name ?? spouse.Name;
        line.SpouseLevel = (uint)(online?.Level ?? spouse.Level);
        line.Breed = spouse.Breed;
        line.Sex = online?.Character.Sex ?? spouse.Sex;
        line.SpouseEntityLook = online is not null ? Dofus2World.LookOf(online)
            : Dofus2Looks.Character(spouse.Breed, spouse.Sex == 1, DatabaseManager.GetCharacterById(spouse.CharacterId)?.Colors ?? default);
        line.GuildInfo = new BasicGuildInformations { GuildId = (uint)(guild?.Id ?? 0), GuildName = guild?.Name ?? "" };
        line.AlignmentSide = online is null ? 0 : Dofus2Alignment.SideOf(online);
        return line;
    }

    /// <summary>Whether the character has a spouse, and the list with it.</summary>
    private static async Task ShowAsync(Dofus2Player player)
    {
        bool married = IsMarried(player);
        if (!married && Following.Remove(player)) await player.Connection.SendAsync(new CompassResetMessage { Type = Compass });
        await player.Connection.SendAsync(new SpouseStatusMessage { HasSpouse = married });
        await player.Connection.SendAsync(Dofus2Social.FriendsOf(player));
    }

    private static Task TellSpouseAsync(Dofus2Player player) =>
        Dofus2MarriageStore.SpouseOf(player.Character.Id) is { } spouse && Online(spouse) is { } other
            ? other.Connection.SendAsync(Dofus2Social.FriendsOf(other)) : Task.CompletedTask;

    // ----- following and joining ---------------------------------------------------------------------------------

    private static NetworkMessage FlagOf(Dofus2Player spouse)
    {
        var (x, y) = Dofus2Interactives.PositionOf(spouse.MapId);
        return new CompassUpdateMessage { Type = Compass, WorldX = x, WorldY = y };
    }

    private static async Task FollowAsync(Dofus2Player player, bool enable)
    {
        if (await SpouseHereAsync(player) is not { } spouse) return;
        Following.Remove(player);
        if (enable) Following.Add(player, new object());
        await player.Connection.SendAsync(enable ? FlagOf(spouse) : new CompassResetMessage { Type = Compass }, Dofus2Social.FriendsOf(player));
    }

    /// <summary>The connected spouse, or null once the character has been told why not.</summary>
    private static async Task<Dofus2Player?> SpouseHereAsync(Dofus2Player player)
    {
        if (Dofus2MarriageStore.SpouseOf(player.Character.Id) is not { } spouse)
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 38));
            return null;
        }
        if (Online(spouse) is { } other) return other;
        await player.Connection.SendAsync(Dofus2Belongings.Line(1, spouse.Sex == 1 ? 36 : 37));
        return null;
    }

    private static async Task JoinAsync(Dofus2Player player)
    {
        if (await SpouseHereAsync(player) is not { } spouse) return;
        bool wife = spouse.Character.Sex == 1;
        int refusal = 0;
        int cell = -1;
        if (player.Fight is not null || Dofus2Souls.IsGhost(player) || Shut(player.MapId)) refusal = wife ? 79 : 78;
        else if (spouse.Fight is not null || !spouse.InWorld || Dofus2Souls.IsGhost(spouse) || Shut(spouse.MapId)) refusal = wife ? 39 : 40;
        else if (Away(player.MapId, spouse.MapId) > Reach) refusal = wife ? 81 : 80;
        else if ((cell = FreeBeside(spouse)) < 0) refusal = wife ? 41 : 42;
        if (refusal != 0) await player.Connection.SendAsync(Dofus2Belongings.Line(1, refusal));
        else await Dofus2World.TeleportAsync(player, spouse.MapId, cell);
    }

    /// <summary>Where nobody comes in or goes out by a wish: dungeon rooms, houses and the tutorial.</summary>
    private static bool Shut(long map) => Dofus2Dungeons.IsRoom(map) || Dofus2EstateData.RoomOn(map) is not null || Dofus2Tutorial.Is(map);

    /// <summary>The maps between two maps; endless between two worlds.</summary>
    internal static int Away(long one, long other)
    {
        if (Dofus2Maps.WorldOf(one) != Dofus2Maps.WorldOf(other)) return int.MaxValue;
        var (ax, ay) = Dofus2Interactives.PositionOf(one);
        var (bx, by) = Dofus2Interactives.PositionOf(other);
        return Math.Abs(ax - bx) + Math.Abs(ay - by);
    }

    private static int FreeBeside(Dofus2Player spouse)
    {
        var (x, y) = Dofus2Maps.Point(spouse.CellId);
        var taken = Dofus2World.Online.Where(p => p.MapId == spouse.MapId).Select(p => p.CellId)
            .Concat(Dofus2Npcs.On(spouse.MapId).Select(n => n.Cell)).ToHashSet();
        foreach (var (dx, dy) in new[] { (1, 0), (0, 1), (-1, 0), (0, -1), (1, 1), (-1, -1), (1, -1), (-1, 1) })
            if (Dofus2Maps.CellAt(x + dx, y + dy) is >= 0 and var cell && Dofus2Maps.IsWalkable(spouse.MapId, cell) && !taken.Contains(cell)) return cell;
        return -1;
    }

    // ----- the system --------------------------------------------------------------------------------------------

    public bool Handles(Dofus2Player player, NetworkMessage message) =>
        message is FriendSpouseJoinRequestMessage or FriendSpouseFollowWithCompassRequestMessage
        || (message is LeaveDialogRequestMessage && player.DialogMessage == Question && Of(player)?.Asked == player);

    public Task HandleAsync(Dofus2Player player, NetworkMessage message) => message switch
    {
        FriendSpouseJoinRequestMessage => JoinAsync(player),
        FriendSpouseFollowWithCompassRequestMessage follow => FollowAsync(player, follow.Enable),
        // Closing the priest's question is no yes.
        LeaveDialogRequestMessage when Of(player) is { } wedding => CallOffAsync(wedding),
        _ => Task.CompletedTask,
    };

    public async Task EnterAsync(Dofus2Player player)
    {
        if (!Entered.TryAdd(player, new object())) return;
        if (Dofus2MarriageStore.Notice(player.Character.Id) is { } former)
            await player.Connection.SendAsync(Dofus2Belongings.Line(0, 47, former));
        if (Dofus2MarriageStore.SpouseOf(player.Character.Id) is { } spouse && Online(spouse) is null && DateTime.UtcNow - spouse.LastSeen > Patience)
        {
            Dofus2MarriageStore.End(player.Character.Id);
            Dofus2MarriageStore.TellLater(spouse.CharacterId, player.Character.Name);
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 223));
        }
        Dofus2MarriageStore.Seen(player);
        await ShowAsync(player);
        await TellSpouseAsync(player);
    }

    /// <summary>Who follows the character sees it move on the map of the world.</summary>
    public async Task MapShownAsync(Dofus2Player player)
    {
        if (Dofus2MarriageStore.SpouseOf(player.Character.Id) is { } spouse && Online(spouse) is { } other && Following.TryGetValue(other, out _))
            await other.Connection.SendAsync(FlagOf(player));
    }

    public Task LeaveMapAsync(Dofus2Player player) => Of(player) is { } wedding ? CallOffAsync(wedding) : Task.CompletedTask;

    public async Task ForgetAsync(Dofus2Player player)
    {
        if (Of(player) is { } wedding) await CallOffAsync(wedding);
        Dofus2MarriageStore.Seen(player);
        await TellSpouseAsync(player);
    }
}
