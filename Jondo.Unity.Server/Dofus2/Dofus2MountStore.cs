using System.Collections.Concurrent;
using System.Text.Json;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>Where a mount is.</summary>
internal enum MountPlace { Equipped, Certificate, Shed, Paddock, Gone }

/// <summary>What a mother remembers of the father until the birth.</summary>
internal sealed record MountFather(int Model, int Level, List<int> Ancestors, List<int> Behaviours);

/// <summary>What a mount is like; kept as JSON.</summary>
internal sealed class MountSheet
{
    public string Name { get; set; } = "";
    public string OwnerName { get; set; } = "";
    public bool Female { get; set; }
    public bool Wild { get; set; }
    public long Experience { get; set; }
    public int Stamina { get; set; }
    public int Maturity { get; set; }
    public int Energy { get; set; }
    /// <summary>Negative: aggressive.</summary>
    public int Serenity { get; set; }
    public int Love { get; set; }
    /// <summary>How tired it was at <see cref="RestedAt"/>; it rests with time.</summary>
    public int Tiredness { get; set; }
    public DateTime RestedAt { get; set; }
    public int Matings { get; set; }
    public bool Sterile { get; set; }
    public List<int> Behaviours { get; set; } = [];
    /// <summary>The family tree by generations: mother, father, mother's mother, mother's father... 0 when unknown.</summary>
    public List<int> Ancestors { get; set; } = [];
    public DateTime? PregnantSince { get; set; }
    public MountFather? Father { get; set; }
    /// <summary>Where it stands in a paddock.</summary>
    public int Cell { get; set; }
    public int Direction { get; set; } = 1;
    /// <summary>When it was put in the certificate it is in.</summary>
    public DateTime? CertifiedAt { get; set; }
}

internal sealed class Dofus2Mount
{
    public long Id { get; init; }
    public required int Model { get; init; }
    public long OwnerId { get; set; }
    public MountPlace Place { get; set; }
    /// <summary>The map of the paddock it is in.</summary>
    public long Map { get; set; }
    public required MountSheet Sheet { get; init; }

    /// <summary>Whose the things it carries are, among the inventories.</summary>
    public long StockKey => -(5_000_000_000_000 + Id);
    public int Level => Dofus2MountRules.LevelFor(Sheet.Experience);
}

/// <summary>A character as a rider.</summary>
internal sealed class Dofus2Rider
{
    public bool Riding { get; set; }
    /// <summary>The share of the experience the mount takes, in percent.</summary>
    public int XpRatio { get; set; }
}

/// <summary>The numbers of a mount. The client shows them but does not have them.</summary>
internal static class Dofus2MountRules
{
    public const int MaxLevel = 100, RiderLevel = 60, MaxXpRatio = 90;
    public const int GaugeMax = 10_000, SerenityMax = 10_000, TirednessMax = 240, MatingsMax = 20;
    public const int Tireless = 1, Carrier = 2, Breeder = 3, Wise = 4, Tough = 5, Amorous = 6, Precocious = 7, Predisposed = 8, Chameleon = 9;
    private static readonly TimeSpan RestPerPoint = TimeSpan.FromMinutes(10);

    /// <summary>The 3.6 client's curve, whose first hundred levels are those of a 2.07 mount.</summary>
    public static long FloorOf(int level) => level <= 1 ? 0 : Breeding.ExperienceAt(Math.Min(level, MaxLevel));

    public static int LevelFor(long experience) => Math.Clamp(Breeding.LevelFor(experience), 1, MaxLevel);

    public static int GenerationOf(int model) => Math.Max(1, Breeding.RideOf(model)?.Generation ?? 1);

    public static int EnergyMax(int level) => 1000 + 100 * level;

    public static int AdultAt(int model) => 1000 * GenerationOf(model);

    public static bool IsAdult(Dofus2Mount mount) => mount.Sheet.Maturity >= AdultAt(mount.Model);

    public static int TirednessOf(MountSheet sheet, DateTime now) =>
        Math.Max(0, sheet.Tiredness - (int)Math.Min(int.MaxValue, Math.Max(0, (now - sheet.RestedAt) / RestPerPoint)));

    public static bool IsFecund(Dofus2Mount mount, DateTime now) =>
        !mount.Sheet.Sterile && mount.Sheet.Matings < MatingsMax && mount.Sheet.PregnantSince is null && mount.Level >= 5
        && IsAdult(mount) && mount.Sheet.Stamina >= 7500 && mount.Sheet.Love >= 7500 && TirednessOf(mount.Sheet, now) < TirednessMax;

    /// <summary>How long a certificate keeps its mount. The client says that it is a limited time, not which.</summary>
    public static readonly TimeSpan CertificateLife = TimeSpan.FromDays(20);

    /// <summary>The time a mount has left in its certificate, null when it is in none.</summary>
    public static TimeSpan? LeftInCertificate(Dofus2Mount mount, DateTime now) =>
        mount is { Place: MountPlace.Certificate, Sheet.CertifiedAt: { } since } ? since + CertificateLife - now : null;

    public static bool HasEscaped(Dofus2Mount mount, DateTime now) => LeftInCertificate(mount, now) <= TimeSpan.Zero;

    public static TimeSpan GestationOf(int model) => TimeSpan.FromHours(24 + 12 * GenerationOf(model));

    /// <summary>Mother, father, and their own ancestors a generation further; as deep as the client's tree goes.</summary>
    public static List<int> AncestorsOf(int mother, IReadOnlyList<int> hers, int father, IReadOnlyList<int> his)
    {
        var tree = new List<int> { mother, father };
        int At(IReadOnlyList<int> list, int index) => index < list.Count ? list[index] : 0;
        for (int from = 0, size = 2; size <= 4; from += size, size *= 2)
        {
            for (int i = 0; i < size; i++) tree.Add(At(hers, from + i));
            for (int i = 0; i < size; i++) tree.Add(At(his, from + i));
        }
        return tree;
    }
}

/// <summary>Every mount there is, by its id, and who rides.</summary>
internal static class Dofus2MountStore
{
    private static readonly Lazy<ConcurrentDictionary<long, Dofus2Mount>> Mounts = new(() => new ConcurrentDictionary<long, Dofus2Mount>(
        Dofus2EstateDb.Read("SELECT Id, Model, OwnerId, Place, Map, Data FROM Dofus2Mounts;", r => new Dofus2Mount
        {
            Id = r.GetInt64(0), Model = r.GetInt32(1), OwnerId = r.GetInt64(2), Place = (MountPlace)r.GetInt32(3), Map = r.GetInt64(4),
            Sheet = JsonSerializer.Deserialize<MountSheet>(r.GetString(5)) ?? new MountSheet(),
        }).ToDictionary(m => m.Id)), LazyThreadSafetyMode.PublicationOnly);

    private static readonly ConcurrentDictionary<long, Dofus2Rider> Riders = new();

    public static Dofus2Mount? Get(long id) => Mounts.Value.GetValueOrDefault(id);

    public static Dofus2Mount? Equipped(long character) =>
        Mounts.Value.Values.FirstOrDefault(m => m.OwnerId == character && m.Place == MountPlace.Equipped);

    public static List<Dofus2Mount> InShed(long character) =>
        Mounts.Value.Values.Where(m => m.OwnerId == character && m.Place == MountPlace.Shed).OrderBy(m => m.Id).ToList();

    public static List<Dofus2Mount> OfOwner(long character) =>
        Mounts.Value.Values.Where(m => m.OwnerId == character).OrderBy(m => m.Id).ToList();

    public static List<Dofus2Mount> InPaddock(long map) =>
        Mounts.Value.Values.Where(m => m.Place == MountPlace.Paddock && m.Map == map).OrderBy(m => m.Id).ToList();

    /// <summary>The paddocks that have mounts in them.</summary>
    public static List<long> Paddocks() =>
        Mounts.Value.Values.Where(m => m.Place == MountPlace.Paddock).Select(m => m.Map).Distinct().ToList();

    public static Dofus2Mount Create(int model, long owner, MountPlace place, MountSheet sheet)
    {
        if (place == MountPlace.Certificate) sheet.CertifiedAt = DateTime.UtcNow;
        long id = Dofus2EstateDb.Run("INSERT INTO Dofus2Mounts (Model, OwnerId, Place, Map, Data) VALUES ($1, $2, $3, 0, $4);",
            model, owner, (int)place, JsonSerializer.Serialize(sheet));
        Dofus2Ledger.Undo(() => Mounts.Value.TryRemove(id, out _));
        return Mounts.Value[id] = new Dofus2Mount { Id = id, Model = model, OwnerId = owner, Place = place, Sheet = sheet };
    }

    /// <summary>Where the mount is and whose is put back as they are now if the move under way fails.</summary>
    public static void Keep(Dofus2Mount mount)
    {
        var (owner, place, map, name, certified, cell) =
            (mount.OwnerId, mount.Place, mount.Map, mount.Sheet.OwnerName, mount.Sheet.CertifiedAt, mount.Sheet.Cell);
        Dofus2Ledger.Undo(() =>
        {
            (mount.OwnerId, mount.Place, mount.Map) = (owner, place, map);
            (mount.Sheet.OwnerName, mount.Sheet.CertifiedAt, mount.Sheet.Cell) = (name, certified, cell);
            Mounts.Value[mount.Id] = mount;
        });
    }

    public static void Save(Dofus2Mount mount) =>
        Dofus2EstateDb.Run("UPDATE Dofus2Mounts SET OwnerId = $2, Place = $3, Map = $4, Data = $5 WHERE Id = $1;",
            mount.Id, mount.OwnerId, (int)mount.Place, mount.Map, JsonSerializer.Serialize(mount.Sheet));

    /// <summary>Puts a mount somewhere else; a mount that goes for good is forgotten.</summary>
    public static void Move(Dofus2Mount mount, MountPlace place, long map = 0) => Dofus2Ledger.Together(() =>
    {
        Keep(mount);
        if (place != mount.Place) mount.Sheet.CertifiedAt = place == MountPlace.Certificate ? DateTime.UtcNow : null;
        (mount.Place, mount.Map) = (place, map);
        if (place != MountPlace.Gone)
        {
            Save(mount);
            return;
        }
        Dofus2EstateDb.Run("DELETE FROM Dofus2Mounts WHERE Id = $1;", mount.Id);
        Mounts.Value.TryRemove(mount.Id, out _);
        Dofus2EstateStorage.Forget(mount);
    });

    public static Dofus2Rider RiderOf(long character) => Riders.GetOrAdd(character, static id =>
        Dofus2EstateDb.Read("SELECT Riding, XpRatio FROM Dofus2Riders WHERE CharacterId = $1;",
            r => new Dofus2Rider { Riding = r.GetInt32(0) != 0, XpRatio = r.GetInt32(1) }, id).FirstOrDefault() ?? new Dofus2Rider());

    public static void Save(long character, Dofus2Rider rider) =>
        Dofus2EstateDb.Run("""
            INSERT INTO Dofus2Riders (CharacterId, Riding, XpRatio) VALUES ($1, $2, $3)
            ON CONFLICT (CharacterId) DO UPDATE SET Riding = $2, XpRatio = $3;
            """, character, rider.Riding ? 1 : 0, rider.XpRatio);
}
