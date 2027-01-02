using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;

namespace Jondo.Unity.Server
{
    /// <summary>Mutable game data owned by exactly one network session.</summary>
    public sealed class SessionState
    {
        internal DateTime? KeyringRefreshAt { get; set; }

        /// <summary>
        /// The map a condition is asked as if standing on, while the marks of a whole subarea are judged from one of
        /// its maps; 0 for the one he is on. The quest «only from this map» of an NPC next door is his all the same.
        /// </summary>
        internal long AskedOfMap { get; set; }

        /// <summary>The map a condition is asked of: <see cref="AskedOfMap"/>, or the one he stands on.</summary>
        internal long MapAsked => AskedOfMap != 0 ? AskedOfMap : MapId;

        // The client repeats its saved preference on entering placement.
        internal Protocol.Game.ChallengeBonus ChallengeReward { get; set; }

        // Player Identity
        public long CharacterId
        {
            get;
            set
            {
                if (field != value)
                {
                    LeaveMap();
                    ChallengeReward = Protocol.Game.ChallengeBonus.Experience;
                }
                field = value;
            }
        }
        public string CharacterName { get; set; } = "";
        public int CharacterLevel { get; set; } = 1;

        /// <summary>
        /// The levels of the other characters of his account on his server, by character: those above
        /// him multiply his experience (<see cref="Managers.SecondaryCharacters"/>).
        /// </summary>
        public Dictionary<long, int> AccountLevels { get; set; } = new();

        /// <summary>The character the «you are dead» window went to on this connection (EpicMode).</summary>
        public long GameOverSentTo { get; set; }
        public int Breed { get; set; }
        public int Sex { get; set; }
        internal long BallotinPartner { get; set; }
        public string Language { get; set; } = "es";

        /// <summary>The chat status the player picked (kus), as the client numbers it: 1 available on entering.</summary>
        public int ChatStatus { get; set; } = Handlers.ChatStatusHandler.Available;

        /// <summary>The message that goes with «away», empty otherwise.</summary>
        public string ChatStatusMessage { get; set; } = "";

        /// <summary>Null until the client supplies channel preferences; empty means all channels off.</summary>
        internal IReadOnlyList<Jondo.Unity.Protocol.Game.ChatChannel>? ActiveChatChannels { get; set; }

        // Positioning
        public long MapId
        {
            get;
            set
            {
                if (field != value) LeaveMap();
                field = value;
            }
        }
        // A delayed close only owns the exact opening that scheduled it.
        internal Dictionary<int, object> TimedDoors { get; } = new();
        internal Managers.Resources.Harvest? Harvest { get; set; }
        internal void CancelHarvest()
        {
            if (Harvest is { } harvest) Managers.Resources.Release(harvest);
            Harvest = null;
        }
        internal void LeaveMap()
        {
            System.Threading.Interlocked.Increment(ref _platePresenceRevision);
            CancelHarvest();
            Handlers.OpenWindows.LeftBehind(this);
            TravelWindow = null;
            HouseDialog = null;
            Storage = null;
            BankMapId = 0;
            IsChestOpen = false;
            Marketplace = null;
            CloseDocument();
            TimedDoors.Clear();
        }
        /// <summary>Closes the client is still waiting for, of windows forgotten with the map they were on.</summary>
        internal List<Protocol.Game.GameEvent> ClosesOwed { get; } = new();
        /// <summary>The map changed with something open: what is open is the old map's (<see cref="Handlers.OpenWindows"/>).</summary>
        internal bool WindowsLeftBehind { get; set; }
        private long _platePresenceRevision;
        internal long PlatePresenceRevision => System.Threading.Interlocked.Read(ref _platePresenceRevision);
        public int CellId
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                System.Threading.Interlocked.Increment(ref _platePresenceRevision);
            }
        }
        public int Orientation { get; set; } = 1;

        /// <summary>
        /// Destination of the last <c>jrw</c> movement, awaiting its
        /// <c>jqi</c> confirmation. A null map value means there is nothing to confirm.
        /// </summary>
        /// <remarks>
        /// The client does not ask for an <c>iwo</c> for some exits laid on the ground: it walks
        /// to their cell and then confirms the end of the movement. This state must stay specific to
        /// the session, otherwise one player's confirmation could trigger another's exit.
        /// </remarks>
        public long PendingMovementMapId
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                System.Threading.Interlocked.Increment(ref _platePresenceRevision);
            }
        }
        public int PendingMovementCellId { get; set; } = -1;

        /// <summary>
        /// The cells walked over since the last finished walk, for the NPCs that attack whoever
        /// passes close by (Managers.NpcFights.Fight.Reach).
        /// </summary>
        public List<int> CrossedCells { get; } = new();

        public long Kamas { get; set; }

        /// <summary>The character's ACCUMULATED experience, not the current level's.</summary>
        public long Experience { get; set; }

        /// <summary>
        /// When the client's life regeneration counter was last started (the ktz), so that the
        /// kuq that stops it at fight entry can say how many ticks it ran. Default when it never
        /// was.
        /// </summary>
        public DateTime RegenerationStartedUtc { get; set; }

        /// <summary>
        /// Back from a fight he fought as a monster, his bar goes once more when the client asks who is on the map.
        /// The client applies a spell list later than it comes, and the bar at once: the one sent right behind the
        /// list is drawn against the monster's spells, empty, and nothing draws it again.
        /// </summary>
        public bool SpellBarOwed { get; set; }

        // Combat State
        public bool IsInFight
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                System.Threading.Interlocked.Increment(ref _platePresenceRevision);
            }
        }

        /// <summary>Whether the client was last told he cannot run for his weight (the kur's CannotRun).</summary>
        public bool ToldOverloaded { get; set; }

        /// <summary>Whether he has been told, in words, that he walks because of what he carries.</summary>
        public bool KnowsWhyHeWalks { get; set; }

        /// <summary>
        /// This session came back into a fight that was already running, and the client has
        /// not asked for the board yet. Cleared by the burst that answers that request.
        /// </summary>
        public bool FightRejoinPending { get; set; }

        /// <summary>
        /// Where this player came from on entering a fight, to return him there at the end.
        ///
        /// They were two statics of the fight handler, one for the whole server: the second to
        /// start fighting overwrote the first's place, and at the end both appeared where
        /// the last one was.
        /// </summary>
        public long RoleplayMapId { get; set; }
        public int RoleplayCellId { get; set; }

        /// <summary>Which fight this character is in. Zero when they are not in one.</summary>
        /// <remarks>
        /// Needed because <see cref="MapId"/> stops telling fights apart the moment a fight starts.
        /// Two fights on the same roleplay map resolve to the SAME arena through
        /// <c>MapManager.ResolveArenaMapId</c> -- one arena per roleplay map, by design, because the
        /// arena is a real map from the game files and its cell layout is what the fight is drawn
        /// on. So both groups sit on one map id, and anything that reaches "everybody on this map"
        /// reaches the other fight as well. Map chat did exactly that: you could read what the
        /// strangers fighting beside you were saying, and they could read you.
        ///
        /// The fight packets themselves were never affected -- those go to the fight's own list of
        /// participants and never through the map. It is only what broadcasts by map that has to
        /// ask this question.
        /// </remarks>
        public long FightId { get; set; }
        public long CurrentFightMobId { get; set; }

        // Characteristics / Capital
        public int CharacterRemainingPoints { get; set; }
        public int StatVitality { get; set; }
        public int StatWisdom { get; set; }
        public int StatStrength { get; set; }

        /// <summary>
        /// The AP and MP reduction a game master gave himself with ".stats retpa|retpm", on top of what
        /// wisdom and the gear give (FightHandler.RellenarLaFicha). A test aid: never saved, gone at
        /// the next login. A removal is rolled against it, so a spell that steals AP can be tried on
        /// a boss that dodges nearly everything.
        /// </summary>
        public int StaffApReduction { get; set; }
        public int StaffMpReduction { get; set; }

        /// <summary>Where this session connected from. It is kept for next time.</summary>
        public string ClientIp { get; set; } = "";

        /// <summary>When and where he connected from last time, read before overwriting it.</summary>
        public DatabaseManager.LastVisit? PreviousVisit { get; set; }

        /// <summary>
        /// The experience of each of this character's professions, loaded on entering and saved in the
        /// base every time it goes up. It lives here and not in a static because two players at once
        /// have different professions.
        /// </summary>
        public Dictionary<int, Managers.JobExperience.Progress> Jobs { get; } = new();

        /// <summary>The interactives this character has ever used.</summary>
        /// <remarks>
        /// It is filled on entering the world and grows with each use. The NPCs' reply filter
        /// reads it: there are conversations whose option must not exist until something has been read, like the
        /// job offer of the Incarnam tavern.
        /// </remarks>
        public HashSet<int> ElementsUsed { get; set; } = new HashSet<int>();

        /// <summary>The quest elements that already gave their item in this session (objective, element).</summary>
        public HashSet<(int Objective, int Element)> QuestElementsTaken { get; } = new HashSet<(int, int)>();

        /// <summary>
        /// When each template last came into the bag in this session. An item whose template carries
        /// no «Recibido el» (805) has no date of its own, and the trail of «L'allégorie de la taverne»
        /// still asks how fresh its clue is («DM&lt;2,18322»).
        /// </summary>
        public Dictionary<int, DateTimeOffset> ItemsArrived { get; } = new Dictionary<int, DateTimeOffset>();

        /// <summary>
        /// This character's quests: which ones he carries, which step he is on and what he has met.
        /// </summary>
        /// <remarks>
        /// Here and not in a static, for the same reason as the professions and with more cause: a quest is
        /// checked on every sentence of every dialogue, so a shared dictionary would make
        /// talking to an NPC move the quest of the one next to you.
        ///
        /// It is <c>null</c> until entering the world. <c>Managers.Quests.LoadFrom</c> sets it,
        /// because it needs the catalogue, which is from another project and weighs 3 MB: building it here
        /// would force loading it also in the sessions that never get to play.
        /// </remarks>
        public World.Quests.QuestLog? Quests { get; set; }

        /// <summary>This character's achievements. Null until entering the world, like the quests.</summary>
        public World.Achievements.AchievementLog? Achievements { get; set; }

        /// <summary>
        /// The tallies achievements count — monsters beaten, zones entered, items crafted — by
        /// kind and key, loaded on entering the world and written as they change.
        /// </summary>
        public Dictionary<(string Kind, long Key), long> AchievementTallies { get; set; } = new();

        /// <summary>The dungeon and anomaly challenges this character has validated, for <c>EH</c>.</summary>
        public HashSet<int> ChallengesDone { get; set; } = new HashSet<int>();

        /// <summary>The level the level-based achievements were last looked at on, so a map change does not look again for nothing.</summary>
        public int AchievementLevelChecked { get; set; }

        /// <summary>Achievements a fight may have earned, looked at once the character is back on the map.</summary>
        public HashSet<int> AchievementsPending { get; } = new HashSet<int>();

        /// <summary>The emotes this character can play: the starting ones and the ones learned.</summary>
        public HashSet<int> Emotes { get; set; } = new HashSet<int>();

        /// <summary>When the last emote played, for the gap the real server keeps between two.</summary>
        public DateTime LastEmoteUtc { get; set; } = DateTime.MinValue;
        internal (int Emote, int Cell, int Direction)? LastCacaoEmote { get; set; }

        /// <summary>The emotes played on the current map since arriving, for the quests' «emote» objectives.</summary>
        internal HashSet<int> MapEmotes { get; } = new HashSet<int>();
        internal long MapEmotesMap { get; set; }

        /// <summary>When the last smiley went up, for the same gap.</summary>
        public DateTime LastSmileyUtc { get; set; } = DateTime.MinValue;
        /// <summary>The mood smiley set with hor (0 when cleared), shown in the friends list.</summary>
        public int MoodSmileyId { get; set; }

        /// <summary>What level a profession is at. Zero experience is level 1, not level zero.</summary>
        public int JobLevel(int jobId)
            => Jobs.TryGetValue(jobId, out var progress) ? progress.Level : 1;

        /// <summary>The experience a profession holds in all, or zero if it was never trained.</summary>
        public long JobExperienceOf(int jobId)
            => Jobs.TryGetValue(jobId, out var progress) ? progress.Experience : 0;

        /// <summary>Adds experience to a profession and says whether it went up.</summary>
        public bool AddJobExperience(int jobId, long amount, out long total, out int level)
        {
            bool sube = Managers.JobExperience.Add(Jobs, jobId, amount, out var progress);
            total = progress.Experience;
            level = progress.Level;
            return sube;
        }
        public int StatIntelligence { get; set; }
        public int StatChance { get; set; }
        public int StatAgility { get; set; }

        /// <summary>
        /// What the scrolls gave, per characteristic, kept apart from the points the player spent.
        /// </summary>
        /// <remarks>
        /// The two are different things to the client and to the cost of the next point: the
        /// sheet draws them as "Base" and "Adicional", the next point of strength is priced off the
        /// base alone, and the capital the player has left is the capital minus the base. Measured:
        /// every scrolled character in the captures carries its scrolls in f3 of the
        /// characteristic and its spent points in f2, and never the sum in either. Keeping the
        /// scrolls inside the base was what made a fresh level 200 show 183 points to spend
        /// instead of 995.
        /// </remarks>
        public int ScrolledVitality { get; set; }
        public int ScrolledWisdom { get; set; }
        public int ScrolledStrength { get; set; }
        public int ScrolledIntelligence { get; set; }
        public int ScrolledChance { get; set; }
        public int ScrolledAgility { get; set; }

        /// <summary>The characteristic as the game uses it: points spent plus scrolls.</summary>
        public int TotalVitality => StatVitality + ScrolledVitality;
        public int TotalWisdom => StatWisdom + ScrolledWisdom;
        public int TotalStrength => StatStrength + ScrolledStrength;
        public int TotalIntelligence => StatIntelligence + ScrolledIntelligence;
        public int TotalChance => StatChance + ScrolledChance;
        public int TotalAgility => StatAgility + ScrolledAgility;

        // Session-local UI/dialog state. These used to be static fields in handlers.
        /// <summary>The map of the zaap open right now, to charge from the right place.</summary>
        internal Network.TravelWindow? TravelWindow { get; set; }

        /// <summary>
        /// Which door the house one is in was entered through, to leave through that same one.
        ///
        /// Several doors in the world can lead to the same interior, so without this one leaves through
        /// the first that leads there and the player appears in another neighbourhood. If there is nothing —because
        /// he disconnected inside— the door the data says is used, which at least exists.
        /// </summary>
        public long HouseEntryMapId { get; set; }

        /// <summary>The street cell it was entered from.</summary>
        public int HouseEntryCell { get; set; }

        /// <summary>
        /// The street door one came in by: which house this is, since several doors lead to the
        /// same interior and each door is a house of its own, with its own owner and chests.
        /// </summary>
        public int HouseEntryElementId { get; set; }

        /// <summary>Which copy of that building -- most have one, some many, each with its owner.</summary>
        public int HouseEntryInstance { get; set; }

        /// <summary>Whether he wants to know when a member of his guild comes on line (jha/jhf).</summary>
        public bool WarnGuildConnections { get; set; }

        public bool ListeningPlayerRaids { get; set; }
        public bool ListeningRaidLadder { get; set; }
        public string? WatchedRunningRaid { get; set; }

        /// <summary>The fight he watches, or 0 (FightHandler, FightSpectators.cs).</summary>
        public long SpectatingFightId
        {
            get;
            set
            {
                if (field == value) return;
                field = value;
                System.Threading.Interlocked.Increment(ref _platePresenceRevision);
            }
        }

        /// <summary>Whether his client still waits for the board of the fight he watches.</summary>
        public bool SpectatorBoardPending { get; set; }

        /// <summary>Whether his client was shown the end screen of the fight he watches.</summary>
        public bool SpectatorSawTheEnd { get; set; }

        /// <summary>The house window this character has open -- a sale, a purchase, a code keypad -- if any.</summary>
        public Handlers.HouseHandler.Dialog? HouseDialog { get; set; }

        /// <summary>The house chest, bin or guild chest this character has open, if any.</summary>
        public Handlers.StorageHandler.Window? Storage { get; set; }

        /// <summary>The uuid of the tax collector whose equipment this character has open, if any.</summary>
        public string? TaxCollectorExchange { get; set; }

        /// <summary>
        /// The choice an item has proposed and not been answered yet (kss, then kso): which item,
        /// to spend it once a destination is chosen, and which choice.
        /// </summary>
        public (long ItemUid, int ChoiceId)? ItemChoice { get; set; }
        internal long MercenarySince { get; set; }
        internal Managers.TravelData.Choice? MercenaryOffer { get; set; }

        /// <summary>
        /// A document is open -- a book of the bag, a notice on the map --, so the close button's kla
        /// is its own, answered with the empty kld of «abrir libro el escudo de feca y leerlo».
        /// </summary>
        public bool DocumentOpen { get; set; }
        internal (int Element, int Accept)? NoticeOffer { get; set; }

        internal void CloseDocument()
        {
            DocumentOpen = false;
            DocumentItemTemplate = 0;
            NoticeOffer = null;
        }
        public int DocumentItemTemplate { get; set; }

        /// <summary>
        /// The criminal whose report a jailer was just paid for, so his «Listen carefully» -- one
        /// reply for all of them -- says whether that one has been seen.
        /// </summary>
        public int WantedAskedAbout { get; set; }

        /// <summary>The estate agency's last search while its window is open; null when it is not.</summary>
        public Handlers.EstateAgencyHandler.Filter? EstateFilter { get; set; }

        /// <summary>
        /// Which map the haven bag was entered from, to go back there with the same key.
        /// </summary>
        /// <remarks>
        /// It is needed because the client sends THE SAME message to enter and to leave: in
        /// «Movimiento/ir al merkasako y volver.pcapng» the player's two requests, #1 and
        /// #8, are a jbn with the body 1081f092cbdd08 byte for byte, and the server answers the
        /// first with the bag's map and the second with a world map. So whoever
        /// decides the direction is the server, looking at where the player is, and for that one has to
        /// know where he came from.
        ///
        /// Separate from RoleplayMapId, which belongs to the fight: one can enter the haven bag and fight
        /// inside, and sharing the field would leave whoever leaves the fight in the street.
        /// </remarks>
        public long HavenBagEntryMapId { get; set; }

        /// <summary>The world cell the haven bag was entered from.</summary>
        public int HavenBagEntryCell { get; set; }

        /// <summary>
        /// Whose haven bag the character is visiting, or 0 in his own (and out of every bag). Who
        /// stands on a bag's map with him, its furniture and its owner's line on the map all go by
        /// it (MerkasakoHandler.BagOwnerOf).
        /// </summary>
        public long HavenBagOwnerId
        {
            get;
            set { if (field != value) LeaveMap(); field = value; }
        }
        public bool IsChestOpen { get; set; }

        /// <summary>
        /// The mutations, curses and other bonus slots' items a fight dropped, waiting for the
        /// character to be back on a map to be put in their slots (BonusItemHandler.PlacePendingAsync).
        /// </summary>
        public List<int> PendingSlotItems { get; } = new();

        /// <summary>
        /// The map where this character opened the bank, or zero when the bank is not open.
        /// A map rather than a flag: see <see cref="Handlers.BankHandler.IsOpen"/>.
        /// </summary>
        public long BankMapId { get; set; }

        /// <summary>The workshop this character has open -- craft station, magus table, grinder -- if any.</summary>
        public Handlers.WorkshopHandler.Bench? Workshop { get; set; }

        /// <summary>The commission this character is in, as the magus or as the customer, if any.</summary>
        public Handlers.Commission? Commission { get; set; }

        /// <summary>The trade with another player this character is in, asked or open, if any.</summary>
        public Handlers.Trade? Trade { get; set; }

        /// <summary>An NPC's barter window, while it is open (NpcBarterHandler).</summary>
        public Handlers.NpcBarterHandler.Barter? Barter { get; set; }

        /// <summary>The marketplace this character has open, to buy or to sell, if any.</summary>
        public Handlers.MarketplaceWindow? Marketplace { get; set; }

        /// <summary>
        /// The storages to show beside the bag at a marketplace, a bench and a magus table, as the two
        /// buttons of each were left (<see cref="Handlers.WorkshopStock"/>).
        /// </summary>
        internal System.Collections.Concurrent.ConcurrentDictionary<Handlers.WorkshopStock.Window,
            IReadOnlyList<Jondo.Unity.Protocol.Game.ObjectStorage>> StoragesShown { get; } = new();

        /// <summary>
        /// Which <see cref="Managers.MarketplaceListings.SalesVersion"/> the average prices this client
        /// last got (ivi) were reckoned at; -1 until it gets any.
        /// </summary>
        public long AveragePricesVersion { get; set; } = -1;

        /// <summary>
        /// This character's settings as an artisan, job by job: the minimum level asked of a
        /// customer, whether they craft for free, and whether they are in the public list.
        /// </summary>
        public Dictionary<int, Handlers.ArtisanHandler.Setting> CrafterSettings { get; } = new();

        /// <summary>Whose list this character is reading in the artisans' directory; zero when none.</summary>
        public int DirectoryJob { get; set; }

        /// <summary>
        /// Forgegod mode (".forjadios on"): no rune fails, no cap nor restriction applies at the
        /// forge. Administrators only, and for this session only -- it is off again at the next login.
        /// </summary>
        public bool ForgeGod { get; set; }
        public bool IsHavenBagEditing { get; set; }
        /// <summary>The furniture arriving while placement mode is open.</summary>
        public List<Managers.HavenBagStore.Furniture> PendingHavenBagFurniture { get; }
            = new List<Managers.HavenBagStore.Furniture>();
        public int WardrobeDraftTitle { get; set; }
        public int WardrobeDraftOrnament { get; set; }
        public bool IsWardrobeDraftLoaded { get; set; }
        public long OpenNpcShopId { get; set; }
        public int OpenNpcShopNpcId { get; set; }

        /// <summary>
        /// Which conversation is open and where it is at.
        ///
        /// It has to be stored because the client, on choosing a reply, sends the ioy with the
        /// reply's id AND NOTHING ELSE: neither which NPC nor which sentence it came from. Without this there is no way
        /// of knowing which line it leads to, and that is why the dialogue could only have one sentence.
        ///
        /// It goes in the session state and not in a static like everything else: with eight clients at
        /// once, a static one would make one player's reply advance another's conversation.
        /// </summary>
        public int OpenDialogueNpcId { get; set; }

        /// <summary>
        /// The last question an NPC put to this character (its ios) and the replies it offered,
        /// as they went out: what the test harness reads back to walk a conversation and to judge
        /// it against the quest it belongs to.
        /// </summary>
        public long LastNpcQuestion { get; set; }

        /// <summary>See <see cref="LastNpcQuestion"/>.</summary>
        public IReadOnlyList<long> LastNpcReplies { get; set; } = Array.Empty<long>();

        /// <summary>The map where it was opened, which is part of which conversation it is.</summary>
        public long OpenDialogueMapId { get; set; }

        /// <summary>Which sentence it is on right now.</summary>
        public long OpenDialogueMessage { get; set; }

        /// <summary>
        /// The objective left open that this talk went back for (<see cref="Managers.QuestHoles"/>), or zero.
        /// </summary>
        public int DialogueBehind { get; set; }

        /// <summary>The companions this talk has moved on with this character.</summary>
        internal Handlers.TalkFollowing TalkFollowing { get; set; } = new();

        /// <summary>
        /// The tax collector or prism being talked to, by its actor id, or zero. Its dialogue has
        /// no NPC behind it and no replies but «Leave», which the client sends as the kla.
        /// </summary>
        public long OpenActorDialogue { get; set; }

        /// <summary>The prism whose crystal window is open (PrismHandler.CrystalWindowAsync), or zero.</summary>
        public long OpenPrismCrystals { get; set; }

        // Per-character manager caches. These must never be static: loading the second account
        // would otherwise replace the first account's equipment, appearance and spell bar.
        internal Dictionary<long, Managers.Equipment.Item> EquipmentItems { get; }
            = new Dictionary<long, Managers.Equipment.Item>();
        internal Dictionary<int, int> ChosenSpells { get; } = new Dictionary<int, int>();
        internal Dictionary<int, int> SpellBar { get; } = new Dictionary<int, int>();
        internal long SpellChoicesCharacterId { get; set; }

        /// <summary>The level whose spells the bar has been given; zero when it was never written.</summary>
        internal int SpellBarLevel { get; set; }

        // Thread-Safety Synchronization Lock
        private readonly object _lock = new object();

        // Inventory / Items (Private Backing Fields)
        private readonly List<PlayerItem> _inventory = new List<PlayerItem>();

        // Equipped Items Cache (Private Backing Fields)
        private readonly Dictionary<long, EquippedItemInfo> _equippedItems = new Dictionary<long, EquippedItemInfo>();

        public List<PlayerItem> GetInventoryCopy()
        {
            lock (_lock)
            {
                return new List<PlayerItem>(_inventory);
            }
        }

        public void SetInventory(List<PlayerItem> items)
        {
            lock (_lock)
            {
                _inventory.Clear();
                _inventory.AddRange(items);
            }
        }

        public void AddInventoryItem(PlayerItem item)
        {
            lock (_lock)
            {
                _inventory.Add(item);
            }
        }

        public PlayerItem? GetInventoryItem(long uid)
        {
            lock (_lock)
            {
                return _inventory.Find(i => i.Uid == uid);
            }
        }

        public Dictionary<long, EquippedItemInfo> GetEquippedItemsCopy()
        {
            lock (_lock)
            {
                var dict = new Dictionary<long, EquippedItemInfo>();
                foreach (var kvp in _equippedItems)
                {
                    var info = new EquippedItemInfo { Slot = kvp.Value.Slot };
                    foreach (var stat in kvp.Value.Stats)
                    {
                        info.Stats[stat.Key] = stat.Value;
                    }
                    dict[kvp.Key] = info;
                }
                return dict;
            }
        }

        public void SetEquippedItem(long uid, EquippedItemInfo info)
        {
            lock (_lock)
            {
                _equippedItems[uid] = info;
            }
        }

        public void RemoveEquippedItem(long uid)
        {
            lock (_lock)
            {
                _equippedItems.Remove(uid);
            }
        }

        public void ClearEquippedItems()
        {
            lock (_lock)
            {
                _equippedItems.Clear();
            }
        }
    }
}
