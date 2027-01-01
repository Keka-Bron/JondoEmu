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

    /// <summary>Its client has been given a context: the loading screen is over.</summary>
    public bool Entered { get; set; }
    /// <summary>The dialog open (DialogTypeEnum), 0 when none.</summary>
    public uint Dialog { get; set; }

    /// <summary>In an NPC dialog: the NPC (its template id) and the message on screen.</summary>
    public int DialogNpc { get; set; }

    public int DialogMessage { get; set; }

    /// <summary>The reply that led to the message now shown, 0 on the dialog's first one.</summary>
    public int DialogReply { get; set; }
    public int ActorId { get; } = Dofus2Ids.Of(character.Id);
    public Dofus2Progress Progress { get; } = Dofus2Progress.Of(character);
    public Dofus2Bag Inventory { get; } = Dofus2Items.Load(character.Id);

    /// <summary>A fight waited for the character when it was chosen: until that ends, what it wins is not in here.</summary>
    public bool Awaited { get; } = Dofus2Fight.Awaits(character.Id);
    public int Level => Math.Max(1, Character.Level);

    /// <summary>What the worn items add, per characteristic.</summary>
    public Dictionary<string, int> Gear => Dofus2Stats.Of(Inventory.Concat(Dofus2Mounts.Worn(this)));

    /// <summary>What the worn items change of its spells.</summary>
    public Dofus2SpellBoosts SpellBoosts => Dofus2SpellBoosts.Of(Inventory);

    /// <summary>One of its spells at the level it has it, as its items let it cast it.</summary>
    public Dofus2SpellLevel? SpellOf(int spellId) => SpellBoosts.Apply(Dofus2Spells.Level(spellId, Progress.SpellLevel(spellId)));

    public int BaseActionPoints => Level >= 100 ? 7 : 6;
    public const int BaseMovementPoints = 3;
    public int MaxLife => 50 + 5 * (Level - 1) + Progress.Vitality + Gear.GetValueOrDefault("vitality");
    public int ActionPoints => ServerSettings.Capped(BaseActionPoints + Gear.GetValueOrDefault("ap"), Dofus2Rules.Current.MaxActionPoints);
    public int MovementPoints => ServerSettings.Capped(BaseMovementPoints + Gear.GetValueOrDefault("mp"), Dofus2Rules.Current.MaxMovementPoints);

    /// <summary>A characteristic with what the worn items add to it.</summary>
    public int Total(string stat) => Gear.GetValueOrDefault(stat) + stat switch
    {
        "vitality" => Progress.Vitality, "wisdom" => Progress.Wisdom, "strength" => Progress.Strength,
        "intelligence" => Progress.Intelligence, "chance" => Progress.Chance, "agility" => Progress.Agility,
        "prospecting" => 100, _ => 0,
    };

    public int WeightMax => 1000 + 5 * Math.Max(0, Total("strength")) + Gear.GetValueOrDefault("pods") + Dofus2Jobs.Pods(this);

    /// <summary>Life left after the last fight, coming back since; it is full when the character logs in again.</summary>
    public int Life { get => Rest.Life; set => Rest.Life = value; }

    public Dofus2Rest Rest { get; } = new();

    private int _most, _owed;

    /// <summary>
    /// The most life changed: what is missing stays missing, so taking a belt off and putting it back costs nothing and
    /// heals nothing. The client moves both together for a vitality boost too (its StatBuff).
    /// </summary>
    public void FitLife()
    {
        int most = MaxLife;
        Rest.Fit(most);
        if (Life >= _most) _owed = 0;
        int life = _most > 0 ? Life + most - _most - _owed : Life;
        // One point always stays: what that hides is owed when the most goes up again.
        _owed = Math.Max(0, 1 - life);
        Life = Math.Clamp(life, 1, Math.Max(1, most));
        _most = most;
    }

    public Dofus2Fight? Fight { get; set; }

    private int _leaving;
    private readonly TaskCompletionSource _gone = new(TaskCreationOptions.RunContinuationsAsynchronously);

    /// <summary>Ends once the character is out of the world and saved.</summary>
    public Task Gone => _gone.Task;

    /// <summary>Whether this is the one that takes the character out: only the first who asks is.</summary>
    public bool TakesOut() => Interlocked.Exchange(ref _leaving, 1) == 0;

    public void IsGone() => _gone.TrySetResult();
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
        var (map, cell) = Dofus2Roster.PlaceOf(character.Id);
        if (map <= 0 || !Dofus2Maps.Exists(map)) (map, cell) = Dofus2Maps.Start;
        if (!Dofus2Maps.IsWalkable(map, cell)) cell = Dofus2Maps.NearestWalkable(map, cell);
        var player = new Dofus2Player(connection, character) { MapId = map, CellId = cell };
        player.Life = player.MaxLife;
        player.FitLife();
        Connected[character.Id] = player;
        return player;
    }

    public static Task SendCharacterStateAsync(Dofus2Connection connection)
    {
        var player = connection.Player!;
        Dofus2ShortcutBars.Fill(player);
        Dofus2LivingObjects.Starve(player.Inventory);
        return connection.SendAsync(
            new InventoryContentAndPresetMessage
            {
                Presets = Dofus2Presets.All(player),
                Kamas = (uint)Math.Clamp(player.Progress.Kamas, 0, uint.MaxValue),
                Objects = player.Inventory.Select(i => i.ToObjectItem()).ToList(),
            },
            WeightOf(player),
            new SpellListMessage { SpellPrevisualization = true, Spells = SpellsOf(player) },
            Dofus2ShortcutBars.Content(player, Dofus2ShortcutBars.General),
            Dofus2ShortcutBars.Content(player, Dofus2ShortcutBars.Spells),
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
            Dofus2ChatChannels.Of(player));
    }

    /// <summary>
    /// The blow first: the client only lets it be used, from the bar or with its key, when it is one of the spells. Position
    /// 63 is "in the spell book" (the client refuses anything lower); the bars are their own messages.
    /// </summary>
    private static List<SpellItem> SpellsOf(Dofus2Player player) =>
    [
        new SpellItem { Position = 63, SpellId = Dofus2Spells.Punch, SpellLevel = 1 },
        .. Dofus2Belongings.SpellsOf(player).Select(id => new SpellItem { Position = 63, SpellId = id, SpellLevel = player.Progress.SpellLevel(id) }),
    ];

    /// <summary>The spell book and bar again, after a level or a spell point changed them.</summary>
    public static Task SendSpellsAsync(Dofus2Player player)
    {
        Dofus2ShortcutBars.Fill(player);
        return player.Connection.SendAsync(
            new SpellListMessage
            {
                SpellPrevisualization = true,
                Spells = SpellsOf(player),
            },
            Dofus2ShortcutBars.Content(player, Dofus2ShortcutBars.Spells));
    }

    public static InventoryWeightMessage WeightOf(Dofus2Player player) =>
        new() { Weight = (uint)Dofus2Items.Weight(player.Inventory), WeightMax = (uint)player.WeightMax };

    /// <summary>The character's look with what it wears that has an appearance (anything but a pet).</summary>
    /// <summary>The initiative of the sheet: the four element characteristics with the items' initiative.</summary>
    public static int InitiativeOf(Dofus2Player player) =>
        player.Total("strength") + player.Total("intelligence") + player.Total("chance") + player.Total("agility")
        + player.Gear.GetValueOrDefault("initiative");

    public static EntityLook LookOf(Dofus2Player player) => Dofus2Souls.IsDead(player) ? Dofus2Looks.Parse(Dofus2Souls.LookOf(player)) :
        Dofus2Boosts.LookOf(player.Inventory) ?? Dofus2Social.WithAura(player, Dressed(player.Character, player.Inventory));

    /// <summary>A character with what it wears, beside its pet or on its mount, whether or not it is in the world.</summary>
    private static EntityLook Dressed(DbCharacter character, IEnumerable<Dofus2Item> inventory) =>
        Dofus2PetLooks.With(inventory, Dofus2Mounts.Riding(character.Id, Dofus2Looks.Character(character.Breed, character.Sex == 1, character.Colors,
            inventory.Where(i => i.Position != Dofus2Items.Bag && i.Position != Dofus2Mounts.PetPosition && !Dofus2Boosts.IsSlot(i.Position))
                .Select(Dofus2LivingObjects.SkinOf).Where(a => a > 0))));

    /// <summary>The look of a character in the list of its account, where nobody is in the world yet.</summary>
    public static EntityLook ListedLook(DbCharacter character)
    {
        var inventory = Dofus2Items.Load(character.Id);
        return Dofus2Boosts.LookOf(inventory) ?? Dressed(character, inventory);
    }

    private static CharacterBaseCharacteristic Characteristic(int value, int gear) =>
        new() { Base = value, ObjectsAndMountBonus = gear };

    /// <summary>The character sheet: life, AP and MP now (in a fight, what is left of them this turn).</summary>
    public static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp) => StatsOf(player, life, ap, mp, player.Gear);

    private static CharacterStatsListMessage StatsOf(Dofus2Player player, int life, int ap, int mp, Dictionary<string, int> gear) => new()
    {
        Stats = new CharacterCharacteristicsInformations
        {
            AlignmentInfos = Dofus2Alignment.ExtendedOf(player),
            SpellModifications = player.SpellBoosts.Sheet(),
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
            EnergyPoints = (uint)Dofus2Souls.EnergyOf(player),
            MaxEnergyPoints = Dofus2Souls.Most,
            ActionPointsCurrent = ap,
            MovementPointsCurrent = mp,
            ActionPoints = Characteristic(player.BaseActionPoints, gear.GetValueOrDefault("ap")),
            MovementPoints = Characteristic(Dofus2Player.BaseMovementPoints, gear.GetValueOrDefault("mp")),
            Prospecting = Characteristic(100, gear.GetValueOrDefault("prospecting")),
            SummonableCreaturesBoost = Characteristic(1, gear.GetValueOrDefault("summons")),
            Reflect = Characteristic(0, gear.GetValueOrDefault("reflect")),
            CriticalMiss = Characteristic(0, gear.GetValueOrDefault("fumble")),
            TrapBonus = Characteristic(0, gear.GetValueOrDefault("trapDamage")),
            TrapBonusPercent = Characteristic(0, gear.GetValueOrDefault("trapPower")),
            PushDamageBonus = Characteristic(0, gear.GetValueOrDefault("pushDamage")),
            PushDamageReduction = Characteristic(0, gear.GetValueOrDefault("pushResist")),
            CriticalDamageBonus = Characteristic(0, gear.GetValueOrDefault("criticalDamage")),
            CriticalDamageReduction = Characteristic(0, gear.GetValueOrDefault("criticalResist")),
            EarthDamageBonus = Characteristic(0, gear.GetValueOrDefault("earthDamage")),
            EarthElementResistPercent = Characteristic(0, gear.GetValueOrDefault("earthResist")),
            EarthElementReduction = Characteristic(0, gear.GetValueOrDefault("earthReduction")),
            PvpEarthElementResistPercent = Characteristic(0, gear.GetValueOrDefault("pvpEarthResist")),
            PvpEarthElementReduction = Characteristic(0, gear.GetValueOrDefault("pvpEarthReduction")),
            WaterDamageBonus = Characteristic(0, gear.GetValueOrDefault("waterDamage")),
            WaterElementResistPercent = Characteristic(0, gear.GetValueOrDefault("waterResist")),
            WaterElementReduction = Characteristic(0, gear.GetValueOrDefault("waterReduction")),
            PvpWaterElementResistPercent = Characteristic(0, gear.GetValueOrDefault("pvpWaterResist")),
            PvpWaterElementReduction = Characteristic(0, gear.GetValueOrDefault("pvpWaterReduction")),
            AirDamageBonus = Characteristic(0, gear.GetValueOrDefault("airDamage")),
            AirElementResistPercent = Characteristic(0, gear.GetValueOrDefault("airResist")),
            AirElementReduction = Characteristic(0, gear.GetValueOrDefault("airReduction")),
            PvpAirElementResistPercent = Characteristic(0, gear.GetValueOrDefault("pvpAirResist")),
            PvpAirElementReduction = Characteristic(0, gear.GetValueOrDefault("pvpAirReduction")),
            FireDamageBonus = Characteristic(0, gear.GetValueOrDefault("fireDamage")),
            FireElementResistPercent = Characteristic(0, gear.GetValueOrDefault("fireResist")),
            FireElementReduction = Characteristic(0, gear.GetValueOrDefault("fireReduction")),
            PvpFireElementResistPercent = Characteristic(0, gear.GetValueOrDefault("pvpFireResist")),
            PvpFireElementReduction = Characteristic(0, gear.GetValueOrDefault("pvpFireReduction")),
            NeutralDamageBonus = Characteristic(0, gear.GetValueOrDefault("neutralDamage")),
            NeutralElementResistPercent = Characteristic(0, gear.GetValueOrDefault("neutralResist")),
            NeutralElementReduction = Characteristic(0, gear.GetValueOrDefault("neutralReduction")),
            PvpNeutralElementResistPercent = Characteristic(0, gear.GetValueOrDefault("pvpNeutralResist")),
            PvpNeutralElementReduction = Characteristic(0, gear.GetValueOrDefault("pvpNeutralReduction")),
            // A tenth of the agility holds and gets away, a tenth of the wisdom takes points and keeps them.
            TackleBlock = Characteristic(player.Progress.Agility / 10, gear.GetValueOrDefault("agility") / 10 + gear.GetValueOrDefault("tackleBlock")),
            TackleEvade = Characteristic(player.Progress.Agility / 10, gear.GetValueOrDefault("agility") / 10 + gear.GetValueOrDefault("tackleEvade")),
            PAAttack = Characteristic(player.Progress.Wisdom / 10, gear.GetValueOrDefault("wisdom") / 10 + gear.GetValueOrDefault("removeAp")),
            PMAttack = Characteristic(player.Progress.Wisdom / 10, gear.GetValueOrDefault("wisdom") / 10 + gear.GetValueOrDefault("removeMp")),
            DodgePALostProbability = Characteristic(player.Progress.Wisdom / 10, gear.GetValueOrDefault("wisdom") / 10 + gear.GetValueOrDefault("dodgeAp")),
            DodgePMLostProbability = Characteristic(player.Progress.Wisdom / 10, gear.GetValueOrDefault("wisdom") / 10 + gear.GetValueOrDefault("dodgeMp")),
        },
    };

    public static Task HandleAsync(Dofus2Connection connection, NetworkMessage message)
    {
        var player = connection.Player;
        if (player is null) return Task.CompletedTask;
        // The client asks for its friends once its modules are up, right before it asks for its context.
        if (message is FriendsGetListMessage && !player.Entered) _ = EnterLateAsync(player);
        // The staff's commands, in or out of a fight: in the chat with a dot, or in the admin console.
        if (message is ChatClientMultiMessage typed && Dofus2Commands.IsCommand(typed.Content.Trim()))
            return Dofus2Commands.RunAsync(player, typed.Content, console: false);
        if (message is AdminCommandMessage admin) return Dofus2Commands.RunAsync(player, admin.Content, console: true, quiet: message is AdminQuietCommandMessage);
        // The party and its window, in or out of a fight.
        if (Dofus2Parties.Handles(message)) return Dofus2Parties.HandleAsync(player, message);
        // The quest book opens in a fight too, and the tutorial goes on through its own.
        if (message is QuestStepInfoRequestMessage info) return Dofus2Quests.SendStepAsync(player, (int)info.QuestId);
        if (message is QuestObjectiveValidationMessage done) return Dofus2Tutorial.ValidateAsync(player, (int)done.QuestId, (int)done.ObjectiveId);
        if (Dofus2Systems.Handle(player, message) is { } handled) return handled;
        if (message is ChatClientMultiMessage chat) return Dofus2Social.SayAsync(player, chat);
        if (player.Fight is { } fight) return fight.HandleAsync(player, message);
        return message switch
        {
            GameContextCreateRequestMessage => EnterAsync(player),
            MapInformationsRequestMessage request => SendMapAsync(player, request.MapId),
            GameMapMovementRequestMessage move => MoveAsync(player, move),
            GameMapMovementConfirmMessage => ConfirmMoveAsync(player),
            GameMapMovementCancelMessage cancel => CancelMoveAsync(player, (int)cancel.CellId),
            ChangeMapMessage change => ChangeMapAsync(player, change.MapId),
            // A channel switched on or off in the chat's options: the client waits for the server to agree.
            ChannelEnablingMessage channel => Dofus2ChatChannels.SetAsync(player, channel.Channel, channel.Enable),
            StatsUpgradeRequestMessage boost => BoostStatAsync(player, (int)boost.StatId, (int)boost.BoostPoint),
            SpellUpgradeRequestMessage upgrade => UpgradeSpellAsync(player, (int)upgrade.SpellId),
            ObjectSetPositionMessage set => Dofus2Inventory.SetPositionAsync(player, (long)set.ObjectUID, (int)set.Position, (int)set.Quantity),
            ObjectDeleteMessage delete => Dofus2Inventory.DestroyAsync(player, (long)delete.ObjectUID, (int)delete.Quantity),
            InteractiveUseRequestMessage use => UseAsync(player, use),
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
            SetEnablePVPRequestMessage pvp => Dofus2Alignment.SetPvpAsync(player, pvp.Enable),
            GameRolePlayArenaRegisterMessage => Dofus2Arena.RegisterAsync(player),
            GameRolePlayArenaUnregisterMessage => Dofus2Arena.UnregisterAsync(player),
            GameRolePlayArenaFightAnswerMessage answer => Dofus2Arena.AnswerAsync(player, answer.FightId, answer.Accept),
            _ => Unanswered(message),
        };
    }

    private static Task Unanswered(NetworkMessage message)
    {
        Dofus2Log.Info("game", $"nobody answers {message.GetType().Name}");
        return Task.CompletedTask;
    }

    private static async Task UseAsync(Dofus2Player player, InteractiveUseRequestMessage use)
    {
        CheckReach(player, (int)use.ElemId);
        if (!await Dofus2Systems.UseAsync(player, (int)use.ElemId, use.SkillInstanceUid))
            await Dofus2Interactives.UseAsync(player, (int)use.ElemId, use.SkillInstanceUid);
    }

    /// <summary>How much farther than the nearest cell one may stand from an element: its drawing covers several cells.</summary>
    private const int Reach = 10;

    /// <summary>
    /// The client walks to the nearest cell it can get to and uses the element from there, or from where it stands when
    /// it cannot walk: using one from far away is never refused, only written down.
    /// </summary>
    private static void CheckReach(Dofus2Player player, int elementId)
    {
        if (Dofus2Interactives.On(player.MapId).FirstOrDefault(e => e.Id == elementId) is not { Cell: >= 0 and < 560 } element) return;
        int here = player.PendingCell >= 0 ? player.PendingCell : player.CellId;
        int far = Dofus2Maps.Distance(here, element.Cell);
        if (far <= Reach) return;
        int near = Dofus2Maps.Reachable(player.MapId, here).Min(c => Dofus2Maps.Distance(c, element.Cell));
        if (far > near + Reach)
            Dofus2Log.Warn(Tag, $"character {player.Character.Id} uses the element {elementId} of {player.MapId} from {far} cells away");
    }

    /// <summary>
    /// Now and then a module of the client fails while the game starts (its tips window, asked for before it is
    /// built): the client then never sends its request for a context and stays on the loading screen at 50 %. When the
    /// request is missing after a while (the time is our own choice), the world opens without it.
    /// </summary>
    private static async Task EnterLateAsync(Dofus2Player player)
    {
        try
        {
            await Task.Delay(TimeSpan.FromSeconds(4));
            if (!player.Entered && player.Connection.Player == player) await EnterAsync(player);
        }
        catch (Exception ex) { Dofus2Log.Warn("game", $"late entry failed: {ex.Message}"); }
    }

    private static async Task EnterAsync(Dofus2Player player)
    {
        player.Entered = true;
        bool fighting = await Dofus2Fight.TakeBackAsync(player);
        if (player.Awaited && !fighting)
        {
            // Its fight ended while the game was loading, and what came of it is written down but not in this player.
            var connection = player.Connection;
            var character = Dofus2Game.Characters(connection).FirstOrDefault(c => c.Id == player.Character.Id) ?? player.Character;
            player = connection.Player = Load(connection, character);
            player.Entered = true;
            await SendCharacterStateAsync(connection);
        }
        await player.Connection.SendAsync(
            new GameContextDestroyMessage(),
            new GameContextCreateMessage { Context = fighting ? GameContextEnum.FIGHT : GameContextEnum.ROLE_PLAY },
            // The banner shows life, AP and MP from the sheet it gets once it exists, not the one sent at selection.
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
            Dofus2Arena.InfosOf(player),
            // Without a rank the alignment tab of the 2.07 client fails to open. Rank 0 is the neutral one.
            Dofus2Alignment.Rank(player));
        if (Jondo.Unity.Launcher.Roles.AlMenos(DatabaseManager.GetAccountRole(player.Connection.AccountId), Jondo.Unity.Launcher.Roles.Moderador))
            await player.Connection.SendAsync(Dofus2Commands.List(player));
        await Dofus2Systems.EachAsync(s => s.EnterAsync(player));
        if (fighting) await player.Fight!.BringBackAsync(player);
        else await SendCurrentMapAsync(player);
        if (Dofus2Rules.Current.WelcomeMessage is { Length: > 0 } words)
            await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 0, Parameters = [words] });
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
            Actors = [Actor(player), .. others.Select(Actor), .. Groups(player.MapId), .. Dofus2Npcs.ShownTo(player).Select(n => Dofus2QuestMarks.Actor(player, n)),
                .. Dofus2Systems.All.SelectMany(s => s.ActorsOn(player.MapId))],
            InteractiveElements = Dofus2Interactives.InteractivesOf(player.MapId),
            StatedElements = Dofus2Interactives.StatesOf(player.MapId),
        };
        foreach (var system in Dofus2Systems.All) system.Furnish(player, info);
        info = Dofus2Houses.Inside(player, info);
        await player.Connection.SendAsync(info);
        await Dofus2Systems.EachAsync(s => s.MapShownAsync(player));
        await BroadcastAsync(player.MapId, new GameRolePlayShowActorMessage { Informations = Actor(player) }, except: player);
    }

    private static List<GameRolePlayActorInformations> Groups(long mapId)
    {
        var groups = Dofus2Monsters.On(mapId);
        lock (groups) return groups.Select(g => (GameRolePlayActorInformations)Dofus2Monsters.Actor(g)).ToList();
    }

    private static GameRolePlayActorInformations Actor(Dofus2Player player)
    {
        var actor = new GameRolePlayCharacterInformations
        {
            ContextualId = player.ActorId,
            Look = LookOf(player),
            Disposition = new EntityDispositionInformations { CellId = player.CellId, Direction = (uint)player.Direction },
            Name = player.Character.Name,
            HumanoidInfo = new HumanInformations { Restrictions = new ActorRestrictionsInformations() },
            AlignmentInfos = Dofus2Alignment.Of(player),
        };
        foreach (var system in Dofus2Systems.All) system.Dress(player, actor);
        return actor;
    }

    private static async Task MoveAsync(Dofus2Player player, GameMapMovementRequestMessage move)
    {
        if (move.MapId != player.MapId || move.KeyMovements.Count == 0 || Dofus2Souls.IsTomb(player))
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
        var walk = Dofus2Maps.WalkOf(player.MapId, move.KeyMovements.Select(k => (int)(k & 0xFFF)).ToList());
        if (walk is null)
        {
            Dofus2Log.Warn(Tag, $"character {player.Character.Id} asks for a walk nobody can make on {player.MapId}");
            await player.Connection.SendAsync(new GameMapNoMovementMessage());
            return;
        }
        // A walk cut short by another one starts where the client stopped, which the server may not know yet.
        if (walk[0] != player.CellId && walk[0] != player.PendingCell && walk.Count > 1)
            Dofus2Log.Info(Tag, $"character {player.Character.Id} walks from {walk[0]} on {player.MapId}, and was on {player.CellId}");
        player.PendingCell = cell;
        player.Direction = (int)(last >> 12 & 7);
        await BroadcastAsync(player.MapId, new GameMapMovementMessage { KeyMovements = move.KeyMovements, ActorId = player.ActorId });
        await Dofus2Social.WalkedAsync(player);
        await Dofus2Transformations.WalkedAsync(player);
    }

    private static async Task ConfirmMoveAsync(Dofus2Player player)
    {
        if (player.PendingCell < 0) return;
        player.CellId = player.PendingCell;
        player.PendingCell = -1;
        Save(player);
        await Dofus2Ground.PickUpAsync(player);
        if (Dofus2Houses.IsWayOut(player.MapId, player.CellId)) await Dofus2Houses.LeaveAsync(player);
        else if (Dofus2Interactives.FloorWarp(player.MapId, player.CellId) is { } warp)
        {
            HangUp(player);
            await TeleportAsync(player, warp.Map, warp.Cell);
        }
        // Walking onto a group of monsters is how a fight starts in the 2012 client.
        else if ((Dofus2AlignSpots.FoeAt(player) ?? Dofus2Monsters.At(player.MapId, player.CellId)) is { } group) await Dofus2Fight.StartAsync(player, group);
    }

    /// <summary>Experience outside a fight (the test route): the sheet, and the level and spells if it went up.</summary>
    public static async Task GainExperienceAsync(Dofus2Player player, long amount)
    {
        int levels = AddExperience(player, amount);
        await player.Connection.SendAsync(StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        // In a fight the results' window says it.
        if (Dofus2Estates.Of(player).MountShare is > 0 and var share)
            await player.Connection.SendAsync(new CharacterExperienceGainMessage { ExperienceMount = share });
        if (levels <= 0) return;
        await ShowLevelUpAsync(player, levels);
        await Dofus2QuestMarks.RefreshAsync(player);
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
        await Dofus2Social.LevelGainedAsync(player);
    }

    /// <summary>
    /// Adds experience; each level reached gives 5 characteristic points and 1 spell point, and the character's
    /// level is saved with it. Returns how many levels were gained.
    /// </summary>
    public static int AddExperience(Dofus2Player player, long amount)
    {
        var progress = player.Progress;
        int before = player.Level;
        amount = Dofus2Mounts.Share(player, amount);
        progress.Experience = Math.Min(progress.Experience + Math.Max(0, amount), Dofus2Experience.Floor(Dofus2Experience.MaxLevel));
        int after = Math.Max(before, Dofus2Experience.LevelFor(progress.Experience));
        int gained = after - before;
        if (gained > 0)
        {
            progress.StatsPoints += 5 * gained;
            progress.SpellsPoints += gained;
            player.Character.Level = after;
            Dofus2Roster.SetLevel(player.Character.Id, after);
            player.FitLife();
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
            if (stat == 11) player.FitLife();
            progress.Save();
        }
        await player.Connection.SendAsync(
            new StatsUpgradeResultMessage { NbCharacBoost = (uint)gained },
            StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        await Dofus2Wearing.CheckAsync(player);
        await Dofus2Social.RestAsync(player);
    }

    internal static ref int StatRef(Dofus2Progress progress, int stat)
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
        bool known = Dofus2Belongings.SpellsOf(player).Contains(spellId);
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

    /// <summary>Called away to a defence, wherever it is: what the player was doing on its map ends.</summary>
    public static async Task LeaveMapForDefenceAsync(Dofus2Player player)
    {
        await LeavingMapAsync(player);
        RemoveFromMap(player);
    }

    /// <summary>
    /// The walk stopped halfway, on that cell. With none begun the cell belongs to the map the character has just been
    /// taken from.
    /// </summary>
    private static Task CancelMoveAsync(Dofus2Player player, int cell)
    {
        if (player.PendingCell < 0) return Task.CompletedTask;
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

    /// <summary>Whoever walks away is no longer talking to anybody: the NPC could be answered from any other map.</summary>
    internal static void HangUp(Dofus2Player player) => (player.Dialog, player.DialogNpc, player.DialogMessage) = (0, 0, 0);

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
            Dofus2Log.Warn(Tag, $"character {player.Character.Id}: map {target} is not next to {player.MapId}");
            return;
        }
        // The client crosses from the nearest cell it could get to, which need not be one of the border's.
        if (!Dofus2Maps.IsMapChange(player.MapId, cell))
            Dofus2Log.Info(Tag, $"character {player.Character.Id} leaves {player.MapId} to {target} from the cell {cell}, inside the map");
        if (target == right && await Dofus2Tutorial.CrossAsync(player)) return;
        var edge = Dofus2Edges.Of(player.MapId, target);
        if (edge is { } known) (target, next) = ((uint)known.ToMap, known.ToCell ?? next);
        if (!Dofus2Maps.Exists(target)) return;
        if (edge is null && Dofus2Maps.IsScenery(player.MapId, target))
        {
            // The client's map file leads to a piece of scenery drawn for the edge of the screen: the walk goes on to
            // the map at its other side.
            int dx = target == right ? 1 : target == left ? -1 : 0, dy = target == bottom ? 1 : target == top ? -1 : 0;
            if ((Dofus2Maps.BeyondScenery(target, dx, dy) ?? Dofus2Maps.OutdoorNextTo(player.MapId, dx, dy)) is not { } real)
            {
                Dofus2Log.Info(Tag, $"character {player.Character.Id}: nothing beyond that edge of {player.MapId}");
                return;
            }
            target = (uint)real;
        }
        next = Math.Clamp(next, 0, 559);
        if (!Dofus2Maps.IsWalkable(target, next)) next = Dofus2Maps.NearestWalkable(target, next);

        await LeavingMapAsync(player);
        HangUp(player);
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
        await Dofus2Systems.EachAsync(s => s.LeaveMapAsync(player));
    }

    /// <summary>
    /// A fight begins for the character, wherever it stood: a trade, a bench or a dialog left open would still be so
    /// when it comes back, with no window of the client's to close it by.
    /// </summary>
    internal static async Task LeaveForFightAsync(Dofus2Player player)
    {
        await Dofus2Duels.Forget(player);
        await Dofus2Trades.Forget(player);
        await Dofus2Systems.EachAsync(s => s.LeaveForFightAsync(player));
        (player.Dialog, player.DialogNpc, player.DialogMessage) = (0, 0, 0);
    }

    /// <summary>Every connected 2.x character, on a map or in a fight.</summary>
    public static IEnumerable<Dofus2Player> Online => Connected.Values;

    private static readonly ConcurrentDictionary<long, Dofus2Player> Connected = new();

    /// <summary>The connected characters somebody plays: those the server plays by itself are not among them.</summary>
    public static IEnumerable<Dofus2Player> People => Online.Where(p => !p.Connection.Simulated);

    /// <summary>A connected character by its id.</summary>
    public static Dofus2Player? Playing(long characterId) => Connected.GetValueOrDefault(characterId);

    /// <summary>A connected character by its name, whatever its case.</summary>
    public static Dofus2Player? Named(string name) =>
        Online.FirstOrDefault(p => string.Equals(p.Character.Name, name.Trim(), StringComparison.OrdinalIgnoreCase));

    /// <summary>A character standing on the map, by its actor id.</summary>
    public static Dofus2Player? OnMap(long mapId, long actorId) =>
        MapActors.TryGetValue(mapId, out var actors) ? actors.Values.FirstOrDefault(p => p.ActorId == actorId) : null;

    /// <summary>Whether somebody real stands on the map.</summary>
    public static bool HasPeople(long mapId) => MapActors.TryGetValue(mapId, out var actors) && actors.Values.Any(p => !p.Connection.Simulated);

    public static int CountOn(long mapId) => MapActors.TryGetValue(mapId, out var actors) ? actors.Count : 0;

    public static Task ShowLookAsync(Dofus2Player player) =>
        BroadcastAsync(player.MapId, new GameContextRefreshEntityLookMessage { Id = player.ActorId, Look = LookOf(player) });

    /// <summary>The character's actor again, for everybody on its map: the client replaces the one it had.</summary>
    public static Task ShowAgainAsync(Dofus2Player player) => !player.InWorld || player.Fight is not null
        ? Task.CompletedTask
        : BroadcastAsync(player.MapId, new GameRolePlayShowActorMessage { Informations = Actor(player) });

    public static async Task BroadcastAsync(long mapId, NetworkMessage message, Dofus2Player? except = null)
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
        Dofus2Roster.SetPlace(player.Character.Id, player.MapId, player.CellId);

    /// <summary>Called when a game connection closes.</summary>
    public static void Leave(Dofus2Connection connection)
    {
        // Once: a second time would take the character's next visit off its map and write over where that one is.
        if (connection.Player is not { } player || !player.TakesOut()) return;
        try
        {
            Connected.TryRemove(new KeyValuePair<long, Dofus2Player>(player.Character.Id, player));
            Dofus2Duels.Forget(player).GetAwaiter().GetResult();
            Dofus2Trades.Forget(player).GetAwaiter().GetResult();
            Dofus2Parties.Forget(player).GetAwaiter().GetResult();
            Dofus2Arena.Forget(player);
            Dofus2Systems.EachAsync(s => s.ForgetAsync(player)).GetAwaiter().GetResult();
            if (player.Fight is { } fight) fight.LeaveAsync(player).GetAwaiter().GetResult();
            RemoveFromMap(player);
            Save(player);
        }
        finally { player.IsGone(); }
    }
}
