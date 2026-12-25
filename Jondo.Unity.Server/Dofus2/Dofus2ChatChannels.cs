using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The chat channels a character has on: every one but the staff's (which only the staff gets), less those it has
/// turned off in its chat's menu, which stay off the next time it comes. The client shows only what comes on an
/// enabled channel, the fight log it writes itself included.
/// </summary>
internal static class Dofus2ChatChannels
{
    private const uint Staff = 8;
    private static readonly uint[] Everybodys = [0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13];
    private static readonly ConcurrentDictionary<long, HashSet<uint>> Off = new();
    private static readonly object Gate = new();

    public static EnabledChannelsMessage Of(Dofus2Player player)
    {
        var off = Off.GetOrAdd(player.Character.Id, Read);
        lock (Gate) return new EnabledChannelsMessage { Channels = OpenTo(player).Where(c => !off.Contains(c)).ToList(), Disallowed = [] };
    }

    public static Task SetAsync(Dofus2Player player, uint channel, bool enable)
    {
        if (!OpenTo(player).Contains(channel)) return Task.CompletedTask;
        var off = Off.GetOrAdd(player.Character.Id, Read);
        lock (Gate)
            if (enable ? off.Remove(channel) : off.Add(channel)) Write(player.Character.Id, off);
        return player.Connection.SendAsync(new ChannelEnablingChangeMessage { Channel = channel, Enable = enable });
    }

    /// <summary>For the tests: what is kept is read again.</summary>
    internal static void Forget(long characterId) => Off.TryRemove(characterId, out _);

    private static IEnumerable<uint> OpenTo(Dofus2Player player) =>
        Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), Roles.Moderador) ? [.. Everybodys, Staff] : Everybodys;

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2ChatChannels (CharacterId INTEGER PRIMARY KEY, Off TEXT NOT NULL);";
        create.ExecuteNonQuery();
        return connection;
    }

    private static HashSet<uint> Read(long characterId)
    {
        lock (Gate)
        {
            using var connection = Connect();
            using var select = connection.CreateCommand();
            select.CommandText = "SELECT Off FROM Dofus2ChatChannels WHERE CharacterId = $c;";
            select.Parameters.AddWithValue("$c", characterId);
            return (select.ExecuteScalar() as string ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).Select(uint.Parse).ToHashSet();
        }
    }

    private static void Write(long characterId, HashSet<uint> off)
    {
        using var connection = Connect();
        using var upsert = connection.CreateCommand();
        upsert.CommandText = "INSERT OR REPLACE INTO Dofus2ChatChannels (CharacterId, Off) VALUES ($c, $o);";
        upsert.Parameters.AddWithValue("$c", characterId);
        upsert.Parameters.AddWithValue("$o", string.Join(',', off.Order()));
        upsert.ExecuteNonQuery();
    }
}
