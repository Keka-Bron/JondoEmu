using System.Collections;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The 2.07 world's NPCs. Their places come from the later world (the official placements captured on its maps,
/// and the authored ones that need no condition), kept where the 2.07 client has the same map, the same NPC and a
/// cell one can stand on, and from content/dofus2/npcs.json for the 2.07 world's own places (old Incarnam and Astrub
/// were rebuilt later). Their looks, names and words come from the 2.07 Npcs.d2o. Talking follows the NPC's dialog
/// tree in content/dofus2/dialogs (which message opens, the replies each one shows, what a reply does and where it
/// leads); an NPC without one shows its first message.
/// </summary>
internal static partial class Dofus2Npcs
{
    private const string Tag = "npcs";
    private const int TalkAction = 3;
    /// <summary>«Has ganado %1 kamas» and «Has perdido %1 kamas».</summary>
    private const int KamasWon = 45, KamasLost = 46;
    private const uint NpcDialog = 1, ExchangeDialog = 5;

    internal sealed record Npc(int ActorId, int NpcId, int Cell, int Direction, EntityLook Look, bool Female, int FirstMessage, string Criterion = "");

    private sealed record Template(string Look, bool Female, int FirstMessage, IReadOnlyList<int> Actions);

    /// <summary>What the people of Frigost say to a player who is ill ("Don't come near me! You are ill, go and see Albert Pess").
    /// Some seventy of them list it before their plain greeting, which is the next line, so a healthy player was sent away.</summary>
    private static readonly HashSet<int> SickGreetings = [7704, 8219, 8220];

    private static Dictionary<int, Template> _templates = [];
    private static Dictionary<long, List<Npc>> _byMap = [];

    /// <summary>The look of an NPC wherever it stands, or null: the followers that are NPCs.</summary>
    public static EntityLook? LookOf(int npcId) =>
        _templates.TryGetValue(npcId, out var template) && template.Look.Length > 0 ? Dofus2Looks.Parse(template.Look) : null;

    /// <summary>Say is what the next message says as #1 in place of the character's name: dopeul.hours:M.</summary>
    private sealed record Reply(int Id, string? If, IReadOnlyList<string> Do, int Next, string? Say = null, string? Criterion = null);

    private sealed record Dialog(IReadOnlyList<(string? If, int Message)> Start, Dictionary<int, List<Reply>> Messages);

    private static Dictionary<int, Dialog> _dialogs = [];

    public static void Open(string clientFolder)
    {
        var templates = new Dictionary<int, Template>();
        foreach (var npc in D2oFile.Open(Path.Combine(clientFolder, "data", "common", "Npcs.d2o")).ReadAll())
        {
            var messages = (npc.GetValueOrDefault("dialogMessages") as IList)?.Cast<IList>().ToList() ?? [];
            int first = messages.Select(m => m.Count > 0 ? Convert.ToInt32(m[0]) : 0).FirstOrDefault(m => !SickGreetings.Contains(m));
            var actions = (npc.GetValueOrDefault("actions") as IList)?.Cast<object>().Select(Convert.ToInt32).ToList() ?? [];
            templates[Convert.ToInt32(npc["id"])] = new Template(
                npc.GetValueOrDefault("look") as string ?? "", Convert.ToInt32(npc.GetValueOrDefault("gender") ?? 0) == 1, first, actions);
        }
        _templates = templates;

        var spawns = new List<(long Map, int Npc, int Cell, int Direction, bool Guess)>();
        try
        {
            // The 2.07 world's own places come first, so they win a cell over the later world's.
            var own = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/npcs.json"))).RootElement;
            foreach (var spawn in own.GetProperty("spawns").EnumerateArray())
                spawns.Add((spawn.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32(),
                    spawn.GetProperty("cell").GetInt32(), spawn.GetProperty("direction").GetInt32(), false));
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the 2.07 NPC placements could not be read: {ex.Message}");
        }
        try
        {
            var official = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/official.json"))).RootElement;
            foreach (var map in official.GetProperty("maps").EnumerateArray())
                foreach (var spawn in map.GetProperty("spawns").EnumerateArray())
                    spawns.Add((map.GetProperty("map").GetInt64(), spawn.GetProperty("npc").GetInt32(),
                        spawn.GetProperty("cell").GetInt32(), spawn.GetProperty("orientation").GetInt32(), false));
            var authored = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("npcs/spawns.json"))).RootElement;
            foreach (var spawn in authored.GetProperty("spawns").EnumerateArray())
            {
                long map = spawn.GetProperty("map").GetInt64();
                int npc = spawn.GetProperty("npc").GetInt32();
                if (spawn.TryGetProperty("remove", out var remove) && remove.ValueKind == JsonValueKind.True)
                {
                    // Only the copy on that cell goes: the same NPC may have been put on a better one.
                    spawns.RemoveAll(s => s.Map == map && s.Npc == npc && s.Cell == spawn.GetProperty("cell").GetInt32());
                    continue;
                }
                if (spawn.TryGetProperty("criterion", out var criterion) && criterion.GetString() is { Length: > 0 }) continue;
                int direction = spawn.TryGetProperty("orientation", out var o) ? o.GetInt32() : 1;
                spawns.Add((map, npc, spawn.GetProperty("cell").GetInt32(), direction, true));
            }
        }
        catch (Exception ex)
        {
            Dofus2Log.Warn(Tag, $"the NPC placements could not be read: {ex.Message}");
        }

        var byMap = new Dictionary<long, List<Npc>>();
        var known = spawns.Where(s => !s.Guess).Select(s => (s.Map, s.Npc)).ToHashSet();
        foreach (var (map, npcId, place, direction, guess, criterion) in spawns.Select(s => (s.Map, s.Npc, s.Cell, s.Direction, s.Guess, (string?)null))
                     .Concat(QuestSpawns().Select(s => (s.Map, s.Npc, s.Cell, s.Direction, false, (string?)s.Criterion))))
        {
            int cell = place;
            if (!templates.TryGetValue(npcId, out var template) || template.Look.Length == 0) continue;
            if (Dofus2Maps.Map(map) is not { } file || cell is < 0 or >= 560 || !file.Cells[cell].Mov) continue;
            if (!byMap.TryGetValue(map, out var list)) byMap[map] = list = [];
            if (criterion is null && list.Any(n => n.Cell == cell)) continue;
            // Where the NPC already stands on its known cell, the place written by hand goes (NpcSpawnContent.ReadOfficial).
            if (guess && known.Contains((map, npcId))) continue;
            // A quest's NPC: not twice on a map it already stands on, and never on somebody else's cell.
            if (criterion is not null && list.Any(n => n.NpcId == npcId && n.Criterion.Length == 0)) continue;
            if (criterion is not null && (cell = FreeCell(map, cell, list.Where(n => n.NpcId != npcId).ToList())) < 0) continue;
            // Negative ids, below the monster groups' range.
            int actorId = -1_000_000 - list.Count;
            list.Add(new Npc(actorId, npcId, cell, Math.Clamp(direction, 0, 7), Dofus2Looks.Parse(template.Look),
                template.Female, template.FirstMessage, criterion ?? ""));
        }
        _byMap = byMap;
        _dialogs = LoadDialogs();
        _overlays = LoadOverlays();
        Dofus2Log.Info(Tag, $"{byMap.Values.Sum(l => l.Count)} NPCs on {byMap.Count} maps, {_dialogs.Count} dialog trees");
    }

    /// <summary>
    /// The dialog trees: one file per NPC, with the messages that open the dialog (the first whose condition holds)
    /// and, for each message, its replies in the order the client shows them.
    /// </summary>
    private static Dictionary<int, Dialog> LoadDialogs()
    {
        var dialogs = new Dictionary<int, Dialog>();
        string folder = Paths.ContentFile("dofus2/dialogs");
        if (!Directory.Exists(folder)) return dialogs;
        foreach (var file in Directory.GetFiles(folder, "*.json").Order())
        {
            try
            {
                var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
                var start = root.GetProperty("start").EnumerateArray()
                    .Select(s => (If(s), s.GetProperty("message").GetInt32())).ToList();
                var messages = new Dictionary<int, List<Reply>>();
                foreach (var message in root.GetProperty("messages").EnumerateObject())
                    messages[int.Parse(message.Name)] = message.Value.EnumerateArray().Select(r => new Reply(
                        r.GetProperty("reply").GetInt32(), If(r),
                        r.TryGetProperty("do", out var actions) ? actions.EnumerateArray().Select(a => a.GetString() ?? "").ToList() : [],
                        r.TryGetProperty("next", out var next) && next.ValueKind == JsonValueKind.Number ? next.GetInt32() : 0,
                        r.TryGetProperty("say", out var say) ? say.GetString() : null)).ToList();
                dialogs[root.GetProperty("npc").GetInt32()] = new Dialog(start, messages);
            }
            catch (Exception ex)
            {
                Dofus2Log.Warn(Tag, $"the dialog {Path.GetFileName(file)} could not be read: {ex.Message}");
            }
        }
        return dialogs;

        static string? If(JsonElement e) => e.TryGetProperty("if", out var c) ? c.GetString() : null;
    }

    /// <summary>Whether an NPC only stands somewhere at some hours.</summary>
    internal static bool KeepsHours(int npcId) => _byMap.Values.Any(l => l.Any(n => n.NpcId == npcId && n.Criterion.Contains("SH")));

    public static IReadOnlyList<Npc> On(long mapId) => _byMap.GetValueOrDefault(mapId) ?? [];

    public static GameRolePlayActorInformations Actor(Npc npc) => new GameRolePlayNpcInformations
    {
        ContextualId = npc.ActorId,
        Look = npc.Look,
        Disposition = new EntityDispositionInformations { CellId = npc.Cell, Direction = (uint)npc.Direction },
        NpcId = (uint)npc.NpcId,
        Sex = npc.Female,
        SpecialArtworkId = 0,
    };

    /// <summary>An action chosen on an NPC: talking opens its dialog.</summary>
    public static async Task ActAsync(Dofus2Player player, int actorId, int action)
    {
        var npc = On(player.MapId).FirstOrDefault(n => n.ActorId == actorId && Shows(player, n));
        // Not over a trade, a bench or a bank: its window would stay open with nothing behind it.
        if (player.Dialog == ExchangeDialog || Dofus2Trades.Busy(player)) npc = null;
        if (npc is not null && action == Dofus2Shops.BuySellAction && Dofus2Shops.Sells(player.MapId, npc.NpcId))
        {
            await Dofus2Shops.OpenAsync(player, npc);
            return;
        }
        if (npc is null || action != TalkAction
            || !_templates.TryGetValue(npc.NpcId, out var template) || !template.Actions.Contains(TalkAction))
        {
            await player.Connection.SendAsync(new NpcGenericActionFailureMessage());
            return;
        }
        // What a quest wants of the NPC by just coming to it is done before it chooses what to say.
        int said = await Dofus2QuestWatch.TalkedAsync(player, npc.NpcId);
        int message = GreetingOf(player, npc, said);
        if (message <= 0)
        {
            await player.Connection.SendAsync(new NpcGenericActionFailureMessage());
            return;
        }
        await OpenAsync(player, npc, message);
    }

    /// <summary>Opens the NPC's dialog at one of its messages.</summary>
    public static async Task OpenAsync(Dofus2Player player, Npc npc, int message)
    {
        player.Dialog = NpcDialog;
        player.DialogNpc = npc.NpcId;
        player.DialogReply = 0;
        await player.Connection.SendAsync(new NpcDialogCreationMessage { MapId = (int)player.MapId, NpcId = npc.ActorId });
        await AskAsync(player, message);
    }

    public static Task CloseAsync(Dofus2Player player)
    {
        player.Dialog = 0;
        player.DialogNpc = 0;
        player.DialogMessage = 0;
        return player.Connection.SendAsync(new LeaveDialogMessage { DialogType = NpcDialog });
    }

    /// <summary>A reply chosen in an NPC dialog: its actions, then the message it leads to or the end of the dialog.</summary>
    public static async Task ReplyAsync(Dofus2Player player, int replyId)
    {
        if (player.Dialog != NpcDialog) return;
        var reply = Visible(player, player.DialogNpc, player.DialogMessage).FirstOrDefault(r => r.Id == replyId);
        if (reply is null) return;
        if (!Affords(player, reply.Do))
        {
            Dofus2Log.Warn(Tag, $"the reply {replyId} of the NPC {player.DialogNpc} takes what character {player.Character.Id} has not got: nothing done");
            return;
        }
        foreach (var action in reply.Do.Where(a => !StartsFight(a))) await DoAsync(player, action);
        player.DialogReply = replyId;
        if (reply.Next > 0)
        {
            await AskAsync(player, reply.Next, reply.Say);
            return;
        }
        var speaker = On(player.MapId).FirstOrDefault(n => n.NpcId == player.DialogNpc);
        await CloseAsync(player);
        // The ceremony puts its question to one after the other, each once the last dialog is over.
        if (speaker is not null && reply.Do.Contains("marriage.ask")) await Dofus2Marriage.BeginAsync(player, speaker);
        if (reply.Do.Contains("marriage.yes")) await Dofus2Marriage.AnswerAsync(player, yes: true);
        if (reply.Do.Contains("marriage.no")) await Dofus2Marriage.AnswerAsync(player, yes: false);
        // A window opens once the dialog has left the screen.
        if (reply.Do.Contains("bank.open")) await Dofus2Bank.OpenAsync(player);
        if (reply.Do.Contains(SpellForget)) await Dofus2SpellForget.OpenAsync(player);
        foreach (var action in reply.Do.Where(StartsFight)) await DoAsync(player, action);
    }

    /// <summary>
    /// Whether the character has all a reply takes, kamas, items and souls, counting what the reply itself gives
    /// first. The conditions of the replies already ask for it; this holds when one of them forgets to. An item that
    /// is taken and given back is only being replaced, and may be missing.
    /// </summary>
    internal static bool Affords(Dofus2Player player, IEnumerable<string> actions)
    {
        var parts = actions.Select(a => a.Split(':')).ToList();
        var given = parts.Where(p => p[0] == "item.give" && p.Length > 1).Select(p => p[1]).ToHashSet();
        long kamas = player.Progress.Kamas;
        var asked = new Dictionary<int, int>();
        foreach (var part in parts)
            switch (part)
            {
                case ["kamas", var amount] when long.TryParse(amount, out long moved):
                    if ((kamas += moved) < 0) return false;
                    break;
                case ["item.take", var item, var count] when !given.Contains(item) && int.TryParse(item, out int gid) && int.TryParse(count, out int taken):
                    int all = asked[gid] = asked.GetValueOrDefault(gid) + taken;
                    if (Dofus2AlignFights.Held(player, gid) < all) return false;
                    break;
                case ["align.souls", var monster, var count] when int.TryParse(monster, out int grade) && int.TryParse(count, out int souls):
                    if (StonesWith(player, grade).Sum(s => s.Souls) < souls) return false;
                    break;
            }
        return true;
    }

    private static bool StartsFight(string action) => action.StartsWith("trial.fight") || action.StartsWith("dopeul.fight")
        || action.StartsWith("align.fight") || action.StartsWith(QuestFight);

    /// <summary>Every action of that kind in the dialogs, with its arguments.</summary>
    internal static IEnumerable<string> ActionsOf(string kind) => _dialogs.Values.SelectMany(d => d.Messages.Values)
        .SelectMany(m => m).SelectMany(r => r.Do).Where(a => a.StartsWith(kind + ":")).Distinct();

    private const string SpellForget = "spell.forget";

    /// <summary>Whether somebody on the character's map would give it this quest.</summary>
    public static bool Offers(Dofus2Player player, int questId) => On(player.MapId).Any(npc => Shows(player, npc)
        && (_dialogs.TryGetValue(npc.NpcId, out var dialog)
        && dialog.Messages.Keys.Any(m => Visible(player, dialog, m).Any(r => r.Do.Contains($"quest.start:{questId}")))
        || QuestsOf(player, npc).Start.Contains(questId)));

    /// <summary>The bankers' greeting, which says what the bank costs instead of a name.</summary>
    private const int BankGreeting = 318;

    private static async Task AskAsync(Dofus2Player player, int message, string? say = null)
    {
        player.DialogMessage = message;
        await HearAsync(player, message);
        var replies = Visible(player, player.DialogNpc, message);
        // The texts that speak to somebody say their name as #1.
        string first = say?.Split(':') is ["dopeul.hours", var dopeul] ? Dofus2Dopeuls.HoursLeft(player, int.Parse(dopeul)).ToString()
            : message == BankGreeting ? Dofus2Bank.FeeOf(player.Connection.AccountId).ToString() : player.Character.Name;
        await player.Connection.SendAsync(new NpcDialogQuestionMessage
        {
            MessageIdValue = (uint)message, DialogParams = [first], VisibleReplies = replies.Select(r => (uint)r.Id).ToList(),
        });
    }

    private static List<Reply> Visible(Dofus2Player player, Dialog dialog, int message) =>
        dialog.Messages.TryGetValue(message, out var replies) ? replies.Where(r => Holds(player, r.If) && Dofus2Events.MaySail(player, r.Do)).ToList() : [];

    /// <summary>
    /// A condition: terms joined by "&amp;", each one possibly negated with "!": quest.active:Q, quest.finished:Q,
    /// quest.canStart:Q, objective.done:Q:O, dungeon.keys:D (the dungeon's keys in the bag),
    /// map:M (the character stands on that map, for an NPC with several places), align.side:S (0 neutral, 1 Bonta,
    /// 2 Brakmar), align.mayChange, align.clean (no dishonour), align.minority:S (that city has the fewer sworn
    /// characters), align.step:N (the step, 0 to 9, of what becoming neutral costs), level:N (at least that level),
    /// kamas:N (at least that many), item:G:N (at least that many in the bag), spells.raised, job.knows:J,
    /// job.canLearn:J (nothing in the way of learning it), job.full:J (no room for another of its kind), job.canForget:J,
    /// trial.done:J, trial.within:J:S (the job's trial took, or has lasted, at most S seconds),
    /// marriage.married, marriage.may (with a ring on, beside somebody single with one), marriage.spouse:S (the spouse's sex, 0 or 1),
    /// dopeul.rested:M (that dopeul may be fought again), dopeul.beaten:M (beaten, and not spent yet),
    /// stats.raised:N (some characteristic above that base value),
    /// reply.last:R (that reply led to this message, for a message two replies share).
    /// The rest are the alignment quests' (Dofus2AlignNpcs). No condition always holds.
    /// </summary>
    private static bool Holds(Dofus2Player player, string? condition)
    {
        if (string.IsNullOrWhiteSpace(condition)) return true;
        foreach (var raw in condition.Split('&', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            bool negated = raw.StartsWith('!');
            var parts = raw.TrimStart('!').Split(':');
            int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
            bool value = parts[0] switch
            {
                "quest.active" => Dofus2Quests.IsActive(player, Arg(1)),
                "quest.finished" => Dofus2Quests.IsFinished(player, Arg(1)),
                "quest.canStart" => Dofus2Quests.CanStart(player, Arg(1)),
                "objective.done" => Dofus2Quests.IsObjectiveDone(player, Arg(1), Arg(2)),
                "dungeon.keys" => Dofus2Dungeons.HasKeys(player, Arg(1)),
                "map" => player.MapId == Arg(1),
                "align.side" => Dofus2Alignment.SideOf(player) == Arg(1),
                "align.mayChange" => Dofus2Alignment.MayChange(player),
                "align.clean" => Dofus2Alignment.IsClean(player),
                "align.minority" => Dofus2Alignment.Oaths.Minority() == Arg(1) + Alignments.Neutral,
                "align.step" => Dofus2Alignment.LeaveStep(player) == Arg(1),
                "level" => player.Level >= Arg(1),
                "kamas" => player.Progress.Kamas >= Arg(1),
                "item" => player.Inventory.Where(i => i.Gid == Arg(1) && Dofus2Boosts.InHand(i)).Sum(i => i.Quantity) >= Arg(2),
                "job.knows" => Dofus2Jobs.LevelOf(player, Arg(1)) > 0,
                "job.canLearn" => Dofus2Jobs.CanLearn(player, Arg(1)),
                "job.full" => Dofus2Jobs.IsFull(player, Arg(1)),
                "job.canForget" => Dofus2Jobs.CanForget(player, Arg(1)),
                "trial.done" => Dofus2JobTrials.Done(player, Arg(1)),
                "trial.within" => Dofus2JobTrials.Within(player, Arg(1), Arg(2)),
                "dopeul.rested" => Dofus2Dopeuls.Rested(player, Arg(1)),
                "dopeul.beaten" => Dofus2Dopeuls.Beaten(player, Arg(1)),
                "stats.raised" => Dofus2StatReset.Raised(player, Arg(1)),
                "spells.raised" => player.Progress.SpellLevels.Values.Any(l => l > 1),
                "marriage.married" => Dofus2Marriage.IsMarried(player),
                "marriage.may" => Dofus2Marriage.MayMarry(player),
                "marriage.spouse" => Dofus2Marriage.SpouseSex(player) == Arg(1),
                "reply.last" => player.DialogReply == Arg(1),
                _ => AlignHolds(player, parts),
            };
            if (value == negated) return false;
        }
        return true;
    }

    /// <summary>
    /// An action of a reply: quest.start:Q, quest.objective:Q:O, xp:N, dungeon.enter:D, dungeon.room:M (one of the
    /// boss rooms chosen in the dungeon's hall), dungeon.leave:D, balloon.astrub, tutorial.quit,
    /// align.side:S (joins that city; 0 leaves it), kamas:N (given, or taken when negative),
    /// marriage.ask, marriage.yes, marriage.no (the ceremony, once the dialog is over), marriage.divorce,
    /// job.learn:J, job.forget:J, spell.learn:S, item.take:G:N, item.give:G:N, trial.start:J, trial.fight:J:M (once the dialog is over), dopeul.fight:Q:M (the same, with the daily
    /// quest it does), dopeul.circuit (takes up the round of the temples), dopeul.trial (the evil dopeul's
    /// fight), dopeul.spend:M (what beating it opened is used), stats.reset:N (the characteristics above N go back to it and give their points back),
    /// map.go:M:C (takes the character to that cell), bank.open (the bank's window, once the dialog is over), spell.forget (the window to forget a spell).
    /// </summary>
    private static async Task DoAsync(Dofus2Player player, string action)
    {
        var parts = action.Split(':');
        int Arg(int i) => parts.Length > i && int.TryParse(parts[i], out int v) ? v : 0;
        if (await DoForQuestAsync(player, parts)) return;
        switch (parts[0])
        {
            case "quest.start":
                await Dofus2Quests.StartAsync(player, Arg(1));
                break;
            case "quest.objective":
                await Dofus2Quests.ValidateObjectiveAsync(player, Arg(1), Arg(2));
                break;
            case "balloon.astrub" when Dofus2Interactives.StatueOf(player.Character.Breed) is { } statue:
                // The balloon lands by the statue of the character's god.
                await Dofus2World.TeleportAsync(player, statue.Map, Dofus2Maps.NearestWalkable(statue.Map, statue.Cell));
                break;
            case "bank.open":
                // Opened by ReplyAsync when the dialog has closed.
                break;
            case "tutorial.quit":
                await Dofus2Tutorial.QuitAsync(player);
                break;
            case "dungeon.enter":
                await Dofus2Dungeons.EnterAsync(player, Arg(1));
                break;
            case "dungeon.room":
                await Dofus2Dungeons.BranchAsync(player, Arg(1));
                break;
            case "dungeon.leave":
                await Dofus2Dungeons.LeaveAsync(player, Arg(1));
                break;
            case "align.side":
                await Dofus2Alignment.SwearAsync(player, Arg(1));
                break;
            case SpellForget: // Its window opens once the conversation is over.
            case "marriage.ask" or "marriage.yes" or "marriage.no":
                break;
            case "marriage.divorce":
                await Dofus2Marriage.DivorceAsync(player);
                break;
            case "kamas" when Arg(1) != 0:
                await MoveKamasAsync(player, Arg(1));
                break;
            case "job.learn":
                await Dofus2Jobs.LearnAsync(player, Arg(1));
                break;
            case "job.forget":
                await Dofus2Jobs.ForgetAsync(player, Arg(1));
                break;
            case "spell.learn":
                await Dofus2ItemUseEffects.TeachAsync(player, Arg(1));
                break;
            case "trial.start":
                Dofus2JobTrials.Start(player, Arg(1));
                break;
            case "trial.fight":
                await Dofus2JobTrials.FightAsync(player, Arg(1), Arg(2));
                break;
            case "dopeul.fight":
                await Dofus2Dopeuls.FightAsync(player, Arg(1), Arg(2));
                break;
            case "dopeul.circuit":
                await Dofus2Quests.StartAsync(player, Dofus2Dopeuls.Round, again: true);
                break;
            case "dopeul.trial":
                await Dofus2Dopeuls.TrialAsync(player);
                break;
            case "dopeul.spend":
                Dofus2Dopeuls.Spend(player, Arg(1));
                break;
            case "stats.reset":
                await Dofus2StatReset.ResetAsync(player, Arg(1));
                break;
            case "map.go":
                await Dofus2World.TeleportAsync(player, Arg(1), Arg(2));
                break;
            case "item.give":
                if (await Dofus2Inventory.GiveAsync(player, Arg(1), Arg(2)))
                    await player.Connection.SendAsync(Dofus2Jobs.Info(0, 21, Arg(2), Arg(1)));
                break;
            case "item.take":
                await Dofus2Jobs.TakeAsync(player, Arg(1), Arg(2));
                break;
            case "xp" when Arg(1) > 0:
                long won = ServerSettings.WithBonus(Arg(1), Dofus2Rules.Current.ExperienceBonusPercent);
                await Dofus2World.GainExperienceAsync(player, won);
                await player.Connection.SendAsync(new TextInformationMessage { MsgType = 0, MsgId = 8, Parameters = [won.ToString()] });
                break;
            default:
                await AlignDoAsync(player, action);
                break;
        }
    }

    /// <summary>Kamas an NPC gives, or takes: a reply that takes them asks for them in its condition.</summary>
    private static async Task MoveKamasAsync(Dofus2Player player, int amount)
    {
        KamasUpdateMessage purse;
        lock (Dofus2Ledger.Gate) purse = Dofus2Commerce.Pay(player, Math.Max(amount, -player.Progress.Kamas));
        await player.Connection.SendAsync(purse);
        await player.Connection.SendAsync(new TextInformationMessage
        {
            MsgType = 0, MsgId = (uint)(amount > 0 ? KamasWon : KamasLost), Parameters = [Math.Abs(amount).ToString()],
        });
    }
}
