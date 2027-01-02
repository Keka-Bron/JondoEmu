using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server
{
    /// <summary>
    /// What the server's operator can change from its Settings window: rates, caps and modes that
    /// the game itself does not decide. Kept in the emulator's own folder (config\server_settings.json).
    /// </summary>
    /// <remarks>
    /// The server reads them ONCE, when it starts (<see cref="Current"/>), and every rule reads that
    /// snapshot: a change saved from the window applies at the next start, which the window offers
    /// to do at once, telling the players first. A setting at its default leaves the game as it is.
    /// </remarks>
    public sealed class ServerSettings
    {
        /// <summary>
        /// Server ID used by the world and advertised to the client. With none in the file, 290; on an
        /// Epic server 50, the only one the client draws the Epic character screen for.
        /// </summary>
        [JsonIgnore]
        public int ServerId { get => WrittenServerId ?? DefaultServerId; set => WrittenServerId = value; }

        private const int UsualServerId = 290;

        // What the file says, or null when it says nothing: the default then follows EpicServer, and
        // saving does not turn it into a choice.
        [JsonInclude, JsonPropertyName(nameof(ServerId)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal int? WrittenServerId { get; set; }

#if JONDO_MODERN_PROTOCOL
        // The 3.8 client's request to start a dead character again is not known, so its Epic screen would be a dead end.
        private const int DefaultServerId = UsualServerId;
#else
        private int DefaultServerId => EpicServer.Enabled ? EpicSettings.ClientServerId : UsualServerId;
#endif

        /// <summary>
        /// Epic server: permanent death against monsters, triple gains and a faster way back up. true,
        /// false, or an object with its rules (<see cref="EpicSettings"/>).
        /// </summary>
        public EpicSettings EpicServer { get => _epicServer; set => _epicServer = value ?? new(); }
        private EpicSettings _epicServer = new();

        private int DefaultBonusPercent => EpicServer.Enabled ? EpicSettings.DefaultBonusPercent : 0;

        /// <summary>
        /// Optional second classic 3.6 server in the same process (290..294).
        /// Separate character selection and shared world, markets and Koliseo.
        /// Zero hides this server without moving or deleting its characters.
        /// </summary>
        public int LinkedClassicServerId { get; set; }

        /// <summary>Start the isolated Osatopia worlds installed under temporis at the next boot.</summary>
        public bool EnableTemporisVII { get; set; }
        public bool EnableTemporisVIII { get; set; }

        /// <summary>Optional Sophrie Louth rotation for VIII. Explicit calendar dates take precedence.</summary>
        public int[] OsatopiaDailyRotation { get; set; } = [];

        [JsonIgnore]
        internal int ClientServerId => ServerId > 0
            ? ServerId
            : throw new InvalidOperationException("ServerId in server_settings.json must be a positive integer among the valid client server ID defined in docs\\server-ids.md.");

        /// <summary>The fewest players a guild raid starts with; 0 keeps the client's data (eight).</summary>
        public int RaidMinPlayers { get; set; }

        /// <summary>
        /// How many players the automatic dungeon search groups; 0 keeps the game's four. Lower
        /// for a server with few players.
        /// </summary>
        public int MatchmakingGroupSize { get; set; }

        /// <summary>Disable the 60-minute automatic dungeon search ban for leaving or being kicked from a group.</summary>
        public bool DisableDungeonSearchPenalties { get; set; }

        /// <summary>Waive door and matchmaking keys for the party, without changing weekly records.</summary>
        public bool UnlimitedDungeonKeys { get; set; }

        /// <summary>Limit Elmer's departures and resumes to the guild's weekly contracts.</summary>
        public bool RequireGuildExpeditionMission { get; set; }

        /// <summary>Fill player-created dungeon announcements with temporary connected playerbots.</summary>
        public bool EnableLobbyBots { get; set; }

        /// <summary>Maximum temporary announcement bots across all active rooms (1-64).</summary>
        public int MaxLobbyBots { get; set; } = 64;

        /// <summary>The most action points a character can have; 0 means no cap (the official one is 12).</summary>
        public int MaxActionPoints { get; set; }

        /// <summary>The most movement points a character can have; 0 means no cap (the official one is 6).</summary>
        public int MaxMovementPoints { get; set; }

        /// <summary>Extra experience for everybody, in percent: what fights, quests and rewards give.</summary>
        /// <remarks>With none in the file: <see cref="EpicSettings.DefaultBonusPercent"/> on an Epic server, 0 on any other.</remarks>
        [JsonIgnore]
        public int ExperienceBonusPercent { get => WrittenExperienceBonus ?? DefaultBonusPercent; set => WrittenExperienceBonus = value; }

        [JsonInclude, JsonPropertyName(nameof(ExperienceBonusPercent)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal int? WrittenExperienceBonus { get; set; }

        /// <summary>Extra job experience for everybody, in percent: what gathering, crafting and breeding give.</summary>
        /// <inheritdoc cref="ExperienceBonusPercent" path="/remarks"/>
        [JsonIgnore]
        public int JobExperienceBonusPercent { get => WrittenJobExperienceBonus ?? DefaultBonusPercent; set => WrittenJobExperienceBonus = value; }

        [JsonInclude, JsonPropertyName(nameof(JobExperienceBonusPercent)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal int? WrittenJobExperienceBonus { get; set; }

        /// <summary>Extra chance of every item a monster drops, in percent.</summary>
        /// <inheritdoc cref="ExperienceBonusPercent" path="/remarks"/>
        [JsonIgnore]
        public int DropBonusPercent { get => WrittenDropBonus ?? DefaultBonusPercent; set => WrittenDropBonus = value; }

        [JsonInclude, JsonPropertyName(nameof(DropBonusPercent)), JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
        internal int? WrittenDropBonus { get; set; }

        /// <summary>
        /// On a server that is not Epic a bonus of 0 is no choice, nor is the usual server number: every
        /// file saved before there was an Epic mode has them written. Forgotten, they follow EpicServer the
        /// day it is turned on; with 290 kept, an Epic server had no Epic screens, and picking a dead
        /// character started him again without a question.
        /// </summary>
        internal void ForgetZeroBonuses()
        {
            if (WrittenExperienceBonus == 0) WrittenExperienceBonus = null;
            if (WrittenJobExperienceBonus == 0) WrittenJobExperienceBonus = null;
            if (WrittenDropBonus == 0) WrittenDropBonus = null;
            if (WrittenServerId == UsualServerId) WrittenServerId = null;
        }

        /// <summary>What of an Epic server's settings is probably not what its owner meant.</summary>
        internal IEnumerable<string> EpicWarnings()
        {
            if (!EpicServer.Enabled) yield break;
            foreach (var (name, written) in new[] { (nameof(ExperienceBonusPercent), WrittenExperienceBonus),
                         (nameof(JobExperienceBonusPercent), WrittenJobExperienceBonus), (nameof(DropBonusPercent), WrittenDropBonus) })
                if (written == 0)
                    yield return $"EpicServer is on but {name} is written as 0, so there is no bonus. Remove the line for {EpicSettings.DefaultBonusPercent}.";
#if JONDO_MODERN_PROTOCOL
            if (ServerId == EpicSettings.ClientServerId)
                yield return $"ServerId {ServerId} opens the client's Epic character screen, from which this version cannot start a dead character again. Use a classic ID.";
#else
            if (ServerId != EpicSettings.ClientServerId)
                yield return $"EpicServer is on but ServerId is {ServerId}: the client shows its Epic character screen for {EpicSettings.ClientServerId} only. " +
                             "The rules apply all the same, and picking a dead character starts him again at once.";
#endif
        }

        /// <summary>Extra kamas from fights, in percent.</summary>
        public int KamasBonusPercent { get; set; }

        /// <summary>
        /// Hardcore: every monster twice its size and with three times its life and characteristics.
        /// </summary>
        public bool Hardcore { get; set; }

        /// <summary>A lost fight costs no energy.</summary>
        public bool NoEnergyLoss { get; set; }

        /// <summary>
        /// Random loot: besides its own table, a monster can drop a handful of items picked at random
        /// around its level (<see cref="Managers.RandomLoot"/>).
        /// </summary>
        public bool RandomLoot { get; set; }

        /// <summary>The chance, in percent, that a monster drops a random handful when random loot is on.</summary>
        public double RandomLootChancePercent { get; set; } = 10;

        /// <summary>
        /// The haven bag's lottery machine (<see cref="Managers.Lottery"/>): on, it draws a piece of
        /// equipment with effects no item of the game carries, once a day for each account; off, it refuses.
        /// </summary>
        public bool HavenBagLottery { get; set; } = true;

        /// <summary>The equipment lottery without its limit of one draw a day. The daily gift catalogue always keeps it.</summary>
        public bool HavenBagLotteryUnlimited { get; set; }

        /// <summary>Item template ids and relative weights for a daily account gift. An empty catalogue uses the equipment lottery.</summary>
        public Dictionary<int, int> HavenBagLotteryPrizes { get; set; } = new();

        /// <summary>Interpolate missing ranked rows from the observed 2v2 range. False keeps flat payouts.</summary>
        public bool EstimateKoliseoPayouts { get; set; } = true;

        /// <summary>Optional 3.6 community estimate for natural rolls above 80% of the line's range.</summary>
        public bool EstimateNaturalRuneThreshold { get; set; }

        /// <summary>Offer the best ranked tier's title and ornament this season. Off keeps the free wardrobe.</summary>
        public bool EarnKoliseoOrnaments { get; set; }

        /// <summary>3.6 only. Require personal unlocks for titles and ornaments, including league awards.
        /// False preserves the free wardrobe and the independent EarnKoliseoOrnaments option.</summary>
        public bool EarnTitlesAndOrnaments { get; set; }

        /// <summary>
        /// The achievement rewards that say «Ob!» (1,063: nearly all the items of dungeons, monsters and events) go to
        /// the first character of the account that earns them, as in the official game. False: to every character.
        /// </summary>
        public bool AchievementRewardsOncePerAccount { get; set; } = true;

        /// <summary>3.6 standings only. Remote world id to absolute local path of a trusted SQLite
        /// snapshot with Characters, KoliseoRatings and KoliseoSeasons. Opened read-only.</summary>
        public Dictionary<int,string> KoliseoPeerDatabases { get; set; } = new();

        /// <summary>Optional victory payouts by "mode:league" (use * for every league).
        /// Modes 0/1/2 = 1v1/2v2/3v3. League -1 is placement. XP in level-band basis points.
        /// Omitted fields inherit the mode wildcard then the estimated or flat payout. Zero disables a component.</summary>
        public Dictionary<string, Managers.KoliseoRewards.PayoutRow> KoliseoPayouts { get; set; } = new();

        /// <summary>A line every player reads in the chat on coming into the world; empty, none.</summary>
        public string WelcomeMessage { get; set; } = "";

        /// <summary>
        /// The hours a beaten prism stays weakened before it turns vulnerable: «la hora elegida por
        /// la defensa (con un plazo mínimo de 24 horas)», Translations 354323. The 3.6 client has no
        /// window to choose that hour in, so the server keeps the minimum; 0 turns it vulnerable at once.
        /// </summary>
        public int PrismWeakenedHours { get; set; } = 24;

        /// <summary>
        /// The longest a conquest of a vulnerable prism lasts, in minutes: if no alliance has
        /// dominated twenty minutes by then, the defence keeps its prism.
        /// </summary>
        public int ConquestMaxMinutes { get; set; } = 120;

        /// <summary>
        /// A conquered prism's hours of invulnerability, divided by the prisms its alliance holds:
        /// «inversamente proporcional al número de prismas que tenga», Translations 1149317.
        /// </summary>
        public int ConquestInvulnerabilityHours { get; set; } = 24;

        /// <summary>
        /// The minutes a new prism cannot be attacked: «No puedes atacar este prisma durante su
        /// primera hora de vida» (info 1/154). 0 lets it be attacked at once.
        /// </summary>
        public int PrismProtectionMinutes { get; set; } = 60;

        /// <summary>
        /// Simulated players: accounts the server plays itself (<see cref="Bots.SimulatedPlayers"/>),
        /// each over a connection of its own like any client's. They walk, fight monsters, gather,
        /// enrol in the Koliseo and accept every duel, so the world feels inhabited and the server
        /// carries the load of that many players.
        /// </summary>
        public bool SimulatedPlayers { get; set; }

        /// <summary>The most simulated players in the world at once; how many are in varies under it.</summary>
        public int SimulatedPlayersMax { get; set; } = 20;

        /// <summary>
        /// Seconds somebody waits in a Koliseo queue before bots take the places left, while there are simulated
        /// players in the world; zero never fills them.
        /// </summary>
        public int KoliseoBotSeconds { get; set; } = 20;

        /// <summary>
        /// EXPERIMENTAL. Open world: the players get the open-world client mod (<see cref="OpenWorldClientDll"/> from the
        /// mods folder), which draws the maps around their own, and the server sends those maps' actors too
        /// (Network/OpenWorldView): monsters, NPCs and players, kept up to date. Off unless the owner turns it on.
        /// </summary>
        public bool OpenWorld { get; set; }

        /// <summary>The open-world client mod, served while <see cref="OpenWorld"/> is on and only then.</summary>
        public const string OpenWorldClientDll = "JondoOpenWorld.dll";

        /// <summary>The client mods served: <see cref="ClientMods"/>, with the open-world mod added or taken out by <see cref="OpenWorld"/>.</summary>
        public string[] ServedClientMods() => ClientMods
            .Where(name => !string.Equals(name, OpenWorldClientDll, StringComparison.OrdinalIgnoreCase))
            .Concat(OpenWorld ? [OpenWorldClientDll] : [])
            .ToArray();

        /// <summary>Client mods to serve, in their configured load order.</summary>
        public string[] ClientMods { get; set; } = [];

        /// <summary>Server mod filenames and package manifest IDs in startup order.</summary>
        public string[] ServerMods { get; set; } = ["heroes", "headhunters"];

        /// <summary>Abort server startup when mod discovery, loading, or startup throws.</summary>
        public bool FailOnServerModError { get; set; }

        /// <summary>Package settings and unrecognized fields preserved when the server saves this file.</summary>
        [JsonExtensionData]
        public Dictionary<string, JsonElement> ModSettings { get; set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// How many characters an account may have per category of server: the server list's
        /// «Clásico (5/8)». Eight by default; the official server's is five.
        /// </summary>
        public int CharacterSlots { get; set; } = 8;

        /// <summary>
        /// Whether an account somebody signs up for can be used at once. Off, it is created inactive and signs in nowhere
        /// until an administrator activates it on the website. Accounts that exist keep their state.
        /// </summary>
        public bool NewAccountsActive { get; set; } = true;

        /// <summary>How many scrolled stats a player starts with.</summary>
        public int StartingScrollStats { get; set; } = Handlers.CharacterCreationHandler.ScrolledStat;

        /// <summary>How many kamas a player starts with.</summary>
        public long StartingKamas { get; set; } = 1_000_000L;

        /// <summary>Give each new character an Adventurer's Set.</summary>
        public bool StartingAdventurerSet { get; set; } = true;

        /// <summary>Require characters to visit ordinary zaaps before travelling to them. Set in the file.</summary>
        public bool RequireZaapDiscovery { get; set; } = true;

        /// <summary>The server window's language: es, en, fr or pt. Empty until one is chosen: the system's.</summary>
        public string WindowLanguage { get; set; } = "";

        /// <summary>How much bigger Hardcore makes monsters, and how much stronger.</summary>
        public const int HardcoreScale = 200;
        public const int HardcoreStatsFactor = 3;

        private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, PropertyNameCaseInsensitive = true };

        private static ServerSettings _current;

        /// <summary>The settings this run started with.</summary>
        public static ServerSettings Current => _current ??= Load();

        /// <summary>For the tests: the settings to run with, or null for the file's.</summary>
        internal static void UseForTests(ServerSettings settings) => _current = settings;

        /// <summary>The settings as the files have them now, or the defaults.</summary>
        public static ServerSettings Load() => Load(migrateModFiles: false);

        /// <summary>Those of the other version's server, which this one is not; whoever asks sees to a file that cannot be read.</summary>
        internal static ServerSettings LoadFrom(string file, string modDirectory)
        {
            var settings = File.Exists(file) ? Read(File.ReadAllText(file)) : new ServerSettings();
            settings.ReadModFiles(modDirectory, Console.WriteLine);
            return settings;
        }

        internal static void LoadAtStartup()
        {
            _current = Load(migrateModFiles: true);
            foreach (string warning in _current.EpicWarnings()) Console.WriteLine("[Settings] " + warning);
        }

        private static ServerSettings Load(bool migrateModFiles)
        {
            ServerSettings settings;
            try
            {
                string file = Paths.ServerSettingsFile;
                settings = File.Exists(file) ? Read(File.ReadAllText(file)) : new ServerSettings();
            }
            catch (Exception ex)
            {
                if (migrateModFiles)
                {
                    Console.WriteLine($"[Settings] {Paths.ServerSettingsFile} could not be read ({ex.Message}); startup cancelled to protect the world.");
                    throw;
                }
                Console.WriteLine($"[Settings] {Paths.ServerSettingsFile} could not be read ({ex.Message}); the defaults stand.");
                // The world's server ID is not a default: a save made now must not move the world back to 290.
                settings = new ServerSettings { ServerId = _current?.ServerId ?? new ServerSettings().ServerId };
            }
            settings.ReadModFiles(Paths.ModConfigDirectory, Console.WriteLine, Paths.LegacyModConfigDirectory, migrateModFiles);
            return settings;
        }

        /// <summary>Mod files that could not be read: left untouched on save, so a hand edit with a typo is never lost.</summary>
        [JsonIgnore]
        internal HashSet<string> UnreadableModFiles { get; private set; } = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Reads mods\config\&lt;id&gt;.json and moves files from the previous directory when possible.
        /// A file wins over an older section in server_settings.json.
        /// </summary>
        internal void ReadModFiles(string directory, Action<string> log, string? legacyDirectory = null, bool migrate = false)
        {
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (Directory.Exists(directory))
            {
                foreach (string path in Directory.EnumerateFiles(directory, "*.json"))
                {
                    string id = Path.GetFileNameWithoutExtension(path);
                    seen.Add(id);
                    ReadFile(path, id);
                }
            }
            if (!Directory.Exists(legacyDirectory)) return;
            foreach (string legacyPath in Directory.EnumerateFiles(legacyDirectory!, "*.json"))
            {
                string id = Path.GetFileNameWithoutExtension(legacyPath);
                if (!seen.Add(id)) continue;
                if (!migrate)
                {
                    ReadFile(legacyPath, id);
                    continue;
                }
                string path = Path.Combine(directory, Path.GetFileName(legacyPath));
                try
                {
                    Directory.CreateDirectory(directory);
                    File.Move(legacyPath, path);
                    log($"[Settings] Moved {legacyPath} to {path}.");
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    log($"[Settings] Could not move {legacyPath} to {path} ({ex.Message}).");
                    if (!File.Exists(path)) path = legacyPath;
                }
                ReadFile(path, id);
            }

            void ReadFile(string path, string id)
            {
                try
                {
                    using var doc = JsonDocument.Parse(File.ReadAllText(path), new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true });
                    if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException("the file must hold a JSON object");
                    ModSettings[id] = doc.RootElement.Clone();
                }
                catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
                {
                    ModSettings.Remove(id);
                    UnreadableModFiles.Add(id);
                    log($"[Settings] {path} could not be read ({ex.Message}); the mod keeps its defaults and the file is left as it is.");
                }
            }
        }

        internal static ServerSettings Read(string json)
        {
            using var doc = JsonDocument.Parse(json);
            var settings = doc.RootElement.Deserialize<ServerSettings>(Json) ?? new ServerSettings();
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return settings;

            settings.ClientMods = (settings.ClientMods ?? []).Where(name => !ClientModManifest.IsRequiredClientDll(name)).ToArray();
            settings.ServerMods ??= [];
            if (!settings.EpicServer.Enabled) settings.ForgetZeroBonuses();
            var extra = new Dictionary<string, JsonElement>(StringComparer.OrdinalIgnoreCase);
            foreach (var (key, value) in settings.ModSettings)
                extra[key] = value;
            settings.ModSettings = extra;
            RenameLegacyHeadhunters(settings, extra);

            bool hasSelection = doc.RootElement.EnumerateObject()
                .Any(property => property.Name.Equals("ServerMods", StringComparison.OrdinalIgnoreCase));
            if (extra.TryGetValue("HeroMode", out var heroMode))
            {
                if (heroMode.ValueKind == JsonValueKind.False && !hasSelection)
                    settings.ServerMods = ["headhunters"];
                else if (heroMode.ValueKind == JsonValueKind.True)
                {
                    if (!settings.ServerMods.Contains("heroes", StringComparer.OrdinalIgnoreCase))
                        settings.ServerMods = [..settings.ServerMods, "heroes"];
                    // A saved selection can now disable Heroes without the old flag re-adding it.
                    extra.Remove("HeroMode");
                }
            }
            return settings;
        }

        // The head hunters' package once had a Spanish id, DLL and settings section; old settings files keep them.
        private const string LegacyHeadhuntersId = "cazacabezas";
        private const string LegacyHeadhuntersDll = "Cazacabezas.dll";

        private static void RenameLegacyHeadhunters(ServerSettings settings, Dictionary<string, JsonElement> extra)
        {
            settings.ServerMods = settings.ServerMods
                .Select(id => id.Equals(LegacyHeadhuntersId, StringComparison.OrdinalIgnoreCase) ? "headhunters" : id)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            settings.ClientMods = settings.ClientMods
                .Select(name => name.Equals(LegacyHeadhuntersDll, StringComparison.OrdinalIgnoreCase) ? "Headhunters.dll" : name)
                .Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            if (extra.Remove(LegacyHeadhuntersId, out var section))
                extra.TryAdd("headhunters", section);
        }

        /// <summary>Writes these settings to the files, for the next start: the server's own, then one per mod package.</summary>
        public void Save() => Save(Paths.ServerSettingsFile, Paths.ModConfigDirectory,
            Mods.ServerModLoader.ListInstalled(Paths.ModsDirectory).Select(mod => mod.Id).ToHashSet(StringComparer.OrdinalIgnoreCase));

        /// <summary>
        /// A section goes to mods\config\&lt;id&gt;.json when it belongs to an installed mod or already has its file;
        /// anything else (unknown fields, sections of packages not installed) stays in server_settings.json as before.
        /// </summary>
        internal void Save(string file, string modDirectory, IReadOnlySet<string> packages)
        {
            var own = new Dictionary<string, JsonElement>(ModSettings, StringComparer.OrdinalIgnoreCase);
            foreach (var (id, section) in ModSettings)
            {
                if (section.ValueKind != JsonValueKind.Object || !IsFileName(id)) continue;
                string path = Path.Combine(modDirectory, id + ".json");
                if (!packages.Contains(id) && !File.Exists(path)) continue;
                own.Remove(id);
                if (UnreadableModFiles.Contains(id)) continue;
                Directory.CreateDirectory(modDirectory);
                WriteAtomically(path, JsonSerializer.Serialize(section, Json));
            }
            var server = (ServerSettings)MemberwiseClone();
            server.ModSettings = own;
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            WriteAtomically(file, JsonSerializer.Serialize(server, Json));
        }

        private static bool IsFileName(string id) => id.Length > 0 && id.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 && id is not "." and not "..";

        private static void WriteAtomically(string file, string text)
        {
            string pending = file + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllText(pending, text);
                File.Move(pending, file, overwrite: true);
            }
            finally
            {
                File.Delete(pending);
            }
        }

        /// <summary>A copy, for the window to edit.</summary>
        public ServerSettings Copy()
        {
            var copy = (ServerSettings)MemberwiseClone();
            copy.CopyModsFrom(this);
            return copy;
        }

        internal void CopyModsFrom(ServerSettings source)
        {
            ClientMods = (string[])source.ClientMods.Clone();
            ServerMods = (string[])source.ServerMods.Clone();
            ModSettings = new(source.ModSettings, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Whether two settings differ in anything that needs a restart.</summary>
        public bool DiffersFrom(ServerSettings other)
            => JsonSerializer.Serialize(WithoutLanguage()) != JsonSerializer.Serialize(other.WithoutLanguage());

        /// <summary>A copy without the window's language, which changes nothing in the game.</summary>
        private ServerSettings WithoutLanguage()
        {
            var copy = Copy();
            copy.WindowLanguage = "";
            // Sections come back from their own files in another order: the order means nothing.
            copy.ModSettings = new Dictionary<string, JsonElement>(
                copy.ModSettings.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);
            return copy;
        }

        // ─── What the rules ask ────────────────────────────────────────────────

        /// <summary>An amount with a percent bonus on top.</summary>
        public static long WithBonus(long amount, int percent)
            => percent <= 0 || amount <= 0 ? amount : amount + amount * percent / 100;

        /// <summary>A chance with a percent bonus on top, never over certainty.</summary>
        public static double ChanceWithBonus(double percentChance, int percent)
            => percent <= 0 ? percentChance : Math.Min(100.0, percentChance * (100.0 + percent) / 100.0);

        /// <summary>A characteristic under a cap, where there is one.</summary>
        public static int Capped(int value, int cap) => cap > 0 ? Math.Min(value, cap) : value;
    }
}
