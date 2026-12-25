using Jondo.Dofus2.Protocol;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The hunt between the two cities: a blank scroll used on an enemy becomes scrolls that find that enemy again, and an
/// execution order names a target of its own and is over when one of the two has beaten the other.
/// </summary>
internal static class Dofus2Bounties
{
    // Effects.d2o: the marks of a scroll with a target.
    public const int Side = 960, Rank = 961, Level = 962, Target = 964;

    public const int ExecutionOrder = 10085, MercenaryScroll = 9995;

    /// <summary>CompassTypeEnum.COMPASS_TYPE_PVP_SEEK.</summary>
    private const uint Compass = 3;

    /// <summary>How many levels an order's target may be from the hunter.</summary>
    private const int LevelsApart = 20;

    private static List<(int EffectId, int Value)> MarksOf(Dofus2Player target) =>
    [
        (Side, Dofus2Alignment.SideOf(target)), (Rank, (int)Dofus2Alignment.Of(target).AlignmentGrade), (Level, target.Level),
        (Target, Dofus2JobStore.SignatureOf(target.Character.Name)),
    ];

    private static bool IsEnemy(Dofus2Player hunter, Dofus2Player target)
    {
        int mine = Dofus2Alignment.SideOf(hunter), theirs = Dofus2Alignment.SideOf(target);
        return target != hunter && theirs is Dofus2Alignment.Bonta or Dofus2Alignment.Brakmar && theirs != mine;
    }

    /// <summary>A blank scroll on somebody: it goes, and its linked scrolls come, all for the same target.</summary>
    public static void Mark(Dofus2ItemUse.Use use, Dofus2EffectLine line)
    {
        // Whoever marks for a mercenary needs no city; the scrolls of the cities are for the other one's people.
        bool valid = line.Value == MercenaryScroll ? use.Target != use.Player : IsEnemy(use.Player, use.Target);
        if (!valid)
        {
            use.Refuse(1, 238);
            return;
        }
        use.Spent = use.Done = true;
        var scroll = new Dofus2Item { Gid = line.Value, Quantity = 1, Effects = MarksOf(use.Target) };
        use.After.Add(async () =>
        {
            var (item, created) = Dofus2Items.Receive(use.Player.Character.Id, use.Player.Inventory, scroll, line.Num);
            await use.Player.Connection.SendAsync(created ? new ObjectAddedMessage { Object = item.ToObjectItem() }
                : new ObjectQuantityMessage { ObjectUID = (uint)item.Uid, Quantity = (uint)item.Quantity },
                Dofus2World.WeightOf(use.Player), Dofus2Belongings.Line(0, 21, line.Num, line.Value));
        });
    }

    /// <summary>
    /// Where the target is, on the compass and the map. A linked scroll finds it once; an order names its target the
    /// first time and lasts until the fight.
    /// </summary>
    public static void Locate(Dofus2ItemUse.Use use)
    {
        var (player, item) = (use.Player, use.Item!);
        bool order = item.Gid == ExecutionOrder;
        int name = Dofus2ItemEffects.Get(item, Target);
        if (name == 0 && order)
        {
            var enemies = Dofus2World.Online.Where(p => p.InWorld && IsEnemy(player, p) && !Dofus2Social.Of(p).Invisible
                && Math.Abs(p.Level - player.Level) <= LevelsApart).ToList();
            if (enemies.Count > 0)
            {
                foreach (var (effect, value) in MarksOf(enemies[Random.Shared.Next(enemies.Count)])) Dofus2ItemEffects.Set(item, effect, value);
                Dofus2Items.Update(item);
                use.Messages.Add(new ObjectModifiedMessage { Object = item.ToObjectItem() });
                name = Dofus2ItemEffects.Get(item, Target);
            }
        }
        var target = name == 0 ? null : Dofus2World.Named(Dofus2JobStore.NameOf(name));
        if (target is not { InWorld: true })
        {
            use.Refuse(1, 198);
            return;
        }
        if (Dofus2Social.Of(target).Invisible)
        {
            use.Refuse(1, 202);
            return;
        }
        var (x, y) = Dofus2Interactives.PositionOf(target.MapId);
        use.Done = true;
        use.Spent = !order;
        use.Messages.Add(new CompassUpdatePvpSeekMessage
        {
            Type = Compass, WorldX = x, WorldY = y, MemberId = (uint)target.ActorId, MemberName = target.Character.Name,
        });
    }

    /// <summary>An aggression is over: the orders between the two sides are, too.</summary>
    public static async Task SettleAsync(IReadOnlyList<Dofus2Player> winners, IReadOnlyList<Dofus2Player> losers)
    {
        foreach (var player in winners.Concat(losers))
        {
            var others = (winners.Contains(player) ? losers : winners).Select(p => p.Character.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var order in player.Inventory.Where(i => i.Gid == ExecutionOrder && Dofus2ItemEffects.Get(i, Target) is > 0 and var name
                         && others.Contains(Dofus2JobStore.NameOf(name))).ToList())
            {
                var messages = new List<NetworkMessage>();
                Dofus2Inventory.Take(player, order, 1, messages);
                messages.Add(new CompassResetMessage { Type = Compass });
                messages.Add(Dofus2Belongings.Line(0, winners.Contains(player) ? 175 : 179));
                await player.Connection.SendAsync([.. messages]);
            }
        }
    }
}
