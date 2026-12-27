using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// A character's energy, and what becomes of it without any: a tomb where it fell, then a soul that walks to a
/// phoenix to live again.
/// </summary>
internal static class Dofus2Souls
{
    public const int Most = 10000;

    /// <summary>The phoenix statues' picture, and their «Resucitar».</summary>
    public const string PhoenixDrawing = "7521";
    public const int RiseSkill = 211;

    private const int LostPerLevel = 10, AfterRising = 1000, Low = 1000;
    private const uint Alive = 0, Tomb = 1, Ghost = 2;

    private sealed class Soul
    {
        public int Energy = Most;
        public uint State;
        public DateTime? Left;
    }

    private static readonly ConcurrentDictionary<long, Soul> Souls = new();
    private static readonly object Gate = new();
    private static bool _ready;

    public static int EnergyOf(Dofus2Player player) => Of(player.Character.Id).Energy;
    public static bool IsDead(Dofus2Player player) => Of(player.Character.Id).State != Alive;
    public static bool IsTomb(Dofus2Player player) => Of(player.Character.Id).State == Tomb;
    public static bool IsGhost(Dofus2Player player) => Of(player.Character.Id).State == Ghost;

    /// <summary>The cross on a grave of a tomb, or the souls' body, by sex, as the client's own characters that are
    /// one wear it (Npcs.d2o).</summary>
    public static string LookOf(Dofus2Player player) =>
        IsTomb(player) ? "{24}" : player.Character.Sex != 0 ? "{3|323,340}" : "{3|322,341}";

    private static TextInformationMessage Line(uint type, uint id, params string[] parameters) =>
        new() { MsgType = type, MsgId = id, Parameters = [.. parameters] };

    /// <summary>What a fight lost to monsters costs; without any left the character is a tomb.</summary>
    public static async Task DefeatedAsync(Dofus2Player player, bool there)
    {
        var soul = Of(player.Character.Id);
        if (soul.State != Alive) return;
        if (Dofus2Rules.Current.NoEnergyLoss) return;
        int lost = Math.Min(soul.Energy, LostPerLevel * player.Level);
        soul.Energy -= lost;
        if (soul.Energy == 0) soul.State = Tomb;
        Store(player.Character.Id, soul);
        if (!there) return;
        await player.Connection.SendAsync(Line(0, 34, lost.ToString()), Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        if (soul.State == Tomb) await player.Connection.SendAsync(new GameRolePlayPlayerLifeStatusMessage { State = Tomb }, Dofus2Restrictions.MessageOf(player));
        else if (soul.Energy < Low) await player.Connection.SendAsync(Line(4, 11, soul.Energy.ToString()));
    }

    /// <summary>Energy given back: rest, food.</summary>
    public static async Task GainAsync(Dofus2Player player, int amount)
    {
        amount = Restore(player, amount);
        if (amount <= 0) return;
        await player.Connection.SendAsync(Line(0, 7, amount.ToString()), Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
    }

    /// <summary>The same without a word to the client: how much came back.</summary>
    public static int Restore(Dofus2Player player, int amount)
    {
        var soul = Of(player.Character.Id);
        amount = Math.Min(amount, Most - soul.Energy);
        if (amount <= 0 || soul.State != Alive) return 0;
        soul.Energy += amount;
        Store(player.Character.Id, soul);
        return amount;
    }

    /// <summary>A point of energy comes back for each minute spent out of the game.</summary>
    public static async Task EnterAsync(Dofus2Player player)
    {
        var soul = Of(player.Character.Id);
        if (soul.Left is { } left)
        {
            soul.Left = null;
            await GainAsync(player, (int)Math.Clamp((DateTime.UtcNow - left).TotalMinutes, 0, Most));
        }
        if (soul.State != Alive) await player.Connection.SendAsync(new GameRolePlayPlayerLifeStatusMessage { State = soul.State });
    }

    public static void Left(Dofus2Player player)
    {
        if (!Souls.TryGetValue(player.Character.Id, out var soul) || soul is { Energy: Most, State: Alive }) return;
        soul.Left = DateTime.UtcNow;
        Store(player.Character.Id, soul);
    }

    /// <summary>The character leaves its tomb: a soul, at the phoenix nearest to it.</summary>
    public static async Task FreeAsync(Dofus2Player player)
    {
        var soul = Of(player.Character.Id);
        if (soul.State != Tomb || player.Fight is not null) return;
        soul.State = Ghost;
        Store(player.Character.Id, soul);
        await player.Connection.SendAsync(new GameRolePlayPlayerLifeStatusMessage { State = Ghost }, Dofus2Restrictions.MessageOf(player), Line(4, 15));
        if (Dofus2Phoenixes.Nearest(player.MapId) is { } phoenix) await Dofus2World.TeleportAsync(player, phoenix.Map, phoenix.Cell);
        else await RiseAsync(player); // Nowhere to go: nobody stays a soul for ever.
    }

    /// <summary>
    /// The phoenix brings a soul back, with little energy. A potion of resurrection (with the energy it gives) does it
    /// from the tomb, too.
    /// </summary>
    public static async Task<bool> RiseAsync(Dofus2Player player, int energy = 0)
    {
        var soul = Of(player.Character.Id);
        if (energy > 0 ? soul.State == Alive || player.Fight is not null : soul.State != Ghost) return false;
        soul.State = Alive;
        soul.Energy = energy > 0 ? Math.Min(energy, Most) : AfterRising;
        Store(player.Character.Id, soul);
        await player.Connection.SendAsync(new GameRolePlayPlayerLifeStatusMessage { State = Alive }, Dofus2Restrictions.MessageOf(player), Line(0, 33),
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        await Dofus2World.ShowAgainAsync(player);
        return true;
    }

    /// <summary>For the tests: a character with this much energy.</summary>
    internal static void Set(Dofus2Player player, int energy)
    {
        var soul = Of(player.Character.Id);
        (soul.Energy, soul.State) = (energy, Alive);
    }

    // ----- storing --------------------------------------------------------------------------------------------

    private static Soul Of(long characterId) => Souls.GetOrAdd(characterId, Read);

    private static SqliteConnection Connect()
    {
        var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
        connection.Open();
        if (_ready) return connection;
        using var create = connection.CreateCommand();
        create.CommandText = "CREATE TABLE IF NOT EXISTS Dofus2Souls (CharacterId INTEGER PRIMARY KEY, Energy INTEGER NOT NULL, State INTEGER NOT NULL, LeftAt TEXT);";
        create.ExecuteNonQuery();
        _ready = true;
        return connection;
    }

    private static Soul Read(long characterId)
    {
        try
        {
            lock (Gate)
            {
                using var connection = Connect();
                using var select = connection.CreateCommand();
                select.CommandText = "SELECT Energy, State, LeftAt FROM Dofus2Souls WHERE CharacterId = $id;";
                select.Parameters.AddWithValue("$id", characterId);
                using var row = select.ExecuteReader();
                if (!row.Read()) return new Soul();
                return new Soul
                {
                    Energy = row.GetInt32(0), State = (uint)row.GetInt32(1),
                    Left = row.IsDBNull(2) ? null : DateTime.Parse(row.GetString(2), null, System.Globalization.DateTimeStyles.RoundtripKind),
                };
            }
        }
        catch (SqliteException) { return new Soul(); }
    }

    private static void Store(long characterId, Soul soul)
    {
        try
        {
            lock (Gate)
            {
                using var connection = Connect();
                using var upsert = connection.CreateCommand();
                upsert.CommandText = "INSERT OR REPLACE INTO Dofus2Souls (CharacterId, Energy, State, LeftAt) VALUES ($id, $energy, $state, $left);";
                upsert.Parameters.AddWithValue("$id", characterId);
                upsert.Parameters.AddWithValue("$energy", soul.Energy);
                upsert.Parameters.AddWithValue("$state", (int)soul.State);
                upsert.Parameters.AddWithValue("$left", soul.Left is { } left ? left.ToString("O") : DBNull.Value);
                upsert.ExecuteNonQuery();
            }
        }
        catch (SqliteException ex) { Dofus2Log.Warn("fight", $"an energy could not be stored: {ex.Message}"); }
    }
}
