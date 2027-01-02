using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Jondo.Unity.Protocol;
using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Microsoft.Data.Sqlite;

namespace Jondo.Unity.Server.Network
{
    /// <summary>
    /// The test harness's routes for playing quests out of a fight: where the character stands
    /// and what is around him (the NPCs, their quest marks, the interactives), a conversation
    /// walked reply by reply as the client walks it (iov, ioy, kla), an interactive used (iwo),
    /// the quests he holds; and, to set a quest's scene, a teleport, an item handed over and a
    /// quest started, finished or forgotten.
    /// </summary>
    /// <remarks>
    /// Every action goes through the handler the client's packet goes to, inside the character's
    /// session: what is judged is what a player gets. The texts come back in Spanish, from the
    /// client's own keys -- an NPC says what its template's message and reply keys say, in every
    /// language the client carries.
    /// </remarks>
    public static partial class ControlApi
    {
        /// <summary>A translation key's Spanish text, empty when there is none.</summary>
        private static string TextOf(long key)
        {
            if (key <= 0) return "";
            try
            {
                using var connection = new SqliteConnection(DatabaseManager.WorldConnectionString);
                connection.Open();
                var command = connection.CreateCommand();
                command.CommandText = "SELECT Text FROM Translations WHERE Key = $key;";
                command.Parameters.AddWithValue("$key", key.ToString(CultureInfo.InvariantCulture));
                return command.ExecuteScalar() as string ?? "";
            }
            catch { return ""; }
        }

        /// <summary>The conversation as it stands: the NPC, the question put and the replies offered, with their texts.</summary>
        private static object DialogueNow(GameSession session, List<string>? lines = null)
        {
            var state = session.State;
            var template = state.OpenDialogueNpcId != 0 ? Npcs.TemplateOf(state.OpenDialogueNpcId) : null;
            string Message(long id)
            {
                if (template == null) return "";
                int at = Array.IndexOf(template.Messages, id);
                return at >= 0 && at < template.MessageTexts.Length ? TextOf(template.MessageTexts[at]) : "";
            }
            string Reply(long id)
            {
                if (template == null) return "";
                int at = Array.IndexOf(template.Replies, id);
                return at >= 0 && at < template.ReplyTexts.Length ? TextOf(template.ReplyTexts[at]) : "";
            }
            bool open = state.OpenDialogueNpcId != 0;
            return new
            {
                open,
                npc = state.OpenDialogueNpcId,
                question = open ? state.LastNpcQuestion : 0,
                text = open ? Message(state.LastNpcQuestion) : "",
                replies = open ? state.LastNpcReplies.Select(r => new { id = r, text = Reply(r) }).ToList() : null,
                lines = lines?.Where(l => l.Contains("[Quest") || l.Contains("[NPC") || l.Contains("[Dialog") || l.Contains("quest"))
                              .Select(l => l.Length > 220 ? l[..220] : l).ToList(),
            };
        }

        /// <summary>A quest's run as the log holds it: its step, and each objective of the step, done or not.</summary>
        private static object RunOf(World.Quests.QuestLog log, World.Quests.QuestRun run)
        {
            var book = Quests.Book;
            var step = book?.Step(run.StepId);
            return new
            {
                quest = run.QuestId,
                finished = run.Finished,
                step = run.StepId,
                objectives = step?.Objectives.Select(o => new
                {
                    id = o.Id, type = o.TypeId, done = run.Done.Contains(o.Id),
                    counted = run.Counted.TryGetValue(o.Id, out int n) ? n : 0,
                    npc = o.NpcId, map = o.MapId, parameters = o.Parameters,
                }).ToList(),
            };
        }

        /// <summary>
        /// Where the character stands and what is around him: the map's NPCs (template, actor id,
        /// cell, the quests each offers or is on right now), the players, and the interactives with
        /// the skills they answer.
        /// </summary>
        private static Respuesta TestWorld()
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            var state = session.State;
            long map = state.MapId;
            object? npcs = null, interactives = null;
            RunInSession(session, _ =>
            {
                // What the character sees: a placement whose quest terms do not hold is not there for him.
                npcs = Npcs.OnMap(map).Select(n => new
                {
                    npc = n.NpcId, actor = n.ContextualId, cell = n.Cell, orientation = n.Orientation,
                    offers = Quests.OfferedRightNowBy(n.NpcId, map),
                    onQuests = Quests.InProgressWith(n.NpcId, map),
                }).ToList();
                interactives = InteractiveRegistry.OnMap(map).Select(i => new
                {
                    element = i.Element.Id, cell = i.Element.Cell, gfx = i.Element.Gfx, type = i.Type,
                    skills = i.Actions.Select(a => new { skill = a.SkillId, instance = a.SkillInstanceId, kind = a.Kind.ToString() }).ToList(),
                }).ToList();
                return System.Threading.Tasks.Task.CompletedTask;
            });
            return Bien(new
            {
                map, cell = state.CellId, subArea = MapManager.GetMapInfo(map)?.SubAreaId ?? 0,
                level = state.CharacterLevel,
                npcs, interactives,
            });
        }

        /// <summary>{ npc | actor, action? }: an NPC clicked (iov, action 3 by default: talk), and the conversation it opens.</summary>
        private static Respuesta TestTalk(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            long map = session.State.MapId;
            long actor = Numero(cuerpo, "actor");
            int npcId = (int)Numero(cuerpo, "npc");
            if (actor == 0)
            {
                // The placement this character sees, as its client would click it: an NPC with a cell
                // before and another after a step (Kalisto on Sombra's ledge) was clicked on the hidden one.
                var spawns = Npcs.Of(map).Where(n => n.NpcId == npcId).ToList();
                var spawn = spawns.FirstOrDefault();
                if (spawn == null) return Mal(404, $"npc {npcId} is not on map {map}");
                RunInSession(session, _ =>
                {
                    spawn = spawns.FirstOrDefault(Npcs.VisibleNow) ?? spawn;
                    return Task.CompletedTask;
                });
                actor = spawn.ContextualId;
            }
            long action = Numero(cuerpo, "action");
            if (action == 0) action = Npcs.Talk;
            var lines = RunInSession(session, _ => NpcHandler.InteractAsync(session,
                new(checked((int)action), map, checked((int)actor))));
            return Bien(DialogueNow(session, lines));
        }

        /// <summary>{ reply }: a reply chosen (ioy), and where the conversation went.</summary>
        private static Respuesta TestReply(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            long reply = Numero(cuerpo, "reply");
            var lines = RunInSession(session, _ => NpcHandler.ReplyAsync(session,
                new(checked((int)reply))));
            return Bien(DialogueNow(session, lines));
        }

        /// <summary>The conversation's X (kla).</summary>
        private static Respuesta TestCloseDialogue()
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            // The X closes whatever is open, as the client's kla does (GameNodeProxy): a workshop too,
            // whose closing is what marks a quest's «Fabricar … y cerrar la interfaz».
            var lines = RunInSession(session, _ => WorkshopHandler.IsOpen
                ? WorkshopHandler.CloseAsync(session)
                : NpcHandler.CloseAsync(session));
            return Bien(DialogueNow(session, lines));
        }

        /// <summary>
        /// { item }: an item of the bag used as its double click uses it (iuu with its uid), found by
        /// template: a quest item whose use is an objective, the sacred urn of «Leyenda del otoño».
        /// </summary>
        private static Respuesta TestUseItem(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            int template = (int)Numero(cuerpo, "item");
            long uid = 0;
            var lines = RunInSession(session, async stream =>
            {
                uid = Managers.Equipment.All(session).FirstOrDefault(i => i.Template == template && i.Quantity > 0)?.Uid ?? 0;
                if (uid != 0)
                    await ItemUseHandler.UseAsync(session, new(checked((int)uid)));
            });
            if (uid == 0) return Mal(404, $"item {template} not carried");
            return Bien(new { item = template, uid, lines = lines.Select(l => l.Length > 220 ? l[..220] : l).ToList() });
        }

        /// <summary>
        /// { item }: how many of the template the slot's character carries, whether one is worn, and
        /// the uid of the last placed -- what a play script checks between two steps, from the
        /// session's own inventory.
        /// </summary>
        private static Respuesta TestCarried(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            int template = (int)Numero(cuerpo, "item");
            int count = 0, worn = 0;
            long uid = 0;
            int[] positions = Array.Empty<int>();
            RunInSession(session, _ =>
            {
                var mine = Managers.Equipment.All(session).Where(i => i.Template == template && i.Quantity > 0).ToList();
                count = mine.Sum(i => i.Quantity);
                worn = Managers.Equipment.HowManyWorn(session, template);
                uid = mine.OrderByDescending(i => i.Position).FirstOrDefault()?.Uid ?? 0;
                positions = mine.Select(i => i.Position).ToArray();
                return Task.CompletedTask;
            });
            return Bien(new { item = template, count, worn, uid, positions });
        }

        /// <summary>
        /// { text }: one of the administrator's chat commands as the character typed it -- «.oficio 26
        /// 80» puts the alchemist at level 80 for a quest that asks for it (Des fleurs épineuses).
        /// </summary>
        private static Respuesta TestCommand(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            string text = Texto(cuerpo, "text");
            bool handled = false;
            var lines = RunInSession(session, async _ =>
            {
                handled = await CommandHandler.TryHandleAsync(session, text);
            });
            return Bien(new { handled, lines = lines.Select(l => l.Length > 220 ? l[..220] : l).ToList() });
        }

        /// <summary>{ element, skill }: an interactive used (iwo), with the skill instance the map gives it when none is named.</summary>
        private static Respuesta TestUse(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            long map = session.State.MapId;
            int element = (int)Numero(cuerpo, "element");
            int skill = (int)Numero(cuerpo, "skill");
            if (skill == 0)
                skill = InteractiveRegistry.OnMap(map).FirstOrDefault(i => i.Element.Id == element)?.Actions.FirstOrDefault()?.SkillInstanceId ?? 0;
            // A quest's element travels in the character's own jss, not in the registry
            // (MapInteractiveMessages.Snapshot), with the instance every element has.
            if (skill == 0) skill = Interactives.SkillInstanceOf(element);
            var lines = RunTypedRequest(session, new Jondo.Unity.Protocol.Game.InteractiveUseRequest(skill, element, null));
            return Bien(new { element, skill, dialogue = DialogueNow(session), lines = lines.Select(l => l.Length > 220 ? l[..220] : l).ToList() });
        }

        /// <summary>{ map }: the character taken there as a teleport takes him, out of a fight.</summary>
        private static Respuesta TestGoto(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            long map = Numero(cuerpo, "map");
            if (MapManager.GetMapInfo(map) == null) return Mal(404, $"map {map}");
            if (FightHandler.FightOf(session.State.CharacterId) != null) return Mal(409, "in a fight");
            int landed = -1;
            int cell = cuerpo.Contains("\"cell\"") ? (int)Numero(cuerpo, "cell") : -1;
            var lines = RunInSession(session, async _ => landed = await TeleportHandler.ToMapAsync(session, map,
                cell >= 0 ? cell : TeleportHandler.MapCentre));
            return Bien(new { map = session.State.MapId, cell = session.State.CellId, landed, lines = lines.Where(l => l.Contains("[Quest")).ToList() });
        }

        /// <summary>The 2.x character of the slot asked for; with no slot, whoever is online.</summary>
        private static Dofus2.Dofus2Player? TestDofus2Player()
        {
            if (_testSlot <= 0) return Dofus2.Dofus2World.People.FirstOrDefault();
            long account = DatabaseManager.AccountIdOf(TestLoginNow);
            return Dofus2.Dofus2World.Online.FirstOrDefault(p => p.Connection.AccountId == account);
        }

        /// <summary>
        /// { item, quantity }: an item handed to the character as the administrator hands one; a
        /// negative quantity takes it back instead, a follower out of his slot too -- what a quest
        /// closed by hand leaves behind. { item, souls: [monster, ...] }: a full soul stone holding
        /// those souls, as a capture leaves it -- the Professor's soul of Thor Pestruz.
        /// </summary>
        private static Respuesta TestDofus2Give(string cuerpo)
        {
            var player = TestDofus2Player();
            if (player == null) return Mal(404, "offline");
            int item = (int)Numero(cuerpo, "item");
            int quantity = Math.Max(1, (int)Numero(cuerpo, "quantity"));
            bool given = Dofus2.Dofus2Inventory.GiveAsync(player, item, quantity).GetAwaiter().GetResult();
            return given ? Bien(new { item, quantity }) : Mal(404, $"item {item}");
        }

        private static Respuesta TestDofus2Experience(string cuerpo)
        {
            var player = TestDofus2Player();
            if (player == null) return Mal(404, "offline");
            long amount = Math.Max(0, Numero(cuerpo, "amount"));
            Dofus2.Dofus2World.GainExperienceAsync(player, amount).GetAwaiter().GetResult();
            return Bien(new { amount, level = player.Level });
        }

        private static Respuesta TestDofus2Cinematic(string cuerpo)
        {
            var player = TestDofus2Player();
            if (player == null) return Mal(404, "offline");
            uint id = (uint)Numero(cuerpo, "id");
            player.Connection.SendAsync(new Jondo.Dofus2.Protocol.CinematicMessage { CinematicId = id }).GetAwaiter().GetResult();
            return Bien(new { cinematic = id });
        }

        private static Respuesta TestDofus2Kamas(string cuerpo)
        {
            var player = TestDofus2Player();
            if (player == null) return Mal(404, "offline");
            player.Progress.Kamas = Math.Max(0, player.Progress.Kamas + Numero(cuerpo, "amount"));
            player.Progress.Save();
            player.Connection.SendAsync(new Jondo.Dofus2.Protocol.KamasUpdateMessage
            {
                KamasTotal = (int)Math.Min(player.Progress.Kamas, int.MaxValue),
            }).GetAwaiter().GetResult();
            return Bien(new { kamas = player.Progress.Kamas });
        }

        private static Respuesta TestDofus2Goto(string cuerpo)
        {
            var player = TestDofus2Player();
            if (player == null) return Mal(404, "offline");
            long map = Numero(cuerpo, "map");
            int cell = (int)Numero(cuerpo, "cell");
            if (!Dofus2.Dofus2Maps.Exists(map)) return Mal(404, "no such map");
            Dofus2.Dofus2World.TeleportAsync(player, map, cell).GetAwaiter().GetResult();
            return Bien(new { map = player.MapId, cell = player.CellId });
        }

        private static Respuesta TestGive(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            int item = (int)Numero(cuerpo, "item");
            int asked = (int)Numero(cuerpo, "quantity");
            if (asked < 0)
            {
                bool taken = false;
                RunInSession(session, async stream => taken = await Managers.QuestFollowers.TakeAsync(stream, item, -asked));
                return taken ? Bien(new { item, quantity = asked }) : Mal(422, "not carried");
            }
            int quantity = Math.Max(1, asked);
            if (!DatabaseManager.TryGetItemTemplateEffects(item, out _)) return Mal(404, $"item {item}");
            var souls = System.Text.RegularExpressions.Regex.Match(cuerpo, @"""souls""\s*:\s*\[([^\]]*)\]");
            if (souls.Success)
            {
                var stone = new Managers.SoulCapture.Stone(item, souls.Groups[1].Value
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(m => new Managers.SoulCapture.Soul(int.Parse(m), 1, 0, false, false)).ToList());
                bool filled = false;
                RunInSession(session, async _ => filled = await Handlers.SoulCaptureHandler.GrantAsync(session, stone));
                return filled ? Bien(new { item, souls = stone.Souls.Count }) : Mal(422, "not given");
            }
            bool given = false;
            RunInSession(session, async _ => given = await Equipment.GiveAsync(session, item, quantity));
            return given ? Bien(new { item, quantity }) : Mal(422, "not given");
        }

        /// <summary>
        /// The authored content of the quests read again with the server running: the NPCs'
        /// placements and conversations, the objectives' bindings and criteria, the fights replies
        /// start, the gathering and fight drops, the hand-written loot groups and monster groups, the readable signs and the passages. The
        /// clients stay connected; what a map
        /// shows changes on entering it again.
        /// </summary>
        private static Respuesta TestReload()
        {
            long ms = Managers.ContentReload.Run();
            return Bien(new { reloaded = true, ms });
        }

        /// <summary>The character's quests: those in hand with their step and objectives, and those finished.</summary>
        private static Respuesta TestQuests()
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            var log = session.State.Quests;
            if (log == null) return Mal(409, "no quest log");
            return Bien(new
            {
                doing = log.Runs.Values.Where(r => !r.Finished).Select(r => RunOf(log, r)).ToList(),
                finished = log.Runs.Values.Where(r => r.Finished).Select(r => r.QuestId).OrderBy(q => q).ToList(),
            });
        }

        /// <summary>
        /// { event, on }: a yearly event («Sc», SeasonalEvents) held open whatever the day, or let
        /// go back to its dates. Answers the events held open.
        /// </summary>
        private static Respuesta TestSeason(string cuerpo)
        {
            int season = (int)Numero(cuerpo, "event");
            if (!Managers.SeasonalEvents.IsEvent(season)) return Mal(404, $"event {season}");
            if (HeldOpen(cuerpo)) Managers.SeasonalEvents.ForcedOn[season] = true;
            else Managers.SeasonalEvents.ForcedOn.TryRemove(season, out _);
            return Bien(new { forced = Managers.SeasonalEvents.ForcedOn.Keys.OrderBy(k => k).ToList() });
        }

        /// <summary>
        /// { event, mode, osavora, monsters, chance }: what the server window's Events page does -- one
        /// event on its calendar ("Auto"), held open ("On") or held shut ("Off"), Osavora's season
        /// ("Auto" or its name) and the event monsters -- applied at once without touching the operator's config\events.json. Any
        /// field left out stays as it is; the answer is the settings now.
        /// </summary>
        private static Respuesta TestEvents(string cuerpo)
        {
            var settings = EventSettings.Current.Copy();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo.Length == 0 ? "{}" : cuerpo);
                var root = doc.RootElement;
                if (root.TryGetProperty("event", out var id) && root.TryGetProperty("mode", out var mode))
                {
                    if (!Managers.SeasonalEvents.IsEvent(id.GetInt32())) return Mal(404, $"event {id.GetInt32()}");
                    if (!Enum.TryParse<EventMode>(mode.GetString(), true, out var parsed)) return Mal(400, "mode");
                    settings.SetMode(id.GetInt32(), parsed);
                }
                if (root.TryGetProperty("osavora", out var osavora))
                {
                    string held = osavora.GetString() ?? "";
                    if (held.Equals("Auto", StringComparison.OrdinalIgnoreCase)) settings.Osavora = null;
                    else if (Enum.TryParse<Managers.OsavoraSeasons.Season>(held, true, out var season)) settings.Osavora = season;
                    else return Mal(400, "osavora");
                }
                if (root.TryGetProperty("monsters", out var monsters)) settings.EventMonsters = monsters.GetBoolean();
                if (root.TryGetProperty("chance", out var chance)) settings.EventMonsterChance = chance.GetInt32();
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or FormatException)
            {
                return Mal(400, ex.Message);
            }
            EventSettings.Apply(settings, save: false);
            return Bien(new
            {
                events = new[] { Managers.SeasonalEvents.Kwismas, Managers.SeasonalEvents.Halouine, Managers.SeasonalEvents.Vulkania, Managers.SeasonalEvents.SainBallotin, Managers.SeasonalEvents.Pwak, Managers.SeasonalEvents.Ripate }
                    .Select(e => new { id = e, mode = settings.ModeOf(e).ToString(), on = Managers.SeasonalEvents.IsOn(e, Managers.Almanax.Clock()) }),
                osavora = settings.Osavora?.ToString() ?? "Auto", season = Managers.OsavoraSeasons.At(DateTimeOffset.UtcNow).ToString(),
                settings.EventMonsters, settings.EventMonsterChance,
            });
        }

        /// <summary>
        /// { at } or { reset }: the server's clock (QuestCriterion.Clock, which Almanax.Clock, the
        /// hour «SH»/«Sh», the date «Sd»/«SG»/«SD», the almanax day «Ad», the yearly events «Sc» and
        /// the world events «WE» all read) moved to «at», a Paris local time such as
        /// "2026-12-16T19:05:00", and left ticking from there; «reset» puts it back on the real
        /// time. Never saved: a restart resets it too. Answers the clock's Paris time and the shift.
        /// </summary>
        private static Respuesta TestClock(string cuerpo)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo.Length == 0 ? "{}" : cuerpo);
                var root = doc.RootElement;
                if (root.TryGetProperty("reset", out var reset) && reset.ValueKind == System.Text.Json.JsonValueKind.True)
                    Jondo.Unity.World.Quests.QuestCriterion.ClockShift = TimeSpan.Zero;
                else if (root.TryGetProperty("at", out var at))
                {
                    if (!DateTime.TryParse(at.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.None, out var paris))
                        return Mal(400, "at: a Paris local time, yyyy-MM-ddTHH:mm:ss");
                    Jondo.Unity.World.Quests.QuestCriterion.ShiftClockTo(paris);
                }
            }
            catch (Exception ex) when (ex is System.Text.Json.JsonException or InvalidOperationException or ArgumentException)
            {
                return Mal(400, ex.Message);
            }
            var shift = Jondo.Unity.World.Quests.QuestCriterion.ClockShift;
            // The criminals whose time away is up on that clock come back at once.
            if (shift > TimeSpan.Zero) Managers.MobSpawnManager.PlaceCriminalsNow();
            var now = Jondo.Unity.World.Quests.QuestCriterion.OnParisClock(Managers.Almanax.Clock());
            Console.WriteLine($"[Clock] Test: the server's clock reads {now:yyyy-MM-dd HH:mm:ss} Paris (shift {(long)shift.TotalSeconds} s).");
            return Bien(new
            {
                paris = now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture),
                shiftSeconds = (long)Math.Round(shift.TotalSeconds),
                shifted = shift != TimeSpan.Zero,
                almanaxDay = Managers.Almanax.Today()?.Id,
            });
        }

        /// <summary>«on» false lets the event go back to its dates; anything else holds it open.</summary>
        private static bool HeldOpen(string cuerpo)
        {
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo.Length == 0 ? "{}" : cuerpo);
                return !(doc.RootElement.TryGetProperty("on", out var on) && on.ValueKind == System.Text.Json.JsonValueKind.False);
            }
            catch { return true; }
        }

        /// <summary>
        /// { quest, op }: a quest's scene set -- "start" it as an NPC hands it over, "finish" it
        /// whole (a quest another one asks for), "forget" it to play it again; "tick" and
        /// "untick" one objective of the step in hand.
        /// </summary>
        private static Respuesta TestQuest(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            int quest = (int)Numero(cuerpo, "quest");
            string op = Texto(cuerpo, "op");
            var log = session.State.Quests;
            if (log == null || Quests.Book?.Of(quest) == null) return Mal(404, $"quest {quest}");
            var lines = new List<string>();
            switch (op)
            {
                case "start":
                    lines = RunInSession(session, _ => Quests.StartAsync(session, quest));
                    break;
                case "finish":
                    lines = RunInSession(session, stream => QuestAdmin.FinishAsync(stream, quest));
                    break;
                case "forget":
                    lines = RunInSession(session, stream => QuestAdmin.ForgetAsync(stream, quest));
                    break;
                case "tick":
                    // One objective of the step in hand marked done, to try a later one again
                    // without replaying what comes before it.
                    int objective = (int)Numero(cuerpo, "objective");
                    lines = RunInSession(session, _ => Quests.TickAsync(session, quest, objective));
                    break;
                case "untick":
                    // And back: one objective done made undone, to play it again after a change.
                    int undone = (int)Numero(cuerpo, "objective");
                    lines = RunInSession(session, _ =>
                    {
                        System.Console.WriteLine($"[Quests] Test: objective {undone} of {quest} undone: {Quests.UntickForTest(quest, undone)}.");
                        return System.Threading.Tasks.Task.CompletedTask;
                    });
                    break;
                default:
                    return Mal(400, "op: start, finish, forget, tick or untick");
            }
            var run = log.Run(quest);
            return Bien(new { quest, op, run = run == null ? null : RunOf(log, run), lines = lines.Where(l => l.Contains("[Quest")).ToList() });
        }

        /// <summary>
        /// Alterations taken away by id, {"ids": [..]}: lost as a raid's fragments are lost (lzo and
        /// the info line), so a pass can put a character back before a blessing it already drank.
        /// </summary>
        private static Respuesta TestLoseAlteration(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            long characterId = session.State.CharacterId;

            var ids = new List<int>();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
                if (doc.RootElement.TryGetProperty("ids", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var one in list.EnumerateArray())
                        if (one.TryGetInt32(out int id)) ids.Add(id);
            }
            catch (System.Text.Json.JsonException) { return Mal(400, "json"); }

            var held = ids.Distinct().Where(id => Alterations.Has(characterId, id)).ToList();
            AlterationHandler.LoseForAsync(characterId, held).GetAwaiter().GetResult();
            return Bien(new { lost = held, left = Alterations.Of(characterId).Select(a => a.Id).ToList() });
        }

        /// <summary>
        /// Achievements granted by id, {"ids": [..]}: earned as the game earns them (saved, the
        /// client told, the map shown), so a quest line that asks for achievement points («Oa»)
        /// can be played without earning a thousand of them first. Ids he already holds himself are skipped.
        /// </summary>
        private static Respuesta TestAchievement(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            var log = session.State.Achievements;
            if (log == null || Achievements.Book == null) return Mal(409, "achievements not loaded");

            var ids = new List<int>();
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
                if (doc.RootElement.TryGetProperty("ids", out var list) && list.ValueKind == System.Text.Json.JsonValueKind.Array)
                    foreach (var one in list.EnumerateArray())
                        if (one.TryGetInt32(out int id)) ids.Add(id);
            }
            catch (System.Text.Json.JsonException) { return Mal(400, "json"); }

            var unknown = ids.Where(id => Achievements.Book.Of(id) == null).ToList();
            if (unknown.Count > 0) return Mal(404, "achievements " + string.Join(",", unknown));
            var granted = ids.Distinct().Where(id => !log.HasHimself(id)).ToList();
            // Into the live log first: the announcement only notes who earned what is already there.
            foreach (int id in granted) log.Grant(id);
            var lines = RunInSession(session, _ => AchievementStateService.Live.AnnounceAsync(session, session, granted));
            return Bien(new { granted, points = log.Points, lines = lines.Where(l => l.Contains("[Achievements]")).ToList() });
        }

        /// <summary>
        /// A Beliade's lineage, {"lineage": id, "experience": N}: followed, and given that experience
        /// as a won fight gives it (told, its level shown, its spells on the bar), so its six levels
        /// can be tried without a hundred fights each.
        /// </summary>
        private static Respuesta TestLineage(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            int lineage = 0;
            long experience = 0;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
                if (doc.RootElement.TryGetProperty("lineage", out var id)) id.TryGetInt32(out lineage);
                if (doc.RootElement.TryGetProperty("experience", out var xp)) xp.TryGetInt64(out experience);
            }
            catch (System.Text.Json.JsonException) { return Mal(400, "json"); }
            var state = session.State;
            if (Lineages.For(state.CharacterId, state.Breed) == null) return Mal(409, "no lineages for this class");
            if (lineage != 0)
            {
                var request = new Jondo.Unity.Protocol.Game.LineageSelectRequest(lineage);
                RunInSession(session, _ => Handlers.LineageHandler.TryHandleAsync(session, request, 0));
            }
            if (experience > 0) RunInSession(session, _ => Handlers.LineageHandler.EarnAsync(session, experience));
            var now = Lineages.For(state.CharacterId, state.Breed);
            return Bien(new { lineage = now.Current.Id, name = now.Current.Name, level = now.Level,
                              experience = now.ExperienceOf(now.Current.Id) });
        }

        /// <summary>
        /// Guild kamas put in the slot character's guild, {"amount": N}: a raid is bought with them,
        /// and the game earns them ten at a time from each member's weekly contributions.
        /// </summary>
        private static Respuesta TestGuildKamas(string cuerpo)
        {
            var session = TestSessionOnline();
            if (session == null) return Mal(404, "offline");
            var guild = GuildStore.GuildOf(session.State.CharacterId);
            if (guild == null) return Mal(409, "no guild");
            long amount = 0;
            try
            {
                using var doc = System.Text.Json.JsonDocument.Parse(cuerpo);
                if (doc.RootElement.TryGetProperty("amount", out var value)) value.TryGetInt64(out amount);
            }
            catch (System.Text.Json.JsonException) { return Mal(400, "json"); }
            if (amount <= 0) return Mal(400, "amount");
            GuildStore.SpendGuildKamas(guild.Id, -amount);
            return Bien(new { guild = guild.Id, kamas = GuildStore.GuildOf(session.State.CharacterId)?.GuildKamas });
        }
    }
}
