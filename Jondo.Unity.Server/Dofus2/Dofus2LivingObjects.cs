using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Living objects: put on a worn item they lend it their look, eat other items of the same kind, grow through twenty
/// levels (each one more look) and talk. What one is made of is kept in its host's effects 970 to 974.
/// </summary>
internal static class Dofus2LivingObjects
{
    public const int Lean = 0, Satisfied = 1, Fat = 2;

    private const int RefusedFood = 8, LevelTooLow = 7;

    /// <summary>The client's own steps (LivingObjectSkinWrapper / LivingObject.LEVEL_STEP).</summary>
    private static readonly int[] Steps = [0, 10, 21, 33, 46, 60, 75, 91, 108, 126, 145, 165, 186, 208, 231, 255, 280, 306, 333, 361];

    /// <summary>The type of item each one lives on: the client's data does not say it, their names and pictures do.</summary>
    private static readonly Dictionary<int, int> Categories = new()
    {
        [9233] = 17, [9234] = 16, [9255] = 1, [9256] = 9, [12424] = 16, [12425] = 17, [12426] = 10, [12427] = 11,
        [13210] = 11, [13211] = 17, [13212] = 10, [13213] = 16,
    };

    /// <summary>The first of the twenty looks of those that show on the character (hats and capes).</summary>
    private static readonly Dictionary<int, int> FirstLook = new()
    {
        [9234] = 1136, [9233] = 1116, [12425] = 1470, [12424] = 1490, [13211] = 1688, [13213] = 1708,
    };

    private static readonly int[] States =
    [
        Dofus2ItemEffects.LivingGid, Dofus2ItemEffects.Mood, Dofus2ItemEffects.Skin, Dofus2ItemEffects.Category,
        Dofus2ItemEffects.LivingExperience, Dofus2ItemEffects.LastMeal,
    ];

    public static int CategoryOf(int gid) => Categories.GetValueOrDefault(gid);

    /// <summary>The living object on an item, or 0.</summary>
    public static int LivingOn(Dofus2Item item) => Dofus2ItemEffects.Get(item, Dofus2ItemEffects.LivingGid);

    public static int LevelOf(int experience) => Math.Max(1, Array.FindLastIndex(Steps, s => experience >= s) + 1);

    /// <summary>What an item draws on the character: its living object's look, or its own.</summary>
    public static int SkinOf(Dofus2Item item) => FirstLook.TryGetValue(LivingOn(item), out int first)
        ? first + Math.Clamp(Dofus2ItemEffects.Get(item, Dofus2ItemEffects.Skin, 1), 1, Steps.Length) - 1
        : Dofus2Items.SkinOf(item.Gid);

    /// <summary>A living object dropped on a slot joins the item worn there.</summary>
    public static async Task AssociateAsync(Dofus2Player player, Dofus2Item living, int position)
    {
        var host = player.Inventory.FirstOrDefault(i => i.Position == position && position != Dofus2Items.Bag);
        NetworkMessage? refusal =
            Dofus2Items.Template(living.Gid) is { } template && template.Level > player.Level ? new ObjectErrorMessage { Reason = LevelTooLow }
            : host is null || Dofus2Items.Template(host.Gid)?.TypeId != CategoryOf(living.Gid) || LivingOn(host) != 0 ? Dofus2Belongings.Line(1, 161)
            : Dofus2ItemEffects.IsLinked(host) ? Dofus2Belongings.Line(1, 162) : null;
        if (refusal is not null)
        {
            await player.Connection.SendAsync(refusal);
            return;
        }
        var messages = new List<NetworkMessage>();
        Dofus2Ledger.Together(() =>
        {
            host!.Effects.Add((Dofus2ItemEffects.LivingGid, living.Gid));
            foreach (int state in States.Skip(1)) Dofus2ItemEffects.Set(host, state, Dofus2ItemEffects.Get(living, state));
            Dofus2Items.Update(host);
            Dofus2Inventory.Take(player, living, 1, messages);
        }, player);
        await ModifiedAsync(player, host!, messages);
    }

    public static async Task DissociateAsync(Dofus2Player player, long uid)
    {
        if (Host(player, uid) is not { } host) return;
        var messages = new List<NetworkMessage>();
        host = Dofus2Ledger.Together(() =>
        {
            var one = Dofus2Items.Single(player.Character.Id, player.Inventory, host, messages);
            var effects = States.Skip(1).Select(s => (s, Dofus2ItemEffects.Get(one, s))).ToList();
            var living = Dofus2Items.Insert(player.Character.Id, LivingOn(one), 1, Dofus2Items.Bag, effects);
            player.Inventory.Add(living);
            one.Effects.RemoveAll(e => States.Contains(e.EffectId));
            Dofus2Items.Update(one);
            messages.Add(new ObjectAddedMessage { Object = living.ToObjectItem() });
            return one;
        }, player);
        await ModifiedAsync(player, host, messages);
    }

    public static async Task ChangeSkinAsync(Dofus2Player player, long uid, int skin)
    {
        if (Host(player, uid) is not { } host || skin < 1
            || skin > LevelOf(Dofus2ItemEffects.Get(host, Dofus2ItemEffects.LivingExperience))) return;
        Dofus2ItemEffects.Set(host, Dofus2ItemEffects.Skin, skin);
        Dofus2Items.Update(host);
        await ModifiedAsync(player, host, []);
    }

    private static Dofus2Item? Host(Dofus2Player player, long uid) =>
        player.Fight is null && player.Inventory.FirstOrDefault(i => i.Uid == uid) is { } item && LivingOn(item) != 0 ? item : null;

    private static async Task ModifiedAsync(Dofus2Player player, Dofus2Item host, List<NetworkMessage> messages)
    {
        messages.Add(new ObjectModifiedMessage { Object = host.ToObjectItem() });
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
        if (host.Position != Dofus2Items.Bag) await Dofus2World.ShowLookAsync(player);
    }

    // ----- eating ---------------------------------------------------------------------------------------------

    /// <summary>What a meal does, by the hours since the last: the experience it gives and the mood after it; null refuses it.</summary>
    internal static (int Experience, int Mood)? Meal(int mood, int minutesSince, int foodLevel)
    {
        if (minutesSince < 12 * 60) return mood == Fat ? null : (0, Fat);
        return (Math.Max(1, foodLevel / 10), Satisfied);
    }

    public static async Task FeedAsync(Dofus2Player player, Dofus2Item host, Dofus2Item food)
    {
        if (food.Position != Dofus2Items.Bag || food == host || LivingOn(food) != 0
            || Dofus2Items.Template(food.Gid) is not { } template || template.TypeId != Dofus2ItemEffects.Get(host, Dofus2ItemEffects.Category))
        {
            await player.Connection.SendAsync(new ObjectErrorMessage { Reason = RefusedFood });
            return;
        }
        int now = Dofus2ItemEffects.Now();
        if (Meal(Dofus2ItemEffects.Get(host, Dofus2ItemEffects.Mood), now - Dofus2ItemEffects.Get(host, Dofus2ItemEffects.LastMeal), template.Level)
            is not var (experience, mood))
        {
            await player.Connection.SendAsync(Dofus2Belongings.Line(1, 163));
            return;
        }
        var messages = new List<NetworkMessage>();
        host = Dofus2Ledger.Together(() =>
        {
            var one = Dofus2Items.Single(player.Character.Id, player.Inventory, host, messages);
            int before = Dofus2ItemEffects.Get(one, Dofus2ItemEffects.LivingExperience);
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.LivingExperience, Math.Min(before + experience, Steps[^1]));
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.Mood, mood);
            Dofus2ItemEffects.Set(one, Dofus2ItemEffects.LastMeal, now);
            Dofus2Items.Update(one);
            Dofus2Inventory.Take(player, food, 1, messages);
            return one;
        }, player);
        await ModifiedAsync(player, host, messages);
    }

    /// <summary>Three days without a meal and it is thin.</summary>
    public static void Starve(IEnumerable<Dofus2Item> items)
    {
        foreach (var item in items.Where(i => LivingOn(i) != 0 && Dofus2ItemEffects.Get(i, Dofus2ItemEffects.Mood) != Lean))
        {
            if (Dofus2ItemEffects.Now() - Dofus2ItemEffects.Get(item, Dofus2ItemEffects.LastMeal) < 3 * 24 * 60) continue;
            Dofus2ItemEffects.Set(item, Dofus2ItemEffects.Mood, Lean);
            Dofus2Items.Update(item);
        }
    }

    // ----- talking --------------------------------------------------------------------------------------------

    /// <summary>The client picks what its living object says; the server passes it on to the map.</summary>
    public static Task TalkAsync(Dofus2Player player, LivingObjectMessageRequestMessage said) =>
        player.Inventory.FirstOrDefault(i => i.Uid == said.LivingObject) is not { Position: not Dofus2Items.Bag } host || LivingOn(host) == 0
        || player.Fight is not null
            ? Task.CompletedTask
            : Dofus2World.BroadcastAsync(player.MapId, new LivingObjectMessageMessage
            {
                MsgId = said.MsgId, TimeStamp = (uint)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), Owner = player.Character.Name,
                ObjectGenericId = (uint)LivingOn(host),
            });
}
