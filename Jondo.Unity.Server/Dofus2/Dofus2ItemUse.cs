using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Using an item: its criteria, then its effects one by one (<see cref="Dofus2ItemUseEffects"/>), then the item
/// itself, which goes when it did something and is not a book or a key.
/// </summary>
internal static class Dofus2ItemUse
{
    private const string Tag = "items";

    /// <summary>One use: who, on whom, where, and what it has brought so far.</summary>
    internal sealed class Use
    {
        public required Dofus2Player Player { get; init; }
        public required Dofus2Player Target { get; init; }
        public required Dofus2ItemTemplate Template { get; init; }
        public required int Cell { get; init; }

        /// <summary>The stack used, for the items that carry something of their own.</summary>
        public Dofus2Item? Item { get; init; }

        /// <summary>The item goes away with the use.</summary>
        public bool Spent { get; set; }

        /// <summary>It did something, even if the item stays (a document opened).</summary>
        public bool Done { get; set; }

        /// <summary>Why it did nothing, for the first effect that had a reason.</summary>
        public NetworkMessage? Refusal { get; set; }

        /// <summary>Numbers to tell once, added up over several uses: the information line to its total.</summary>
        public Dictionary<int, long> Gains { get; } = [];

        public List<NetworkMessage> Messages { get; } = [];

        /// <summary>The monsters it has called, for one group.</summary>
        public List<(Dofus2MonsterKind Kind, int Grade)>? Called { get; set; }

        /// <summary>What waits until the item has been spent and the sheet sent (a journey, a fight, items given).</summary>
        public List<Func<Task>> After { get; } = [];

        public void Gain(int line, long amount)
        {
            Gains[line] = Gains.GetValueOrDefault(line) + amount;
            Spent = Done = true;
        }

        public void Refuse(int type, int line, params object[] values) => Refusal ??= Dofus2Belongings.Line(type, line, values);
    }

    /// <summary>
    /// The effects a use goes by: the client's when it has any this server knows how to apply, else the ones the 3.x
    /// data gives the same item (2.7.6 leaves those lists empty: the server alone knew them).
    /// </summary>
    public static IReadOnlyList<Dofus2EffectLine> LinesOf(Dofus2ItemTemplate template)
    {
        if (template.Lines.Any(l => Dofus2ItemUseEffects.Applies(l.Id))) return template.Lines;
        var later = DatabaseManager.GetItemEffectsData(DatabaseManager.GetItemTemplatePossibleEffects(template.Id))
            .Select(e => new Dofus2EffectLine(e.EffectId, e.DiceNum, e.DiceSide, e.Value)).ToList();
        if (!later.Any(l => Dofus2ItemUseEffects.Applies(l.Id)) && Dofus2ItemNames.LineOf(template.Id) is { } named) return [named];
        return later.Count == 0 ? template.Lines : later;
    }

    public static async Task UseAsync(Dofus2Player player, long uid, int quantity = 1, int cell = -1, long target = 0)
    {
        if (player.Inventory.FirstOrDefault(i => i.Uid == uid) is not { } item) return;
        if (Refusal(player, item, cell, target) is { } refusal)
        {
            await player.Connection.SendAsync(refusal);
            return;
        }
        var template = Dofus2Items.Template(item.Gid)!;
        if (Dofus2ItemEffects.IsBoost(template))
        {
            await Dofus2Boosts.PutOnAsync(player, item);
            return;
        }

        if (await Dofus2Wraps.OpenAsync(player, item)) return;
        var souls = Dofus2Captures.SoulsIn(item);
        if (souls.Count > 0 && !Dofus2Captures.MayCall(player.MapId))
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 13));
            return;
        }

        var whom = target != 0 ? Dofus2World.OnMap(player.MapId, target)! : player;
        var lines = souls.Count > 0 ? souls : LinesOf(template);
        var use = new Use { Player = player, Target = whom, Template = template, Cell = cell >= 0 ? cell : whom.CellId, Item = item };
        int times = lines.All(l => Dofus2ItemUseEffects.Repeats(l.Id)) ? Math.Clamp(quantity, 1, item.Quantity) : 1, spent = 0;
        for (int i = 0; i < times; i++)
        {
            // A scroll that gives up to so many points stops there, with the rest of the stack kept.
            if (i > 0 && !Dofus2ItemCriteria.Meets(player, template)) break;
            use.Spent = false;
            foreach (var line in lines) Dofus2ItemUseEffects.Apply(use, line);
            if (!use.Spent) break;
            spent++;
        }
        if (!use.Done)
        {
            if (!await Dofus2QuestWatch.ItemUsedAsync(player, item.Gid)) await player.Connection.SendAsync(use.Refusal ?? Dofus2Belongings.Line(1, 230));
            return;
        }

        foreach (var (line, amount) in use.Gains)
        {
            var told = Dofus2Belongings.Line(0, line, amount);
            use.Messages.Add(told);
            if (whom != player) await whom.Connection.SendAsync(told);
        }
        player.Progress.Save();
        if (spent > 0) Dofus2Inventory.Take(player, item, spent, use.Messages);
        use.Messages.Add(Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        use.Messages.Add(Dofus2World.WeightOf(player));
        use.Messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. use.Messages]);
        await Dofus2Social.RestAsync(player);
        if (whom != player) await whom.Connection.SendAsync(Dofus2World.StatsOf(whom, whom.Life, whom.ActionPoints, whom.MovementPoints));
        if (use.Gains.ContainsKey(1)) await Dofus2Parties.ShowLifeAsync(whom);
        foreach (var after in use.After) await after();
        await Dofus2QuestWatch.ItemUsedAsync(player, template.Id);
        Dofus2Log.Info(Tag, $"character {player.Character.Id} uses item {template.Id} x{Math.Max(1, spent)}");
    }

    /// <summary>What stands in the way of a use before looking at what the item does.</summary>
    private static NetworkMessage? Refusal(Dofus2Player player, Dofus2Item item, int cell, long target)
    {
        if (player.Fight is not null) return Dofus2Belongings.Line(1, 91);
        if (Dofus2Items.Template(item.Gid) is not { } template || item.Position != Dofus2Items.Bag) return Dofus2Belongings.Line(1, 230);
        if (!template.Usable && !template.Targetable) return Dofus2Belongings.Line(1, 230);
        if (Dofus2Trades.Busy(player) || player.Dialog != 0) return Dofus2Belongings.Line(1, 230);
        if (cell >= Dofus2Ground.CellCount || (target != 0 && (!template.Targetable || Dofus2World.OnMap(player.MapId, target) is null)))
            return Dofus2Belongings.Line(1, 230);
        return Dofus2ItemCriteria.Meets(player, template) ? null : Dofus2Belongings.Line(1, 1);
    }

    // ----- emotes ---------------------------------------------------------------------------------------------

    public static bool HasEmote(Dofus2Player player, int emote) =>
        Jondo.Unity.World.Emotes.EmoteRules.Starting.Contains(emote) || DatabaseManager.LoadEmotes(player.Character.Id).Contains(emote);
}
