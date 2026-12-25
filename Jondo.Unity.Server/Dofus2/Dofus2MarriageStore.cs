namespace Jondo.Unity.Server.Dofus2;

/// <summary>A married character, as it was when last seen: what its spouse's window shows while it is away.</summary>
internal sealed record Dofus2Spouse(long CharacterId, long SpouseId, long AccountId, string Name, int Level, int Breed, int Sex, DateTime LastSeen);

/// <summary>Who is married to whom, one row for each of the two, and what the absent ones have yet to be told.</summary>
internal static class Dofus2MarriageStore
{
    private static readonly object Gate = new();
    private static Dictionary<long, Dofus2Spouse>? _all;

    private static Dictionary<long, Dofus2Spouse> All()
    {
        if (_all is not null) return _all;
        Dofus2EstateDb.Run("CREATE TABLE IF NOT EXISTS Dofus2Marriages (CharacterId INTEGER PRIMARY KEY, SpouseId INTEGER NOT NULL, " +
                           "AccountId INTEGER NOT NULL, Name TEXT NOT NULL, Level INTEGER NOT NULL, Breed INTEGER NOT NULL, Sex INTEGER NOT NULL, " +
                           "LastSeen INTEGER NOT NULL);");
        Dofus2EstateDb.Run("CREATE TABLE IF NOT EXISTS Dofus2MarriageNotices (CharacterId INTEGER PRIMARY KEY, Name TEXT NOT NULL);");
        return _all = Dofus2EstateDb.Read("SELECT CharacterId, SpouseId, AccountId, Name, Level, Breed, Sex, LastSeen FROM Dofus2Marriages;",
            r => new Dofus2Spouse(r.GetInt64(0), r.GetInt64(1), r.GetInt64(2), r.GetString(3), r.GetInt32(4), r.GetInt32(5), r.GetInt32(6),
                DateTimeOffset.FromUnixTimeSeconds(r.GetInt64(7)).UtcDateTime)).ToDictionary(s => s.CharacterId);
    }

    /// <summary>The one a character is married to, or null.</summary>
    public static Dofus2Spouse? SpouseOf(long characterId)
    {
        lock (Gate) return All().TryGetValue(characterId, out var own) ? All().GetValueOrDefault(own.SpouseId) : null;
    }

    public static void Marry(Dofus2Player one, Dofus2Player other)
    {
        lock (Gate)
        {
            Write(one, other.Character.Id, DateTime.UtcNow);
            Write(other, one.Character.Id, DateTime.UtcNow);
        }
    }

    /// <summary>A married character comes or goes: what is kept of it is brought up to date.</summary>
    public static void Seen(Dofus2Player player, DateTime? now = null)
    {
        lock (Gate)
            if (All().TryGetValue(player.Character.Id, out var own)) Write(player, own.SpouseId, now ?? DateTime.UtcNow);
    }

    private static void Write(Dofus2Player player, long spouse, DateTime now)
    {
        var c = player.Character;
        All()[c.Id] = new Dofus2Spouse(c.Id, spouse, player.Connection.AccountId, c.Name, player.Level, c.Breed, c.Sex, now);
        Dofus2EstateDb.Run("INSERT OR REPLACE INTO Dofus2Marriages (CharacterId, SpouseId, AccountId, Name, Level, Breed, Sex, LastSeen) " +
                           "VALUES ($1, $2, $3, $4, $5, $6, $7, $8);",
            c.Id, spouse, player.Connection.AccountId, c.Name, player.Level, c.Breed, c.Sex, new DateTimeOffset(now).ToUnixTimeSeconds());
    }

    /// <summary>Ends a marriage for both.</summary>
    public static void End(long characterId)
    {
        lock (Gate)
        {
            if (!All().Remove(characterId, out var own)) return;
            All().Remove(own.SpouseId);
            Dofus2EstateDb.Run("DELETE FROM Dofus2Marriages WHERE CharacterId IN ($1, $2);", characterId, own.SpouseId);
        }
    }

    /// <summary>Somebody who is away will be told, on coming back, that its marriage with that one is over.</summary>
    public static void TellLater(long characterId, string name)
    {
        lock (Gate)
        {
            All();
            Dofus2EstateDb.Run("INSERT OR REPLACE INTO Dofus2MarriageNotices (CharacterId, Name) VALUES ($1, $2);", characterId, name);
        }
    }

    /// <summary>What a character had yet to be told, once.</summary>
    public static string? Notice(long characterId)
    {
        lock (Gate)
        {
            All();
            var name = Dofus2EstateDb.Read("SELECT Name FROM Dofus2MarriageNotices WHERE CharacterId = $1;", r => r.GetString(0), characterId).FirstOrDefault();
            if (name is not null) Dofus2EstateDb.Run("DELETE FROM Dofus2MarriageNotices WHERE CharacterId = $1;", characterId);
            return name;
        }
    }
}
