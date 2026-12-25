using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// The social windows and the chat of the 2.07 client: what each request is answered with, and who else hears of it.
/// The players are real server side ones on a loopback socket. Without the client's files it checks nothing.
/// </summary>
public sealed class Dofus2SocialTests
{
    private const long OutOfIncarnam = 84674563;
    private const uint General = 0, Team = 1, Alignment = 3, Party = 4, Sales = 5, Seek = 6, Novices = 7, Staff = 8, Whispers = 9, Arena = 13;
    private const int Sit = 1, UnownedEmote = 22;

    private static readonly SemaphoreSlim Once = new(1, 1);
    private static bool? _ready;

    private static async Task<bool> ReadyAsync()
    {
        await Once.WaitAsync();
        try
        {
            if (_ready is { } known) return known;
            if (Dofus2Maps.FindClient() is not { } client) return (_ready = false).Value;
            Dofus2Log.Verbose = false;
            Dofus2Maps.Open(client);
            Dofus2Spells.Open(client);
            Dofus2Monsters.Open(client);
            Dofus2Items.Open(client);
            Dofus2Interactives.Open(client);
            Dofus2Npcs.Open(client);
            Dofus2Social.Open(client);
            DatabaseManager.EnsureAuthDatabase();
            return (_ready = true).Value;
        }
        finally { Once.Release(); }
    }

    /// <summary>A character of a new account, and everything its client has been sent.</summary>
    private sealed class Someone : IDisposable
    {
        private readonly TcpClient _client;
        private readonly List<byte> _pending = [];

        public required Dofus2Player Player { get; init; }
        public string Name => Player.Character.Name;
        public string Nickname => Player.Connection.AccountNickname;
        public long Account => Player.Connection.AccountId;

        public static async Task<Someone> ComeAsync(long map = 0, bool enter = true)
        {
            string tail = string.Concat(RandomNumberGenerator.GetBytes(9).Select(b => (char)('a' + b % 26)));
            Assert.True(DatabaseManager.RegisterNewAccount("s" + tail, Convert.ToHexString(RandomNumberGenerator.GetBytes(8)), "n" + tail, "127.0.0.1", out var error), error);
            long account = DatabaseManager.AccountIdOfNickname("n" + tail);
            string name = char.ToUpperInvariant(tail[0]) + tail[1..];
            var start = Dofus2World.StartPosition;
            long id = DatabaseManager.CreateCharacter(account, Dofus2Settings.CharacterServerId, name, 8, 0, 0, [-1, -1, -1, -1, -1], start.MapId, 1, 0, 0, [], start.CellId);
            Assert.NotEqual(0, id);
            return await ComeBackAsync(account, "n" + tail, id, map, enter);
        }

        public static async Task<Someone> ComeBackAsync(long account, string nickname, long character, long map = 0, bool enter = true)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var client = new TcpClient();
            var accepting = listener.AcceptTcpClientAsync();
            await client.ConnectAsync(IPAddress.Loopback, ((IPEndPoint)listener.LocalEndpoint).Port);
            var connection = new Dofus2Connection(await accepting, "test") { AccountId = account, AccountNickname = nickname };
            listener.Stop();
            connection.Player = Dofus2World.Load(connection, DatabaseManager.GetCharacterById(character)!);
            var someone = new Someone(client) { Player = connection.Player };
            if (map > 0) (someone.Player.MapId, someone.Player.CellId) = (map, Dofus2Maps.NearestWalkable(map, 300));
            if (enter) await someone.EnterAsync();
            return someone;
        }

        private Someone(TcpClient client) => _client = client;

        public async Task EnterAsync()
        {
            await SendAsync(new GameContextCreateRequestMessage());
            await SendAsync(new MapInformationsRequestMessage { MapId = (uint)Player.MapId });
        }

        public Task SendAsync(NetworkMessage message) => Dofus2World.HandleAsync(Player.Connection, message);

        /// <summary>What it was sent since the last time.</summary>
        public async Task<List<NetworkMessage>> HeardAsync()
        {
            const string end = "end of what was sent";
            await Player.Connection.SendAsync(new BasicWhoIsNoMatchMessage { Search = end });
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            var heard = new List<NetworkMessage>();
            var buffer = new byte[8192];
            while (true)
            {
                int read = await _client.GetStream().ReadAsync(buffer, limit.Token);
                Assert.NotEqual(0, read);
                _pending.AddRange(buffer.AsSpan(0, read).ToArray());
                var frames = new List<(ushort Id, byte[] Body)>();
                _pending.RemoveRange(0, MessageFraming.Unpack(_pending.ToArray(), frames));
                foreach (var (id, body) in frames)
                    if (MessageFraming.Read(id, body) is { } message) heard.Add(message);
                if (heard.LastOrDefault() is BasicWhoIsNoMatchMessage { Search: end }) return heard[..^1];
            }
        }

        public async Task<T> AnswerAsync<T>(NetworkMessage request) where T : NetworkMessage
        {
            await HeardAsync();
            await SendAsync(request);
            return Assert.Single((await HeardAsync()).OfType<T>());
        }

        public void Dispose()
        {
            Dofus2World.Leave(Player.Connection);
            Player.Connection.Close();
            _client.Dispose();
        }
    }

    private static bool Says(IEnumerable<NetworkMessage> heard, uint type, uint id) =>
        heard.OfType<TextInformationMessage>().Any(t => t.MsgType == type && t.MsgId == id);

    private static ChatClientMultiMessage Line(uint channel, string text = "hola") => new() { Channel = channel, Content = text };

    private static ChatClientPrivateMessage To(string receiver) => new() { Receiver = receiver, Content = "hola" };

    [Fact]
    public async Task Coming_in_sends_the_emotes_once_and_the_settings_of_the_friends_window()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        await me.EnterAsync();
        var heard = await me.HeardAsync();
        Assert.Contains((uint)Sit, Assert.Single(heard.OfType<EmoteListMessage>()).EmoteIds);
        Assert.Single(heard.OfType<FriendWarnOnConnectionStateMessage>());
        Assert.False(Assert.Single(heard.OfType<FriendWarnOnLevelGainStateMessage>()).Enable);
        Assert.False(Assert.Single(heard.OfType<SpouseStatusMessage>()).HasSpouse);
    }

    [Fact]
    public async Task A_whisper_reaches_its_receiver_and_comes_back_as_a_copy()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        foreach (var name in new[] { other.Name, other.Name.ToUpperInvariant(), "*" + other.Nickname })
        {
            await other.HeardAsync();
            var copy = await me.AnswerAsync<ChatServerCopyMessage>(To(name));
            Assert.Equal((other.Name, (uint)other.Player.ActorId, Whispers, "hola"), (copy.ReceiverName, copy.ReceiverId, copy.Channel, copy.Content));
            var line = Assert.Single((await other.HeardAsync()).OfType<ChatServerMessage>());
            Assert.Equal((me.Name, me.Player.ActorId, Whispers, "hola"), (line.SenderName, line.SenderId, line.Channel, line.Content));
        }
    }

    [Fact]
    public async Task A_whisper_to_nobody_to_oneself_or_to_who_ignores_us_is_refused()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        Assert.Equal(ChatErrorEnum.CHAT_ERROR_INTERIOR_MONOLOGUE, (await me.AnswerAsync<ChatErrorMessage>(To(me.Name))).Reason);
        Assert.Equal(ChatErrorEnum.CHAT_ERROR_RECEIVER_NOT_FOUND, (await me.AnswerAsync<ChatErrorMessage>(To("nobody-at-all"))).Reason);
        foreach (bool session in new[] { true, false })
        {
            await other.SendAsync(new IgnoredAddRequestMessage { Name = me.Name, Session = session });
            await other.HeardAsync();
            Assert.Equal(ChatErrorEnum.CHAT_ERROR_RECEIVER_NOT_FOUND, (await me.AnswerAsync<ChatErrorMessage>(To(other.Name))).Reason);
            Assert.Empty((await other.HeardAsync()).OfType<ChatServerMessage>());
            await other.SendAsync(new IgnoredDeleteRequestMessage { Name = me.Nickname, Session = session });
            await me.AnswerAsync<ChatServerCopyMessage>(To(other.Name));
        }
    }

    [Fact]
    public async Task Whoever_is_away_gets_no_whisper_and_is_reminded_of_it_when_writing_one()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        Assert.Equal(37u, (await other.AnswerAsync<TextInformationMessage>(new BasicSetAwayModeRequestMessage { Enable = true })).MsgId);
        var told = await me.AnswerAsync<TextInformationMessage>(To(other.Name));
        Assert.Equal((1u, 14u, other.Name), (told.MsgType, told.MsgId, told.Parameters.Single()));
        Assert.Empty((await other.HeardAsync()).OfType<ChatServerMessage>());
        await other.SendAsync(To(me.Name));
        Assert.True(Says(await other.HeardAsync(), 0, 72));
        Assert.Equal(38u, (await other.AnswerAsync<TextInformationMessage>(new BasicSetAwayModeRequestMessage { Enable = false })).MsgId);
        await me.AnswerAsync<ChatServerCopyMessage>(To(other.Name));
    }

    [Fact]
    public async Task An_invisible_character_is_there_for_its_friends_only()
    {
        if (!await ReadyAsync()) return;
        using var hidden = await Someone.ComeAsync();
        using var friend = await Someone.ComeAsync();
        using var stranger = await Someone.ComeAsync();
        await hidden.SendAsync(new FriendAddRequestMessage { Name = friend.Name });
        foreach (var other in new[] { friend, stranger }) await other.SendAsync(new FriendAddRequestMessage { Name = hidden.Name });
        await friend.HeardAsync();
        await stranger.HeardAsync();
        await hidden.SendAsync(new BasicSetAwayModeRequestMessage { Enable = true, Invisible = true });
        Assert.True(Says(await hidden.HeardAsync(), 0, 50));
        Assert.IsType<FriendOnlineInformations>(Assert.Single((await friend.HeardAsync()).OfType<FriendsListMessage>().Last().FriendsList));
        Assert.IsNotType<FriendOnlineInformations>(Assert.Single((await stranger.HeardAsync()).OfType<FriendsListMessage>().Last().FriendsList));
        await friend.AnswerAsync<ChatServerCopyMessage>(To(hidden.Name));
        await stranger.AnswerAsync<ChatErrorMessage>(To(hidden.Name));
        await stranger.AnswerAsync<BasicWhoIsNoMatchMessage>(new BasicWhoIsRequestMessage { Search = hidden.Name });
        await friend.AnswerAsync<BasicWhoIsMessage>(new BasicWhoIsRequestMessage { Search = hidden.Name });
    }

    [Fact]
    public async Task Linked_items_are_those_of_the_bag_and_only_where_the_channel_takes_them()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        var item = Dofus2Items.Give(me.Player.Character.Id, me.Player.Inventory, Dofus2Items.All.First().Id, 3)!.Value.Item;
        var linked = new List<ObjectItem>
        {
            new() { ObjectGID = (uint)item.Gid, ObjectUID = (uint)item.Uid, Quantity = 99 },
            new() { ObjectGID = (uint)item.Gid, ObjectUID = (uint)item.Uid + 1000, Quantity = 99, Effects = [new ObjectEffectInteger { ActionId = 111, Value = 50 }] },
        };
        var copy = await me.AnswerAsync<ChatServerCopyWithObjectMessage>(new ChatClientPrivateWithObjectMessage { Receiver = other.Name, Content = "x", Objects = linked });
        var line = Assert.Single((await other.HeardAsync()).OfType<ChatServerWithObjectMessage>());
        foreach (var shown in new[] { copy.Objects, line.Objects })
        {
            Assert.Equal([3u, 1u], shown.Select(o => o.Quantity));
            Assert.Equal((uint)item.Uid, shown[0].ObjectUID);
            Assert.Empty(shown[1].Effects);
        }
        await me.SendAsync(new ChatClientMultiWithObjectMessage { Channel = General, Content = "x", Objects = linked });
        Assert.True(Says(await me.HeardAsync(), 0, 114));
        Assert.Empty((await other.HeardAsync()).OfType<ChatServerMessage>());
    }

    [Theory]
    [InlineData(Team, ChatErrorEnum.CHAT_ERROR_NO_TEAM)]
    [InlineData(Alignment, ChatErrorEnum.CHAT_ERROR_ALIGN)]
    [InlineData(Party, ChatErrorEnum.CHAT_ERROR_NO_PARTY)]
    [InlineData(Staff, ChatErrorEnum.CHAT_ERROR_UNKNOWN)]
    [InlineData(Arena, ChatErrorEnum.CHAT_ERROR_NO_PARTY_ARENA)]
    public async Task A_channel_one_is_not_on_says_so(uint channel, uint reason)
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        Assert.Equal(reason, (await me.AnswerAsync<ChatErrorMessage>(Line(channel))).Reason);
    }

    [Fact]
    public async Task Each_channel_reaches_those_it_is_for()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var near = await Someone.ComeAsync();
        using var far = await Someone.ComeAsync(OutOfIncarnam);
        async Task<(bool Near, bool Far)> HeardBy(uint channel)
        {
            await near.HeardAsync();
            await far.HeardAsync();
            await me.SendAsync(Line(channel));
            bool Heard(List<NetworkMessage> all) => all.OfType<ChatServerMessage>().Any(l => l.Channel == channel && l.SenderId == me.Player.ActorId);
            return (Heard(await near.HeardAsync()), Heard(await far.HeardAsync()));
        }
        Assert.Equal((true, false), await HeardBy(General));
        Assert.Equal((true, false), await HeardBy(Novices));
        Assert.Equal((true, false), await HeardBy(Sales));
        Assert.Equal((true, true), await HeardBy(Seek));
        await me.HeardAsync();
        Assert.Equal((false, false), await HeardBy(Seek));
        Assert.True(Says(await me.HeardAsync(), 0, 115));
        await far.SendAsync(Line(Novices));
        Assert.True(Says(await far.HeardAsync(), 0, 139));
    }

    [Fact]
    public async Task A_muted_character_writes_nowhere()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        Sanctions.Mute(me.Player.Character.Id, TimeSpan.FromMinutes(5));
        await other.HeardAsync();
        await me.SendAsync(Line(General));
        await me.SendAsync(To(other.Name));
        Assert.Empty((await other.HeardAsync()).OfType<ChatServerMessage>());
        Assert.Equal(2, (await me.HeardAsync()).OfType<TextInformationMessage>().Count(t => t is { MsgType: 0, MsgId: 0 }));
    }

    [Fact]
    public async Task A_friend_is_added_shown_in_full_once_mutual_and_deleted()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        var added = Assert.IsType<FriendOnlineInformations>((await me.AnswerAsync<FriendAddedMessage>(new FriendAddRequestMessage { Name = other.Name })).FriendAdded);
        Assert.Equal((other.Nickname, other.Name, 0u, -1), (added.AccountName, added.PlayerName, added.Level, added.MoodSmileyId));
        async Task<uint> Refused(string name) => (await me.AnswerAsync<FriendAddFailureMessage>(new FriendAddRequestMessage { Name = name })).Reason;
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_IS_DOUBLE, await Refused(other.Nickname));
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_EGOCENTRIC, await Refused(me.Name));
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_NOT_FOUND, await Refused("nobody-at-all"));

        await me.HeardAsync();
        await other.SendAsync(new FriendAddRequestMessage { Name = me.Name });
        var mutual = Assert.IsType<FriendOnlineInformations>(Assert.Single(Assert.Single((await me.HeardAsync()).OfType<FriendsListMessage>()).FriendsList));
        Assert.Equal(1u, mutual.Level);

        var gone = await me.AnswerAsync<FriendDeleteResultMessage>(new FriendDeleteRequestMessage { Name = other.Nickname });
        Assert.Equal((true, other.Nickname), (gone.Success, gone.Name));
        Assert.Empty((await me.AnswerAsync<FriendsListMessage>(new FriendsGetListMessage())).FriendsList);
        Assert.False((await me.AnswerAsync<FriendDeleteResultMessage>(new FriendDeleteRequestMessage { Name = other.Nickname })).Success);
    }

    [Fact]
    public async Task Friends_see_each_other_come_and_go()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        var other = await Someone.ComeAsync();
        var (account, nickname, character) = (other.Account, other.Nickname, other.Player.Character.Id);
        await me.SendAsync(new FriendAddRequestMessage { Name = other.Name });
        Assert.True((await me.AnswerAsync<FriendWarnOnConnectionStateMessage>(new FriendSetWarnOnConnectionMessage { Enable = true })).Enable);
        other.Dispose();
        Assert.IsNotType<FriendOnlineInformations>(Assert.Single((await me.HeardAsync()).OfType<FriendsListMessage>().Last().FriendsList));

        using (var back = await Someone.ComeBackAsync(account, nickname, character))
        {
            var heard = await me.HeardAsync();
            Assert.IsType<FriendOnlineInformations>(Assert.Single(heard.OfType<FriendsListMessage>().Last().FriendsList));
            var told = Assert.Single(heard.OfType<TextInformationMessage>(), t => t is { MsgType: 0, MsgId: 143 });
            Assert.Equal([nickname, back.Name], told.Parameters);
            await back.SendAsync(new FriendAddRequestMessage { Name = me.Name });
        }

        await me.AnswerAsync<FriendWarnOnConnectionStateMessage>(new FriendSetWarnOnConnectionMessage { Enable = false });
        using var again = await Someone.ComeBackAsync(account, nickname, character);
        Assert.False(Says(await me.HeardAsync(), 0, 143));
        Assert.True(Says(await again.HeardAsync(), 0, 197));
    }

    [Fact]
    public async Task A_friends_level_is_told_to_who_asked_for_it()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        // Somewhere else: whoever sees the character on its map is told anyway.
        using var other = await Someone.ComeAsync(OutOfIncarnam);
        await me.SendAsync(new FriendAddRequestMessage { Name = other.Name });
        await me.HeardAsync();
        await Dofus2World.ShowLevelUpAsync(other.Player, 1);
        Assert.Empty((await me.HeardAsync()).OfType<CharacterLevelUpInformationMessage>());
        Assert.True((await me.AnswerAsync<FriendWarnOnLevelGainStateMessage>(new FriendSetWarnOnLevelGainMessage { Enable = true })).Enable);
        await Dofus2World.ShowLevelUpAsync(other.Player, 1);
        var told = Assert.Single((await me.HeardAsync()).OfType<CharacterLevelUpInformationMessage>());
        Assert.Equal((other.Name, (uint)other.Player.Level), (told.Name, told.NewLevel));
    }

    [Fact]
    public async Task Enemies_of_the_session_are_not_on_the_list_that_stays()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        var added = await me.AnswerAsync<IgnoredAddedMessage>(new IgnoredAddRequestMessage { Name = other.Name, Session = true });
        Assert.Equal((true, other.Nickname), (added.Session, added.IgnoreAdded.AccountName));
        Assert.Empty((await me.AnswerAsync<IgnoredListMessage>(new IgnoredGetListMessage())).IgnoredList);
        await me.AnswerAsync<IgnoredAddedMessage>(new IgnoredAddRequestMessage { Name = other.Name });
        Assert.Equal(ListAddFailureEnum.LIST_ADD_FAILURE_IS_DOUBLE,
            (await me.AnswerAsync<IgnoredAddFailureMessage>(new IgnoredAddRequestMessage { Name = other.Name })).Reason);
        Assert.IsType<IgnoredOnlineInformations>(Assert.Single((await me.AnswerAsync<IgnoredListMessage>(new IgnoredGetListMessage())).IgnoredList));
        var gone = await me.AnswerAsync<IgnoredDeleteResultMessage>(new IgnoredDeleteRequestMessage { Name = other.Nickname });
        Assert.Equal((true, other.Nickname, false), (gone.Success, gone.Name, gone.Session));
        Assert.Empty((await me.AnswerAsync<IgnoredListMessage>(new IgnoredGetListMessage())).IgnoredList);
    }

    [Fact]
    public async Task One_joins_somebody_within_Incarnam_only()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var near = await Someone.ComeAsync();
        using var far = await Someone.ComeAsync(OutOfIncarnam);
        await me.AnswerAsync<CurrentMapMessage>(new FriendJoinRequestMessage { Name = near.Name });
        Assert.Equal(near.Player.MapId, me.Player.MapId);
        await me.SendAsync(new FriendJoinRequestMessage { Name = far.Name });
        Assert.True(Says(await me.HeardAsync(), 1, 213));
        await me.SendAsync(new FriendJoinRequestMessage { Name = "nobody-at-all" });
        Assert.True(Says(await me.HeardAsync(), 1, 211));
    }

    [Fact]
    public async Task Moods_and_smileys_are_those_of_the_client()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        await other.SendAsync(new FriendAddRequestMessage { Name = me.Name });
        await other.HeardAsync();
        Assert.Equal(0u, (await me.AnswerAsync<MoodSmileyResultMessage>(new MoodSmileyRequestMessage { SmileyId = 1 })).ResultCode);
        Assert.Equal(1, Assert.IsType<FriendOnlineInformations>((await other.HeardAsync()).OfType<FriendsListMessage>().Last().FriendsList.Single()).MoodSmileyId);
        Assert.Equal(1u, (await me.AnswerAsync<MoodSmileyResultMessage>(new MoodSmileyRequestMessage { SmileyId = 999999 })).ResultCode);
        await me.SendAsync(new ChatSmileyRequestMessage { SmileyId = 999999 });
        await me.SendAsync(new ChatSmileyRequestMessage { SmileyId = 1 });
        var shown = Assert.Single((await other.HeardAsync()).OfType<ChatSmileyMessage>(), s => s.EntityId == me.Player.ActorId);
        Assert.Equal((1u, (uint)me.Account), (shown.SmileyId, shown.AccountId));
    }

    [Fact]
    public async Task Sitting_is_seen_by_newcomers_and_ends_with_a_step_or_the_same_again()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        Assert.Equal(UnownedEmote, (await me.AnswerAsync<EmotePlayErrorMessage>(new EmotePlayRequestMessage { EmoteId = UnownedEmote })).EmoteId);
        Assert.Equal((uint)Sit, (await me.AnswerAsync<EmotePlayMessage>(new EmotePlayRequestMessage { EmoteId = Sit })).EmoteId);
        using var newcomer = await Someone.ComeAsync();
        var seen = (await newcomer.HeardAsync()).OfType<MapComplementaryInformationsDataMessage>().Last().Actors
            .OfType<GameRolePlayCharacterInformations>().Single(a => a.ContextualId == me.Player.ActorId);
        Assert.Equal(Sit, seen.HumanoidInfo.EmoteId);
        Assert.Equal(0u, (await me.AnswerAsync<EmotePlayMessage>(new EmotePlayRequestMessage { EmoteId = Sit })).EmoteId);
        // Too soon after the last one.
        Assert.Equal(Sit, (await me.AnswerAsync<EmotePlayErrorMessage>(new EmotePlayRequestMessage { EmoteId = Sit })).EmoteId);
        Dofus2Social.Of(me.Player).LastEmote = default;
        await me.AnswerAsync<EmotePlayMessage>(new EmotePlayRequestMessage { EmoteId = Sit });
        await Dofus2Social.WalkedAsync(me.Player);
        Assert.Equal(0, Dofus2Social.Of(me.Player).Emote);
    }

    [Fact]
    public async Task Life_comes_back_faster_sitting_and_stops_for_a_fight()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        long now = 0;
        me.Player.Rest.Clock = () => now;
        Assert.Empty((await me.HeardAsync()).OfType<LifePointsRegenBeginMessage>());
        me.Player.Life = 10;
        await Dofus2Social.RestAsync(me.Player);
        Assert.Equal(20u, Assert.Single((await me.HeardAsync()).OfType<LifePointsRegenBeginMessage>()).RegenRate);
        now += 4000;
        await me.SendAsync(new EmotePlayRequestMessage { EmoteId = Sit });
        var heard = await me.HeardAsync();
        var ended = Assert.Single(heard.OfType<LifePointsRegenEndMessage>());
        Assert.Equal((12u, 2u), (ended.LifePoints, ended.LifePointsGained));
        Assert.Equal(10u, Assert.Single(heard.OfType<LifePointsRegenBeginMessage>()).RegenRate);
        now += 5000;
        await Dofus2Social.FightBeginsAsync(me.Player);
        Assert.Equal((17u, 5u), Assert.Single((await me.HeardAsync()).OfType<LifePointsRegenEndMessage>()) is var end ? (end.LifePoints, end.LifePointsGained) : default);
        now += 60000;
        Assert.Equal(17, me.Player.Life);
    }

    [Fact]
    public async Task In_a_fight_the_map_channel_reaches_both_sides_and_the_team_one_its_own()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync(OutOfIncarnam);
        using var foe = await Someone.ComeAsync(OutOfIncarnam);
        using var watching = await Someone.ComeAsync(OutOfIncarnam);
        await watching.SendAsync(new FriendAddRequestMessage { Name = me.Name });
        await watching.HeardAsync();
        await Dofus2Fight.StartDuelAsync(me.Player, foe.Player);
        Assert.NotNull(me.Player.Fight);
        foreach (var fighter in new[] { me, foe }) await fighter.SendAsync(new GameContextReadyMessage { MapId = (uint)me.Player.MapId });
        Assert.Equal(PlayerStateEnum.GAME_TYPE_FIGHT, (await watching.HeardAsync()).OfType<FriendsListMessage>().Last().FriendsList.Single().PlayerState);
        await foe.HeardAsync();
        await me.HeardAsync();
        await me.SendAsync(Line(General));
        await me.SendAsync(Line(Team));
        Assert.Equal([General, Team], (await me.HeardAsync()).OfType<ChatServerMessage>().Where(l => l.SenderId == me.Player.ActorId).Select(l => l.Channel));
        Assert.Equal([General], (await foe.HeardAsync()).OfType<ChatServerMessage>().Where(l => l.SenderId == me.Player.ActorId).Select(l => l.Channel));
        Assert.Empty((await watching.HeardAsync()).OfType<ChatServerMessage>().Where(l => l.SenderId == me.Player.ActorId));
        await me.AnswerAsync<EmotePlayErrorMessage>(new EmotePlayRequestMessage { EmoteId = Sit });
    }

    [Fact]
    public async Task Who_is_look_and_facing_are_answered()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        using var other = await Someone.ComeAsync();
        var card = await me.AnswerAsync<BasicWhoIsMessage>(new BasicWhoIsRequestMessage { Search = other.Name });
        Assert.Equal((false, other.Name, other.Nickname), (card.Self, card.CharacterName, card.AccountNickname));
        Assert.True((await me.AnswerAsync<BasicWhoIsMessage>(new BasicWhoAmIRequestMessage())).Self);
        uint id = (uint)other.Player.ActorId;
        Assert.Equal((uint)other.Account, (await me.AnswerAsync<NumericWhoIsMessage>(new NumericWhoIsRequestMessage { PlayerId = id })).AccountId);
        Assert.Equal(other.Name, (await me.AnswerAsync<ContactLookMessage>(new ContactLookRequestByIdMessage { RequestId = 5, ContactType = 4, PlayerId = id })).PlayerName);
        Assert.Equal(6u, (await me.AnswerAsync<ContactLookErrorMessage>(new ContactLookRequestByIdMessage { RequestId = 6, ContactType = 4, PlayerId = int.MaxValue })).RequestId);
        await other.HeardAsync();
        await me.SendAsync(new GameMapChangeOrientationRequestMessage { Direction = 5 });
        var turned = Assert.Single((await other.HeardAsync()).OfType<GameMapChangeOrientationMessage>());
        Assert.Equal((me.Player.ActorId, 5u), (turned.Orientation.Id, turned.Orientation.Direction));
        Assert.Equal(5, me.Player.Direction);
    }

    [Fact]
    public async Task The_server_list_finds_where_an_acquaintance_plays()
    {
        if (!await ReadyAsync()) return;
        using var me = await Someone.ComeAsync();
        NetworkMessage Search(string name, long asking = 1) => Dofus2Social.Acquaintance(asking, name, Dofus2Settings.ServerId, Dofus2Settings.CharacterServerId);
        Assert.Equal([(int)Dofus2Settings.ServerId], Assert.IsType<AcquaintanceServerListMessage>(Search(me.Nickname)).Servers);
        Assert.Equal(2u, Assert.IsType<AcquaintanceSearchErrorMessage>(Search("nobody-at-all")).Reason);
        Assert.IsType<AcquaintanceSearchErrorMessage>(Search(me.Nickname, asking: 0));
    }
}
