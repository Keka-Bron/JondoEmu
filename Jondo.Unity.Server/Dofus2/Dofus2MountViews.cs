using System.Collections.Concurrent;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>A mount as the client is told of it.</summary>
internal static class Dofus2MountViews
{
    private const int FirstActor = -2_000_000;

    private static readonly ConcurrentDictionary<(int Model, int Level), List<(int EffectId, int Value)>> Cache = new();

    /// <summary>What a mount gives its rider at a level: the 3.6 client's table, up to level 100.</summary>
    public static List<(int EffectId, int Value)> EffectsOf(int model, int level) => Cache.GetOrAdd((model, level), static key =>
        Breeding.RideOf(key.Model) is not { } ride ? []
            : Rides.CharacteristicsAt(ride.Item, key.Level).Select(e => (e.Effect, (int)e.Value)).ToList());

    /// <summary>The weight a mount carries; twice as much when it is a carrier.</summary>
    public static int PodsOf(Dofus2Mount mount) =>
        (100 + 10 * mount.Level) * (mount.Sheet.Behaviours.Contains(Dofus2MountRules.Carrier) ? 2 : 1);

    public static MountClientData Describe(Dofus2Mount mount) => Describe(mount, DateTime.UtcNow);

    internal static MountClientData Describe(Dofus2Mount mount, DateTime now)
    {
        var sheet = mount.Sheet;
        int level = mount.Level;
        return new MountClientData
        {
            Id = mount.Id, Model = (uint)mount.Model, Ancestor = sheet.Ancestors.Select(a => (uint)a).ToList(),
            Behaviors = sheet.Behaviours.Select(b => (uint)b).ToList(), Name = sheet.Name, Sex = sheet.Female,
            OwnerId = (uint)Dofus2Ids.Of(mount.OwnerId), Experience = sheet.Experience, ExperienceForLevel = Dofus2MountRules.FloorOf(level),
            ExperienceForNextLevel = Dofus2MountRules.FloorOf(level + 1), Level = (uint)level,
            IsRideable = !sheet.Wild && Dofus2MountRules.IsAdult(mount), MaxPods = (uint)PodsOf(mount), IsWild = sheet.Wild,
            Stamina = (uint)sheet.Stamina, StaminaMax = Dofus2MountRules.GaugeMax, Love = (uint)sheet.Love, LoveMax = Dofus2MountRules.GaugeMax,
            Maturity = (uint)sheet.Maturity, MaturityForAdult = (uint)Dofus2MountRules.AdultAt(mount.Model),
            Energy = (uint)sheet.Energy, EnergyMax = (uint)Dofus2MountRules.EnergyMax(level),
            Serenity = sheet.Serenity, AggressivityMax = -Dofus2MountRules.SerenityMax, SerenityMax = Dofus2MountRules.SerenityMax,
            FecondationTime = HoursLeft(mount, now), IsFecondationReady = Dofus2MountRules.IsFecund(mount, now),
            BoostLimiter = (uint)Dofus2MountRules.TirednessOf(sheet, now), BoostMax = Dofus2MountRules.TirednessMax,
            ReproductionCount = sheet.Sterile ? -1 : sheet.Matings, ReproductionCountMax = Dofus2MountRules.MatingsMax,
            EffectList = EffectsOf(mount.Model, level).Select(e => new ObjectEffectInteger { ActionId = (uint)e.EffectId, Value = (uint)Math.Max(0, e.Value) }).ToList(),
        };
    }

    /// <summary>The hours until the birth: at least one while it is pregnant, 0 when it is not.</summary>
    private static int HoursLeft(Dofus2Mount mount, DateTime now) => mount.Sheet.PregnantSince is not { } since ? 0
        : Math.Max(1, (int)Math.Ceiling((since + Dofus2MountRules.GestationOf(mount.Model) - now).TotalHours));

    public static int ActorIdOf(Dofus2Mount mount) => FirstActor - (int)mount.Id;

    public static Dofus2Mount? OfActor(int actor) => actor < FirstActor ? Dofus2MountStore.Get(FirstActor - actor) : null;

    public static EntityLook LookOf(int model) => Dofus2Looks.Parse(Dofus2EstateData.Mounts.GetValueOrDefault(model)?.Look ?? "");

    public static GameRolePlayActorInformations ActorOf(Dofus2Mount mount) => new GameRolePlayMountInformations
    {
        ContextualId = ActorIdOf(mount), Look = LookOf(mount.Model), Name = mount.Sheet.Name, OwnerName = mount.Sheet.OwnerName, Level = (uint)mount.Level,
        Disposition = new EntityDispositionInformations { CellId = mount.Sheet.Cell, Direction = (uint)mount.Sheet.Direction },
    };

    /// <summary>
    /// A character on its mount: the mount's look with the character on its back (sub-entity 2, 0), sitting (bones 2).
    /// A chameleon takes the rider's first three colours.
    /// </summary>
    public static EntityLook Riding(Dofus2Mount mount, EntityLook rider)
    {
        var look = LookOf(mount.Model);
        if (look.BonesId == 0) return rider;
        if (mount.Sheet.Behaviours.Contains(Dofus2MountRules.Chameleon))
        {
            look.IndexedColors.RemoveAll(c => c >> 24 is >= 1 and <= 3);
            look.IndexedColors.AddRange(rider.IndexedColors.Where(c => c >> 24 is >= 1 and <= 3));
        }
        rider.BonesId = 2;
        look.Subentities.Add(new SubEntity { BindingPointCategory = 2, BindingPointIndex = 0, SubEntityLook = rider });
        return look;
    }
}
