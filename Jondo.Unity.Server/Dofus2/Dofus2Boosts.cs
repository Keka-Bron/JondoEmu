using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// Items that act by themselves for a number of fights from a slot of their own next to the inventory: food, blessings,
/// curses, transformations, followers. Each new one takes the place of the one before.
/// </summary>
internal static class Dofus2Boosts
{
    private const int FirstSlot = 20, LastSlot = 27, FollowerSlot = 27;

    private const int ChangeLook = 149, MonsterLook = 197, Follower = 148;

    public static bool IsSlot(int position) => position is >= FirstSlot and <= LastSlot;

    /// <summary>What an NPC can ask for or take: what is in the bag, and those that go straight to a slot (followers).</summary>
    internal static bool InHand(Dofus2Item item) => item.Position == Dofus2Items.Bag || IsSlot(item.Position);

    /// <summary>The slots of a boost (CharacterInventoryPositionEnum) by its super type.</summary>
    private static int[] SlotsOf(Dofus2ItemTemplate template) => template.SuperType switch
    {
        15 => [20], 16 => [21], 17 => [22, 23], 18 => [24, 25], 19 => [26], 20 => [FollowerSlot], _ => [],
    };

    /// <summary>One of a stack in the bag goes to its slot.</summary>
    public static async Task PutOnAsync(Dofus2Player player, Dofus2Item item)
    {
        var messages = new List<NetworkMessage>();
        bool put = Dofus2Ledger.Together(() =>
        {
            if (item.Quantity <= 0 || !player.Inventory.Contains(item)) return false;
            var one = Dofus2Items.Insert(player.Character.Id, item.Gid, 1, SlotFor(player, item.Gid, messages), [.. item.Effects]);
            Dofus2Inventory.Take(player, item, 1, messages);
            Add(player, one, messages);
            return true;
        }, player);
        if (put) await SendAsync(player, messages, looks: true);
    }

    /// <summary>A new one, straight to its slot.</summary>
    public static async Task<bool> GiveAsync(Dofus2Player player, int gid)
    {
        var messages = new List<NetworkMessage>();
        if (!Give(player, gid, messages)) return false;
        await SendAsync(player, messages, looks: true);
        return true;
    }

    /// <summary>The same without telling: the caller sends the messages with <see cref="SendAsync"/>.</summary>
    internal static bool Give(Dofus2Player player, int gid, List<NetworkMessage> messages)
    {
        if (Dofus2Items.Template(gid) is not { } template) return false;
        Dofus2Ledger.Together(() => Add(player,
            Dofus2Items.Insert(player.Character.Id, gid, 1, SlotFor(player, gid, messages), Dofus2ItemEffects.Fresh(template)), messages), player);
        return true;
    }

    /// <summary>The slot a boost takes: the one the same boost has, a free one, or the first. What was there goes.</summary>
    private static int SlotFor(Dofus2Player player, int gid, List<NetworkMessage> messages)
    {
        int[] slots = SlotsOf(Dofus2Items.Template(gid)!);
        var there = player.Inventory.FirstOrDefault(i => i.Gid == gid && IsSlot(i.Position));
        int slot = there?.Position ?? slots.FirstOrDefault(s => player.Inventory.All(i => i.Position != s), slots[0]);
        there ??= player.Inventory.FirstOrDefault(i => i.Position == slot);
        if (there is not null) Dofus2Inventory.Take(player, there, there.Quantity, messages);
        return slot;
    }

    private static void Add(Dofus2Player player, Dofus2Item one, List<NetworkMessage> messages)
    {
        player.Inventory.Add(one);
        messages.Add(new ObjectAddedMessage { Object = one.ToObjectItem() });
    }

    internal static async Task SendAsync(Dofus2Player player, List<NetworkMessage> messages, bool looks)
    {
        player.FitLife();
        messages.Add(Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints));
        messages.Add(Dofus2World.WeightOf(player));
        messages.AddRange(Dofus2ShortcutBars.Follow(player));
        await player.Connection.SendAsync([.. messages]);
        if (looks) await Dofus2World.ShowAgainAsync(player);
    }

    /// <summary>A fight is over: every boost counted in fights has one less, and those at none are gone.</summary>
    public static async Task AfterFightAsync(Dofus2Player player)
    {
        var messages = new List<NetworkMessage>();
        bool gone = false;
        foreach (var boost in player.Inventory.Where(i => IsSlot(i.Position)).ToList())
        {
            int left = Dofus2ItemEffects.Get(boost, Dofus2ItemEffects.FightsLeft);
            if (left <= 0) continue;
            if (left == 1)
            {
                gone = true;
                Dofus2Inventory.Take(player, boost, boost.Quantity, messages);
                continue;
            }
            Dofus2ItemEffects.Set(boost, Dofus2ItemEffects.FightsLeft, left - 1);
            Dofus2Items.Update(boost);
            messages.Add(new ObjectModifiedMessage { Object = boost.ToObjectItem() });
        }
        if (messages.Count > 0) await SendAsync(player, messages, gone);
    }

    // ----- looks ----------------------------------------------------------------------------------------------

    /// <summary>The look a transformation, or a worn item that disguises, gives instead of the character's own, or null.</summary>
    public static EntityLook? LookOf(IEnumerable<Dofus2Item> inventory)
    {
        foreach (var boost in inventory.Where(i => (IsSlot(i.Position) || i.Position is >= 0 and <= 15) && i.Position != FollowerSlot))
        {
            if (Dofus2Items.Template(boost.Gid) is not { } template) continue;
            foreach (var line in Dofus2ItemUse.LinesOf(template))
            {
                if (line.Id == ChangeLook && Dofus2Disguises.LookOf(boost.Gid) is { } body) return body;
                if (line.Id == MonsterLook && Dofus2Monsters.Kind(line.Num)?.Look is { } monster) return monster;
            }
        }
        return null;
    }

    /// <summary>What walks behind the character. The first number says of whom the look is: 1 an NPC's, 2 a monster's.</summary>
    public static List<EntityLook> Followers(Dofus2Player player) =>
        player.Inventory.Where(i => i.Position == FollowerSlot).Select(i => Dofus2Items.Template(i.Gid)).OfType<Dofus2ItemTemplate>()
            .SelectMany(t => Dofus2ItemUse.LinesOf(t)).Where(l => l.Id == Follower)
            .Select(l => l.Num switch { 1 => Dofus2Npcs.LookOf(l.Value), 2 => Dofus2Monsters.Kind(l.Value)?.Look, _ => null })
            .OfType<EntityLook>().ToList();
}
