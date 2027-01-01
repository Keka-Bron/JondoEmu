using Jondo.Unity.Launcher;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Jondo.Unity.Protocol;
using Game = Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;
using Jondo.Unity.World.Fights;

namespace Jondo.Unity.Server.Handlers
{
    /// <summary>
    /// The staff's commands: the ones the admin menu of the client (menuadmin.xml) and the staff
    /// console (F11) run, and that work in the chat with a dot all the same.
    ///
    /// Two rules shape them. A command about a PLAYER takes the name first (".jail Name", ".mute Name
    /// 30"), which is what the menu's %p fills in. A command that changes a CHARACTER -- the ones
    /// that existed already (.kamas, .level, ...) and the ones here (.energy, .quest, ...) -- acts
    /// on the staff's own character unless the name comes LAST (".kamas 1000 Name"): see
    /// <see cref="SplitTarget"/>. Both reuse what the control API's routes and the other handlers
    /// already do -- the jail, the map's spawns, the gifts, the quest and content calls -- instead of
    /// doing it again.
    ///
    /// The role of each is in CommandHandler's table: a moderator moves and sanctions, a game master
    /// touches characters and the map, an administrator rules the server.
    /// </summary>
    public static partial class CommandHandler
    {
        /// <summary>How long to wait for another session's turn before telling the staff it is busy.</summary>
        private static readonly TimeSpan TurnWait = TimeSpan.FromSeconds(5);

        /// <summary>
        /// The commands that may name another character as their LAST word: the ones that change the
        /// character they run for. The rest take the player first, or none.
        /// </summary>
        private static readonly HashSet<string> Targetable = new(StringComparer.OrdinalIgnoreCase)
        {
            ".kamas", ".level", ".oficio", ".oficios", ".size", ".item", ".itemset", ".receta",
            ".energy", ".heal", ".stats", ".quest", ".gift",
        };

        /// <summary>
        /// Last words that are options and never a player: with these, ".item 39 5 max" is not an item
        /// for a player called Max.
        /// </summary>
        private static readonly HashSet<string> OptionWords = new(StringComparer.OrdinalIgnoreCase)
        {
            "max", "random", "aleatorio", "all", "todos", "tous", "on", "off", "start", "finish", "forget", "objective",
        };

        // ─── Who the command is for ─────────────────────────────────────────────

        /// <summary>
        /// Takes the target off the end of a command's arguments. The last word is the target when it
        /// is a connected player (<paramref name="isPlayer"/>), is not an option word and is not a
        /// number; a leading '@' ("@Name") forces it to be read as a name. Returns the arguments
        /// without it and the name, or the arguments untouched and null.
        /// </summary>
        internal static (string Arguments, string? Target) SplitTarget(string rest, Func<string, bool> isPlayer)
        {
            string trimmed = (rest ?? "").Trim();
            if (trimmed.Length == 0) return ("", null);

            int cut = trimmed.LastIndexOfAny(new[] { ' ', '\t' });
            string last = cut < 0 ? trimmed : trimmed[(cut + 1)..];
            string before = cut < 0 ? "" : trimmed[..cut].TrimEnd();

            bool forced = last.StartsWith("@", StringComparison.Ordinal);
            string name = forced ? last[1..] : last;
            if (name.Length == 0) return (trimmed, null);
            if (!forced && (OptionWords.Contains(name) || long.TryParse(name, NumberStyles.Integer,
                    CultureInfo.InvariantCulture, out _) || name.StartsWith("[", StringComparison.Ordinal)))
                return (trimmed, null);
            return isPlayer(name) ? (before, name) : (trimmed, null);
        }

        private static GameSession? FindOnline(string name)
        {
            var found = SessionRegistry.FindByName(name);
            return found != null && found.IsInWorld && found.HasCharacter && found.Stream != null ? found : null;
        }

        /// <summary>
        /// Runs work as another connected session: on ITS turn, so it does not cross a packet the
        /// client is being answered, and in its context, so that the handlers that read the ambient
        /// state act on it. The staff's own session runs the work directly: its turn is the one the
        /// command is being served on, and waiting for it would wait for itself.
        /// </summary>
        private static async Task<bool> RunAsAsync(GameSession actor, GameSession target, Func<GameSession, Task> work)
        {
            if (ReferenceEquals(target, actor))
            {
                await work(target);
                return true;
            }
            if (!await target.UnoCadaVez.WaitAsync(TurnWait)) return false;
            try
            {
                using (SessionContext.Push(target)) await work(target);
            }
            finally
            {
                target.UnoCadaVez.Release();
            }
            return true;
        }

        /// <summary>
        /// Whether the staff may act on a character: its own, or one whose account has a lower role.
        /// A moderator does not jail, kick, mute or summon an administrator, nor does a game master
        /// change his kamas: whoever is sanctioned could not lift it himself (a prisoner runs no
        /// command at all).
        /// </summary>
        internal static bool MayActOn(int staffRole, long staffAccount, int targetRole, long targetAccount)
            => staffAccount == targetAccount || staffRole > targetRole;

        /// <summary><see cref="MayActOn"/> for the session serving the command, told to the staff when refused.</summary>
        private static async Task<bool> OutranksAsync(GameSession session, GameSession target)
        {
            long mine = session.AccountId;
            if (MayActOn(DatabaseManager.GetAccountRole(mine), mine,
                         DatabaseManager.GetAccountRole(target.AccountId), target.AccountId))
                return true;
            await ReplyAsync(session, "admin.outranked", target.State.CharacterName ?? "");
            return false;
        }

        /// <summary>
        /// A command of the existing set run for another character: refused if he is fighting or
        /// does not rank below the staff, and answered to the staff, since what the command tells
        /// goes to whoever it ran for.
        /// </summary>
        private static async Task RunOnOtherAsync(GameSession staffSession, GameSession target, string command,
                                                  string rest)
        {
            string name = target.State.CharacterName ?? "";
            if (!await OutranksAsync(staffSession, target)) return;
            if (target.State.IsInFight)
            {
                await ReplyAsync(staffSession, "admin.in_fight", name);
                return;
            }
            bool ran = await RunAsAsync(staffSession, target, s => DispatchAsync(command, s, rest));
            if (!ran)
            {
                await ReplyAsync(staffSession, "admin.busy", name);
                return;
            }
            await ReplyAsync(staffSession, "admin.done_on", name, command.TrimStart('.'), rest);
            ActivityJournal.Current.Write("command.on_target", staffSession.AccountId, staffSession.CharacterId,
                new { command, target = target.CharacterId, args = rest });
        }

        // ─── The commands ───────────────────────────────────────────────────────

        private static async Task AdminAsync(string command, GameSession session, string rest)
        {
            switch (command)
            {
                case ".who": await WhoAsync(session); break;
                case ".whoami": await WhoisAsync(session, session); break;
                case ".whois": await WithPlayerAsync(session, command, rest, (s, name) => WhoisAsync(session, s)); break;
                case ".where": await WhereAsync(session, rest); break;
                case ".mapinfo": await MapInfoAsync(session); break;
                case ".dialdebug": await DialogueDebugAsync(session, rest); break;
                case ".version": await ReplyAsync(session, "version.result", Contract.Version, SessionRegistry.InWorld().Count); break;
                case ".goto": await WithPlayerAsync(session, command, rest, (s, name) => GotoAsync(session, s)); break;
                case ".summon": await WithPlayerAsync(session, command, rest, (s, name) => SummonAsync(session, s)); break;
                case ".jail": await WithPlayerAsync(session, command, rest, (s, name) => JailAsync(session, s)); break;
                case ".unjail": await UnjailAsync(session, rest); break;
                case ".jailed": await JailedAsync(session); break;
                case ".kick": await WithPlayerAsync(session, command, rest, (s, name) => KickAsync(session, s)); break;
                case ".mute": await MuteAsync(session, rest); break;
                case ".unmute": await WithPlayerAsync(session, command, rest, (s, name) => UnmuteAsync(session, s)); break;
                case ".warn": await WarnAsync(session, rest); break;
                case ".ban": await BanAsync(session, rest); break;
                case ".unban": await UnbanAsync(session, rest); break;
                case ".bans": await BansAsync(session); break;
                case ".announce": await AnnounceAsync(session, rest); break;
                case ".save": await SaveAsync(session); break;
                case ".reload": await ReloadAsync(session); break;
                case ".shutdown": await ShutdownAsync(session, rest); break;
                case ".quest": await QuestAsync(session, rest); break;
                case ".quests": await QuestsAsync(session); break;
                case ".questinfo": await QuestInfoAsync(session, rest); break;
                case ".energy": await EnergyAsync(session, rest); break;
                case ".heal": await HealAsync(session); break;
                case ".stats": await StatsAsync(session, rest); break;
                case ".spawn": await SpawnAsync(session, rest); break;
                case ".remove": await RemoveAsync(session, rest); break;
                case ".gate": await GateAsync(session, rest); break;
                case ".paddockstats": await PaddockStatsAsync(session, rest); break;
                case ".nexthint": await NextHintAsync(session, rest); break;
                case ".gift": await GiftAsync(session, rest); break;
            }
        }

        /// <summary>
        /// The commands about a player: the name is the first word. Usage when it is missing, and
        /// "not connected" when nobody has it; the rest of the arguments are the command's own.
        /// </summary>
        private static async Task WithPlayerAsync(GameSession session, string command, string rest,
                                                  Func<GameSession, string, Task> act)
        {
            string name = FirstWord(rest, out _);
            if (name.Length == 0)
            {
                await ReplyUsageAsync(session, command);
                return;
            }
            var player = FindOnline(name.TrimStart('@'));
            if (player == null)
            {
                await ReplyAsync(session, "admin.no_player", name);
                return;
            }
            await act(player, name);
        }

        /// <summary>The last word of the arguments, or "" when there are none.</summary>
        internal static string LastWordOf(string rest)
        {
            string trimmed = (rest ?? "").Trim();
            int cut = trimmed.LastIndexOfAny(new[] { ' ', '\t' });
            return cut < 0 ? trimmed : trimmed[(cut + 1)..];
        }

        /// <summary>The first word of the arguments, and what comes after it.</summary>
        internal static string FirstWord(string rest, out string after)
        {
            string trimmed = (rest ?? "").Trim();
            int space = trimmed.IndexOfAny(new[] { ' ', '\t' });
            after = space < 0 ? "" : trimmed[(space + 1)..].Trim();
            return space < 0 ? trimmed : trimmed[..space];
        }

        // ─── Information ────────────────────────────────────────────────────────

        private static string PlaceOf(GameSession session, long mapId, int cell, out int x, out int y)
        {
            var info = MapManager.GetMapInfo(mapId);
            x = info?.PosX ?? 0;
            y = info?.PosY ?? 0;
            return info == null ? Text(session, "map.subarea", 0) : SubAreaName(session, info.SubAreaId);
        }

        private static async Task WhoAsync(GameSession session)
        {
            var online = SessionRegistry.InWorld().Where(s => s.HasCharacter).OrderBy(s => s.State.CharacterName).ToList();
            await ReplyAsync(session, "who.header", online.Count);
            foreach (var s in online.Take(40))
            {
                PlaceOf(session, s.State.MapId, s.State.CellId, out int x, out int y);
                await ReplyAsync(session, "who.line", s.State.CharacterName, s.State.CharacterLevel, x, y, s.State.MapId);
            }
        }

        private static async Task WhoisAsync(GameSession session, GameSession who)
        {
            var s = who.State;
            string where = PlaceOf(session, s.MapId, s.CellId, out int x, out int y);
            string flags = (Jail.IsJailed(s.CharacterId) ? Text(session, "whois.jailed") : "")
                         + (Sanctions.IsMuted(s.CharacterId) ? Text(session, "whois.muted") : "")
                         + (s.IsInFight ? Text(session, "whois.fighting") : "");
            int role = DatabaseManager.GetAccountRole(who.AccountId);
            string roleKey = role switch
            {
                Roles.Jugador => "role.player",
                Roles.Moderador => "role.moderator",
                Roles.GameMasterPadawan => "role.padawan",
                Roles.GameMaster => "role.gamemaster",
                Roles.Administrador => "role.administrator",
                _ => "role.unknown",
            };
            await ReplyAsync(session, "whois.result", s.CharacterName, s.CharacterId, s.CharacterLevel, who.AccountId,
                                        Text(session, roleKey, role), s.MapId, x, y,
                                        s.CellId, s.Kamas, s.Language, flags, where);
        }

        private static async Task WhereAsync(GameSession session, string rest)
        {
            var who = session;
            if (rest.Trim().Length > 0)
            {
                who = FindOnline(rest.Trim().TrimStart('@'))!;
                if (who == null)
                {
                    await ReplyAsync(session, "admin.no_player", rest.Trim());
                    return;
                }
            }
            var s = who.State;
            string where = PlaceOf(session, s.MapId, s.CellId, out int x, out int y);
            await ReplyAsync(session, "where.result", s.CharacterName, s.MapId, x, y, where, s.CellId);
        }

        private static async Task MapInfoAsync(GameSession session)
        {
            long mapId = session.MapId;
            string where = PlaceOf(session, mapId, session.State.CellId, out int x, out int y);
            var (npcs, groups) = MapAdmin.On(mapId);
            await ReplyAsync(session, "mapinfo.result", mapId, x, y, where, session.State.CellId, npcs.Count, groups.Count,
                                        SessionRegistry.OnMap(mapId).Count);
            // What ".remove" takes: the ids of what stands here.
            foreach (var npc in npcs.Take(15))
                await ReplyAsync(session, "mapinfo.npc", npc.ContextualId, npc.NpcId, npc.Cell);
            foreach (var group in groups.Take(15))
                await ReplyAsync(session, "mapinfo.group", group.MobId, group.Cell,
                    string.Join(", ", group.Members.Select(m => $"{m.MonsterId}:{m.Grade}")));
        }

        internal static async Task NextHintAsync(GameSession session, string rest)
        {
            if (!string.IsNullOrWhiteSpace(rest))
            {
                await ReplyUsageAsync(session, ".nexthint");
                return;
            }

            var hunts = TreasureHunts.All(session.CharacterId).OrderBy(hunt => hunt.Type).ToArray();
            if (hunts.Length == 0)
            {
                await ReplyAsync(session, "nexthint.none");
                return;
            }

            foreach (var hunt in hunts)
            {
                string kind = hunt.Type switch
                {
                    TreasureHunts.Classic => Text(session, "nexthint.classic"),
                    TreasureHunts.Portal => Text(session, "nexthint.portal"),
                    TreasureHunts.Legendary => Text(session, "nexthint.legendary"),
                    _ => hunt.Type.ToString(CultureInfo.InvariantCulture),
                };
                int index = hunt.Flags.FindIndex(flag => flag.State == TreasureHunts.FlagWrong);
                if (index < 0) index = hunt.Flags.Count;
                if (index >= hunt.Steps.Count)
                {
                    await ReplyAsync(session, "nexthint.complete", kind);
                    continue;
                }

                long mapId = hunt.Steps[index].Target;
                var map = MapManager.GetMapInfo(mapId);
                if (map == null)
                    await ReplyAsync(session, "nexthint.map_missing", kind, index + 1, mapId);
                else
                    await ReplyAsync(session, "nexthint.result", kind, index + 1, map.PosX, map.PosY, mapId);
            }
        }

        internal static async Task DialogueDebugAsync(GameSession session, string rest)
        {
            var args = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length != 2
                || !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out int npcId) || npcId <= 0
                || !long.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out long message) || message <= 0)
            {
                await ReplyUsageAsync(session, ".dialdebug");
                return;
            }

            long map = session.State.MapId;
            var spawns = Npcs.Of(map).Where(n => n.NpcId == npcId).ToArray();
            if (spawns.Length == 0)
            {
                await ReplyAsync(session, "dialdebug.no_npc", npcId, map);
                return;
            }
            var tree = NpcDialogues.For(npcId, map);
            if (tree == null)
            {
                await ReplyAsync(session, "dialdebug.no_tree", npcId, map);
                return;
            }
            var line = tree.Line(message);
            if (line == null)
            {
                await ReplyAsync(session, "dialdebug.no_line", npcId, message);
                return;
            }

            await ReplyAsync(session, "dialdebug.header", npcId, map, message);
            if (!Npcs.OnMap(map).Any(n => n.NpcId == npcId))
                await ReplyAsync(session, "dialdebug.hidden", string.Join(" / ", spawns.Select(n => n.Criterion).Distinct()));
            if (line.Choices.Count == 0)
                await ReplyAsync(session, "dialdebug.empty");
            foreach (var group in line.Choices.GroupBy(c => c.Reply))
            {
                var variants = group.Select(c => (Choice: c, Blocker: NpcHandler.DialogueDebugBlocker(c, npcId))).ToArray();
                bool eligible = variants.Any(v => v.Blocker == null);
                bool random = session.State.Quests != null && variants.Any(v => v.Choice.RandomGroup != 0);
                await ReplyAsync(session, eligible ? (random ? "dialdebug.random" : "dialdebug.available") : "dialdebug.blocked", group.Key);
                foreach (var variant in variants.Where(v => v.Blocker != null))
                    await ReplyAsync(session, "dialdebug.reason", variant.Blocker!);
            }
        }

        /// <summary>".gate open": opens the plate gate of the map under the staff's feet, if it has one.</summary>
        private static async Task GateAsync(GameSession session, string rest)
        {
            string action = FirstWord(rest, out _).ToLowerInvariant();
            if (action != "open")
            {
                await ReplyUsageAsync(session, ".gate");
                return;
            }

            long mapId = session.MapId;
            if (PlateGates.On(mapId) == null)
            {
                await ReplyAsync(session, "gate.none");
                return;
            }

            if (!await PlateGates.ForceOpenAsync(mapId, session.State.CharacterName))
            {
                await ReplyAsync(session, "gate.already_open");
                return;
            }

            await ReplyAsync(session, "gate.opened");
        }

        internal static async Task PaddockStatsAsync(GameSession session, string rest)
        {
            var args = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (args.Length != 2
                || !int.TryParse(args[0], NumberStyles.None, CultureInfo.InvariantCulture, out int paddock)
                || !int.TryParse(args[1], NumberStyles.None, CultureInfo.InvariantCulture, out int value)
                || value < 0 || value > 20000)
            {
                await ReplyUsageAsync(session, ".paddockstats");
                return;
            }
            if (Breeding.PaddockOf(paddock) == null)
            {
                await ReplyAsync(session, "paddockstats.unknown", paddock);
                return;
            }

            int count = Stable.SetRideGauges(session.CharacterId, paddock, value);
            if (count == 0)
            {
                await ReplyAsync(session, "paddockstats.empty", paddock);
                return;
            }
            await BreedingHandler.RefreshWatchedPaddockAsync(session, paddock);
            await ReplyAsync(session, "paddockstats.result", count, paddock, value);
        }

        // ─── Moving ─────────────────────────────────────────────────────────────

        private static async Task GotoAsync(GameSession session, GameSession player)
        {
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "teleport.in_fight");
                return;
            }
            var s = player.State;
            int landed = await TeleportHandler.ToMapAsync(session, s.MapId, s.CellId);
            if (landed < 0)
            {
                await ReplyAsync(session, "teleport.load_failed", s.MapId, 0, 0);
                return;
            }
            PlaceOf(session, s.MapId, landed, out int x, out int y);
            await ReplyAsync(session, "goto.result", s.CharacterName, s.MapId, x, y, landed);
        }

        private static async Task SummonAsync(GameSession session, GameSession player)
        {
            string name = player.State.CharacterName ?? "";
            long map = session.MapId;
            int cell = session.State.CellId;
            string staff = session.State.CharacterName ?? "";
            if (ReferenceEquals(player, session))
            {
                await ReplyAsync(session, "admin.self");
                return;
            }
            if (!await OutranksAsync(session, player)) return;
            if (player.State.IsInFight || session.State.IsInFight)
            {
                await ReplyAsync(session, "admin.in_fight", player.State.IsInFight ? name : staff);
                return;
            }

            int landed = -1;
            bool ran = await RunAsAsync(session, player, async s =>
            {
                landed = await TeleportHandler.ToMapAsync(s, map, cell);
                if (landed >= 0)
                    await ReplyAsync(s, "summon.notice", staff);
            });
            if (!ran || landed < 0) await ReplyAsync(session, ran ? "admin.refused" : "admin.busy", name);
            else await ReplyAsync(session, "summon.result", name, map, landed);
        }

        // ─── Sanctions ──────────────────────────────────────────────────────────

        private static string JailReason(Jail.Refusal refusal) => refusal switch
        {
            Jail.Refusal.NotConnected => "admin.no_player",
            Jail.Refusal.InFight => "admin.in_fight",
            Jail.Refusal.Busy => "admin.busy",
            Jail.Refusal.AlreadyIn => "jail.already",
            Jail.Refusal.NotIn => "jail.not_in",
            Jail.Refusal.Self => "admin.self",
            _ => "jail.no_prison",
        };

        private static async Task JailAsync(GameSession session, GameSession player)
        {
            string name = player.State.CharacterName ?? "";
            if (ReferenceEquals(player, session))
            {
                await ReplyAsync(session, "admin.self");
                return;
            }
            if (!await OutranksAsync(session, player)) return;
            // No warden: the call would take the staff session's turn to walk him to the corridor,
            // and that turn is the one this command is running on.
            var (refusal, sentence) = await Jail.LockUpAsync(player, null);
            if (refusal != Jail.Refusal.None)
            {
                await ReplyAsync(session, JailReason(refusal), name);
                return;
            }
            await ReplyAsync(session, "jail.done", name, (int)Jail.Sentence.TotalMinutes);
            ActivityJournal.Current.Write("admin.jailed", session.AccountId, session.CharacterId,
                new { prisoner = sentence!.CharacterId, name = sentence.Name, until = sentence.UntilUtc, via = "command" });
        }

        private static async Task UnjailAsync(GameSession session, string rest)
        {
            string name = FirstWord(rest, out _).TrimStart('@');
            if (name.Length == 0)
            {
                await ReplyUsageAsync(session, ".unjail");
                return;
            }
            // A prisoner may be offline: he is found among the sentences, not among the sessions.
            var prisoner = Jail.Prisoners.FirstOrDefault(p => string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));
            if (prisoner == null)
            {
                await ReplyAsync(session, "jail.not_in", name);
                return;
            }
            var refusal = await Jail.ReleaseAsync(prisoner.CharacterId, "released by a command");
            await ReplyAsync(session, refusal == Jail.Refusal.None ? "unjail.done" : JailReason(refusal), prisoner.Name);
            if (refusal == Jail.Refusal.None)
                ActivityJournal.Current.Write("admin.released", session.AccountId, session.CharacterId,
                    new { prisoner = prisoner.CharacterId, name = prisoner.Name, via = "command" });
        }

        private static async Task JailedAsync(GameSession session)
        {
            var prisoners = Jail.Prisoners;
            if (prisoners.Count == 0)
            {
                await ReplyAsync(session, "jailed.none");
                return;
            }
            foreach (var p in prisoners)
                await ReplyAsync(session, "jailed.line", p.Name,
                    Math.Max(1, (int)Math.Ceiling((p.UntilUtc - DateTime.UtcNow).TotalMinutes)));
        }

        private static async Task KickAsync(GameSession session, GameSession player)
        {
            string name = player.State.CharacterName ?? "";
            if (ReferenceEquals(player, session))
            {
                await ReplyAsync(session, "admin.self");
                return;
            }
            if (!await OutranksAsync(session, player)) return;
            // The socket is closed as the second connection of an account closes the first one: the
            // session's own way out saves the character.
            try { player.Stream?.Dispose(); } catch { }
            await ReplyAsync(session, "kick.done", name);
            ActivityJournal.Current.Write("admin.kicked", session.AccountId, session.CharacterId,
                new { target = player.CharacterId, name });
        }

        private static async Task MuteAsync(GameSession session, string rest)
        {
            string name = FirstWord(rest, out string after);
            if (name.Length == 0)
            {
                await ReplyUsageAsync(session, ".mute");
                return;
            }
            var player = FindOnline(name.TrimStart('@'));
            if (player == null)
            {
                await ReplyAsync(session, "admin.no_player", name);
                return;
            }
            // Ten minutes when no time is given, and never more than three weeks.
            var time = TimeSpan.FromMinutes(10);
            string timeWord = FirstWord(after, out _);
            if (timeWord.Length > 0 && (!Sanctions.TryParseDuration(timeWord, out time) || time <= TimeSpan.Zero))
            {
                await ReplyUsageAsync(session, ".mute");
                return;
            }
            if (time.TotalMinutes > Sanctions.MaxMuteMinutes) time = TimeSpan.FromMinutes(Sanctions.MaxMuteMinutes);
            if (ReferenceEquals(player, session))
            {
                await ReplyAsync(session, "admin.self");
                return;
            }
            if (!await OutranksAsync(session, player)) return;

            Sanctions.Mute(player.CharacterId, time);
            int minutes = (int)Math.Ceiling(time.TotalMinutes);
            await ReplyAsync(player, "mute.notice", minutes);
            await ReplyAsync(session, "mute.done", player.State.CharacterName, minutes);
            ActivityJournal.Current.Write("admin.muted", session.AccountId, session.CharacterId,
                new { target = player.CharacterId, minutes });
        }

        private static async Task UnmuteAsync(GameSession session, GameSession player)
        {
            string name = player.State.CharacterName ?? "";
            if (!Sanctions.Unmute(player.CharacterId))
            {
                await ReplyAsync(session, "unmute.none", name);
                return;
            }
            await ReplyAsync(player, "unmute.notice");
            await ReplyAsync(session, "unmute.done", name);
        }

        private static async Task WarnAsync(GameSession session, string rest)
        {
            string name = FirstWord(rest, out string text);
            if (name.Length == 0 || text.Length == 0)
            {
                await ReplyUsageAsync(session, ".warn");
                return;
            }
            var player = FindOnline(name.TrimStart('@'));
            if (player == null)
            {
                await ReplyAsync(session, "admin.no_player", name);
                return;
            }
            await ReplyAsync(player, "warn.notice", text);
            await ReplyAsync(session, "warn.sent", player.State.CharacterName);
            ActivityJournal.Current.Write("admin.warned", session.AccountId, session.CharacterId,
                new { target = player.CharacterId, text });
        }

        /// <summary>
        /// ".ban Name [duration]": the ACCOUNT of a connected character is refused at the game's door
        /// and thrown out now. No duration is for good; "30m", "12h", "7d" or a number of minutes
        /// make it a ban that ends. An administrator's.
        /// </summary>
        private static async Task BanAsync(GameSession session, string rest)
        {
            string name = FirstWord(rest, out string after);
            if (name.Length == 0)
            {
                await ReplyUsageAsync(session, ".ban");
                return;
            }
            var player = FindOnline(name.TrimStart('@'));
            if (player == null)
            {
                await ReplyAsync(session, "admin.no_player", name);
                return;
            }
            TimeSpan? time = null;
            string timeWord = FirstWord(after, out _);
            if (timeWord.Length > 0)
            {
                if (!Sanctions.TryParseDuration(timeWord, out var parsed))
                {
                    await ReplyUsageAsync(session, ".ban");
                    return;
                }
                if (parsed > TimeSpan.Zero) time = parsed;
            }
            // Neither oneself nor another administrator: the ban is an administrator's, but nobody
            // is locked out of the server by a slip of the menu's click.
            if (player.AccountId == session.AccountId
                || Roles.AlMenos(DatabaseManager.GetAccountRole(player.AccountId), Roles.Administrador))
            {
                await ReplyAsync(session, "ban.protected", player.State.CharacterName);
                return;
            }

            string who = player.State.CharacterName ?? "";
            var ban = Sanctions.Add(player.AccountId, who, time, session.AccountId);
            try { player.Stream?.Dispose(); } catch { }
            string until = ban.UntilUtc == null ? Text(session, "ban.forever")
                : Text(session, "ban.minutes", (int)Math.Ceiling((ban.UntilUtc.Value - DateTime.UtcNow).TotalMinutes));
            await ReplyAsync(session, "ban.done", who, player.AccountId, until);
            ActivityJournal.Current.Write("admin.banned", session.AccountId, session.CharacterId,
                new { account = player.AccountId, name = who, until = ban.UntilUtc });
        }

        private static async Task UnbanAsync(GameSession session, string rest)
        {
            string name = FirstWord(rest, out _).TrimStart('@');
            if (name.Length == 0)
            {
                await ReplyUsageAsync(session, ".unban");
                return;
            }
            bool lifted = Sanctions.Lift(name);
            await ReplyAsync(session, lifted ? "unban.done" : "unban.none", name);
            if (lifted)
                ActivityJournal.Current.Write("admin.unbanned", session.AccountId, session.CharacterId,
                    new { name });
        }

        private static async Task BansAsync(GameSession session)
        {
            var bans = Sanctions.Bans();
            if (bans.Count == 0)
            {
                await ReplyAsync(session, "bans.none");
                return;
            }
            foreach (var ban in bans)
                await ReplyAsync(session, "bans.line", ban.Name, ban.AccountId, ban.UntilUtc == null ? Text(session, "ban.forever")
                    : Text(session, "ban.minutes", (int)Math.Ceiling((ban.UntilUtc.Value - DateTime.UtcNow).TotalMinutes)));
        }

        // ─── The server ─────────────────────────────────────────────────────────

        private static async Task AnnounceAsync(GameSession session, string rest)
        {
            string text = (rest ?? "").Trim();
            if (text.Length == 0)
            {
                await ReplyUsageAsync(session, ".announce");
                return;
            }
            int told = await AnnounceToAllAsync("announce.line", text);
            await ReplyAsync(session, "announce.sent", told);
            ActivityJournal.Current.Write("admin.announced", session.AccountId, session.CharacterId,
                new { text, told });
        }

        /// <summary>A line to everybody in the world, in each one's own language.</summary>
        internal static async Task<int> AnnounceToAllAsync(string key, params object[] values)
        {
            int told = 0;
            foreach (var s in SessionRegistry.InWorld())
            {
                try
                {
                    await ReplyAsync(s, key, values);
                    told++;
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[Commands] An announcement did not reach {s.State.CharacterName}: {ex.Message}");
                }
            }
            return told + await Dofus2.Dofus2StaffDesk.AnnounceAsync(key, values);
        }

        /// <summary>Every connected character written to the database now, each on its own turn.</summary>
        private static async Task SaveAsync(GameSession session)
        {
            int saved = 0;
            foreach (var s in SessionRegistry.InWorld().Where(s => s.HasCharacter).ToList())
            {
                if (await RunAsAsync(session, s, target => { DatabaseManager.SaveCharacter(target.State); return Task.CompletedTask; })) saved++;
            }
            await ReplyAsync(session, "save.done", saved);
            Console.WriteLine($"[Commands] Saved {saved} character(s).");
        }

        private static async Task ReloadAsync(GameSession session)
        {
            long ms = ContentReload.Run();
            await ReplyAsync(session, "reload.done", ms);
        }

        private static CancellationTokenSource? _shutdownCountdown;

        /// <summary>
        /// ".shutdown [minutes]": the server stops now, or after a countdown the players are warned of
        /// at the start and at the last minute; ".shutdown cancel" takes it back. An administrator's.
        /// </summary>
        private static async Task ShutdownAsync(GameSession session, string rest)
        {
            string word = rest.Trim();
            if (word.Equals("cancel", StringComparison.OrdinalIgnoreCase))
            {
                await ReplyAsync(session, CancelShutdown() ? "shutdown.cancelled" : "shutdown.none");
                return;
            }
            int minutes = 0;
            if (word.Length > 0 && (!int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out minutes)
                                    || minutes > 24 * 60))
            {
                await ReplyUsageAsync(session, ".shutdown");
                return;
            }

            string who = session.State.CharacterName ?? "";
            ActivityJournal.Current.Write("admin.server.shutdown", session.AccountId, session.CharacterId,
                new { minutes, via = "command" });
            await ReplyAsync(session, minutes == 0 ? "shutdown.now" : "shutdown.scheduled", minutes);
            await ScheduleShutdownAsync(minutes, who);
        }

        /// <summary>Takes back the countdown under way; false when there is none.</summary>
        internal static bool CancelShutdown()
        {
            var pending = Interlocked.Exchange(ref _shutdownCountdown, null);
            pending?.Cancel();
            return pending != null;
        }

        /// <summary>Stops the server now, or after the countdown everybody in the world hears.</summary>
        internal static async Task ScheduleShutdownAsync(int minutes, string who)
        {
            Console.WriteLine($"[Commands] {who} asks for the server to stop in {minutes} minute(s).");
            if (minutes == 0)
            {
                _ = Task.Run(async () =>
                {
                    await Task.Delay(500);
                    Program.RequestShutdown($"the staff's command ({who})");
                });
                return;
            }

            var countdown = new CancellationTokenSource();
            Interlocked.Exchange(ref _shutdownCountdown, countdown)?.Cancel();
            await AnnounceToAllAsync("shutdown.announce", minutes);
            _ = Task.Run(async () =>
            {
                try
                {
                    if (minutes > 1)
                    {
                        await Task.Delay(TimeSpan.FromMinutes(minutes - 1), countdown.Token);
                        await AnnounceToAllAsync("shutdown.announce", 1);
                    }
                    await Task.Delay(TimeSpan.FromMinutes(1), countdown.Token);
                    if (!ReferenceEquals(Interlocked.CompareExchange(ref _shutdownCountdown, null, countdown), countdown)) return;
                    Program.RequestShutdown($"the staff's countdown ({who})");
                }
                catch (OperationCanceledException) { }
            });
        }

        // ─── The character ──────────────────────────────────────────────────────

        /// <summary>What every command that changes the sheet sends after: the stored character, the sheet, the kamas, the pods.</summary>
        public static async Task RefreshSheetAsync(GameSession session)
        {
            DatabaseManager.SaveCharacter(session.State);
            await CharacteristicsMessages.Live.SendAsync(session);
            await session.SendAsync(new Game.KamasUpdateEvent(session.State.Kamas));
            await InventoryMessages.WeighAsync(session);
        }

        /// <summary>Quest operations, including positioning at a pending objective.</summary>
        internal static bool TryParseQuest(string rest, out string op, out int quest, out bool force, out int objective)
        {
            op = "";
            quest = 0;
            force = false;
            objective = 0;
            var parts = (rest ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2 || parts.Length > 3) return false;
            op = parts[0].ToLowerInvariant();
            if (op == "objective")
                return parts.Length == 3
                    && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out quest) && quest > 0
                    && int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out objective) && objective > 0;
            if (parts.Length == 3)
            {
                if (!parts[2].Equals("--force", StringComparison.OrdinalIgnoreCase) || op == "forget") return false;
                force = true;
            }
            return (op is "start" or "finish" or "forget")
                   && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out quest) && quest > 0;
        }

        private static async Task QuestAsync(GameSession session, string rest)
        {
            if (!TryParseQuest(rest, out string op, out int quest, out bool force, out int objective))
            {
                await ReplyUsageAsync(session, ".quest");
                return;
            }
            if (Quests.Book?.Of(quest) == null || session.State.Quests == null)
            {
                await ReplyAsync(session, "quest.unknown", quest);
                return;
            }
            if (op == "objective" && !Quests.Book.Of(quest)!.Steps.Any(s => s.Objectives.Any(o => o.Id == objective)))
            {
                await ReplyAsync(session, "quest.objective_unknown", quest, objective);
                return;
            }
            bool succeeded = true;
            switch (op)
            {
                case "start": succeeded = await Quests.StartAsync(session, quest, force); break;
                case "finish": succeeded = await QuestAdmin.FinishAsync(session.Stream!, quest, force); break;
                case "forget": await QuestAdmin.ForgetAsync(session.Stream!, quest); break;
                case "objective": succeeded = await QuestAdmin.SetObjectiveAsync(session, quest, objective); break;
            }
            if (succeeded && op == "objective")
                await ReplyAsync(session, "quest.objective_result", quest, objective);
            else
                await ReplyAsync(session, succeeded ? "quest.result" : "quest.failed", quest, op);
            ActivityJournal.Current.Write("admin.quest", session.AccountId, session.CharacterId,
                new { quest, op, force, objective, succeeded });
        }

        private static async Task QuestsAsync(GameSession session)
        {
            var log = session.State.Quests;
            if (log == null)
            {
                await ReplyAsync(session, "quest.unknown", 0);
                return;
            }
            var doing = log.Runs.Values.Where(r => !r.Finished).Select(r => r.QuestId).OrderBy(q => q).ToList();
            int finished = log.Runs.Values.Count(r => r.Finished);
            await ReplyAsync(session, "quests.result", doing.Count, string.Join(", ", doing), finished);
        }

        internal static async Task QuestInfoAsync(GameSession session, string rest)
        {
            if (!int.TryParse(rest.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int questId) || questId <= 0)
            {
                await ReplyUsageAsync(session, ".questinfo");
                return;
            }
            var book = Quests.Book;
            if (book == null || !book.Ready || session.State.Quests is not { } log)
            {
                await ReplyAsync(session, "questinfo.unavailable");
                return;
            }
            var quest = book.Of(questId);
            if (quest == null)
            {
                await ReplyAsync(session, "quest.unknown", questId);
                return;
            }
            var run = log.Run(questId);
            if (run == null || run.Finished)
            {
                await ReplyAsync(session, run == null ? "questinfo.not_started" : "questinfo.finished", questId);
                return;
            }
            var step = quest.Steps.FirstOrDefault(s => s.Id == run.StepId);
            if (step == null)
            {
                await ReplyAsync(session, "questinfo.step_missing", questId, run.StepId);
                return;
            }

            var applicable = step.Objectives.Where(o => Quests.AppliesTo(log, o.Id)).Select(o => o.Id).ToArray();
            var shown = Quests.Shown(step, run, applicable, log.ObjectiveDone).ToHashSet();
            await ReplyAsync(session, "questinfo.header", questId, run.StepId);
            if (step.Objectives.Count == 0) await ReplyAsync(session, "questinfo.empty");
            foreach (var objective in step.Objectives)
            {
                string state = !applicable.Contains(objective.Id) ? "questinfo.not_applicable"
                    : run.Done.Contains(objective.Id) ? "questinfo.done"
                    : shown.Contains(objective.Id) ? "questinfo.pending"
                    : "questinfo.not_shown";
                await ReplyAsync(session, "questinfo.objective", objective.Id, objective.TypeId, Text(session, state));
            }
        }

        /// <summary>
        /// The character's sheet is not touched in a fight, the staff's own neither: the fight keeps
        /// its own life and characteristics, as <see cref="RunOnOtherAsync"/> already says for others.
        /// </summary>
        private static async Task<bool> NotInAFightAsync(GameSession session)
        {
            if (!session.State.IsInFight) return true;
            await ReplyAsync(session, "admin.in_fight", session.State.CharacterName ?? "");
            return false;
        }

        private static async Task EnergyAsync(GameSession session, string rest)
        {
            if (!await NotInAFightAsync(session)) return;
            int wanted = DefeatPenalty.MaxEnergy;
            if (rest.Trim().Length > 0 && !int.TryParse(rest.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out wanted))
            {
                await ReplyUsageAsync(session, ".energy");
                return;
            }
            Energy.Set(session.CharacterId, wanted);
            await CharacteristicsMessages.Live.SendAsync(session);
            await ReplyAsync(session, "energy.result", session.State.CharacterName, Energy.Of(session.CharacterId),
                                        DefeatPenalty.MaxEnergy);
        }

        private static async Task HealAsync(GameSession session)
        {
            if (!await NotInAFightAsync(session)) return;
            long id = session.CharacterId;
            RestingLife.Set(id, 0, DateTime.UtcNow);
            await CharacteristicsMessages.Live.SendAsync(session);
            await ReplyAsync(session, "heal.result", session.State.CharacterName);
        }

        /// <summary>The base characteristics ".stats" sets, by the names the staff types.</summary>
        internal static bool TryParseStat(string word, out string stat)
        {
            stat = (word ?? "").Trim().ToLowerInvariant() switch
            {
                "vit" or "vita" or "vitalidad" or "vitality" or "vitalite" => "vitality",
                "sag" or "sab" or "sabiduria" or "wisdom" or "sagesse" => "wisdom",
                "for" or "fuerza" or "strength" or "force" => "strength",
                "int" or "inteligencia" or "intelligence" => "intelligence",
                "cha" or "suerte" or "chance" => "chance",
                "agi" or "agilidad" or "agility" or "agilite" => "agility",
                "retpa" or "rpa" => ApReduction,
                "retpm" or "rpm" => MpReduction,
                _ => "",
            };
            return stat.Length > 0;
        }

        /// <summary>The two ".stats" sets that are no base characteristic: the staff's own AP and MP reduction.</summary>
        internal const string ApReduction = "apreduction", MpReduction = "mpreduction";

        private static async Task StatsAsync(GameSession session, string rest)
        {
            var parts = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length != 2 || !TryParseStat(parts[0], out string stat)
                || !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out int value))
            {
                await ReplyUsageAsync(session, ".stats");
                return;
            }
            // The control API's own ceiling: a vitality at int.MaxValue overflows the maximum life.
            value = Math.Clamp(value, 0, 10_000_000);
            var s = session.State;

            // AP and MP reduction, in a fight too: what a removal is rolled against, to try a spell
            // that steals AP on a boss that dodges. Added to the fighter at once, by the difference.
            if (stat is ApReduction or MpReduction)
            {
                bool ap = stat == ApReduction;
                int before = ap ? s.StaffApReduction : s.StaffMpReduction;
                if (ap) s.StaffApReduction = value; else s.StaffMpReduction = value;
                if (s.IsInFight && FightHandler.FightOf(s.CharacterId)?.Buscar(s.CharacterId) is { } fighter)
                {
                    int characteristic = ap ? EffectEngine.RetiraPA : EffectEngine.RetiraPM;
                    fighter.Otras[characteristic] = fighter.Otra(characteristic) + value - before;
                }
                await CharacteristicsMessages.Live.SendAsync(session);
                await ReplyAsync(session, "stats.result", s.CharacterName, Text(session, "stat." + stat), value);
                return;
            }

            if (!await NotInAFightAsync(session)) return;
            switch (stat)
            {
                case "vitality": s.StatVitality = value; break;
                case "wisdom": s.StatWisdom = value; break;
                case "strength": s.StatStrength = value; break;
                case "intelligence": s.StatIntelligence = value; break;
                case "chance": s.StatChance = value; break;
                case "agility": s.StatAgility = value; break;
            }
            await RefreshSheetAsync(session);
            await ReplyAsync(session, "stats.result", s.CharacterName, Text(session, "stat." + stat), value);
        }

        /// <summary>
        /// A group of monsters as typed: "31", "31:2" (monster:grade), up to eight, the grade from 1 to
        /// 6 and one when it is not given.
        /// </summary>
        internal static bool TryParseMonsters(string rest, out List<(int Monster, int Grade)> members)
        {
            members = new List<(int, int)>();
            foreach (string word in (rest ?? "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries))
            {
                var pair = word.Split(':');
                if (pair.Length > 2 || !int.TryParse(pair[0], NumberStyles.None, CultureInfo.InvariantCulture, out int monster)
                    || monster <= 0) return false;
                int grade = 1;
                if (pair.Length == 2 && (!int.TryParse(pair[1], NumberStyles.None, CultureInfo.InvariantCulture, out grade)
                                         || grade < 1 || grade > 6)) return false;
                members.Add((monster, grade));
            }
            return members.Count is >= 1 and <= MapAdmin.MaxMembers;
        }

        private static async Task SpawnAsync(GameSession session, string rest)
        {
            string kind = FirstWord(rest, out string after).ToLowerInvariant();
            long mapId = session.MapId;
            int cell = session.State.CellId;
            if (session.State.IsInFight)
            {
                await ReplyAsync(session, "admin.in_fight", session.State.CharacterName);
                return;
            }

            if (kind == "npc" && int.TryParse(after.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out int npcId) && npcId > 0)
            {
                var spawn = MapAdmin.SpawnNpc(mapId, npcId, cell, session.State.Orientation);
                if (spawn == null)
                {
                    await ReplyAsync(session, "spawn.refused", npcId);
                    return;
                }
                ActivityJournal.Current.Write("admin.npc.spawned", session.AccountId, session.CharacterId,
                    new { map = mapId, cell, npc = npcId });
                await MapAdmin.RefreshAsync(mapId);
                await ReplyAsync(session, "spawn.npc", npcId, cell);
                return;
            }
            if ((kind == "monster" || kind == "monsters") && TryParseMonsters(after, out var members))
            {
                var group = MapAdmin.SpawnMonsters(mapId, cell, members);
                if (group == null)
                {
                    await ReplyAsync(session, "spawn.refused", after);
                    return;
                }
                ActivityJournal.Current.Write("admin.monsters.spawned", session.AccountId, session.CharacterId,
                    new { map = mapId, cell, group = group.MobId, members = members.Select(m => new { m.Monster, m.Grade }) });
                await MapAdmin.RefreshAsync(mapId);
                await ReplyAsync(session, "spawn.group", group.MobId, members.Count, cell);
                return;
            }
            await ReplyUsageAsync(session, ".spawn");
        }

        private static async Task RemoveAsync(GameSession session, string rest)
        {
            string kind = FirstWord(rest, out string after).ToLowerInvariant();
            // The ids of what stands on a map are negative (".mapinfo" lists them), hence Integer.
            if (!(kind is "npc" or "group") || !long.TryParse(after.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out long id))
            {
                await ReplyUsageAsync(session, ".remove");
                return;
            }
            long mapId = session.MapId;
            bool gone = kind == "npc" ? MapAdmin.RemoveNpc(mapId, id) : MapAdmin.RemoveGroup(mapId, id);
            if (!gone)
            {
                await ReplyAsync(session, "remove.none", Text(session, "remove.kind." + kind), id);
                return;
            }
            ActivityJournal.Current.Write("admin.removed", session.AccountId, session.CharacterId,
                new { map = mapId, kind, id });
            await MapAdmin.RefreshAsync(mapId);
            await ReplyAsync(session, "remove.done", Text(session, "remove.kind." + kind), id);
        }

        /// <summary>
        /// ".gift item [quantity] [Name]": a gift on the account, waiting in the shop's gifts window
        /// (the control API's /api/regalo does the same), so it goes to whoever the command ran for.
        /// </summary>
        private static async Task GiftAsync(GameSession session, string rest)
        {
            var parts = rest.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            int quantity = 1;
            if (parts.Length < 1 || parts.Length > 2
                || !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out int gid) || gid <= 0
                || (parts.Length == 2 && !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out quantity)))
            {
                await ReplyUsageAsync(session, ".gift");
                return;
            }
            if (!DatabaseManager.TryGetItemTemplateEffects(gid, out _))
            {
                await ReplyAsync(session, "gift.unknown", gid);
                return;
            }
            quantity = Math.Clamp(quantity, 1, 1000);
            int id = Gifts.Grant(session.AccountId, gid, quantity, Text(session, "gift.title"), Text(session, "gift.description"));
            if (id == 0)
            {
                await ReplyAsync(session, "admin.refused", session.State.CharacterName ?? "");
                return;
            }
            await GiftHandler.TellAsync(session.AccountId);
            ActivityJournal.Current.Write("admin.gift", session.AccountId, session.CharacterId,
                new { gift = id, account = session.AccountId, gid, quantity });
            await ReplyAsync(session, "gift.sent", gid, quantity, session.State.CharacterName);
        }
    }
}
