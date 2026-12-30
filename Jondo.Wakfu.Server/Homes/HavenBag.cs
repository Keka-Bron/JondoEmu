using System.Text.Json;
using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.World;
using Microsoft.Data.Sqlite;

namespace Jondo.Wakfu.Server.Homes;

/// <summary>The haven bag of a character: a world of its own, with rooms its gems open.</summary>
public sealed record HavenBag(long Owner)
{
    /// <summary>The world all of them are copies of, and its door inside.</summary>
    public const long World = 9;
    public static readonly Place Door = new(World, -3, 2, 0);

    /// <summary>Rooms of six cells by six, three by three from the first cell of the world.</summary>
    public const int RoomCount = 9, RoomSide = 6, InARow = 3;

    /// <summary>The gem everybody has from the start, for a room to show things in.</summary>
    public const int FirstGem = 4262;

    /// <summary>The gems by what they make of a room.</summary>
    private static readonly int[][] Kinds = [[4262, 11098], [4263, 11100], [4264], [27572], [4266, 11099], [27573], [27574], [27575]];

    public IReadOnlyList<HavenRoom> Rooms { get; init; } = [new(FirstGem, 0, Locked: true), .. Enumerable.Repeat(HavenRoom.Closed, RoomCount - 1)];
    public bool Locked { get; init; }
    public bool Stays { get; init; }

    /// <summary>In which rooms the others may be; null until its owner has said it.</summary>
    public HavenRights? Rights { get; init; }

    /// <summary>Whether somebody who is not its owner may be in a cell of the rooms.</summary>
    public bool Lets(long character, bool sameGuild, int x, int y) =>
        RoomAt(x, y) is not { } room || (KindOf(Rooms[room].Gem) is >= 0 and var kind && (Rights ?? HavenRights.Open).Allow(character, sameGuild, kind));

    /// <summary>How it looks inside; 0 is as all of them do at first.</summary>
    public int Look { get; init; }

    /// <summary>What its owner has set the orchestrion to play.</summary>
    public HavenTune? Tune { get; init; }

    /// <summary>What its owner has planted in the gardens.</summary>
    public IReadOnlyList<RanchGrowth> Growing { get; init; } = [];

    /// <summary>Where its owner was when it went in.</summary>
    public Place? Outside { get; init; }

    public Place Inside => Door with { Copy = CopyOf(Owner) };

    /// <summary>The number of its copy of the world, which no party has.</summary>
    public static long CopyOf(long owner) => -owner;

    public static bool IsGem(int item) => KindOf(item) >= 0;

    public static int KindOf(int gem) => Array.FindIndex(Kinds, kind => kind.Contains(gem));

    /// <summary>The room a cell is in; null out of all of them.</summary>
    public static int? RoomAt(int x, int y) =>
        x is >= 0 and < InARow * RoomSide && y is >= 0 and < InARow * RoomSide ? x / RoomSide * InARow + y / RoomSide : null;

    /// <summary>Whether one can be in a cell of the rooms: there is floor only where a gem has opened them.</summary>
    public bool HasFloor(int x, int y) => RoomAt(x, y) is { } room && Rooms[room].Gem != 0;

    /// <summary>The place among the kinds of the gem that makes a garden, and the ground that the client puts in the whole of its room (fzH.gB).</summary>
    private const int Garden = 4, GardenSoil = 28;

    /// <summary>The kind of ground of a cell: only in the gardens does anything grow.</summary>
    public int SoilAt(int x, int y) => RoomAt(x, y) is { } room && KindOf(Rooms[room].Gem) == Garden ? GardenSoil : 0;

    public HavenBag With(int place, HavenRoom room) => this with { Rooms = [.. Rooms.Select((each, at) => at == place ? room : each)] };
}

public interface IWakfuHavenBags
{
    HavenBag Of(long character);

    void Save(HavenBag bag);
}

public sealed class SqliteHavenBags : IWakfuHavenBags
{
    private readonly string _connection;

    public SqliteHavenBags(string connectionString)
    {
        _connection = connectionString;
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "CREATE TABLE IF NOT EXISTS WakfuHavenBags (Owner INTEGER PRIMARY KEY, Data TEXT NOT NULL)";
        command.ExecuteNonQuery();
    }

    public HavenBag Of(long character)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "SELECT Data FROM WakfuHavenBags WHERE Owner = $owner";
        command.Parameters.AddWithValue("$owner", character);
        return command.ExecuteScalar() is string data && JsonSerializer.Deserialize<HavenBag>(data) is { } bag ? bag : new HavenBag(character);
    }

    public void Save(HavenBag bag)
    {
        using SqliteConnection db = Open();
        using SqliteCommand command = db.CreateCommand();
        command.CommandText = "INSERT OR REPLACE INTO WakfuHavenBags VALUES ($owner, $data)";
        command.Parameters.AddWithValue("$owner", bag.Owner);
        command.Parameters.AddWithValue("$data", JsonSerializer.Serialize(bag));
        command.ExecuteNonQuery();
    }

    private SqliteConnection Open()
    {
        var db = new SqliteConnection(_connection);
        db.Open();
        return db;
    }
}
