using Jondo.Unity.Protocol.Game;
using Jondo.Unity.Server.Managers;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Server.Network;

internal static class BreedingMessages
{
    internal static PaddockRideData Ride(Stable.StoredRide ride)
    {
        var e = ride.Effects;
        return new(checked((int)Rides.ExperienceOf(e)), ItemEffectMessages.FromCatalogue.Effects(e.Where(v => !Rides.IsRideEffect(v.Effect)), itemId: ride.Gid),
            Rides.LevelOf(e), Rides.IsMale(e), Rides.NameOf(e) ?? "",
            [new(PaddockRideGauge.Love, Rides.GaugeOf(e, Rides.Love)), new(PaddockRideGauge.Maturity, Rides.GaugeOf(e, Rides.Maturity)),
             new(PaddockRideGauge.Stamina, Rides.GaugeOf(e, Rides.Stamina))], Rides.IsSenile(e), Rides.CapacitiesOf(e).Select(Capacity).ToArray(),
            !Rides.IsFertile(e), Rides.MoodOf(e), Breeding.RideByItem(ride.Gid)?.Id ?? 0);
    }

    internal static Dictionary<string, PaddockRideData> RidesById(IEnumerable<Stable.StoredRide> rides) => rides.ToDictionary(r => r.Uid.ToString(), Ride);

    private static PaddockRideCapacity Capacity(int id) => id switch
    {
        Rides.Chameleon => PaddockRideCapacity.Chameleon, Rides.Reproducer => PaddockRideCapacity.Reproducer,
        Rides.Wise => PaddockRideCapacity.Wise, Rides.Tough => PaddockRideCapacity.Tough,
        Rides.Lover => PaddockRideCapacity.Lover, Rides.Grower => PaddockRideCapacity.Grower,
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    internal static PaddockGauge Gauge(int id) => id switch
    {
        Stable.Slapper => PaddockGauge.Slapper, Stable.Patter => PaddockGauge.Patter, Stable.Blaster => PaddockGauge.Blaster,
        Stable.DrinkingTrough => PaddockGauge.DrinkingTrough, Stable.DragoButt => PaddockGauge.DragoButt, Stable.Feeder => PaddockGauge.Feeder,
        _ => throw new ArgumentOutOfRangeException(nameof(id)),
    };

    internal static PaddockGaugeValue[] Values(Stable.Gauges gauges) => Breeding.Gauges.Select(g => new PaddockGaugeValue(Gauge(g.Id), gauges.ValueOf(g.Id))).ToArray();

    internal static PaddockContentData Content(long character, int paddock)
    {
        var gauges = Stable.GaugesOf(character, paddock);
        return new(Values(gauges), gauges.Active.Distinct().Select(Gauge).ToArray(), RidesById(Stable.In(character, paddock)));
    }

    internal static PaddockMatingPreviewData Preview(Mating.Preview preview, long experience)
    {
        int level = JobExperience.LevelOf(experience + preview.Experience);
        var colours = new List<PaddockColourChance>();
        if (preview.TargetRide != 0) colours.Add(new(true, preview.TargetRide, (float)preview.TargetPercent));
        colours.AddRange(preview.Others.OrderBy(x => x.Key).Select(x => new PaddockColourChance(false, x.Key, (float)x.Value)));
        return new(new(preview.Experience, JobExperience.Next(level), level, JobExperience.Floor(level)),
            preview.Capacities.OrderBy(x => x.Key).Select(x => new PaddockCapacityChance((float)x.Value, Capacity(x.Key))).ToArray(),
            preview.Children, colours, preview.MakinaFits, preview.Tokens);
    }
}
