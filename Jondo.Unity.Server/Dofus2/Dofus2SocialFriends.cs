using System.Globalization;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The social window's friends and enemies, who are accounts, and what they hear of each other. The client drops a
/// FriendUpdateMessage without looking at it, so a friend that changes sends the whole list again.
/// </summary>
internal sealed partial class Dofus2Social
{
    internal static FriendsListMessage FriendsOf(Dofus2Player player) => Dofus2Marriage.WithSpouse(player,
        new() { FriendsList = Contacts.ContactsOf(player.Connection.AccountId).Select(other => FriendOf(player, other)).ToList() });

    private static FriendInformations FriendOf(Dofus2Player player, long account)
    {
        var name = NicknameOf(account);
        if (Playing(account) is not { } friend || !Visible(friend, player.Connection.AccountId))
            return new FriendInformations
            {
                AccountId = (uint)account, AccountName = name, PlayerState = PlayerStateEnum.NOT_CONNECTED, LastConnection = HoursAway(account),
            };
        // The client writes "?" for a level 0: what a friend who has not added us back shows.
        bool mutual = Contacts.IsContact(account, player.Connection.AccountId);
        var guild = mutual ? GuildStore.GuildOf(friend.Character.Id) : null;
        return new FriendOnlineInformations
        {
            AccountId = (uint)account, AccountName = name,
            PlayerState = friend.Fight is null ? PlayerStateEnum.GAME_TYPE_ROLEPLAY : PlayerStateEnum.GAME_TYPE_FIGHT,
            PlayerName = friend.Character.Name, Level = mutual ? (uint)friend.Level : 0,
            AlignmentSide = mutual ? Dofus2Alignment.SideOf(friend) : 0,
            Breed = friend.Character.Breed, Sex = friend.Character.Sex == 1,
            GuildInfo = new BasicGuildInformations { GuildId = (uint)(guild?.Id ?? 0), GuildName = guild?.Name ?? "" },
            MoodSmileyId = Of(friend).Mood,
        };
    }

    /// <summary>Hours since the account's last character was played, which is what the window counts in.</summary>
    private static uint HoursAway(long account)
    {
        var last = DatabaseManager.GetCharactersByAccountId(account)
            .Select(c => DateTimeOffset.TryParse(c.LastConnection, CultureInfo.InvariantCulture, out var when) ? when : (DateTimeOffset?)null).Max();
        return last is null ? 0 : (uint)Math.Max(0, (DateTimeOffset.Now - last.Value).TotalHours);
    }

    private static IgnoredListMessage EnemiesOf(Dofus2Player player) =>
        new() { IgnoredList = Contacts.BlockedOf(player.Connection.AccountId).Select(other => EnemyOf(player, other)).ToList() };

    private static IgnoredInformations EnemyOf(Dofus2Player player, long account) =>
        Playing(account) is { } enemy && Visible(enemy, player.Connection.AccountId)
            ? new IgnoredOnlineInformations
            {
                AccountId = (uint)account, AccountName = NicknameOf(account), PlayerName = enemy.Character.Name,
                Breed = enemy.Character.Breed, Sex = enemy.Character.Sex == 1,
            }
            : new IgnoredInformations { AccountId = (uint)account, AccountName = NicknameOf(account) };

    private static async Task AddFriendAsync(Dofus2Player player, string name)
    {
        long mine = player.Connection.AccountId, other = AccountOf(name);
        if (Refusal(mine, other, Contacts.ContactsOf(mine), () => Contacts.Add(mine, other, Contacts.Contact)) is { } reason)
        {
            await player.Connection.SendAsync(new FriendAddFailureMessage { Reason = reason });
            return;
        }
        await player.Connection.SendAsync(new FriendAddedMessage { FriendAdded = FriendOf(player, other) });
        await RefreshOneAsync(other, mine);
    }

    /// <summary>"No more than 50 players (or 100 with a subscription)", says the client; every account here has one.</summary>
    internal const int MostListed = 100;

    /// <summary>Why an account cannot join a list, or null once it is in.</summary>
    private static uint? Refusal(long mine, long other, IReadOnlyList<long> listed, Func<bool> add)
    {
        if (other <= 0) return ListAddFailureEnum.LIST_ADD_FAILURE_NOT_FOUND;
        if (other == mine) return ListAddFailureEnum.LIST_ADD_FAILURE_EGOCENTRIC;
        if (listed.Count >= MostListed && !listed.Contains(other)) return ListAddFailureEnum.LIST_ADD_FAILURE_OVER_QUOTA;
        return add() ? null : ListAddFailureEnum.LIST_ADD_FAILURE_IS_DOUBLE;
    }

    private static async Task DeleteFriendAsync(Dofus2Player player, string name)
    {
        long mine = player.Connection.AccountId, other = ListedAccount(name);
        bool gone = Contacts.Remove(mine, other, Contacts.Contact);
        // The client takes the line off by the name it has in the list, the nickname.
        await player.Connection.SendAsync(new FriendDeleteResultMessage { Success = gone, Name = gone ? NicknameOf(other) : name });
        if (gone) await RefreshOneAsync(other, mine);
    }

    private static async Task IgnoreAsync(Dofus2Player player, string name, bool session)
    {
        long mine = player.Connection.AccountId, other = AccountOf(name);
        if (Refusal(mine, other, session ? [] : Contacts.BlockedOf(mine), () => session ? Contacts.Ignore(mine, other) : Contacts.Add(mine, other, Contacts.Blocked)) is { } reason)
            await player.Connection.SendAsync(new IgnoredAddFailureMessage { Reason = reason });
        else await player.Connection.SendAsync(new IgnoredAddedMessage { IgnoreAdded = EnemyOf(player, other), Session = session });
    }

    private static Task UnignoreAsync(Dofus2Player player, string name, bool session)
    {
        long mine = player.Connection.AccountId, other = ListedAccount(name);
        bool gone = session ? Contacts.Unignore(mine, other) : Contacts.Remove(mine, other, Contacts.Blocked);
        return player.Connection.SendAsync(new IgnoredDeleteResultMessage { Success = gone, Name = gone ? NicknameOf(other) : name, Session = session });
    }

    /// <summary>"Join" in a character's menu, which the client offers in Incarnam only.</summary>
    private static async Task JoinAsync(Dofus2Player player, string name)
    {
        var friend = Dofus2World.Named(name) ?? Playing(AccountOf(name));
        long mine = player.Connection.AccountId;
        if (friend is null || friend == player || !Of(friend).Entered || !Visible(friend, mine) || Contacts.Shuts(friend.Connection.AccountId, mine))
            await InformAsync(player, Error, NotConnected);
        else if (player.Fight is not null || friend.Fight is not null) await InformAsync(player, Error, CannotBeReachedNow);
        else if (!AmongNovices(player) || !AmongNovices(friend)) await InformAsync(player, Error, TooFar);
        else await Dofus2World.TeleportAsync(player, friend.MapId, friend.CellId);
    }

    private static Task WarnOnConnectionAsync(Dofus2Player player, bool enable)
    {
        Contacts.SetWarnsOnConnection(player.Connection.AccountId, enable);
        return player.Connection.SendAsync(new FriendWarnOnConnectionStateMessage { Enable = enable });
    }

    private static Task WarnOnLevelGainAsync(Dofus2Player player, bool enable)
    {
        using (var connection = OpenWarnings())
        {
            using var command = connection.CreateCommand();
            command.CommandText = enable ? "INSERT OR IGNORE INTO Dofus2LevelWarnings (AccountId) VALUES ($a);"
                                         : "DELETE FROM Dofus2LevelWarnings WHERE AccountId = $a;";
            command.Parameters.AddWithValue("$a", player.Connection.AccountId);
            command.ExecuteNonQuery();
        }
        return player.Connection.SendAsync(new FriendWarnOnLevelGainStateMessage { Enable = enable });
    }

    private static bool WarnsOnLevelGain(long account)
    {
        using var connection = OpenWarnings();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT 1 FROM Dofus2LevelWarnings WHERE AccountId = $a;";
        command.Parameters.AddWithValue("$a", account);
        return command.ExecuteScalar() is not null;
    }

    private static volatile bool _warningsReady;

    private static SqliteConnection OpenWarnings()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (_warningsReady) return connection;
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2LevelWarnings (AccountId INTEGER NOT NULL PRIMARY KEY);";
        create.ExecuteNonQuery();
        _warningsReady = true;
        return connection;
    }

    /// <summary>The connected characters that have the account among their friends, and may know that it is there.</summary>
    private static List<Dofus2Player> Followers(Dofus2Player player) =>
        Contacts.ListedBy(player.Connection.AccountId).Select(Playing).OfType<Dofus2Player>()
            .Where(p => p != player && Visible(player, p.Connection.AccountId)).ToList();

    private static async Task TellConnectionAsync(Dofus2Player player)
    {
        await RefreshListsAsync(player.Connection.AccountId);
        foreach (var friend in Followers(player).Where(f => Contacts.WarnsOnConnection(f.Connection.AccountId)))
            await InformAsync(friend, Notice, FriendConnected, player.Connection.AccountNickname, player.Character.Name);
    }

    /// <summary>
    /// A level more: its party, who sees it on the map and the friends who asked to be warned are told, once each
    /// (the client writes a line, and plays the level's light on the character it sees). Every list shows it.
    /// </summary>
    internal static async Task LevelGainedAsync(Dofus2Player player)
    {
        var party = Dofus2Parties.MembersOf(player);
        var witnesses = Dofus2World.Online.Where(p => p.InWorld && p.Fight is null && p.MapId == player.MapId);
        foreach (var other in Followers(player).Where(f => WarnsOnLevelGain(f.Connection.AccountId)).Concat(party).Concat(witnesses)
                     .Distinct().Where(p => p != player).ToList())
            await other.Connection.SendAsync(new CharacterLevelUpInformationMessage
            {
                NewLevel = (uint)player.Level, Name = player.Character.Name, Id = (uint)player.ActorId,
                RelationType = (int)(party.Contains(other) ? SocialContactCategoryEnum.SOCIAL_CONTACT_PARTY : SocialContactCategoryEnum.SOCIAL_CONTACT_FRIEND),
            });
        await RefreshListsAsync(player.Connection.AccountId);
        await TeachAuraAsync(player);
        await RestAsync(player);
    }

    /// <summary>The friends' lists show whether it fights.</summary>
    private static Task ShowStateAsync(Dofus2Player player, bool fighting)
    {
        var presence = Of(player);
        if (presence.ShownFighting == fighting) return Task.CompletedTask;
        presence.ShownFighting = fighting;
        return RefreshListsAsync(player.Connection.AccountId);
    }

    /// <summary>The lists of the connected players that have the account as a friend or an enemy, again.</summary>
    private static async Task RefreshListsAsync(long account)
    {
        foreach (var listing in Contacts.ListedBy(account).Select(Playing).OfType<Dofus2Player>().ToList())
            await listing.Connection.SendAsync(FriendsOf(listing));
        foreach (var other in Everybody.Where(p => p.Connection.AccountId != account && Contacts.IsBlocked(p.Connection.AccountId, account)).ToList())
            await other.Connection.SendAsync(EnemiesOf(other));
    }

    /// <summary>Being added or taken off changes what the other one, if it has us in its list, may see.</summary>
    private static async Task RefreshOneAsync(long account, long about)
    {
        if (Playing(account) is { } other && Contacts.IsContact(account, about)) await other.Connection.SendAsync(FriendsOf(other));
    }

    /// <summary>A crafter's or a contact's look, for the window that asks for it by its id.</summary>
    private static Task ShowContactAsync(Dofus2Player player, ContactLookRequestByIdMessage request)
    {
        long id = Dofus2Ids.CharacterOf(request.PlayerId);
        var contact = Dofus2World.Online.FirstOrDefault(p => p.Character.Id == id);
        return player.Connection.SendAsync(contact is null
            ? new ContactLookErrorMessage { RequestId = request.RequestId }
            : new ContactLookMessage
            {
                RequestId = request.RequestId, PlayerName = contact.Character.Name, PlayerId = request.PlayerId, Look = Dofus2World.LookOf(contact),
            });
    }

    /// <summary>The server list's "where does this friend play": this server when the account has a character here.</summary>
    internal static NetworkMessage Acquaintance(long asking, string nickname, uint serverId, int characterServer)
    {
        long account = DatabaseManager.AccountIdOfNickname(nickname.Trim());
        if (asking <= 0 || account <= 0 || DatabaseManager.GetCharactersByAccountId(account, characterServer).Count == 0)
            return new AcquaintanceSearchErrorMessage { Reason = NoResult };
        return new AcquaintanceServerListMessage { Servers = [(int)serverId] };
    }

    private const uint NoResult = 2;
}
