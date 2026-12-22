using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Handlers;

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
    /// <summary>The dialog open (DialogTypeEnum), 0 when none.</summary>
    public uint Dialog { get; set; }

    /// <summary>In an NPC dialog: the NPC (its template id) and the message on screen.</summary>
    public int DialogNpc { get; set; }

    public int DialogMessage { get; set; }
    public int ActorId { get; } = Dofus2Ids.Of(character.Id);
    public Dofus2Progress Progress { get; } = Dofus2Progress.Of(character);
    public List<Dofus2Item> Inventory { get; } = Dofus2Items.Load(character.Id);
    public int Level => Math.Max(1, Character.Level);

    /// <summary>What the worn items add, per characteristic.</summary>
    public Dictionary<string, int> Gear => Dofus2Stats.Of(Inventory);

    public int BaseActionPoints => Level >= 100 ? 7 : 6;
    public const int BaseMovementPoints = 3;
    public int MaxLife => 50 + 5 * (Level - 1) + Progress.Vitality + Gear.GetValueOrDefault("vitality");
    public int ActionPoints => BaseActionPoints + Gear.GetValueOrDefault("ap");
    public int MovementPoints => BaseMovementPoints + Gear.GetValueOrDefault("mp");

    /// <summary>A characteristic with what the worn items add to it.</summary>
    public int Total(string stat) => Gear.GetValueOrDefault(stat) + stat switch
    {
        "vitality" => Progress.Vitality, "wisdom" => Progress.Wisdom, "strength" => Progress.Strength,
        "intelligence" => Progress.Intelligence, "chance" => Progress.Chance, "agility" => Progress.Agility,
        "prospecting" => 100, _ => 0,
    };

    public int WeightMax => 1000 + 5 * Math.Max(0, Total("strength"));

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
        Connected[character.Id] = player;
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
            new InventoryContentMessage
            {
                Kamas = (uint)Math.Clamp(player.Progress.Kamas, 0, uint.MaxValue),
                Objects = player.Inventory.Select(i => i.ToObjectItem()).ToList(),
            },
            WeightOf(player),
            new SpellListMessage { SpellPrevisualization = true, Spells = spells },
            new ShortcutBarContentMessage { BarType = 1, Shortcuts = bar },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
            ChannelsOf(player));
    }

    /// <summary>
    /// The chat channels the character has on: every one but the staff's (which only the staff gets), and the
    /// private, information and fight log ones. The client shows only what comes on an enabled channel, the
    /// fight log it writes itself included.
    /// </summary>
    private static EnabledChannelsMessage ChannelsOf(Dofus2Player player)
    {
        bool staff = Jondo.Unity.Launcher.Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), Jondo.Unity.Launcher.Roles.Moderador);
        uint[] channels = [0, 1, 2, 3, 4, 5, 6, 7, 9, 10, 11, 12, 13];
        return new EnabledChannelsMessage { Channels = [.. channels, .. staff ? new uint[] { 8 } : []], Disallowed = [] };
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

    public static InventoryWeightMessage WeightOf(Dofus2Player player) =>
        new() { Weight = (uint)Dofus2Items.Weight(player.Inventory), WeightMax = (uint)player.WeightMax };

    /// <summary>The character's look with what it wears that has an appearance (anything but a pet).</summary>
    /// <summary>The initiative of the sheet: the four element characteristics with the items' initiative.</summary>
    public static int InitiativeOf(Dofus2Player player) =>
        player.Total("strength") + player.Total("intelligence") + player.Total("chance") + player.Total("agility")
        + player.Gear.GetValueOrDefault("initiative");

    public static EntityLook LookOf(Dofus2Player player) =>
        Dofus2Looks.Character(player.Character.Breed, player.Character.Sex == 1, player.Character.Colors,
            player.Inventory.Where(i => i.Position != Dofus2Items.Bag && i.Position != 8)
                .Select(i => Dofus2Items.SkinOf(i.Gid)).Where(a => a > 0));

    private static CharacterBaseCharacteristic Characteristic(int value, int gear) =>
        new() { Base = value, ObjectsAndMountBonus = gear };

    /// <summary>The character sheet: life, AP and MP now (in a fight, what is left of them this turn).</summary>
    public static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp) => StatsOf(player, life, ap, mp, player.Gear);

    private static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp, Dictionary<string, int> gear) => new()
    {
        Stats = new CharacterCharacteristicsInformations
        {
            Experience = player.Progress.Experience,
            ExperienceLevelFloor = Dofus2Experience.Floor(player.Level),
            ExperienceNextLevelFloor = Dofus2Experience.NextFloor(player.Level),
            Kamas = (uint)Math.Clamp(player.Progress.Kamas, 0, uint.MaxValue),
            StatsPoints = (uint)player.Progress.StatsPoints,
            SpellsPoints = (uint)player.Progress.SpellsPoints,
            Vitality = Characteristic(player.Progress.Vitality, gear.GetValueOrDefault("vitality")),
            Wisdom = Characteristic(player.Progress.Wisdom, gear.GetValueOrDefault("wisdom")),
            Strength = Characteristic(player.Progress.Strength, gear.GetValueOrDefault("strength")),
            Intelligence = Characteristic(player.Progress.Intelligence, gear.GetValueOrDefault("intelligence")),
            Chance = Characteristic(player.Progress.Chance, gear.GetValueOrDefault("chance")),
            Agility = Characteristic(player.Progress.Agility, gear.GetValueOrDefault("agility")),
            Range = Characteristic(0, gear.GetValueOrDefault("range")),
            CriticalHit = Characteristic(0, gear.GetValueOrDefault("critical")),
            HealBonus = Characteristic(0, gear.GetValueOrDefault("heal")),
            AllDamagesBonus = Characteristic(0, gear.GetValueOrDefault("damage")),
            DamagesBonusPercent = Characteristic(0, gear.GetValueOrDefault("power")),
            // Initiative: the four element characteristics added up (the client scales it by life left).
            Initiative = Characteristic(
                player.Progress.Strength + player.Progress.Intelligence + player.Progress.Chance + player.Progress.Agility,
                gear.GetValueOrDefault("strength") + gear.GetValueOrDefault("intelligence") + gear.GetValueOrDefault("chance")
                + gear.GetValueOrDefault("agility") + gear.GetValueOrDefault("initiative")),
            LifePoints = (uint)Math.Max(0, life),
            MaxLifePoints = (uint)player.MaxLife,
            EnergyPoints = 10000,
            MaxEnergyPoints = 10000,
            ActionPointsCurrent = ap,
            MovementPointsCurrent = mp,
            ActionPoints = Characteristic(player.BaseActionPoints, gear.GetValueOrDefault("ap")),
            MovementPoints = Characteristic(Dofus2Player.BaseMovementPoints, gear.GetValueOrDefault("mp")),
            Prospecting = Characteristic(100, gear.GetValueOrDefault("prospecting")),
            SummonableCreaturesBoost = Characteristic(1, gear.GetValueOrDefault("summons")),
        },
    };

    public static Task HandleAsync(Dofus2Connection connection, NetworkMessage message)
    {
        var player = connection.Player;
        if (player is null) return Task.CompletedTask;
        // The staff's commands, in or out of a fight: in the chat with a dot, or in the admin console.
        if (message is ChatClientMultiMessage typed && Dofus2Commands.IsCommand(typed.Content.Trim()))
            return Dofus2Commands.RunAsync(player, typed.Content, console: false);
        if (message is AdminCommandMessage admin) return Dofus2Commands.RunAsync(player, admin.Content, console: true);
        // The party, its window and its chat, in or out of a fight.
        if (Dofus2Parties.Handles(message)) return Dofus2Parties.HandleAsync(player, message);
        if (message is ChatClientMultiMessage { Channel: Dofus2Parties.PartyChannel } said) return PartyChatAsync(player, said);
        // The quest book opens in a fight too, and the tutorial goes on through its own.
        if (message is QuestStepInfoRequestMessage info) return Dofus2Quests.SendStepAsync(player, (int)info.QuestId);
        if (message is QuestObjectiveValidationMessage done) return Dofus2Tutorial.ValidateAsync(player, (int)done.QuestId, (int)done.ObjectiveId);
        if (player.Fight is { } fight) return fight.HandleAsync(player, message);
        return message switch
        {
            GameContextCreateRequestMessage => EnterAsync(player),
            MapInformationsRequestMessage request => SendMapAsync(player, request.MapId),
            GameMapMovementRequestMessage move => MoveAsync(player, move),
            GameMapMovementConfirmMessage => ConfirmMoveAsync(player),
            GameMapMovementCancelMessage cancel => CancelMoveAsync(player, (int)cancel.CellId),
            ChangeMapMessage change => ChangeMapAsync(player, change.MapId),
            ChatClientMultiMessage chat => ChatAsync(player, chat),
            // A channel switched on or off in the chat's options: the client waits for the server to agree.
            ChannelEnablingMessage channel => player.Connection.SendAsync(new ChannelEnablingChangeMessage { Channel = channel.Channel, Enable = channel.Enable }),
            StatsUpgradeRequestMessage boost => BoostStatAsync(player, (int)boost.StatId, (int)boost.BoostPoint),
            SpellUpgradeRequestMessage upgrade => UpgradeSpellAsync(player, (int)upgrade.SpellId),
            ObjectSetPositionMessage set => Dofus2Inventory.SetPositionAsync(player, (long)set.ObjectUID, (int)set.Position, (int)set.Quantity),
            ObjectDeleteMessage delete => Dofus2Inventory.DestroyAsync(player, (long)delete.ObjectUID, (int)delete.Quantity),
            InteractiveUseRequestMessage use => Dofus2Interactives.UseAsync(player, (int)use.ElemId, use.SkillInstanceUid),
            TeleportRequestMessage teleport => Dofus2Interactives.TeleportAsync(player, (int)teleport.TeleporterType, teleport.MapId),
            _ when Dofus2Duels.Handles(message) => Dofus2Duels.HandleAsync(player, message),
            _ when Dofus2Trades.Handles(message) => Dofus2Trades.HandleAsync(player, message),
            LeaveDialogRequestMessage when Dofus2Trades.Busy(player) => Dofus2Trades.LeaveAsync(player),
            LeaveDialogRequestMessage when Dofus2Shops.InShop(player) => Dofus2Shops.LeaveAsync(player),
            LeaveDialogRequestMessage => LeaveDialogAsync(player),
            ExchangeBuyMessage buy => Dofus2Shops.BuyAsync(player, (int)buy.ObjectToBuyId, (int)buy.Quantity),
            ExchangeSellMessage sell => Dofus2Shops.SellAsync(player, sell.ObjectToSellId, (int)sell.Quantity),
            NpcGenericActionRequestMessage act => Dofus2Npcs.ActAsync(player, act.NpcId, (int)act.NpcActionId),
            NpcDialogReplyMessage reply => Dofus2Npcs.ReplyAsync(player, (int)reply.ReplyId),
            QuestListRequestMessage => Dofus2Quests.SendListAsync(player),
            GuidedModeReturnRequestMessage => Dofus2Tutorial.ReturnAsync(player),
            GuidedModeQuitRequestMessage => Dofus2Tutorial.QuitAsync(player),
            // The alignment tab's balance and bonus: no prism has been placed, so there is none.
            PrismBalanceRequestMessage => player.Connection.SendAsync(new PrismBalanceResultMessage { TotalBalanceValue = 0, SubAreaBalanceValue = 0 }),
            PrismCurrentBonusRequestMessage => player.Connection.SendAsync(new PrismAlignmentBonusResultMessage
                { AlignmentBonus = new AlignmentBonusInformations { Pctbonus = 0, Grademult = 1 } }),
            GameRolePlayArenaRegisterMessage => Dofus2Arena.RegisterAsync(player),
            GameRolePlayArenaUnregisterMessage => Dofus2Arena.UnregisterAsync(player),
            GameRolePlayArenaFightAnswerMessage answer => Dofus2Arena.AnswerAsync(player, answer.FightId, answer.Accept),
            _ => Task.CompletedTask,
        };
    }

    private static async Task EnterAsync(Dofus2Player player)
    {
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = GameContextEnum.ROLE_PLAY },
            // The banner shows life, AP and MP from the sheet it gets once it exists, not the one sent at selection.
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
            Dofus2Arena.InfosOf(player),
            // Without a rank the alignment tab of the 2.07 client fails to open. Rank 0 is the neutral one.
            new AlignmentRankUpdateMessage { AlignmentRank = 0, Verbose = false });
        if (Jondo.Unity.Launcher.Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), Jondo.Unity.Launcher.Roles.Moderador))
            await player.Connection.SendAsync(Dofus2Commands.List(player));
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
            Actors = [Actor(player), .. others.Select(Actor), .. Groups(player.MapId), .. Dofus2Npcs.On(player.MapId).Select(Dofus2Npcs.Actor)],
            InteractiveElements = Dofus2Interactives.InteractivesOf(player.MapId),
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
        Look = LookOf(player),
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
        if (Dofus2Interactives.FloorWarp(player.MapId, player.CellId) is { } warp)
            return TeleportAsync(player, warp.Map, warp.Cell);
        // Walking onto a group of monsters is how a fight starts in the 2012 client.
        return Dofus2Monsters.At(player.MapId, player.CellId) is { } group
            ? Dofus2Fight.StartAsync(player, group)
            : Task.CompletedTask;
    }

    /// <summary>Experience outside a fight (the test route): the sheet, and the level and spells if it went up.</summary>
    public static async Task GainExperienceAsync(Dofus2Player player, long amount)
    {
        int levels = AddExperience(player, amount);
        await player.Connection.SendAsync(StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        if (levels <= 0) return;
        await ShowLevelUpAsync(player, levels);
    }

    /// <summary>The level-up window, and the spells that open at the new level in the book and the bar.</summary>
    public static async Task ShowLevelUpAsync(Dofus2Player player, int levels)
    {
        await player.Connection.SendAsync(new CharacterLevelUpMessage { NewLevel = (uint)player.Level });
        await SendSpellsAsync(player);
        // The client only looks at whether its Kolizeum button may be used as the character comes in
        // (Banner.checkConquest), so the level that opens it leaves it grey until the character is chosen again.
        if (player.Level >= Dofus2Arena.MinimumLevel && player.Level - levels < Dofus2Arena.MinimumLevel)
            await player.Connection.SendAsync(new TextInformationMessage
            {
                MsgType = 0, MsgId = 0,
                Parameters = [CommandTexts.Get(Dofus2Commands.LanguageOf(player), "arena.reselect")],
            });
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
        if (Dofus2Tutorial.FoeOn(player.MapId) is null)
            await BroadcastAsync(player.MapId, new GameContextRemoveElementMessage { Id = group.Id });
    }

    /// <summary>A Kolizeum fight takes the player away from its map.</summary>
    public static void LeaveMapForArena(Dofus2Player player) => RemoveFromMap(player);

    private static Task CancelMoveAsync(Dofus2Player player, int cell)
    {
        player.PendingCell = -1;
        if (Dofus2Maps.IsWalkable(player.MapId, cell)) player.CellId = cell;
        return Task.CompletedTask;
    }

    private static Task LeaveDialogAsync(Dofus2Player player)
    {
        uint dialog = player.Dialog;
        player.Dialog = 0;
        player.DialogNpc = 0;
        player.DialogMessage = 0;
        return player.Connection.SendAsync(new LeaveDialogMessage { DialogType = dialog });
    }

    /// <summary>Takes a character to a cell of another map (a door, a zaap, a hole in the floor).</summary>
    public static async Task TeleportAsync(Dofus2Player player, long mapId, int cellId)
    {
        if (!Dofus2Maps.Exists(mapId)) return;
        if (!Dofus2Maps.IsWalkable(mapId, cellId)) cellId = Dofus2Maps.NearestWalkable(mapId, cellId);
        await LeavingMapAsync(player);
        RemoveFromMap(player);
        player.MapId = mapId;
        player.CellId = cellId;
        player.PendingCell = -1;
        Save(player);
        await SendCurrentMapAsync(player);
        await Dofus2Parties.ShowPlaceAsync(player);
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
        if (target == right && await Dofus2Tutorial.CrossAsync(player)) return;
        if (!Dofus2Maps.Exists(target)) return;
        if (Dofus2Maps.IsScenery(player.MapId, target))
        {
            // The client's map file leads to a piece of scenery drawn for the edge of the screen: the walk goes on to
            // the map at its other side.
            int dx = target == right ? 1 : target == left ? -1 : 0, dy = target == bottom ? 1 : target == top ? -1 : 0;
            if ((Dofus2Maps.BeyondScenery(target, dx, dy) ?? Dofus2Maps.OutdoorNextTo(player.MapId, dx, dy)) is not { } real)
            {
                Dofus2Log.Info(Tag, $"{player.Character.Name}: nothing beyond that edge of {player.MapId}");
                return;
            }
            target = (uint)real;
        }
        next = Math.Clamp(next, 0, 559);
        if (!Dofus2Maps.IsWalkable(target, next)) next = Dofus2Maps.NearestWalkable(target, next);

        await LeavingMapAsync(player);
        RemoveFromMap(player);
        player.MapId = target;
        player.CellId = next;
        player.PendingCell = -1;
        Save(player);
        await SendCurrentMapAsync(player);
        await Dofus2Parties.ShowPlaceAsync(player);
    }

    /// <summary>Leaving a map ends what was asked to somebody on it: challenges and trades.</summary>
    private static async Task LeavingMapAsync(Dofus2Player player)
    {
        await Dofus2Duels.Forget(player);
        await Dofus2Trades.Forget(player);
    }

    /// <summary>The party channel: every member hears it, wherever it is.</summary>
    private static Task PartyChatAsync(Dofus2Player player, ChatClientMultiMessage chat)
    {
        var text = chat.Content.Trim();
        if (text.Length == 0) return Task.CompletedTask;
        var message = new ChatServerMessage
        {
            Channel = Dofus2Parties.PartyChannel,
            Content = text.Length > 512 ? text[..512] : text,
            Timestamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
            Fingerprint = "",
            SenderId = player.ActorId,
            SenderName = player.Character.Name,
            SenderAccountId = (int)player.Connection.AccountId,
        };
        return Task.WhenAll(Dofus2Parties.MembersOf(player).Select(m => m.Connection.SendAsync(message)));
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

    /// <summary>Every connected 2.x character, on a map or in a fight.</summary>
    public static IEnumerable<Dofus2Player> Online => Connected.Values;

    private static readonly ConcurrentDictionary<long, Dofus2Player> Connected = new();

    /// <summary>A connected character by its name, whatever its case.</summary>
    public static Dofus2Player? Named(string name) =>
        Online.FirstOrDefault(p => string.Equals(p.Character.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A character standing on the map, by its actor id.</summary>
    public static Dofus2Player? OnMap(long mapId, long actorId) =>
        MapActors.TryGetValue(mapId, out var actors) ? actors.Values.FirstOrDefault(p => p.ActorId == actorId) : null;

    public static Task ShowLookAsync(Dofus2Player player) =>
        BroadcastAsync(player.MapId, new GameContextRefreshEntityLookMessage { Id = player.ActorId, Look = LookOf(player) });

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

    internal static void Save(Dofus2Player player) =>
        DatabaseManager.SetPlaceOffline(player.Character.Id, player.MapId, player.CellId);

    /// <summary>Called when a game connection closes.</summary>
    public static void Leave(Dofus2Connection connection)
    {
        if (connection.Player is not { } player) return;
        Connected.TryRemove(new KeyValuePair<long, Dofus2Player>(player.Character.Id, player));
        Dofus2Duels.Forget(player).GetAwaiter().GetResult();
        Dofus2Trades.Forget(player).GetAwaiter().GetResult();
        Dofus2Parties.Forget(player).GetAwaiter().GetResult();
        Dofus2Arena.Forget(player);
        if (player.Fight is { } fight) fight.LeaveAsync(player).GetAwaiter().GetResult();
        RemoveFromMap(player);
        Save(player);
    }
}
