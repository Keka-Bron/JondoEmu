using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Crafts;

/// <summary>A snapshot before the action changes the ecosystem.</summary>
internal readonly record struct HarvestConditions(int Nation, Satisfaction Mood, Wanted? Wish, int Count)
{
    internal static Satisfaction MoodOf(Protector protector, Ecosystem living)
    {
        static bool Met(Wanted wish, int count) => count >= wish.Fewest && count <= wish.Most;
        int total = protector.Resources.Count + protector.Monsters.Count;
        int granted = protector.Resources.Count(w => Met(w, living.Resources.GetValueOrDefault(w.Family)))
            + protector.Monsters.Count(w => Met(w, living.Monsters.GetValueOrDefault(w.Family)));
        return total == 0 ? Satisfaction.WantsNothing : granted == 0 ? Satisfaction.None :
            granted == total ? Satisfaction.All : Satisfaction.Some;
    }

    internal static HarvestConditions From(Protector protector, Ecosystem living, ResourceKind kind)
    {
        var mood = MoodOf(protector, living);
        Wanted? wish = protector.Resources.Where(w => w.Family == (int)kind).Cast<Wanted?>().FirstOrDefault();
        return new(protector.Nation, mood, wish, living.Resources.GetValueOrDefault((int)kind));
    }

    public long Experience(long amount) => amount * (Mood switch
    {
        Satisfaction.None => 90L, Satisfaction.Some => 110L, Satisfaction.All => 130L, _ => 100L,
    }) / 100;

    public int ExtraRange(bool cut) => Wish is not { } target ? 0
        : cut && Count > target.Most ? 1 : !cut && Count < target.Fewest ? 2 : 0;

    public LawKind? Effect(bool planting)
    {
        if (Wish is not { } target)
            return null;
        if (planting ? Count < target.Fewest : Count > target.Most)
            return LawKind.Devotion;
        return (planting ? Count >= target.Most : Count <= target.Fewest) ? LawKind.Disobedience : null;
    }
}
