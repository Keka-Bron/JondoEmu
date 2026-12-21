using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A 2.x character in the world.</summary>
internal sealed class Dofus2Player(Dofus2Connection connection, DbCharacter character)
{
    public Dofus2Connection Connection { get; } = connection;
    public DbCharacter Character { get; } = character;
    public long MapId { get; set; }
    public int CellId { get; set; }
    public int Direction { get; set; } = 1;
    public int PendingCell { get; set; } = -1;
    public bool InWorld { get; set; }
    public int ActorId { get; } = Dofus2Ids.Of(character.Id);
    public int Level => Math.Max(1, Character.Level);
    public int MaxLife => 50 + 5 * (Level - 1);
    public int ActionPoints => Level >= 100 ? 7 : 6;
    public int MovementPoints => 3;

    /// <summary>Life left after the last fight; it is back to full when the character logs in again.</summary>
    public int Life { get; set; } = 50 + 5 * (Math.Max(1, character.Level) - 1);

    public Dofus2Fight? Fight { get; set; }
}

/// <summary>
/// The 2.x role-play world: entering a map, the actors on it, walking, changing map and map chat.
/// Map geometry comes from the 2.07 client's own map files (<see cref="Dofus2Maps"/>).
/// </summary>
internal static class Dofus2World
{
    private const string Tag = "world";

    /// <summary>The key of the 2.07 client's map files, sent in every CurrentMapMessage.</summary>
    public const string MapKey = "649ae451ca33ec53bbcbcc33becf15f4";

    private static readonly ConcurrentDictionary<long, ConcurrentDictionary<long, Dofus2Player>> MapActors = new();

    public static (long MapId, int CellId) StartPosition => Dofus2Maps.Start;

    public static Dofus2Player Load(Dofus2Connection connection, DbCharacter character)
    {
        var (map, cell) = DatabaseManager.PlaceOfOffline(character.Id);
        if (map <= 0 || !Dofus2Maps.Exists(map)) (map, cell) = Dofus2Maps.Start;
        if (!Dofus2Maps.IsWalkable(map, cell)) cell = Dofus2Maps.NearestWalkable(map, cell);
        return new Dofus2Player(connection, character) { MapId = map, CellId = cell };
    }

    public static Task SendCharacterStateAsync(Dofus2Connection connection)
    {
        var player = connection.Player!;
        // Position 63 is "in the spell book" (the client refuses anything lower); the spell bar is its own message,
        // with the class spells from its first slot.
        var known = Dofus2Spells.Known(player.Character.Breed, player.Level);
        var spells = known.Select(id => new SpellItem { Position = 63, SpellId = id, SpellLevel = 1 }).ToList();
        var bar = known.Select((id, slot) => (Shortcut)new ShortcutSpell { Slot = (uint)slot, SpellId = (uint)id }).ToList();
        return connection.SendAsync(
            new InventoryContentMessage { Kamas = 0 },
            new SpellListMessage { SpellPrevisualization = true, Spells = spells },
            new ShortcutBarContentMessage { BarType = 1, Shortcuts = bar },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
    }

    /// <summary>The character sheet: life, AP and MP now (in a fight, what is left of them this turn).</summary>
    public static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp) => new()
    {
        Stats = new CharacterCharacteristicsInformations
        {
            LifePoints = (uint)Math.Max(0, life),
            MaxLifePoints = (uint)player.MaxLife,
            EnergyPoints = 10000,
            MaxEnergyPoints = 10000,
            ActionPointsCurrent = ap,
            MovementPointsCurrent = mp,
            ActionPoints = new CharacterBaseCharacteristic { Base = player.ActionPoints },
            MovementPoints = new CharacterBaseCharacteristic { Base = player.MovementPoints },
            Prospecting = new CharacterBaseCharacteristic { Base = 100 },
            SummonableCreaturesBoost = new CharacterBaseCharacteristic { Base = 1 },
        },
    };

    public static Task HandleAsync(Dofus2Connection connection, NetworkMessage message)
    {
        var player = connection.Player;
        if (player is null) return Task.CompletedTask;
        if (player.Fight is { } fight) return fight.HandleAsync(message);
        return message switch
        {
            GameContextCreateRequestMessage => EnterAsync(player),
            MapInformationsRequestMessage request => SendMapAsync(player, request.MapId),
            GameMapMovementRequestMessage move => MoveAsync(player, move),
            GameMapMovementConfirmMessage => ConfirmMoveAsync(player),
            GameMapMovementCancelMessage cancel => CancelMoveAsync(player, (int)cancel.CellId),
            ChangeMapMessage change => ChangeMapAsync(player, change.MapId),
            ChatClientMultiMessage chat => ChatAsync(player, chat),
            _ => Task.CompletedTask,
        };
    }

    private static async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY });
        await SendCurrentMapAsync(player);
    }

    private static Task SendCurrentMapAsync(Dofus2Player player) =>
        player.Connection.SendAsync(new CurrentMapMessage { MapId = (uint)player.MapId, MapKey = MapKey });

    private static async Task SendMapAsync(Dofus2Player player, uint mapId)
    {
        if (mapId != player.MapId) return;
        var actors = MapActors.GetOrAdd(player.MapId, _ => new());
        var others = actors.Values.Where(p => p != player).ToList();
        actors[player.Character.Id] = player;
        player.InWorld = true;

        var info = new MapComplementaryInformationsDataMessage
        {
            SubAreaId = (uint)Dofus2Maps.SubAreaOf(player.MapId),
            MapId = (uint)player.MapId,
            SubareaAlignmentSide = 0,
            Actors = [Actor(player), .. others.Select(Actor), .. Groups(player.MapId)],
        };
        await player.Connection.SendAsync(info);
        await BroadcastAsync(player.MapId, new GameRolePlayShowActorMessage { Informations = Actor(player) }, except: player);
    }

    private static List<GameRolePlayActorInformations> Groups(long mapId)
    {
        var groups = Dofus2Monsters.On(mapId);
        lock (groups) return groups.Select(g => (GameRolePlayActorInformations)Dofus2Monsters.Actor(g)).ToList();
    }

    private static GameRolePlayActorInformations Actor(Dofus2Player player) => new GameRolePlayCharacterInformations
    {
        ContextualId = player.ActorId,
        Look = Dofus2Looks.Character(player.Character.Breed, player.Character.Sex == 1, player.Character.Colors),
        Disposition = new EntityDispositionInformations { CellId = player.CellId, Direction = (uint)player.Direction },
        Name = player.Character.Name,
        HumanoidInfo = new HumanInformations { Restrictions = new ActorRestrictionsInformations() },
        AlignmentInfos = new ActorAlignmentInformations(),
    };

    private static async Task MoveAsync(Dofus2Player player, GameMapMovementRequestMessage move)
    {
        if (move.MapId != player.MapId || move.KeyMovements.Count == 0)
        {
            await player.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        // Each key movement is (direction << 12) | cell; the last one is where the walk ends.
        var last = move.KeyMovements[^1];
        int cell = (int)(last & 0xFFF);
        if (!Dofus2Maps.IsWalkable(player.MapId, cell))
        {
            await player.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        player.PendingCell = cell;
        player.Direction = (int)(last >> 12 & 7);
        await BroadcastAsync(player.MapId, new GameMapMovementMessage { KeyMovements = move.KeyMovements, ActorId = player.ActorId });
    }

    private static Task ConfirmMoveAsync(Dofus2Player player)
    {
        if (player.PendingCell < 0) return Task.CompletedTask;
        player.CellId = player.PendingCell;
        player.PendingCell = -1;
        Save(player);
        // Walking onto a group of monsters is how a fight starts in the 2012 client.
        return Dofus2Monsters.At(player.MapId, player.CellId) is { } group
            ? Dofus2Fight.StartAsync(player, group)
            : Task.CompletedTask;
    }

    /// <summary>The player and the group it attacked leave the role-play map for the fight.</summary>
    public static async Task LeaveMapForFightAsync(Dofus2Player player, Dofus2MonsterGroup group)
    {
        RemoveFromMap(player);
        await BroadcastAsync(player.MapId, new GameContextRemoveElementMessage { Id = group.Id });
    }

    private static Task CancelMoveAsync(Dofus2Player player, int cell)
    {
        player.PendingCell = -1;
        if (Dofus2Maps.IsWalkable(player.MapId, cell)) player.CellId = cell;
        return Task.CompletedTask;
    }

    private static async Task ChangeMapAsync(Dofus2Player player, uint target)
    {
        var (top, bottom, left, right) = Dofus2Maps.Neighbours(player.MapId);
        int cell = player.PendingCell >= 0 ? player.PendingCell : player.CellId;
        int next;
        if (target == right) next = cell - 13;
        else if (target == left) next = cell + 13;
        else if (target == top) next = cell + 532;
        else if (target == bottom) next = cell - 532;
        else
        {
            Dofus2Log.Warn(Tag, $"{player.Character.Name}: map {target} is not next to {player.MapId}");
            return;
        }
        if (!Dofus2Maps.Exists(target)) return;
        next = Math.Clamp(next, 0, 559);
        if (!Dofus2Maps.IsWalkable(target, next)) next = Dofus2Maps.NearestWalkable(target, next);

        RemoveFromMap(player);
        player.MapId = target;
        player.CellId = next;
        player.PendingCell = -1;
        Save(player);
        await SendCurrentMapAsync(player);
    }

    private static Task ChatAsync(Dofus2Player player, ChatClientMultiMessage chat)
    {
        var text = chat.Content.Trim();
        if (text.Length == 0) return Task.CompletedTask;
        var message = new ChatServerMessage
        {
            Channel = 0,
            Content = text.Length > 512 ? text[..512] : text,
            Timestamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Fingerprint = "",
            SenderId = player.ActorId,
            SenderName = player.Character.Name,
            SenderAccountId = (int)player.Connection.AccountId,
        };
        return BroadcastAsync(player.MapId, message);
    }

    private static async Task BroadcastAsync(long mapId, NetworkMessage message, Dofus2Player? except = null)
    {
        if (!MapActors.TryGetValue(mapId, out var actors)) return;
        foreach (var other in actors.Values)
        {
            if (other != except && other.InWorld) await other.Connection.SendAsync(message);
        }
    }

    private static void RemoveFromMap(Dofus2Player player)
    {
        player.InWorld = false;
        if (MapActors.TryGetValue(player.MapId, out var actors) && actors.TryRemove(player.Character.Id, out _))
            _ = BroadcastAsync(player.MapId, new GameContextRemoveElementMessage { Id = player.ActorId });
    }

    private static void Save(Dofus2Player player) =>
        DatabaseManager.SetPlaceOffline(player.Character.Id, player.MapId, player.CellId);

    /// <summary>Called when a game connection closes.</summary>
    public static void Leave(Dofus2Connection connection)
    {
        if (connection.Player is not { } player) return;
        RemoveFromMap(player);
        Save(player);
    }
}
