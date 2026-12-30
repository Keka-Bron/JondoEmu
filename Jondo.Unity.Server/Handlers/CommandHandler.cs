using Jondo.Unity.Launcher;
using System;
using System.Linq;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.Protocol;
using Jondo.Unity.World.Quests;
using Game = Jondo.Unity.Protocol.Game;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The administration commands the player types in the chat.
    ///
    /// They come in where any chat line comes in -- the ktm, with its channel inside -- so they work
    /// in general, guild, trade or wherever. And they are not published: whoever recognises them
    /// (<see cref="TryHandleAsync"/>) returns true and the echo never goes out, which is what keeps a
    /// ".kamas 10000" from ending up written in the guild chat.
    ///
    /// Command feedback is a text information event sent to the session the command is acting on.
    ///
    /// What each command sends after touching the character comes from messages that already exist
    /// in the emulator and are measured against captures:
    ///
    ///   kub, iun   the sheet and the pods, as when spending characteristics (CharacteristicsHandler)
    ///   ivf        the kamas, as when paying for a zaap trip (ZaapTravelHandler)
    ///   jsd/jru/lqu/hjk   the map change, as the zaap and the edge do (TeleportHandler)
    ///   hms, itg   the spells and their bar, as on entering the world (WorldEntry)
    ///   jsn, lxc   the look, as when equipping something (EquipmentHandler)
    ///
    /// The bvr, bcy and krd/kri/krb that were already there are left as they were so as not to break
    /// what the player already has working, but they do not come from any capture: they go in the
    /// ANSWER envelope (root field 3) and without a request id, which is not how the real server
    /// pushes anything. Everything new goes through Push, which is field 1, the one for the messages
    /// the server sends on its own.
    /// </summary>
    public static partial class CommandHandler
    {
        /// <summary>
        /// The commands that exist and the key of their usage text. It rules in two places: it decides
        /// which lines the server swallows instead of publishing them, and it leads to the catalogue
        /// that answers the player in his session's language when he gets one wrong.
        /// </summary>
        private static readonly Dictionary<string, string> Uso =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                [".kamas"] = "usage.kamas",
                [".level"] = "usage.level",
                [".teleport"] = "usage.teleport",
                [".relative"] = "usage.relative",
                [".shop"] = "usage.shop",
                [".size"] = "usage.size",
                [".item"] = "usage.item",
                [".questitems"] = "usage.questitems",
                [".win"] = "usage.win",
                [".itemset"] = "usage.itemset",
                [".receta"] = "usage.recipe",
                [".packets"] = "usage.packets",
                [".gremio"] = "usage.guild",
                [".oficio"] = "usage.job",
                [".oficios"] = "usage.jobs",
                [".forjadios"] = "usage.forgegod",
                [".forgegod"] = "usage.forgegod",
                [".forgedieu"] = "usage.forgegod",
                [".sueno"] = "usage.dream",
                [".sueño"] = "usage.dream",
                [".dream"] = "usage.dream",
                [".reve"] = "usage.dream",
                [".allycontrol"] = "usage.allycontrol",
                // The staff's commands (CommandHandler.Admin.cs): what the admin menu of the client runs.
                [".who"] = "usage.who",
                [".whoami"] = "usage.whoami",
                [".whois"] = "usage.whois",
                [".where"] = "usage.where",
                [".mapinfo"] = "usage.mapinfo",
                [".dialdebug"] = "usage.dialdebug",
                [".version"] = "usage.version",
                [".goto"] = "usage.goto",
                [".summon"] = "usage.summon",
                [".jail"] = "usage.jail",
                [".unjail"] = "usage.unjail",
                [".jailed"] = "usage.jailed",
                [".kick"] = "usage.kick",
                [".mute"] = "usage.mute",
                [".unmute"] = "usage.unmute",
                [".warn"] = "usage.warn",
                [".ban"] = "usage.ban",
                [".unban"] = "usage.unban",
                [".bans"] = "usage.bans",
                [".announce"] = "usage.announce",
                [".save"] = "usage.save",
                [".reload"] = "usage.reload",
                [".shutdown"] = "usage.shutdown",
                [".quest"] = "usage.quest",
                [".quests"] = "usage.quests",
                [".questinfo"] = "usage.questinfo",
                [".energy"] = "usage.energy",
                [".heal"] = "usage.heal",
                [".stats"] = "usage.stats",
                // Not the staff's ".stats", which sets a characteristic: a player's own lifetime figures.
                [".statistics"] = "usage.statistics",
                [".statistiques"] = "usage.statistics",
                [".estadisticas"] = "usage.statistics",
                [".spawn"] = "usage.spawn",
                [".remove"] = "usage.remove",
                [".gate"] = "usage.gate",
                [".gift"] = "usage.gift",
                [".skin"] = "usage.skin",
                [".paddockstats"] = "usage.paddockstats",
                [".nexthint"] = "usage.nexthint",
            };

        /// <summary>
        /// Which role each command requires.
        ///
        /// The split: moving around the world is a moderator's, because it is what is needed to go and
        /// help somebody; touching the character -- kamas, level, size -- or opening a shop is a game
        /// master's. A command missing from this table is treated as an administrator's, which is the
        /// safe side to be wrong on: adding a new one and forgetting to give it a permission leaves it
        /// closed, not open.
        /// </summary>
        private static readonly Dictionary<string, int> HaceFalta =
            new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                [".teleport"] = Roles.Moderador,
                [".relative"] = Roles.Administrador,
                [".kamas"] = Roles.GameMaster,
                [".level"] = Roles.GameMaster,
                [".oficio"] = Roles.GameMaster,
                [".oficios"] = Roles.GameMaster,
                // Written out rather than left to the default, which is the same: forgegod is for
                // the highest role there is and nobody else, whatever the default becomes.
                [".forjadios"] = Roles.Administrador,
                [".forgegod"] = Roles.Administrador,
                [".forgedieu"] = Roles.Administrador,
                [".win"] = Roles.Administrador,
                // The same for skipping a dream forward: it skips the game.
                [".sueno"] = Roles.Administrador,
                [".sueño"] = Roles.Administrador,
                [".dream"] = Roles.Administrador,
                [".reve"] = Roles.Administrador,
                [".size"] = Roles.GameMaster,
                [".shop"] = Roles.GameMaster,
                [".gremio"] = Roles.Jugador,

                // Information and moving about, to go and help somebody: a moderator's.
                [".who"] = Roles.Moderador,
                [".whoami"] = Roles.Moderador,
                [".whois"] = Roles.Moderador,
                [".where"] = Roles.Moderador,
                [".mapinfo"] = Roles.Moderador,
                [".dialdebug"] = Roles.Moderador,
                [".version"] = Roles.Moderador,
                [".goto"] = Roles.Moderador,
                [".summon"] = Roles.Moderador,
                // Sanctions that end by themselves or with a word: a moderator's. The ban is for
                // good until lifted, and is an account's, so it is the administrator's.
                [".jail"] = Roles.Moderador,
                [".unjail"] = Roles.Moderador,
                [".jailed"] = Roles.Moderador,
                [".kick"] = Roles.Moderador,
                [".mute"] = Roles.Moderador,
                [".unmute"] = Roles.Moderador,
                [".warn"] = Roles.Moderador,
                [".ban"] = Roles.Administrador,
                [".unban"] = Roles.Administrador,
                [".bans"] = Roles.Administrador,
                // The character and the map under the feet: a game master's, like .kamas and .level.
                [".quest"] = Roles.GameMaster,
                [".quests"] = Roles.GameMaster,
                [".questinfo"] = Roles.GameMaster,
                [".energy"] = Roles.GameMaster,
                [".heal"] = Roles.GameMaster,
                [".stats"] = Roles.GameMaster,
                [".statistics"] = Roles.Jugador,
                [".statistiques"] = Roles.Jugador,
                [".estadisticas"] = Roles.Jugador,
                [".spawn"] = Roles.GameMaster,
                [".remove"] = Roles.GameMaster,
                [".gate"] = Roles.GameMaster,
                [".skin"] = Roles.GameMaster,
                [".paddockstats"] = Roles.GameMaster,
                [".nexthint"] = Roles.Administrador,
                // The server itself: an administrator's. Written out although it is the default.
                // A gift creates any item on an account, like .item: an administrator's.
                [".gift"] = Roles.Administrador,
                [".announce"] = Roles.Administrador,
                [".save"] = Roles.Administrador,
                [".reload"] = Roles.Administrador,
                [".shutdown"] = Roles.Administrador,
                [".questitems"] = Roles.Administrador,
            };

        private static readonly ConcurrentDictionary<string, string> Aliases = new(StringComparer.OrdinalIgnoreCase);

        /// <summary>Commands registered by server mod packages: the role they ask for and their handler.</summary>
        private static readonly ConcurrentDictionary<string, (int Role, Func<Jondo.Unity.ServerMods.ModCommandRequest, string?> Handler)> ModCommands =
            new(StringComparer.OrdinalIgnoreCase);

        /// <summary>The commands that exist, for the staff console's help.</summary>
        internal static IEnumerable<string> Names => Uso.Keys.Concat(Aliases.Keys).Concat(ModCommands.Keys);

        private static readonly (string Category, string[] Usages)[] CommandCategories =
        {
            ("commands.character", new[] { "usage.kamas", "usage.level", "usage.size", "usage.energy", "usage.heal", "usage.stats", "usage.statistics", "usage.skin" }),
            ("commands.items", new[] { "usage.item", "usage.itemset", "usage.recipe", "usage.job", "usage.jobs", "usage.forgegod", "usage.gift" }),
            ("commands.breeding", new[] { "usage.paddockstats" }),
            ("commands.world", new[] { "usage.teleport", "usage.relative", "usage.shop", "usage.mapinfo", "usage.dialdebug", "usage.spawn", "usage.remove", "usage.gate" }),
            ("commands.quests", new[] { "usage.quest", "usage.quests", "usage.questitems", "usage.questinfo", "usage.nexthint" }),
            ("commands.combat", new[] { "usage.win", "usage.dream", "usage.allycontrol" }),
            ("commands.social", new[] { "usage.guild", "usage.who", "usage.whoami", "usage.whois", "usage.where", "usage.goto", "usage.summon" }),
            ("commands.moderation", new[] { "usage.jail", "usage.unjail", "usage.jailed", "usage.kick", "usage.mute", "usage.unmute", "usage.warn", "usage.ban", "usage.unban", "usage.bans" }),
            ("commands.server", new[] { "usage.packets", "usage.version", "usage.announce", "usage.save", "usage.reload", "usage.shutdown" }),
        };

        static CommandHandler()
        {
            var usages = Uso.Values.ToHashSet(StringComparer.Ordinal);
            var categorized = new HashSet<string>(StringComparer.Ordinal);
            foreach (string usage in CategorizedUsageKeys)
                if (!usages.Contains(usage) || !categorized.Add(usage))
                    throw new InvalidOperationException($"Invalid or duplicate command category: {usage}");
            if (!usages.SetEquals(categorized))
                throw new InvalidOperationException("Commands without a category: " + string.Join(", ", usages.Except(categorized)));
        }

        /// <summary>One localized spelling per command, in categories; package commands keep their own names.</summary>
        internal static IReadOnlyList<(string Category, IReadOnlyList<string> Commands)> CommandGroups(string language)
        {
            string normalized = language.Trim().ToLowerInvariant();
            var byUsage = Uso.GroupBy(entry => entry.Value).ToDictionary(group => group.Key, group => group.Select(entry => entry.Key).ToArray());
            var groups = new List<(string, IReadOnlyList<string>)>();
            foreach (var (category, usages) in CommandCategories)
            {
                var commands = usages.Select(usage =>
                {
                    var names = byUsage[usage];
                    return usage switch
                    {
                        "usage.forgegod" => normalized switch { "fr" => ".forgedieu", "en" or "pt" or "ru" => ".forgegod", _ => ".forjadios" },
                        "usage.dream" => normalized switch { "fr" => ".reve", "en" or "pt" or "ru" => ".dream", _ => ".sueno" },
                        "usage.statistics" => normalized switch { "fr" => ".statistiques", "en" or "pt" or "ru" => ".statistics", _ => ".estadisticas" },
                        _ => names[0],
                    };
                }).OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
                groups.Add((CommandTexts.Get(language, category), commands));
            }
            var mods = ModCommands.Keys.OrderBy(name => name, StringComparer.OrdinalIgnoreCase).ToArray();
            if (mods.Length > 0) groups.Add((CommandTexts.Get(language, "commands.mods"), mods));
            return groups;
        }

        internal static IEnumerable<string> CategorizedUsageKeys => CommandCategories.SelectMany(category => category.Usages);

        internal static string FormatCommandGroup((string Category, IReadOnlyList<string> Commands) group, bool withDots)
            => $"{group.Category} : {string.Join(", ", group.Commands.Select(name => withDots ? name : name.TrimStart('.')))}";

        internal static string FormatUnknownCommandHelp(string language, string command)
            => CommandTexts.Get(language, "command.unknown", command) + "\n\n"
               + string.Join("\n\n", CommandGroups(language).Select(group =>
                   $"{group.Category}\n  {string.Join(", ", group.Commands)}"));

        /// <summary>
        /// A package's own command, until the returned action removes it. The name is a dot followed by letters and must not
        /// be a built-in command, an alias or another package's command.
        /// </summary>
        internal static Action RegisterModCommand(string command, int minimumRole, Func<Jondo.Unity.ServerMods.ModCommandRequest, string?> handler)
        {
            ArgumentNullException.ThrowIfNull(command);
            ArgumentNullException.ThrowIfNull(handler);
            if (!command.StartsWith('.') || !LooksLikeCommand(command))
                throw new ArgumentException("A command must be a dot followed by letters.", nameof(command));
            if (minimumRole < Roles.Jugador || minimumRole > Roles.Administrador)
                throw new ArgumentOutOfRangeException(nameof(minimumRole), "The role must be one of Jondo.Unity.Launcher.Roles.");
            var entry = (minimumRole, handler);
            if (Uso.ContainsKey(command) || Aliases.ContainsKey(command) || !ModCommands.TryAdd(command, entry))
                throw new InvalidOperationException($"Command '{command}' is already registered.");
            return () => ModCommands.TryRemove(new KeyValuePair<string, (int, Func<Jondo.Unity.ServerMods.ModCommandRequest, string?>)>(command, entry));
        }

        /// <summary>Each built-in command and the catalogue key of its usage text, for the tests.</summary>
        internal static IReadOnlyDictionary<string, string> UsageKeys => Uso;

        /// <summary>The role a command asks for, defaulting to Administrator.</summary>
        internal static int RequiredRole(string command)
            => BuiltInRequiredRole(ResolveAlias(command));

        private static int BuiltInRequiredRole(string command)
            => HaceFalta.TryGetValue(command, out int role) ? role : Roles.Administrador;

        internal static Action RegisterAlias(string alias, string command)
        {
            ArgumentNullException.ThrowIfNull(alias);
            ArgumentNullException.ThrowIfNull(command);
            if (!alias.StartsWith('.') || !LooksLikeCommand(alias))
                throw new ArgumentException("An alias must be a dot followed by letters.", nameof(alias));
            if (!Uso.ContainsKey(command))
                throw new ArgumentException($"Unknown built-in command '{command}'.", nameof(command));
            command = command.ToLowerInvariant();
            if (Uso.ContainsKey(alias) || !Aliases.TryAdd(alias, command))
                throw new InvalidOperationException($"Command '{alias}' is already registered.");
            return () => Aliases.TryRemove(new KeyValuePair<string, string>(alias, command));
        }

        private static string ResolveAlias(string command)
            => Aliases.TryGetValue(command, out string? target) ? target : command;

        /// <summary>The level at which the normal game ends; from there up it is Omega.</summary>
        private const int MaxNormalLevel = CharacteristicRules.MaxLevelWithStats;

        /// <summary>
        /// Serves the line. Returns true when it was a command and so it must NOT be published in the
        /// chat.
        ///
        /// It swallows only the commands that EXIST: a message that starts with a dot and is none of
        /// them is a chat line like any other and goes on its way.
        ///
        /// True as well when the command exists but is written wrong: in that case what is done is
        /// answering how it is written. Publishing a half-written command would be showing everybody
        /// what the player wanted to do, which is exactly what cannot happen.
        /// </summary>
        public static async Task<bool> TryHandleAsync(GameSession session, string text)
            => await Managers.IvoryTrial.Start(session, text) ||
               await Managers.IvoryExchange.Confirm(session, text) ||
               await ExecuteAsync(session, text) != CommandResult.Unknown;

        // Chat must swallow rejected commands, but the staff console needs a failure completion.
        internal enum CommandResult { Unknown, Rejected, Handled }

        internal static async Task<CommandResult> ExecuteAsync(GameSession session, string text)
        {
            string? entered = CommandOf(text);
            if (entered == null) return CommandResult.Unknown;
            using var actor = SessionContext.Push(session); // Gameplay handlers still read the acting character from this context.
            string command = ResolveAlias(entered);

            // In jail, no command of any kind -- an administrator's neither: see Managers.Jail.
            // Swallowed, not echoed, so it does not go out on the general channel either.
            if (Managers.Jail.IsJailed(session.CharacterId)
                && (Uso.ContainsKey(command) || LooksLikeCommand(command)))
            {
                await ReplyAsync(session, "jail.no_commands");
                return CommandResult.Rejected;
            }

            if (ModCommands.TryGetValue(command, out var modCommand))
                return await RunModCommandAsync(session, text, entered, modCommand.Role, modCommand.Handler);

            if (!Uso.ContainsKey(command))
            {
                // Not ours. A notice is given -- only if it looks like a command, so as not to answer
                // whoever writes "...well" -- but the line goes on its normal way.
                if (LooksLikeCommand(command))
                    await session.SendAsync(InfoMessages.Notice(
                        FormatUnknownCommandHelp(session.State.Language, command)));
                return CommandResult.Unknown;
            }

            // May this person type this command?
            //
            // Until now NOBODY checked it: any player could type ".kamas 10000" or ".level 200" and
            // the server gave it to him. It is looked up here, on the server, and against the
            // database, every time the command is typed; it is not kept in the session, so taking a
            // role away from somebody takes effect at once.
            //
            // The account comes from this socket's session, not from anything the client sends.
            long quien = session.AccountId;
            int rol = DatabaseManager.GetAccountRole(quien);
            int haceFalta = BuiltInRequiredRole(command);

            if (!Roles.AlMenos(rol, haceFalta))
            {
                Console.WriteLine($"[Commands] Account {quien} ({Roles.Nombre(rol)}) tried " +
                                  $"{entered}, which is for {Roles.Nombre(haceFalta)}. Rejected.");
                ActivityJournal.Current.Write("command.denied", quien, session.CharacterId,
                    new { command = entered, role = rol, requiredRole = haceFalta });
                await ReplyAsync(session, "command.denied", entered);
                return CommandResult.Rejected;
            }

            string rest = RestOf(text);
            Console.WriteLine($"[Commands] {entered} {rest}".TrimEnd() +
                              $"  (account {quien}, {Roles.Nombre(rol)})");
            ActivityJournal.Current.Write("command.requested", quien, session.CharacterId,
                new { command = entered, role = rol });

            try
            {
                // A command that changes a character may name another connected one as its last
                // word: it then runs as that character (CommandHandler.Admin.cs).
                GameSession? other = null;
                if (Targetable.Contains(command))
                {
                    var (stripped, name) = SplitTarget(rest, n => FindOnline(n) != null);
                    if (name != null)
                    {
                        other = FindOnline(name);
                        rest = stripped;
                    }
                    else if (LastWordOf(rest).StartsWith("@", StringComparison.Ordinal))
                    {
                        // "@Name" is a player and nothing else: one who is not connected is not a
                        // reason to run the command on the staff instead.
                        await ReplyAsync(session, "admin.no_player", LastWordOf(rest)[1..]);
                        return CommandResult.Rejected;
                    }
                }

                if (other != null && !ReferenceEquals(other, session))
                    await RunOnOtherAsync(session, other, command, rest);
                else
                    await DispatchAsync(command, session, rest);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Commands] {entered} failed: {ex}");
                ActivityJournal.Current.Write("command.failed", quien, session.CharacterId,
                    new { command = entered, error = ex.GetType().Name, message = ex.Message });
                await ReplyAsync(session, "command.failed", entered, ex.Message);
                return CommandResult.Rejected;
            }

            return CommandResult.Handled;
        }

        /// <summary>
        /// A package's command: the same role check and journal as a built-in one, then the package's handler; its answer goes
        /// to the author only. A failing handler is reported like a failing built-in command.
        /// </summary>
        private static async Task<CommandResult> RunModCommandAsync(GameSession session, string text, string entered, int haceFalta,
            Func<Jondo.Unity.ServerMods.ModCommandRequest, string?> handler)
        {
            long quien = session.AccountId;
            int rol = DatabaseManager.GetAccountRole(quien);
            if (!Roles.AlMenos(rol, haceFalta))
            {
                Console.WriteLine($"[Commands] Account {quien} ({Roles.Nombre(rol)}) tried " +
                                  $"{entered}, which is for {Roles.Nombre(haceFalta)}. Rejected.");
                ActivityJournal.Current.Write("command.denied", quien, session.CharacterId,
                    new { command = entered, role = rol, requiredRole = haceFalta });
                await ReplyAsync(session, "command.denied", entered);
                return CommandResult.Rejected;
            }
            string rest = RestOf(text);
            Console.WriteLine($"[Commands] {entered} {rest}".TrimEnd() + $"  (account {quien}, {Roles.Nombre(rol)}, server mod)");
            ActivityJournal.Current.Write("command.requested", quien, session.CharacterId, new { command = entered, role = rol });
            try
            {
                var state = session.State;
                string? reply = handler(new Jondo.Unity.ServerMods.ModCommandRequest(quien, state.CharacterId, rol, rest, state.Language ?? ""));
                if (!string.IsNullOrEmpty(reply)) await session.SendAsync(InfoMessages.Notice(reply));
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[Commands] {entered} failed: {ex}");
                ActivityJournal.Current.Write("command.failed", quien, session.CharacterId,
                    new { command = entered, error = ex.GetType().Name, message = ex.Message });
                await ReplyAsync(session, "command.failed", entered, ex.Message);
                return CommandResult.Rejected;
            }
            return CommandResult.Handled;
        }

        /// <summary>
        /// Runs a command that exists, as the session it is given: the staff's own, or another
        /// character's when the staff named one (<see cref="RunOnOtherAsync"/>).
        /// </summary>
        private static async Task DispatchAsync(string command, GameSession session, string rest)
        {
            switch (command)
            {
                case ".kamas": await KamasAsync(session, rest); break;
                case ".level": await LevelAsync(session, rest); break;
                case ".teleport": await TeleportAsync(session, rest); break;
                case ".relative": await RelativeAsync(session, rest); break;
                case ".shop": await ShopAsync(session); break;
                case ".size": await SizeAsync(session, rest); break;
                case ".item": await ItemAsync(session, rest); break;
                case ".questitems": await QuestItemsAsync(session, rest); break;
                case ".win": await WinAsync(session, rest); break;
                case ".itemset": await ItemSetAsync(session, rest); break;
                case ".receta": await RecipeAsync(session, rest); break;
                case ".packets": await PacketsAsync(session, rest); break;
                case ".gremio": await GremioAsync(session, rest); break;
                case ".oficio": await JobAsync(session, rest); break;
                case ".oficios": await AllJobsAsync(session, rest); break;
                case ".forjadios":
                case ".forgegod":
                case ".forgedieu": await ForgeGodAsync(session, rest); break;
                case ".skin": await SkinAsync(session, rest); break;
                case ".sueno":
                case ".sueño":
                case ".dream":
                case ".reve": await DreamAsync(session, rest); break;
                case ".statistics":
                case ".statistiques":
                case ".estadisticas": await StatisticsAsync(session, rest); break;
                case ".allycontrol": await AllyControlProbeAsync(session, rest); break;
                default: await AdminAsync(command, session, rest); break;
            }
        }

        private static async Task WinAsync(GameSession session, string rest)
        {
            if (!string.IsNullOrWhiteSpace(rest))
            {
                await ReplyUsageAsync(session, ".win");
                return;
            }

            var result = await FightHandler.ForceWinAsync(session, session.Stream!);
            string key = result switch
            {
                FightHandler.ForceWinResult.Started => "win.started",
                FightHandler.ForceWinResult.NoFight => "win.no_fight",
                FightHandler.ForceWinResult.NotOngoing => "win.not_ongoing",
                FightHandler.ForceWinResult.AlreadyEnding => "win.already_ending",
                FightHandler.ForceWinResult.NoLivingAlly => "win.no_living_ally",
                _ => throw new InvalidOperationException($"Unexpected force win result: {result}"),
            };
            await ReplyAsync(session, key);
        }

        // ─── .kamas ─────────────────────────────────────────────────────────────

        private static async Task KamasAsync(GameSession session, string rest)
        {
            if (!long.TryParse(rest.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                               out long amount))
            {
                await ReplyUsageAsync(session, ".kamas");
                return;
            }

            var state = session.State;
            long before = state.Kamas;
            state.Kamas = Math.Max(0, before + amount);
            DatabaseManager.SaveCharacter(state);

            // The measured one: what the real server sends when charging for a zaap trip, the WHOLE
            // figure. (A "bvr" went before it, from an earlier protocol: the 3.6 client has no such
            // message.)
            await session.SendAsync(new Game.KamasUpdateEvent(state.Kamas));

            long difference = state.Kamas - before;
            await ReplyAsync(session, "kamas.result", state.Kamas,
                                         difference >= 0 ? "+" : "", difference);

            Console.WriteLine($"[Commands] Kamas {before} -> {state.Kamas}.");
        }

        // ─── .level ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Setting the level, and with it everything that hangs off the level: experience,
        /// characteristic points and spells.
        ///
        /// Experience is set at the level's FLOOR (ExperienceTable.LevelFloor). Without that the
        /// character stayed at level 150 with a level 40's experience, and the client draws the bar
        /// with what the kub sends it: an overflowing or empty bar depending on going up or down.
        ///
        /// The spells are recalculated whole and sent again: SpellTable already knows which pair each
        /// level unlocks and at which grade, reading MinPlayerLevel from SpellLevels, which is the same
        /// as what is sent on entering the world. The list (hms) and the bar (itg) are sent because the
        /// list alone leaves slots pointing at spells no longer owned when going DOWN a level.
        ///
        /// Above 200 -- the Omega levels -- characteristic points are not touched: the capital stays at
        /// level 200's, which is what the game gives.
        /// </summary>
        private static async Task LevelAsync(GameSession session, string rest)
        {
            if (!int.TryParse(rest.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                              out int wanted))
            {
                await ReplyUsageAsync(session, ".level");
                return;
            }

            LevelChange result = await SetLevelAsync(session, wanted);
            string capped = result.Level != wanted ? Text(session, "level.requested", wanted) : "";
            string omega = result.Level > MaxNormalLevel ? Text(session, "level.omega") : "";

            await ReplyAsync(session, "level.result", result.Level, capped, result.PreviousLevel,
                                         result.Experience, result.RemainingPoints,
                                         result.Capital, result.SpellNote, omega);
        }

        // ─── .oficio ────────────────────────────────────────────────────────────

        /// <summary>
        /// Puts a job at a level, to try the recipes of that level without gathering for hours.
        /// The experience goes to the floor of the level, and the client hears it the way a real
        /// level-up says it: isz, then irq.
        /// </summary>
        private static async Task JobAsync(GameSession session, string rest)
        {
            var parts = rest.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length == 2 && AllWords.Contains(parts[0].ToLowerInvariant()))
            {
                await AllJobsAsync(session, parts[1]);
                return;
            }
            if (parts.Length != 2
                || !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int job)
                || !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int wanted)
                || !JobManager.TryGet(job, out _))
            {
                await ReplyUsageAsync(session, ".oficio");
                return;
            }

            int level = Math.Clamp(wanted, 1, JobExperience.MaxLevel);
            var state = session.State;
            int before = state.JobLevel(job);
            long experience = JobExperience.Floor(level);
            state.Jobs[job] = new JobExperience.Progress { JobId = job, Experience = experience };
            var (accountId, serverId) = WorkshopHandler.JobOwnerOf(session);
            DatabaseManager.SaveJobExperience(accountId, serverId, job, experience, allowDecrease: true);

            // The client words the level-up window from its own previous level: lowering a job
            // made it announce (new - old) * 5 pods as an unsigned number (2^32 - 360 for 122 -> 50).
            // A lowered job only gets its new experience bar.
            if (level > before) await WorkshopHandler.SendLevelUpAsync(session, job, level);
            await session.SendAsync(new Game.JobExperiencesUpdateEvent([
                new(job, JobExperience.Next(level), level, experience, experience)]));
            await WorkshopHandler.SyncJobExperienceAsync(session, [(job, experience)]);

            await ReplyAsync(session, "job.result", job, level, before);
        }

        /// <summary>"Every job", in the three languages the replies speak.</summary>
        private static readonly HashSet<string> AllWords = new HashSet<string> { "todos", "all", "tous" };

        /// <summary>The level .oficios puts every job at when it is given none.</summary>
        private const int AllJobsDefault = 200;

        /// <summary>
        /// Every job at one level: ".oficios" for 200, ".oficios 150", or ".oficio todos 150". The
        /// jobs are the directory's -- the twenty with a recipe, a resource or a magus table, the base one aside,
        /// which has no level. The client is told with one irq carrying all of them, the way the
        /// entry into the world does it, and no level-up window: twenty of them in a row would be
        /// twenty windows to close.
        /// </summary>
        private static async Task AllJobsAsync(GameSession session, string rest)
        {
            string word = rest.Trim();
            int wanted = AllJobsDefault;
            if (word.Length > 0 && !int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out wanted))
            {
                await ReplyUsageAsync(session, ".oficios");
                return;
            }

            int level = Math.Clamp(wanted, 1, JobExperience.MaxLevel);
            long experience = JobExperience.Floor(level);
            var state = session.State;
            var jobs = ArtisanHandler.Jobs().Where(j => j != WorkshopHandler.BaseJob).ToList();
            var (accountId, serverId) = WorkshopHandler.JobOwnerOf(session);
            foreach (int job in jobs)
            {
                state.Jobs[job] = new JobExperience.Progress { JobId = job, Experience = experience };
                DatabaseManager.SaveJobExperience(accountId, serverId, job, experience, allowDecrease: true);
            }

            await session.SendAsync(new Game.JobExperiencesUpdateEvent(jobs.Select(job =>
                new Game.JobExperience(job, JobExperience.Next(level), level, experience, experience)).ToArray()));
            await WorkshopHandler.SyncJobExperienceAsync(session,
                jobs.Select(job => (job, experience)).ToArray(), notifyLevelUp: false);

            await ReplyAsync(session, "jobs.result", jobs.Count, level);
            Console.WriteLine($"[Commands] {jobs.Count} jobs of {state.CharacterName} at level {level}.");
        }

        // ─── .forjadios / .forgegod / .forgedieu ───────────────────────────────

        /// <summary>
        /// Forgegod mode, on or off: at the forge no rune fails, no weight cap holds on an over or
        /// an exo (two AP of exo, a thousand vitality), a transcendence goes on anything, an item
        /// "sin forjamagia futura" takes runes again, a magus table takes any item and a recipe
        /// asks no job level. For this session only.
        /// </summary>
        private static async Task ForgeGodAsync(GameSession session, string rest)
        {
            string word = rest.Trim().ToLowerInvariant();
            bool? on = word switch
            {
                "on" or "1" or "si" or "sí" or "yes" or "oui" => true,
                "off" or "0" or "no" or "non" => false,
                _ => null,
            };
            var state = session.State;
            if (on == null)
            {
                await session.SendAsync(InfoMessages.Notice(Text(session, Uso[".forjadios"]) + " " +
                    Text(session, state.ForgeGod ? "forgegod.on" : "forgegod.off")));
                return;
            }

            state.ForgeGod = on.Value;
            await ReplyAsync(session, on.Value ? "forgegod.on" : "forgegod.off");
            Console.WriteLine($"[Commands] Forgegod {(on.Value ? "on" : "off")} for {state.CharacterName}.");
        }

        public sealed class LevelChange
        {
            public int PreviousLevel { get; init; }
            public int Level { get; init; }
            public long Experience { get; init; }
            public int RemainingPoints { get; init; }
            public int Capital { get; init; }
            public string SpellNote { get; init; } = "";
        }

        /// <summary>
        /// Applies the complete level transition and refreshes the client, without writing a chat
        /// response. The chat command and the live administration endpoint share this path.
        /// </summary>
        public static async Task<LevelChange> SetLevelAsync(GameSession session, int wanted)
        {
            using var context = SessionContext.Push(session);

            // The ceiling is set by the client's experience table, which goes up to 1889. Without it
            // loaded there is no experience floor to set and it does not go past 200.
            int ceiling = ExperienceTable.IsLoaded ? ExperienceTable.MaxLevel : MaxNormalLevel;
            int newLevel = Math.Clamp(wanted, 1, ceiling);

            var state = session.State;
            int oldLevel = state.CharacterLevel;
            var before = Spells(session);

            int bonusBefore = CombatExperience.BonusPercent(state);
            state.CharacterLevel = newLevel;

            // The level-up window, with the target level. It goes BEFORE the new characteristics
            // because that is where the client takes what it shows inside from, and that is the
            // capture's order. It is also sent when going DOWN a level: the message only carries the
            // level being reached, so it works the same, and seeing the window is the way to know the
            // command did something.
            if (newLevel != oldLevel)
            {
                await session.SendAsync(new Game.CharacterLevelUpEvent(newLevel));
                await SecondaryCharacters.LevelChangedAsync(session, bonusBefore);
            }

            // Experience is only touched if there is a table to put it where it belongs: without it
            // LevelFloor returns zero for everything, and that is not "the level's floor", it is
            // wiping the character's experience.
            if (ExperienceTable.IsLoaded)
            {
                state.Experience = ExperienceTable.LevelFloor(newLevel);
            }

            // Capital follows the shared progression rule. Above 200 it freezes: Omega levels give no
            // points.
            int capital = CharacteristicRules.TotalCapitalForLevel(Math.Min(newLevel, MaxNormalLevel));
            state.CharacterRemainingPoints = Math.Max(0, capital - SpentCapital(state));

            DatabaseManager.SaveCharacter(state);

            // kri, krb, krd and bcy went out here, an earlier protocol's: read against the 3.6 client's
            // own classes, krb and bcy do not exist and kri is another message whose f1 is an
            // integer -- the client could not parse the stats list sent as it. The kub below is
            // what refreshes the sheet.

            // And the real sheet: the kub carries the level, the life the level gives, the experience
            // with its floor and ceiling, and the points left. It is the same pair of messages
            // CharacteristicsHandler sends when spending points.
            await InventoryMessages.WeighAsync(session);
            await CharacteristicsMessages.Live.SendAsync(session);

            string spellNote = await RefreshSpellsAsync(session, before);
            await FightHandler.RefreshPlayerSpellBarAsync(session);

            Console.WriteLine($"[Commands] Level {oldLevel} -> {newLevel}, experience " +
                              $"{state.Experience}, points {state.CharacterRemainingPoints}.");
            return new LevelChange
            {
                PreviousLevel = oldLevel,
                Level = newLevel,
                Experience = state.Experience,
                RemainingPoints = state.CharacterRemainingPoints,
                Capital = capital,
                SpellNote = spellNote,
            };
        }

        /// <summary>
        /// What the sheet the character is wearing has cost him.
        ///
        /// With the client's prices (<see cref="BreedStatCost"/>), which is what real point spending
        /// uses: the panel works out the cost by itself before sending the kum, and a server that counts
        /// differently gives the player back a number of points the window has just promised him it was
        /// not. Adding the points up plainly -- which is what this command did -- left too many free for
        /// anybody who had gone over a hundred in something, because from there on each point costs
        /// two.
        ///
        /// Shares the same breed bands and missing-data policy as live spending and presets.
        /// </summary>
        internal static int SpentCapital(SessionState state)
        {
            long cost = CharacteristicRules.ComputeDistributionCost(
                state.StatStrength, state.StatIntelligence, state.StatChance,
                state.StatAgility, state.StatVitality, state.StatWisdom, state.Breed);
            return checked((int)Math.Min(cost, int.MaxValue));
        }

        /// <summary>The character's current spells by id and grade.</summary>
        private static Dictionary<int, int> Spells(GameSession session)
        {
            var spells = new Dictionary<int, int>();
            if (!SpellTable.IsLoaded) return spells;

            var state = session.State;
            foreach (var spell in SpellTable.KnownFor(state.Breed, state.CharacterLevel, state.ChosenSpells,
                                                       LearnedSpells.For(session.CharacterId, session.AccountId)))
            {
                spells[spell.SpellId] = spell.Grade;
            }
            return spells;
        }

        /// <summary>
        /// Sends the client the spells of the new level and returns what changed, to tell him in the
        /// chat.
        ///
        /// If the spell table is not loaded nothing is sent: an empty hms does not say "nothing has
        /// changed", it says "you have no spells", and it would leave the panel blank because of a data
        /// problem that has nothing to do with the command.
        /// </summary>
        private static async Task<string> RefreshSpellsAsync(GameSession session,
                                                             Dictionary<int, int> before)
        {
            if (!SpellTable.IsLoaded)
            {
                return Text(session, "spells.table_missing");
            }

            var after = Spells(session);
            if (after.Count == 0)
            {
                return Text(session, "spells.breed_missing", session.State.Breed);
            }

            await SpellHandler.SendSpellsAndBarAsync(session);

            int opened = 0, closed = 0, moved = 0;
            foreach (var spell in after)
            {
                if (!before.TryGetValue(spell.Key, out int grade)) opened++;
                else if (grade != spell.Value) moved++;
            }
            foreach (var spell in before)
            {
                if (!after.ContainsKey(spell.Key)) closed++;
            }

            return Text(session, "spells.result", after.Count, opened, closed, moved);
        }

        // ─── .teleport ──────────────────────────────────────────────────────────

        private static async Task TeleportAsync(GameSession session, string rest)
        {
            // A single number is a map id, and goes straight there: it is the way to reach a specific
            // interior when there are four maps at the same coordinate, as in the Guild Temple.
            // Only if the map exists; a number that is not a map is a usage error.
            bool byId = long.TryParse((rest ?? "").Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long mapId)
                        && mapId > 0;
            var info = byId ? MapManager.GetMapInfo(mapId) : null;

            int x = 0, y = 0;
            if (!byId && !ParseCoordinates(rest, out x, out y))
            {
                await ReplyUsageAsync(session, ".teleport");
                return;
            }

            if (byId && info == null)
            {
                await ReplyAsync(session, "teleport.no_such_map", mapId);
                return;
            }

            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "teleport.in_fight");
                return;
            }

            if (byId)
            {
                int landed = await TeleportHandler.ToMapAsync(session, mapId);
                if (landed < 0)
                {
                    await ReplyAsync(session, "teleport.load_failed", mapId, info!.PosX, info.PosY);
                    return;
                }

                await ReplyAsync(session, "teleport.result", info!.PosX, info.PosY, mapId,
                                             SubAreaName(session, info.SubAreaId), landed, "");
                return;
            }

            var match = MapLookup.AtCoordinates(x, y);
            if (match == null)
            {
                await ReplyAsync(session, "teleport.no_map", x, y);
                return;
            }

            int cell = await TeleportHandler.ToMapAsync(session, match.Map.MapId);
            if (cell < 0)
            {
                await ReplyAsync(session, "teleport.load_failed", match.Map.MapId, x, y);
                return;
            }

            // When there were several, it is said why that one was chosen: they are coordinates shared
            // by houses, interiors and separate worlds, and the player has to be able to know which of
            // them he ended up in.
            string chosen = match.Candidates > 1
                ? Text(session, "teleport.multiple", match.Candidates, match.SubAreaCells)
                : "";

            await ReplyAsync(session, "teleport.result", x, y, match.Map.MapId,
                                         SubAreaName(session, match.Map.SubAreaId), cell, chosen);
        }

        // ─── .relative ──────────────────────────────────────────────────────────

        /// <summary>
        /// Cycles through the MapIds which share the current coordinates. This is useful for
        /// entering houses, workshops and other layers whose world point is the same as outdoors.
        /// </summary>
        private static async Task RelativeAsync(GameSession session, string rest)
        {
            if (!string.IsNullOrWhiteSpace(rest))
            {
                await ReplyUsageAsync(session, ".relative");
                return;
            }
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "teleport.in_fight");
                return;
            }

            long previousMapId = session.MapId;
            var current = MapManager.GetMapInfo(previousMapId);
            if (current == null)
            {
                await ReplyAsync(session, "relative.current_missing", previousMapId);
                return;
            }

            var relative = MapLookup.NextRelative(previousMapId);
            if (relative == null)
            {
                await ReplyAsync(session, "relative.none", current.PosX, current.PosY);
                return;
            }

            int cell = await TeleportHandler.ToMapAsync(session, relative.Map.MapId);
            if (cell < 0)
            {
                await ReplyAsync(session, "relative.load_failed", relative.Map.MapId);
                return;
            }

            string loop = relative.Wrapped ? Text(session, "relative.wrapped") : "";
            await ReplyAsync(session, "relative.result", current.PosX, current.PosY,
                                         previousMapId, relative.Map.MapId, relative.Position,
                                         relative.Candidates, SubAreaName(session, relative.Map.SubAreaId),
                                         cell, loop);
        }

        // ─── .shop ──────────────────────────────────────────────────────────────

        /// <summary>
        /// To the vendors' map, which is looked up instead of written: the one with the most rows in
        /// NpcSpawns. Today that is the 52 of the Amakna Village (88212759, [-1,0]) against a single one
        /// on the second, so a tie is not possible; and if another map is populated one day, the command
        /// still takes you where the vendors are without having to be touched.
        /// </summary>
        private static async Task ShopAsync(GameSession session)
        {
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "teleport.in_fight");
                return;
            }

            var (mapId, npcs) = DatabaseManager.GetMapWithMostNpcSpawns();
            if (mapId <= 0)
            {
                await ReplyAsync(session, "shop.no_npcs");
                return;
            }

            int cell = await TeleportHandler.ToMapAsync(session, mapId);
            if (cell < 0)
            {
                await ReplyAsync(session, "shop.map_missing", mapId);
                return;
            }

            var info = MapManager.GetMapInfo(mapId);
            string where = info != null
                ? $"[{info.PosX},{info.PosY}], {SubAreaName(session, info.SubAreaId)}"
                : Text(session, "shop.unknown_place");

            await ReplyAsync(session, "shop.result", mapId, where, npcs, cell);
        }

        // ─── .size ──────────────────────────────────────────────────────────────

        /// <summary>
        /// The size of the figure. It is stored on the character and CharacterLookBuilder applies it when
        /// building the look; here it only has to be rebuilt, which is the two messages
        /// EquipmentHandler already sends when changing clothes: the jsn redraws the one on the map
        /// and the lxc the one on the sheet.
        /// </summary>
        private static async Task SizeAsync(GameSession session, string rest)
        {
            if (!int.TryParse(rest.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                              out int wanted))
            {
                await ReplyUsageAsync(session, ".size");
                return;
            }

            int size = CharacterSize.Set(session.CharacterId, wanted);

            var character = DatabaseManager.GetCharacterById(session.CharacterId);
            if (character == null)
            {
                await ReplyAsync(session, "size.character_missing");
                return;
            }

            await MapPresenceService.Live.RefreshAsync(session, character, includeMap: false);
            await session.SendAsync(WardrobeMessages.LookChanged(session, character));

            string capped = size != wanted
                ? Text(session, "size.clamped", wanted, CharacterSize.Minimum, CharacterSize.Maximum)
                : "";
            await ReplyAsync(session, "size.result", size, capped, CharacterSize.Normal);

            Console.WriteLine($"[Commands] Size of character {session.CharacterId}: {size} %.");
        }

        // ─── .skin ─────────────────────────────────────────────────────────────

        /// <summary>
        /// Puts one skin on the character's look, on top of what he wears, to try an equipment skin
        /// live; ".skin off" takes it away. Kept in memory only: nothing is saved, a restart clears it.
        /// </summary>
        private static async Task SkinAsync(GameSession session, string rest)
        {
            string arg = rest.Trim();
            long id = session.CharacterId;
            string said;

            if (arg.Equals("off", StringComparison.OrdinalIgnoreCase))
            {
                CharacterLookBuilder.TrialSkins.TryRemove(id, out _);
                said = Text(session, "skin.removed");
            }
            else if (int.TryParse(arg, NumberStyles.Integer, CultureInfo.InvariantCulture, out int skin) && skin > 0)
            {
                CharacterLookBuilder.TrialSkins[id] = skin;
                int type = EquipmentSkins.TypeOfSkin(skin);
                said = type != 0 ? Text(session, "skin.trying_used", skin, type) : Text(session, "skin.trying", skin);
            }
            else
            {
                await ReplyUsageAsync(session, ".skin");
                return;
            }

            var character = DatabaseManager.GetCharacterById(id);
            if (character == null) return;

            await MapPresenceService.Live.RefreshAsync(session, character, includeMap: false);
            await session.SendAsync(WardrobeMessages.LookChanged(session, character));

            await session.SendAsync(InfoMessages.Notice(said));
            Console.WriteLine($"[Commands] Character {id}: {said}");
        }

        internal static (List<(int ItemId, int Quantity)> Items, SoulCapture.Stone? Stone)
            QuestItemsFor(IEnumerable<(QuestRun Run, Quest Quest)> quests)
        {
            var pending = new List<QuestObjective>();
            foreach (var (run, quest) in quests)
            {
                bool reachedCurrent = false;
                foreach (var step in quest.Steps)
                {
                    if (step.Id == run.StepId) reachedCurrent = true;
                    if (!reachedCurrent) continue;
                    pending.AddRange(step.Objectives.Where(o => step.Id != run.StepId || !run.Done.Contains(o.Id)));
                }
                if (!reachedCurrent)
                    throw new InvalidOperationException($"Quest {run.QuestId} has no active step {run.StepId} in the catalogue.");
            }
            var items = pending.Where(o => o.ItemId > 0)
                .GroupBy(o => o.ItemId)
                .Select(group => (ItemId: group.Key, Quantity: group.Sum(o => o.ItemCount)))
                .ToList();
            var souls = pending.Where(o => o.SoulMonster > 0)
                .SelectMany(o => Enumerable.Range(0, o.SoulCount)
                    .Select(_ => new SoulCapture.Soul(o.SoulMonster, 1, 0, false, false)))
                .ToList();
            return (items, souls.Count == 0 ? null : new SoulCapture.Stone(SoulCapture.FullStone, souls));
        }

        private static async Task QuestItemsAsync(GameSession session, string rest)
        {
            if (!string.IsNullOrWhiteSpace(rest))
            {
                await ReplyUsageAsync(session, ".questitems");
                return;
            }

            var log = Quests.Log;
            var book = Quests.Book;
            if (log == null || book == null || !book.Ready)
            {
                await ReplyAsync(session, "questitems.unavailable");
                return;
            }

            var quests = log.Doing().OrderBy(run => run.QuestId)
                .Select(run => (Run: run, Quest: book.Of(run.QuestId)
                    ?? throw new InvalidOperationException($"Active quest {run.QuestId} is missing from the catalogue.")))
                .ToList();
            var (items, stone) = QuestItemsFor(quests);
            if (items.Count == 0 && stone == null)
            {
                await ReplyAsync(session, "questitems.no_objective");
                return;
            }

            foreach (int gid in items.Select(i => i.ItemId).Concat(stone == null ? Array.Empty<int>() : new[] { stone.Item }))
            {
                if (!DatabaseManager.TryGetItemTemplateEffects(gid, out _))
                {
                    await ReplyAsync(session, "item.template_missing", gid);
                    return;
                }
            }

            foreach (var (gid, quantity) in items)
            {
                if (!await Equipment.GiveAsync(session, gid, quantity))
                {
                    await InventoryMessages.WeighAsync(session);
                    await ReplyAsync(session, "questitems.failed", gid);
                    return;
                }
                ActivityJournal.Current.Write("item.granted", session.AccountId, session.CharacterId,
                    new { source = "command", gid, quantity });
            }
            if (stone != null && !await SoulCaptureHandler.GrantAsync(session, stone))
            {
                await InventoryMessages.WeighAsync(session);
                await ReplyAsync(session, "questitems.failed", stone.Item);
                return;
            }
            if (stone != null)
                ActivityJournal.Current.Write("item.granted", session.AccountId, session.CharacterId,
                    new { source = "command", gid = stone.Item, quantity = 1,
                          souls = stone.Souls.Select(s => s.Monster).ToArray() });

            await InventoryMessages.WeighAsync(session);
            await ReplyAsync(session, "questitems.added");
        }

        // ─── .item / .itemset ──────────────────────────────────────────────────

        private static async Task ItemAsync(GameSession session, string rest)
        {
            string[] parts = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

            // A last word of "random" rolls each characteristic in its range, the way a craft
            // does; "max", or nothing, is the top of every one, as it has always been.
            bool random = false;
            if (parts.Length > 1 && TryParseStatMode(parts[^1], out bool asked))
            {
                random = asked;
                parts = parts[..^1];
            }

            if (parts.Length < 1 || parts.Length > 2 ||
                !int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out int gid) ||
                (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.Integer,
                                                   CultureInfo.InvariantCulture, out _)))
            {
                await ReplyUsageAsync(session, ".item");
                return;
            }

            int quantity = 1;
            if (parts.Length == 2)
                int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out quantity);

            if (quantity <= 0)
            {
                await ReplyAsync(session, "item.quantity");
                return;
            }

            if (random && TooManyRolled(gid, quantity))
            {
                await ReplyAsync(session, "item.too_many_rolled", MaxRolledItems);
                return;
            }

            bool given = random
                ? await WorkshopHandler.GiveAsync(session.Stream!, gid, quantity)
                : await Equipment.GiveAsync(session, gid, quantity);
            if (!given)
            {
                await ReplyAsync(session, "item.template_missing", gid);
                return;
            }

            await InventoryMessages.WeighAsync(session);
            ActivityJournal.Current.Write("item.granted",
                session.AccountId,
                session.CharacterId,
                new { source = "command", gid, quantity, random });
            await ReplyAsync(session, "item.added", gid, quantity);
        }

        /// <summary>
        /// The most items that roll one gift hands over, by command or by the control API: each is
        /// a row of its own and a message to the client, and ".item 2469 1000000 random" was a
        /// million of both. What rolls nothing joins one stack and has no such cost.
        /// </summary>
        internal const int MaxRolledItems = 100;

        /// <summary>Whether rolling that many of this item is over <see cref="MaxRolledItems"/>.</summary>
        internal static bool TooManyRolled(int gid, long quantity)
            => quantity > MaxRolledItems
               && Managers.Forgemagic.TemplateOf(gid) is { } template
               && !Managers.Forgemagic.Stacks(template);

        /// <summary>"max" or "random" (and "aleatorio", "aléatoire"): how an item given comes out.</summary>
        internal static bool TryParseStatMode(string word, out bool random)
        {
            random = false;
            switch ((word ?? "").Trim().ToLowerInvariant())
            {
                case "max": return true;
                case "random":
                case "aleatorio":
                case "aléatoire":
                case "aleatoire": random = true; return true;
                default: return false;
            }
        }

        private static async Task ItemSetAsync(GameSession session, string rest)
        {
            if (!int.TryParse(rest.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                              out int setId))
            {
                await ReplyUsageAsync(session, ".itemset");
                return;
            }

            if (!ItemSets.TryGetItems(setId, out var templates))
            {
                await ReplyAsync(session, "itemset.missing", setId);
                return;
            }

            int added = 0;
            var missing = new List<int>();
            foreach (int gid in templates)
            {
                if (await Equipment.GiveAsync(session, gid, 1)) added++;
                else missing.Add(gid);
            }

            await InventoryMessages.WeighAsync(session);
            string warning = missing.Count == 0
                ? ""
                : Text(session, "itemset.templates_missing", string.Join(", ", missing));
            ActivityJournal.Current.Write("itemset.granted",
                session.AccountId,
                session.CharacterId,
                new { source = "command", setId, added, requested = templates.Count, missing });
            await ReplyAsync(session, "itemset.added", setId, added, templates.Count, warning);
        }

        // ─── .receta ───────────────────────────────────────────────────────────

        /// <summary>The most times .receta multiplies a recipe by: a guard on the command, not a rule of the game.</summary>
        internal const int MaxRecipeTimes = 100;

        /// <summary>
        /// ".receta &lt;item&gt; [times]": every ingredient of the item's recipe into the bag, as many
        /// as the recipe asks for, times as many times as given. Each joins the stack of the same
        /// thing the character already has, so the workshop finds it in one piece. Administrators
        /// only, like .item: it makes items out of nothing, and it is left out of the table on
        /// purpose, for the default to close it.
        /// </summary>
        private static async Task RecipeAsync(GameSession session, string rest)
        {
            if (!TryParseRecipe(rest, out int gid, out int times))
            {
                await ReplyUsageAsync(session, ".receta");
                return;
            }
            if (!RecipeManager.TryGetByResult(gid, out var recipe))
            {
                await ReplyAsync(session, "recipe.missing", gid);
                return;
            }

            var ingredients = IngredientsOf(recipe, times);
            var given = new List<(int Item, int Quantity)>();
            var missing = new List<int>();
            foreach (var (item, quantity) in ingredients)
            {
                if (await WorkshopHandler.GiveAsync(session.Stream!, item, quantity)) given.Add((item, quantity));
                else missing.Add(item);
            }

            await InventoryMessages.WeighAsync(session);
            ActivityJournal.Current.Write("recipe.granted",
                session.AccountId,
                session.CharacterId,
                new
                {
                    source = "command", result = gid, times,
                    ingredients = given.Select(g => new { gid = g.Item, quantity = g.Quantity }).ToList(),
                    missing,
                });

            string list = given.Count == 0 ? "-" : string.Join(", ", given.Select(g => $"{g.Quantity} x {g.Item}"));
            string warning = missing.Count == 0 ? "" : Text(session, "itemset.templates_missing", string.Join(", ", missing));
            await ReplyAsync(session, "recipe.added", gid, times, recipe.JobId, recipe.ResultLevel, list, warning);
            Console.WriteLine($"[Commands] Recipe {gid} x{times} for {session.State.CharacterName}: {list}" +
                              (missing.Count == 0 ? "." : $", missing {string.Join(", ", missing)}."));
        }

        /// <summary>".receta 44" or ".receta 44 5": the item, and how many times its recipe, 1 to <see cref="MaxRecipeTimes"/>.</summary>
        internal static bool TryParseRecipe(string rest, out int gid, out int times)
        {
            gid = 0;
            times = 1;
            var parts = (rest ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 1 || parts.Length > 2) return false;
            if (!int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out gid) || gid <= 0) return false;
            if (parts.Length == 2 &&
                !int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out times)) return false;
            return times >= 1 && times <= MaxRecipeTimes;
        }

        /// <summary>
        /// What a recipe asks for, times over: one line per item, in the recipe's order, an item
        /// that appeared twice added up into its first line.
        /// </summary>
        internal static IReadOnlyList<(int Item, int Quantity)> IngredientsOf(RecipeDefinition recipe, int times)
            => recipe.Ingredients
                .GroupBy(i => i.ItemId)
                .Select(g => (g.Key, g.Sum(i => i.Quantity) * times))
                .ToList();

        /// <summary>Start a probe fight with client-controlled allied bots. Administrators only.</summary>
        private static async Task AllyControlProbeAsync(GameSession session, string rest)
        {
            var breeds = new List<int>();
            foreach (string word in rest.Split(new[] { ' ', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (!int.TryParse(word, NumberStyles.Integer, CultureInfo.InvariantCulture, out int breed)
                    || !SpellTable.ClassBreeds.Contains(breed))
                {
                    await ReplyUsageAsync(session, ".allycontrol");
                    return;
                }
                breeds.Add(breed);
            }
            if (breeds.Count == 0 || breeds.Count > 3)
            {
                await ReplyUsageAsync(session, ".allycontrol");
                return;
            }
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "allycontrol.in_fight");
                return;
            }
            if (!ReferenceEquals(SessionRegistry.FindByCharacter(session.CharacterId), session)) return;

            Jondo.Unity.World.Fights.Fighter Bot(int breed)
            {
                var spec = KoliseoBots.Create(breed);
                var bot = KoliseoBots.BuildFighter(spec);
                KoliseoBots.Forget(spec.Id);
                return bot;
            }
            var allies = breeds.Select(Bot).ToList();
            foreach (var ally in allies) FightHandler.AssignAllyController(ally, session.CharacterId);
            var classes = SpellTable.ClassBreeds.ToList();
            var foes = allies.Select(_ => Bot(classes[Random.Shared.Next(classes.Count)])).ToList();

            bool started = await FightHandler.InitiatePvpAsync(new List<GameSession> { session }, new List<GameSession>(),
                                                               session.MapId, blueBots: allies, redBots: foes);
            if (started) await ReplyAsync(session, "allycontrol.started", allies.Count);
            else await ReplyAsync(session, "allycontrol.not_started");
        }

        // ─── .sueno ────────────────────────────────────────────────────────────

        /// <summary>
        /// ".sueno [row]" (".dream", ".reve"): the dream one has going carried forward to a room of
        /// the row given, or to the Fin du rêve with none, the rooms on the way won as if fought.
        /// For testing what lies deep in a dream -- band V's fountain, the end and its waves --
        /// without twenty-five fights first. Administrators only: it skips the game.
        /// </summary>
        private static async Task DreamAsync(GameSession session, string rest)
        {
            if (!TryParseDreamRow(rest, out int? row))
            {
                await ReplyUsageAsync(session, ".sueno");
                return;
            }
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "dream.in_fight");
                return;
            }
            var dream = Dreams.De(session.CharacterId);
            if (dream == null)
            {
                await ReplyAsync(session, "dream.none");
                return;
            }

            var (outcome, room, skipped) = await DreamHandler.SkipToAsync(session, dream, row);
            if (outcome == Dreams.SkipOutcome.Done && room != null)
            {
                ActivityJournal.Current.Write("dream.skipped",
                    session.AccountId,
                    session.CharacterId,
                    new { source = "command", room = room.Id, row = room.Fila, skipped, dreamPoints = dream.DreamPoints });
            }

            await (outcome switch
            {
                Dreams.SkipOutcome.Done when room != null => ReplyAsync(session, "dream.skipped", room.Id, room.Fila, skipped, dream.DreamPoints),
                Dreams.SkipOutcome.Behind => ReplyAsync(session, "dream.behind", dream.SalaActual?.Fila ?? 0),
                Dreams.SkipOutcome.Past => ReplyAsync(session, "dream.past", dream.Salas.Count == 0 ? 0 : dream.Salas.Max(r => r.Fila)),
                _ => ReplyAsync(session, "dream.none"),
            });
        }

        /// <summary>".sueno" alone for the end, or ".sueno 25": a row of rooms, 1 or deeper.</summary>
        internal static bool TryParseDreamRow(string rest, out int? row)
        {
            row = null;
            string text = (rest ?? "").Trim();
            if (text.Length == 0) return true;
            if (!int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out int value) || value < 1) return false;
            row = value;
            return true;
        }

        // ─── .packets ──────────────────────────────────────────────────────────

        /// <summary>
        /// What the client sends us and we do not know how to handle, from the most frequent to the
        /// least.
        ///
        /// It is grouped by SHAPE and not by opcode, which is what makes the list useful: the same
        /// opcode can carry different payloads depending on what the player is doing, and counting them
        /// together hides exactly what has to be seen.
        ///
        /// This deciphers nothing. It says where to look; whatever is looked at is measured against a
        /// capture like everything else, and until then nothing is answered, because a made-up answer
        /// leaves the client with a state the server does not have.
        /// </summary>
        private static async Task PacketsAsync(GameSession session, string rest)
        {
            int cuantas = 10;
            if (rest.Trim().Length > 0 &&
                (!int.TryParse(rest.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture,
                               out cuantas) || cuantas <= 0 || cuantas > 40))
            {
                await ReplyUsageAsync(session, ".packets");
                return;
            }

            var lista = Network.UnknownPackets.Top(cuantas);
            if (lista.Count == 0)
            {
                await ReplyAsync(session, "packets.none");
                return;
            }

            var counts = Network.UnknownPackets.Counts();
            await ReplyAsync(session, "packets.summary", Network.UnknownPackets.ShapeCount,
                                         Network.UnknownPackets.OpcodeCount, counts.Unhandled,
                                         counts.Silenced, counts.Undecodable);
            foreach (var fila in lista)
            {
                string marca = fila.Kind switch
                {
                    Network.UnknownPackets.Kind.Silenced => Text(session, "packets.silenced"),
                    Network.UnknownPackets.Kind.Undecodable => Text(session, "packets.undecodable"),
                    _ => Text(session, "packets.unhandled"),
                };
                await session.SendAsync(InfoMessages.Notice(
                    $"{fila.Opcode} x{fila.Occurrences} ({marca}, f{fila.RootField}, " +
                    $"{fila.PayloadBytes} B) {fila.Signature}"));
            }
        }

        // ─── Loose pieces ───────────────────────────────────────────────────────

        private static string Text(GameSession recipient, string key, params object[] values)
            => CommandTexts.Get(recipient.State.Language, key, values);

        private static Task ReplyAsync(GameSession recipient, string key, params object[] values)
            => recipient.SendAsync(InfoMessages.Notice(Text(recipient, key, values)));

        private static Task ReplyUsageAsync(GameSession recipient, string command)
            => ReplyAsync(recipient, Uso[command]);

        /// <summary>
        /// Inviting somebody to the guild, or sending an application to one.
        ///
        /// Both are the client's own now: a player's menu invites with the jjn and the guild
        /// directory applies with the jlw (GuildHandler.InviteFromClientAsync and
        /// ApplyFromClientAsync). The command calls the same methods.
        /// </summary>
        private static async Task GremioAsync(GameSession session, string rest)
        {
            string entrada = (rest ?? "").Trim();
            string[] crear = entrada.Split(' ', 2, StringSplitOptions.RemoveEmptyEntries);
            if (crear.Length > 0 && (crear[0].Equals("crear", StringComparison.OrdinalIgnoreCase) ||
                                     crear[0].Equals("creer", StringComparison.OrdinalIgnoreCase)))
            {
                if (crear.Length < 2)
                {
                    await ReplyUsageAsync(session, ".gremio");
                    return;
                }

                string name = crear[1].Trim();
                string? fallo = await Handlers.GuildHandler.CreateFromCommandAsync(session, name);
                await ReplyAsync(session, fallo ?? "guild.create.done", name);
                return;
            }

            string[] partes = entrada.Split(' ', 3, StringSplitOptions.RemoveEmptyEntries);
            long who = session.State.CharacterId;

            // Leaving through the chat is the same as leaving through the window: the jho, without the jho.
            if (partes.Length == 1 && partes[0].Equals("salir", StringComparison.OrdinalIgnoreCase))
            {
                var dejado = Managers.GuildStore.GuildOf(who);
                if (dejado == null)
                {
                    await ReplyAsync(session, "guild.invite.noguild");
                    return;
                }

                await Handlers.GuildHandler.LeaveAsync(session, new(who));
                await ReplyAsync(session, "guild.left", dejado.Name);
                return;
            }

            if (partes.Length < 2)
            {
                await ReplyUsageAsync(session, ".gremio");
                return;
            }

            string que = partes[0].ToLowerInvariant();
            string quien = partes[1];

            if (que == "rango" && partes.Length > 2 && int.TryParse(partes[2].Trim(), out int rango))
            {
                string fallo = await Handlers.GuildHandler.SetMemberRankAsync(who, quien, rango);
                if (fallo == null) await ReplyAsync(session, "guild.rank.done", quien, rango.ToString());
                else await ReplyAsync(session, fallo, quien);
                return;
            }

            if (que == "expulsar")
            {
                string fallo = await Handlers.GuildHandler.KickAsync(who, quien);
                await ReplyAsync(session, fallo ?? "guild.kick.done", quien);
                return;
            }

            if (que == "invitar")
            {
                string fallo = await Handlers.GuildHandler.InviteAsync(who, quien);
                await ReplyAsync(session, fallo ?? "guild.invite.sent", quien);
                return;
            }

            if (que == "solicitar")
            {
                string mensaje = partes.Length > 2 ? partes[2] : "";
                string fallo = await Handlers.GuildHandler.ApplyAsync(who, quien, mensaje);
                await ReplyAsync(session, fallo ?? "guild.apply.sent", quien);
                return;
            }

            await ReplyUsageAsync(session, ".gremio");
        }

        /// <summary>The first word in lower case, or null if the line does not start with a dot.</summary>
        private static string? CommandOf(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            string trimmed = text.TrimStart();
            if (!trimmed.StartsWith(".", StringComparison.Ordinal)) return null;

            int space = trimmed.IndexOf(' ');
            string word = space < 0 ? trimmed : trimmed.Substring(0, space);
            return word.ToLowerInvariant();
        }

        /// <summary>What comes after the command, untouched.</summary>
        private static string RestOf(string text)
        {
            string trimmed = text.TrimStart();
            int space = trimmed.IndexOf(' ');
            return space < 0 ? "" : trimmed.Substring(space + 1).Trim();
        }

        /// <summary>
        /// Whether a word starting with a dot LOOKS LIKE a command: a dot and letters, nothing else.
        /// It is there so as not to answer "that command does not exist" to whoever writes "...well"
        /// or ".", which are perfectly ordinary chat lines.
        /// </summary>
        private static bool LooksLikeCommand(string word)
        {
            if (word.Length < 2) return false;
            for (int i = 1; i < word.Length; i++)
            {
                if (!char.IsLetter(word[i])) return false;
            }
            return true;
        }

        /// <summary>
        /// A command's coordinates, as the client sends them, written however: [-1,0], -1 0, -1,0
        /// or (-1;0). Brackets and separators are turned into spaces and what is left has to be two
        /// numbers.
        /// </summary>
        /// <remarks>
        /// And that is not how the player types them. On typing <c>[0,-8]</c> in the chat, the client
        /// turns it into a map link before sending it, and what reaches the server is
        /// <c>.teleport {{map,0,-8,1}}</c> -- measured in the log, three times in a row --. With the old
        /// parser that was four pieces and not two, so the command answered with its usage to whoever
        /// had written it right. Now the link is read: the word «map» and the world after it are
        /// dropped and the two figures are left.
        /// </remarks>
        internal static bool ParseCoordinates(string rest, out int x, out int y)
        {
            x = 0;
            y = 0;
            if (string.IsNullOrWhiteSpace(rest)) return false;

            var cleaned = new System.Text.StringBuilder(rest.Length);
            foreach (char c in rest)
            {
                cleaned.Append(c == '[' || c == ']' || c == '(' || c == ')' || c == '{' || c == '}'
                               || c == ',' || c == ';'
                    ? ' ' : c);
            }

            var parts = new List<string>(cleaned.ToString().Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            if (parts.Count > 0 && parts[0].Equals("map", StringComparison.OrdinalIgnoreCase))
            {
                // {{map,x,y,world}}: the word goes, and the world at the end is not needed.
                parts.RemoveAt(0);
                if (parts.Count == 3) parts.RemoveAt(2);
            }

            if (parts.Count != 2) return false;

            return int.TryParse(parts[0], NumberStyles.Integer, CultureInfo.InvariantCulture, out x)
                && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out y);
        }

        /// <summary>The subarea's name, and if it is not known, its number.</summary>
        private static string SubAreaName(GameSession session, int subAreaId)
        {
            string name = DatabaseManager.GetSubAreaName(subAreaId);
            return string.IsNullOrEmpty(name) ? Text(session, "map.subarea", subAreaId) : name;
        }
    }
}
