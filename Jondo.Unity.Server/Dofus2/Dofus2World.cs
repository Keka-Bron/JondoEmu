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
    public Dofus2Progress Progress { get; } = Dofus2Progress.Of(character);
    public int Level => Math.Max(1, Character.Level);
    public int MaxLife => 50 + 5 * (Level - 1) + Progress.Vitality;
    public int ActionPoints => Level >= 100 ? 7 : 6;
    public int MovementPoints => 3;

    /// <summary>Life left after the last fight; it is back to full when the character logs in again.</summary>
    public int Life { get; set; }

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
        var player = new Dofus2Player(connection, character) { MapId = map, CellId = cell };
        player.Life = player.MaxLife;
        return player;
    }

    public static Task SendCharacterStateAsync(Dofus2Connection connection)
    {
        var player = connection.Player!;
        // Position 63 is "in the spell book" (the client refuses anything lower); the spell bar is its own message,
        // with the class spells from its first slot.
        var known = Dofus2Spells.Known(player.Character.Breed, player.Level);
        var spells = known.Select(id => new SpellItem
        {
            Position = 63, SpellId = id, SpellLevel = player.Progress.SpellLevel(id),
        }).ToList();
        var bar = known.Select((id, slot) => (Shortcut)new ShortcutSpell { Slot = (uint)slot, SpellId = (uint)id }).ToList();
        return connection.SendAsync(
            new InventoryContentMessage { Kamas = (uint)Math.Clamp(player.Progress.Kamas, 0, uint.MaxValue) },
            new SpellListMessage { SpellPrevisualization = true, Spells = spells },
            new ShortcutBarContentMessage { BarType = 1, Shortcuts = bar },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
    }

    /// <summary>The spell book and bar again, after a level or a spell point changed them.</summary>
    public static Task SendSpellsAsync(Dofus2Player player)
    {
        var known = Dofus2Spells.Known(player.Character.Breed, player.Level);
        return player.Connection.SendAsync(
            new SpellListMessage
            {
                SpellPrevisualization = true,
                Spells = known.Select(id => new SpellItem { Position = 63, SpellId = id, SpellLevel = player.Progress.SpellLevel(id) }).ToList(),
            },
            new ShortcutBarContentMessage
            {
                BarType = 1,
                Shortcuts = known.Select((id, slot) => (Shortcut)new ShortcutSpell { Slot = (uint)slot, SpellId = (uint)id }).ToList(),
            });
    }

    /// <summary>The character sheet: life, AP and MP now (in a fight, what is left of them this turn).</summary>
    public static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp) => new()
    {
        Stats = new CharacterCharacteristicsInformations
        {
            Experience = player.Progress.Experience,
            ExperienceLevelFloor = Dofus2Experience.Floor(player.Level),
            ExperienceNextLevelFloor = Dofus2Experience.NextFloor(player.Level),
            Kamas = (uint)Math.Clamp(player.Progress.Kamas, 0, uint.MaxValue),
            StatsPoints = (uint)player.Progress.StatsPoints,
            SpellsPoints = (uint)player.Progress.SpellsPoints,
            Vitality = new CharacterBaseCharacteristic { Base = player.Progress.Vitality },
            Wisdom = new CharacterBaseCharacteristic { Base = player.Progress.Wisdom },
            Strength = new CharacterBaseCharacteristic { Base = player.Progress.Strength },
            Intelligence = new CharacterBaseCharacteristic { Base = player.Progress.Intelligence },
            Chance = new CharacterBaseCharacteristic { Base = player.Progress.Chance },
            Agility = new CharacterBaseCharacteristic { Base = player.Progress.Agility },
            // Initiative: the four element characteristics added up (the client scales it by life left).
            Initiative = new CharacterBaseCharacteristic
            {
                Base = player.Progress.Strength + player.Progress.Intelligence + player.Progress.Chance + player.Progress.Agility,
            },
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
            StatsUpgradeRequestMessage boost => BoostStatAsync(player, (int)boost.StatId, (int)boost.BoostPoint),
            SpellUpgradeRequestMessage upgrade => UpgradeSpellAsync(player, (int)upgrade.SpellId),
            _ => Task.CompletedTask,
        };
    }

    private static async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            // The banner shows life, AP and MP from the sheet it gets once it exists, not the one sent at selection.
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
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

    /// <summary>
    /// Adds experience; each level reached gives 5 characteristic points and 1 spell point, and the character's
    /// level is saved with it. Returns how many levels were gained.
    /// </summary>
    public static int AddExperience(Dofus2Player player, long amount)
    {
        var progress = player.Progress;
        int before = player.Level;
        progress.Experience = Math.Min(progress.Experience + Math.Max(0, amount), Dofus2Experience.Floor(Dofus2Experience.MaxLevel));
        int after = Math.Max(before, Dofus2Experience.LevelFor(progress.Experience));
        int gained = after - before;
        if (gained > 0)
        {
            progress.StatsPoints += 5 * gained;
            progress.SpellsPoints += gained;
            player.Character.Level = after;
            DatabaseManager.SetLevelOffline(player.Character.Id, after);
            player.Life = player.MaxLife;
        }
        progress.Save();
        return gained;
    }

    /// <summary>
    /// Spends characteristic points as the class's table says (Breeds.d2o): the price of each step depends on the
    /// characteristic's base value. Answers how much the characteristic went up.
    /// </summary>
    private static async Task BoostStatAsync(Dofus2Player player, int stat, int points)
    {
        var progress = player.Progress;
        int gained = 0;
        if (Dofus2Spells.StatFields.ContainsKey(stat) && points > 0 && points <= progress.StatsPoints)
        {
            ref int value = ref StatRef(progress, stat);
            int left = points;
            while (true)
            {
                var (cost, gain) = Dofus2Spells.StatCost(player.Character.Breed, stat, value);
                if (left < cost) break;
                left -= cost;
                value += gain;
                gained += gain;
            }
            progress.StatsPoints -= points - left;
            if (stat == 11) player.Life += gained;
            progress.Save();
        }
        await player.Connection.SendAsync(
            new StatsUpgradeResultMessage { NbCharacBoost = (uint)gained },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
    }

    private static ref int StatRef(Dofus2Progress progress, int stat)
    {
        switch (stat)
        {
            case 10: return ref progress.StrengthRef;
            case 11: return ref progress.VitalityRef;
            case 12: return ref progress.WisdomRef;
            case 13: return ref progress.ChanceRef;
            case 14: return ref progress.AgilityRef;
            default: return ref progress.IntelligenceRef;
        }
    }

    /// <summary>
    /// Raises a class spell one level: level N to N+1 costs N spell points, the last level waits for character
    /// level 100, and each level asks the character level SpellLevels.d2o gives it.
    /// </summary>
    private static async Task UpgradeSpellAsync(Dofus2Player player, int spellId)
    {
        var progress = player.Progress;
        int current = progress.SpellLevel(spellId);
        var next = Dofus2Spells.Level(spellId, current + 1);
        bool known = Dofus2Spells.Known(player.Character.Breed, player.Level).Contains(spellId);
        int top = Math.Min(Dofus2Spells.LevelCount(spellId), player.Level >= 100 ? 6 : 5);
        if (!known || next is null || current + 1 > top || progress.SpellsPoints < current || next.MinPlayerLevel > player.Level)
        {
            await player.Connection.SendAsync(new SpellUpgradeFailureMessage());
            return;
        }
        progress.SpellsPoints -= current;
        progress.SpellLevels[spellId] = current + 1;
        progress.Save();
        await player.Connection.SendAsync(
            new SpellUpgradeSuccessMessage { SpellId = spellId, SpellLevel = current + 1 },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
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
