using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>
/// Plays the alignment quests through the real dialogs, places and quest book: goes to each NPC and map a quest
/// names, brings what can be bought or won, and settles the fights at once (the first of each kind lost, if asked to).
/// </summary>
internal sealed class AlignWalker(MsgsSeat seat, bool loses = false)
{
    private const int TestShop = 88212234;
    private static readonly string[] Never = ["align.side", "align.leaveOrder", "job.", "stats.reset", "spell.", "dungeon.", "dopeul.", "trial."];

    private sealed record Line(int Npc, int Message, int Reply, string? If, IReadOnlyList<string> Do);

    private static readonly Lazy<List<Line>> Lines = new(() =>
    {
        var lines = new List<Line>();
        foreach (var file in Directory.GetFiles(Paths.ContentFile("dofus2/dialogs"), "*.json"))
        {
            var root = JsonDocument.Parse(File.ReadAllText(file)).RootElement;
            int npc = root.GetProperty("npc").GetInt32();
            foreach (var start in root.GetProperty("start").EnumerateArray())
                lines.Add(new Line(npc, start.GetProperty("message").GetInt32(), 0, If(start), []));
            foreach (var message in root.GetProperty("messages").EnumerateObject())
                foreach (var reply in message.Value.EnumerateArray())
                    lines.Add(new Line(npc, int.Parse(message.Name), reply.GetProperty("reply").GetInt32(), If(reply),
                        reply.TryGetProperty("do", out var d) ? d.EnumerateArray().Select(a => a.GetString()!).ToList() : []));
        }
        return lines;
        static string? If(JsonElement e) => e.TryGetProperty("if", out var c) ? c.GetString() : null;
    });

    private static readonly Lazy<(HashSet<int> Items, HashSet<int> Types)> Sold = new(() =>
    {
        var items = new HashSet<int>();
        var types = new HashSet<int>();
        foreach (var shop in JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/shops.json"))).RootElement.GetProperty("shops").EnumerateArray())
        {
            if (shop.TryGetProperty("items", out var listed)) items.UnionWith(listed.EnumerateArray().Select(i => i.GetInt32()));
            if (shop.TryGetProperty("itemTypes", out var kinds) && shop.GetProperty("map").GetInt64() == TestShop)
                types.UnionWith(kinds.EnumerateArray().Select(i => i.GetInt32()));
        }
        return (items, types);
    });

    private readonly Dictionary<(int Npc, int Message, int Reply), int> _used = [];
    private readonly HashSet<string> _lost = [];
    private readonly List<string> _said = [];
    private int _round;

    public Dofus2Player Player => seat.Player;

    /// <summary>What was needed and nobody sells.</summary>
    public HashSet<int> Missing { get; } = [];

    public static bool CanBuy(int item) => Dofus2Items.Template(item) is { } template && (Sold.Value.Items.Contains(item) || Sold.Value.Types.Contains(template.TypeId));

    private static IEnumerable<(string Name, int[] Args)> Terms(string? condition) =>
        (condition ?? "").Split('&', StringSplitOptions.RemoveEmptyEntries).Where(t => !t.StartsWith('!')).Select(t => t.Split(':'))
            .Select(p => (p[0], p.Skip(1).Select(a => int.TryParse(a, out int v) ? v : 0).ToArray()));

    private static bool Names(string? text, int quest) => text is not null && Regex.IsMatch(text, $@"(align\.(next|awaits|seen|won|lost|late)|quest\.\w+|objective\.done):{quest}(\D|$)");

    /// <summary>Whether it may be offered, and was taken.</summary>
    public async Task<bool> TakeAsync(int quest)
    {
        for (int i = 0; i < 6 && !Dofus2Quests.IsActive(Player, quest); i++)
            foreach (int npc in Lines.Value.Where(l => l.Do.Contains($"quest.start:{quest}")).Select(l => l.Npc).Distinct().ToList())
                await VisitAsync(npc, quest);
        return Dofus2Quests.IsActive(Player, quest) || Dofus2Quests.IsFinished(Player, quest);
    }

    /// <summary>Plays a quest under way to its end; what is left of it when nothing moves any more.</summary>
    public async Task<string?> FinishAsync(int quest)
    {
        int still = 0;
        while (Dofus2Quests.IsActive(Player, quest))
        {
            string before = State(quest);
            await RoundAsync(quest);
            // Whoever follows is lost once: it must be found again.
            if (loses && Player.Inventory.FirstOrDefault(i => Dofus2Boosts.IsSlot(i.Position)) is { } follower && _lost.Add($"follower {follower.Gid}"))
                await Dofus2Inventory.DestroyAsync(Player, follower.Uid, 1);
            still = State(quest) == before ? still + 1 : 0;
            if (still > 8)
                return $"{quest}: step {Dofus2Quests.StepOf(Player, quest)}, objectives {string.Join(' ', Dofus2Quests.ObjectivesOf(Player, quest))}"
                    + $", missing {string.Join(' ', Missing)}, last said {string.Join(' ', _said.TakeLast(12).Distinct())}";
        }
        return null;
    }

    private string State(int quest) => $"{Dofus2Quests.StepOf(Player, quest)}|{string.Join(',', Dofus2Quests.ObjectivesOf(Player, quest))}|"
        + string.Join(',', Player.Inventory.GroupBy(i => i.Gid).OrderBy(g => g.Key).Select(g => $"{g.Key}x{g.Sum(i => i.Quantity)}"));

    private async Task RoundAsync(int quest)
    {
        _round++;
        await GatherAsync(quest);
        foreach (var spot in Dofus2AlignSpots.All.Where(s => s.Quest == quest).ToList())
        {
            if (!Dofus2Quests.Awaits(Player, quest, spot.Objective)) continue;
            if (spot.Hour.Count > 0) Dofus2AlignSpots.Hour = () => spot.Hour[0];
            foreach (var (item, count) in spot.Take) await BuyAsync(item, count);
            await BringAsync(spot.If);
            await GoAsync(spot.Map);
            await seat.HeardAsync();
            if (spot.Fight is null || Dofus2AlignFights.Battles[spot.Fight] is not { } battle) continue;
            foreach (var (item, count) in battle.Take) await BuyAsync(item, count);
            foreach (int cell in Enumerable.Range(0, 560))
            {
                Player.CellId = cell;
                if (Dofus2AlignSpots.FoeAt(Player) is not { } foe) continue;
                await SettleAsync(Player, foe, spot.Fight);
                break;
            }
        }
        var talkers = Lines.Value.Where(l => Names(l.If, quest) || l.Do.Any(d => Names(d.Replace("quest.objective", "quest.active"), quest))).Select(l => l.Npc)
            .Concat(Dofus2AlignQuests.Heards.Where(h => h.Quest == quest).Select(h => h.Npc)).Distinct().ToList();
        foreach (int npc in talkers)
        {
            if (!Dofus2Quests.IsActive(Player, quest)) return;
            await VisitAsync(npc, quest);
        }
    }

    private async Task GoAsync(long map)
    {
        Assert.True(Dofus2Maps.Exists(map), $"no map {map}");
        Player.MapId = map;
        Player.CellId = Dofus2Maps.NearestWalkable(map, 300);
        await new Dofus2AlignSpots().MapShownAsync(Player);
    }

    /// <summary>What the monsters named by the quest leave, when they can be met.</summary>
    private async Task GatherAsync(int quest)
    {
        foreach (var drop in Dofus2AlignFights.Drops.Where(d => d.Quest == quest && Dofus2Quests.Awaits(Player, quest, d.Objective)).ToList())
        {
            var met = drop.Monsters.Where(Meets).ToList();
            Assert.True(met.Count > 0, $"{quest}: none of the monsters {string.Join(' ', drop.Monsters)} can be met");
            await Dofus2AlignFights.OverAsync(Player, null, Enumerable.Repeat((met[_round % met.Count], 1), 3).ToList(), won: true);
        }
        await seat.HeardAsync();
    }

    private static readonly Dictionary<int, bool> _met = [];

    /// <summary>It wanders somewhere, lives in a dungeon or is one of the quests' own foes.</summary>
    public static bool Meets(int monster) => _met.TryGetValue(monster, out bool met) ? met : _met[monster] =
        Dofus2Monsters.HauntOf(monster) is not null || Dofus2AlignFights.Battles.Values.Any(b => b.Foes.Any(f => f.Monster == monster))
        || Regex.IsMatch(File.ReadAllText(Paths.ContentFile("dofus2/dungeons.json")), $@"\[\s*{monster}\s*,\s*\d+\s*\]");

    private async Task BuyAsync(int item, int count)
    {
        int need = count - Dofus2AlignFights.Held(Player, item);
        if (need <= 0) return;
        if (!CanBuy(item))
        {
            Missing.Add(item);
            return;
        }
        await Dofus2Inventory.GiveAsync(Player, item, need);
    }

    /// <summary>Sees to what a condition asks of the character: items, clothes, souls, the hour, the money.</summary>
    private async Task BringAsync(string? condition)
    {
        foreach (var (name, args) in Terms(condition))
            switch (name)
            {
                case "item": await BuyAsync(args[0], args[1]); break;
                case "align.hour": Dofus2AlignSpots.Hour = () => args[0]; break;
                case "kamas": Player.Progress.Kamas = Math.Max(Player.Progress.Kamas, args[0]); break;
                case "align.worn" when Player.Inventory.All(i => i.Gid != args[0] || i.Position == Dofus2Items.Bag):
                    await BuyAsync(args[0], 1);
                    if (Player.Inventory.FirstOrDefault(i => i.Gid == args[0]) is { } worn) worn.Position = 0;
                    break;
                case "align.souls" when Player.Inventory.All(i => Dofus2Captures.SoulsIn(i).All(s => s.Value != args[0])):
                    Assert.True(Meets(args[0]), $"monster {args[0]} cannot be captured");
                    Player.Inventory.Add(new Dofus2Item
                    {
                        Uid = Player.Inventory.Select(i => i.Uid).DefaultIfEmpty(1).Max() + 1_000_000, Gid = 7010, Quantity = 1,
                        Effects = Enumerable.Repeat((Dofus2Captures.SoulEffect, args[0] * 16 + 1), args[1]).ToList(),
                    });
                    break;
            }
    }

    private async Task VisitAsync(int npc, int quest)
    {
        var places = Dofus2Npcs.PlacesOf(npc);
        Assert.True(places.Count > 0, $"{quest}: NPC {npc} stands nowhere");
        foreach (var (map, one) in places)
        {
            var mine = Lines.Value.Where(l => l.Npc == npc && (Names(l.If, quest) || l.Do.Any(d => Names(d, quest)))).ToList();
            foreach (var line in mine.Where(l => Terms(l.If).Where(t => t.Name == "align.awaits").All(t => Dofus2Quests.Awaits(Player, t.Args[0], t.Args[1]))))
                await BringAsync(line.If);
            foreach (var heard in Dofus2AlignQuests.Heards.Where(h => h.Npc == npc && h.Quest == quest && h.Objectives.Any(o => Dofus2Quests.Awaits(Player, quest, o))))
            {
                foreach (var (item, count) in heard.Take) await BuyAsync(item, count);
                await BringAsync(heard.If);
            }
            await GoAsync(map);
            await seat.HeardAsync();
            await TalkAsync(one, quest);
        }
    }

    private async Task TalkAsync(Dofus2Npcs.Npc npc, int quest)
    {
        var heard = await seat.DoAsync(new NpcGenericActionRequestMessage { NpcId = npc.ActorId, NpcActionId = 3, NpcMapId = (int)Player.MapId });
        for (int i = 0; i < 25 && heard.OfType<NpcDialogQuestionMessage>().LastOrDefault() is { } question && Player.Dialog != 0; i++)
        {
            int message = (int)question.MessageIdValue;
            var may = Lines.Value.Where(l => l.Npc == npc.NpcId && l.Message == message && l.Reply > 0 && question.VisibleReplies.Contains((uint)l.Reply)
                    && Dofus2Npcs.Meets(Player, l.If)
                    && !l.Do.Any(d => Never.Any(d.StartsWith) || (d.StartsWith("quest.start:") && d != $"quest.start:{quest}" && !Sequel(d))))
                .OrderBy(l => _used.GetValueOrDefault((npc.NpcId, message, l.Reply))).ThenByDescending(l => Names(l.If, quest)).ToList();
            _said.Add($"{npc.NpcId}@{Player.MapId}:{message}/{(may.Count > 0 ? may[0].Reply : 0)}");
            if (may.Count == 0) break;
            var line = may[0];
            _used[(npc.NpcId, message, line.Reply)] = _used.GetValueOrDefault((npc.NpcId, message, line.Reply)) + 1;
            string? fight = line.Do.FirstOrDefault(d => d.StartsWith("align.fight:"))?[12..];
            if (fight is not null)
                foreach (var (item, count) in Dofus2AlignFights.Battles[fight].Take) await BuyAsync(item, count);
            heard = await seat.DoAsync(new NpcDialogReplyMessage { ReplyId = (uint)line.Reply });
        }
        if (Player.Dialog != 0) await Dofus2Npcs.CloseAsync(Player);
        await seat.HeardAsync();

        static bool Sequel(string start) => Dofus2AlignQuests.All.GetValueOrDefault(int.Parse(start[12..])) is { Sequel: true };
    }

    /// <summary>In place of the fight itself.</summary>
    public Task SettleAsync(Dofus2Player player, Dofus2MonsterGroup group) =>
        SettleAsync(player, group, string.Join(',', group.Monsters.Select(m => m.Kind.Id)));

    private async Task SettleAsync(Dofus2Player player, Dofus2MonsterGroup group, string name)
    {
        bool mustLose = Dofus2AlignFights.Battles.Values.Any(b => b.Won is null && b.Lost is var (quest, objective) && Dofus2Quests.Awaits(player, quest, objective));
        bool won = !mustLose && (!loses || !_lost.Add(name));
        await Dofus2Boosts.AfterFightAsync(player);
        await Dofus2AlignFights.OverAsync(player, group, won ? group.Monsters.Select(m => (m.Kind.Id, m.Grade)).ToList() : [], won);
    }
}
