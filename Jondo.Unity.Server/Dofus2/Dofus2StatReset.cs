using System.Linq;
using System.Threading.Tasks;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// The two powers of the dopeul masters, of the masters who read a magic orb and of the fairy of Incarnam. The first
/// takes every characteristic back to a newcomer's, scrolls included; the second only undoes what is above 101.
/// </summary>
internal static class Dofus2StatReset
{
    /// <summary>"You have just recovered %1 characteristic points" (InfoMessages.d2o).</summary>
    private const int Recovered = 23;

    private const int PointsPerLevel = 5;

    /// <summary>The effects of the scrolls, one for each characteristic.</summary>
    private const int FirstScroll = 606, LastScroll = 611;

    /// <summary>Whether some characteristic is above a base value.</summary>
    public static bool Raised(Dofus2Player player, int above) =>
        Dofus2Spells.StatFields.Keys.Any(stat => Dofus2World.StatRef(player.Progress, stat) > above);

    /// <summary>Takes down to a base value the characteristics above it, and gives back their points.</summary>
    public static async Task ResetAsync(Dofus2Player player, int floor)
    {
        if (!Raised(player, floor)) return;
        var progress = player.Progress;
        int before = progress.StatsPoints;
        foreach (int stat in Dofus2Spells.StatFields.Keys)
        {
            ref int value = ref Dofus2World.StatRef(progress, stat);
            if (value <= floor) continue;
            if (floor > 0) progress.StatsPoints += CostOf(player.Character.Breed, stat, floor, value);
            value = floor;
        }
        // Scrolls raise a characteristic for nothing: from zero, what comes back is what the levels gave.
        if (floor == 0)
        {
            progress.StatsPoints = PointsPerLevel * (player.Level - 1);
            // And their count starts again: a scroll is refused past a number of points taken from its kind ("Cs<25").
            var extras = Dofus2CharacterExtras.Of(player.Character.Id);
            for (int effect = FirstScroll; effect <= LastScroll; effect++) extras.Scrolled.Remove(effect);
            extras.Save();
        }
        player.FitLife();
        progress.Save();
        await player.Connection.SendAsync(
            Dofus2World.StatsOf(player, player.Life, player.ActionPoints, player.MovementPoints),
            Dofus2Jobs.Info(0, Recovered, progress.StatsPoints - before));
        await Dofus2Wearing.CheckAsync(player);
        await Dofus2Social.RestAsync(player);
    }

    /// <summary>What raising a characteristic from one base value to another costs a class.</summary>
    internal static int CostOf(int breed, int stat, int from, int to)
    {
        int points = 0;
        while (from < to)
        {
            var (cost, gain) = Dofus2Spells.StatCost(breed, stat, from);
            points += cost;
            from += gain;
        }
        return points;
    }
}
