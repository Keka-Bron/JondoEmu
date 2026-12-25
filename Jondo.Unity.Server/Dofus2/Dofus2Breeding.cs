using Jondo.Dofus2.Protocol;
using Jondo.Unity.Server.Managers;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What mounts do in the paddocks: they walk about, use the breeding objects next to them, mate, and give birth in
/// their owner's stable. The client only shows the results, so the paces here are ours.
/// </summary>
internal static class Dofus2Breeding
{
    private const string Tag = "breeding";
    private static readonly TimeSpan Pace = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan BirthPatience = TimeSpan.FromDays(5);
    /// <summary>A mount is balanced between these; more aggressive or more serene than that it stops growing up.</summary>
    private const int Balance = 2000;
    private const int GainPerSize = 100, MatingCost = 7500;
    private const int EnergyBoost = 1, SerenityBoost = 2, StaminaBoost = 3, LoveBoost = 4, MaturityBoost = 5, TirednessBoost = 6;
    private const uint FemaleMates = 4, MaleMates = 5;

    // ----- rules ----------------------------------------------------------------------------------------------

    /// <summary>
    /// A mount uses a breeding object: the gauges that changed with their new value, none when it has no use for it.
    /// Stamina grows in a mount that is not serene, love in one that is not aggressive, maturity in a balanced one.
    /// </summary>
    internal static List<(int Boost, int Value)> Use(Dofus2Mount mount, BreedingObject thing, DateTime now)
    {
        var sheet = mount.Sheet;
        int gain = GainPerSize * thing.Size, tired = Dofus2MountRules.TirednessOf(sheet, now);
        int Twice(int behaviour) => sheet.Behaviours.Contains(behaviour) ? 2 * gain : gain;
        if (thing.Kind is BreedingKind.Slapper or BreedingKind.Patter)
        {
            int mood = Math.Clamp(sheet.Serenity + (thing.Kind == BreedingKind.Patter ? gain : -gain), -Dofus2MountRules.SerenityMax, Dofus2MountRules.SerenityMax);
            if (mood == sheet.Serenity) return [];
            sheet.Serenity = mood;
            return [(SerenityBoost, mood)];
        }
        if (tired >= Dofus2MountRules.TirednessMax) return [];
        (int Boost, int Value) changed;
        switch (thing.Kind)
        {
            case BreedingKind.Lightning when sheet.Serenity <= Balance && sheet.Stamina < Dofus2MountRules.GaugeMax:
                changed = (StaminaBoost, sheet.Stamina = Math.Min(Dofus2MountRules.GaugeMax, sheet.Stamina + Twice(Dofus2MountRules.Tough)));
                break;
            case BreedingKind.Dragobutt when sheet.Serenity >= -Balance && sheet.Love < Dofus2MountRules.GaugeMax:
                changed = (LoveBoost, sheet.Love = Math.Min(Dofus2MountRules.GaugeMax, sheet.Love + Twice(Dofus2MountRules.Amorous)));
                break;
            case BreedingKind.Trough when Math.Abs(sheet.Serenity) <= Balance && !Dofus2MountRules.IsAdult(mount):
                changed = (MaturityBoost, sheet.Maturity = Math.Min(Dofus2MountRules.AdultAt(mount.Model), sheet.Maturity + Twice(Dofus2MountRules.Precocious)));
                break;
            case BreedingKind.Manger when sheet.Energy < Dofus2MountRules.EnergyMax(mount.Level):
                changed = (EnergyBoost, sheet.Energy = Math.Min(Dofus2MountRules.EnergyMax(mount.Level), sheet.Energy + Twice(Dofus2MountRules.Tireless)));
                break;
            default: return [];
        }
        (sheet.Tiredness, sheet.RestedAt) = (tired + 1, now);
        return [changed, (TirednessBoost, tired + 1)];
    }

    /// <summary>Whether two mounts can mate: a fecund male and a fecund female, of the same owner in a public paddock.</summary>
    internal static bool CanMate(Dofus2Mount a, Dofus2Mount b, bool publicPaddock, DateTime now) =>
        a.Sheet.Female != b.Sheet.Female && (!publicPaddock || a.OwnerId == b.OwnerId)
        && Dofus2MountRules.IsFecund(a, now) && Dofus2MountRules.IsFecund(b, now);

    internal static void Mate(Dofus2Mount mother, Dofus2Mount father, DateTime now)
    {
        foreach (var sheet in new[] { mother.Sheet, father.Sheet })
        {
            sheet.Matings++;
            sheet.Love = Math.Max(0, sheet.Love - MatingCost);
            sheet.Stamina = Math.Max(0, sheet.Stamina - MatingCost);
        }
        mother.Sheet.PregnantSince = now;
        mother.Sheet.Father = new MountFather(father.Model, father.Level, [.. father.Sheet.Ancestors], [.. father.Sheet.Behaviours]);
    }

    /// <summary>
    /// The colour of a birth: what the two parents' colours make together (the client's table of crossings) with a
    /// chance that grows with their levels, else one of the family's, each by its genetic weight.
    /// </summary>
    internal static int ColourOf(Dofus2Mount mother, MountFather father, Random dice)
    {
        int target = Mating.TargetOf(mother.Model, father.Model);
        if (target > 0 && Dofus2EstateData.Mounts.ContainsKey(target) && dice.NextDouble() * 100 < 30 + 0.15 * (mother.Level + father.Level)) return target;
        var family = new[] { mother.Model, father.Model }.Concat(mother.Sheet.Ancestors).Concat(father.Ancestors)
            .Where(m => Dofus2EstateData.Mounts.ContainsKey(m)).ToList();
        var weights = family.Select(m => Math.Max(1, Breeding.RideOf(m)?.GeneticWeight ?? 1)).ToList();
        int draw = dice.Next(Math.Max(1, weights.Sum()));
        for (int i = 0; i < family.Count; i++)
            if ((draw -= weights[i]) < 0) return family[i];
        return mother.Model;
    }

    internal static MountSheet ChildOf(Dofus2Mount mother, MountFather father, int model, Random dice)
    {
        var sheet = Dofus2MountItems.NewSheet(model, mother.Sheet.OwnerName, dice);
        sheet.Ancestors = Dofus2MountRules.AncestorsOf(mother.Model, mother.Sheet.Ancestors, father.Model, father.Ancestors);
        // A parent's behaviour comes down one time in ten; a new one, one in twenty; a chameleon is only born of another.
        foreach (int behaviour in mother.Sheet.Behaviours.Concat(father.Behaviours).Distinct())
            if (dice.Next(10) == 0) sheet.Behaviours.Add(behaviour);
        if (sheet.Behaviours.Count == 0 && dice.Next(20) == 0) sheet.Behaviours.Add(dice.Next(Dofus2MountRules.Tireless, Dofus2MountRules.Predisposed + 1));
        return sheet;
    }

    // ----- births ---------------------------------------------------------------------------------------------

    /// <summary>The births that were waiting for the owner to come into its stable.</summary>
    public static async Task GiveBirthAsync(Dofus2Player player)
    {
        var now = DateTime.UtcNow;
        foreach (var mother in Dofus2MountStore.OfOwner(player.Character.Id).Where(m => m.Place != MountPlace.Certificate))
        {
            if (mother.Sheet is not { PregnantSince: { } since, Father: { } father }) continue;
            var due = since + Dofus2MountRules.GestationOf(mother.Model);
            if (now < due) continue;
            bool late = now > due + BirthPatience;
            int babies = late ? 0 : mother.Sheet.Behaviours.Contains(Dofus2MountRules.Breeder) || father.Behaviours.Contains(Dofus2MountRules.Breeder) ? 2 : 1;
            // Without room for the newborn, the birth waits.
            if (Dofus2MountStore.InShed(player.Character.Id).Count + babies > Dofus2MountStable.ShedSize)
            {
                await Dofus2Estates.SayAsync(player, 1, 105);
                return;
            }
            var children = Dofus2Ledger.Together(() =>
            {
                var born = new List<Dofus2Mount>();
                Dofus2Ledger.Undo(() => (mother.Sheet.PregnantSince, mother.Sheet.Father) = (since, father));
                (mother.Sheet.PregnantSince, mother.Sheet.Father) = (null, null);
                Dofus2MountStore.Save(mother);
                for (int i = 0; i < babies; i++)
                {
                    int model = ColourOf(mother, father, Random.Shared);
                    born.Add(Dofus2MountStore.Create(model, player.Character.Id, MountPlace.Shed, ChildOf(mother, father, model, Random.Shared)));
                }
                return born;
            });
            foreach (var child in children)
                await player.Connection.SendAsync(new ExchangeMountStableBornAddMessage { MountDescription = Dofus2MountViews.Describe(child) });
            if (late) await Dofus2Estates.SayAsync(player, 1, 112);
            else if (babies == 1) await Dofus2Estates.SayAsync(player, 1, 110, Dofus2MountItems.NameOf(mother));
            else await Dofus2Estates.SayAsync(player, 1, 111, Dofus2MountItems.NameOf(mother), babies.ToString());
            await Dofus2Mounts.ShowAgainAsync(player, mother);
        }
    }

    // ----- the paddocks' life ---------------------------------------------------------------------------------

    private static Timer? _timer;
    private static int _started, _busy;

    /// <summary>Sets the paddocks going, once, when the first character comes in.</summary>
    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 0) _timer = new Timer(_ => _ = LiveAsync(), null, Pace, Pace);
    }

    private static async Task LiveAsync()
    {
        if (Interlocked.Exchange(ref _busy, 1) != 0) return;
        try
        {
            foreach (long map in Dofus2MountStore.Paddocks()) await LiveAsync(map, Random.Shared, DateTime.UtcNow);
        }
        catch (Exception e)
        {
            Dofus2Log.Warn(Tag, $"a paddock stopped: {e.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _busy, 0);
        }
    }

    /// <summary>One beat of a paddock: each mount takes a step and uses what is next to it.</summary>
    internal static async Task LiveAsync(long map, Random dice, DateTime now)
    {
        if (!Dofus2EstateData.Paddocks.TryGetValue(map, out var place)) return;
        var cells = Dofus2EstateData.FarmCells(map);
        var mounts = Dofus2MountStore.InPaddock(map);
        var things = Dofus2PaddockStore.ObjectsOn(map);
        List<PaddockObject> standing;
        lock (things) standing = [.. things];
        foreach (var mount in mounts)
        {
            // It may have been taken out meanwhile.
            if (mount.Place != MountPlace.Paddock || mount.Map != map) continue;
            var taken = standing.Select(t => t.Cell).Concat(mounts.Where(m => m != mount).Select(m => m.Sheet.Cell)).ToHashSet();
            var steps = cells.Where(c => !taken.Contains(c) && Dofus2Maps.Distance(mount.Sheet.Cell, c) == 1).ToList();
            if (steps.Count > 0) await StepAsync(mount, steps[dice.Next(steps.Count)]);
            var near = standing.Where(t => t.Durability > 0 && Dofus2Maps.Distance(mount.Sheet.Cell, t.Cell) == 1).ToList();
            if (near.Count > 0) await UseAsync(mount, near[dice.Next(near.Count)], now);
            var mate = mounts.FirstOrDefault(m => m.Place == MountPlace.Paddock && Dofus2Maps.Distance(m.Sheet.Cell, mount.Sheet.Cell) == 1 && CanMate(mount, m, place.Public, now));
            if (mate is not null) await MateAsync(mount, mate, now);
            if (mount.Place == MountPlace.Paddock) Dofus2MountStore.Save(mount);
        }
    }

    /// <summary>Moves a mount to a cell in a straight line with its own.</summary>
    internal static Task StepAsync(Dofus2Mount mount, int to)
    {
        int from = mount.Sheet.Cell, direction = Dofus2Maps.Direction(from, to);
        (mount.Sheet.Cell, mount.Sheet.Direction) = (to, direction);
        return Dofus2World.BroadcastAsync(mount.Map, new GameMapMovementMessage
        {
            ActorId = Dofus2MountViews.ActorIdOf(mount), KeyMovements = [(uint)(direction << 12 | from), (uint)(direction << 12 | to)],
        });
    }

    internal static async Task UseAsync(Dofus2Mount mount, PaddockObject thing, DateTime now)
    {
        if (!Dofus2EstateData.Objects.TryGetValue(thing.Gid, out var model)) return;
        var changes = Use(mount, model, now);
        if (changes.Count == 0) return;
        await Dofus2World.BroadcastAsync(mount.Map, new GameDataPlayFarmObjectAnimationMessage { CellId = [(uint)thing.Cell] });
        foreach (var viewer in Dofus2World.Online.Where(p => p.MapId == mount.Map && Dofus2Estates.Of(p).Window == EstateWindow.Stable).ToList())
            await viewer.Connection.SendAsync(new UpdateMountBoostMessage
            {
                RideId = mount.Id, BoostToUpdateList = changes.Select(c => (UpdateMountBoost)new UpdateMountIntBoost { Type = c.Boost, Value = c.Value }).ToList(),
            });
        if (thing.Permanent) return;
        var things = Dofus2PaddockStore.ObjectsOn(mount.Map);
        bool broken = Dofus2Ledger.Together(() =>
        {
            lock (things)
            {
                // Somebody took it away meanwhile: writing it would leave it there as well as in a bag.
                if (!things.Contains(thing)) return false;
                if (thing.Durability > 1)
                {
                    thing.Durability--;
                    Dofus2PaddockStore.Save(thing);
                    return false;
                }
                Dofus2PaddockStore.RemoveObject(mount.Map, thing.Cell);
                thing.Durability = 0;
                things.Remove(thing);
                return true;
            }
        });
        if (!broken) return;
        await Dofus2World.BroadcastAsync(mount.Map, new GameDataPaddockObjectRemoveMessage { CellId = (uint)thing.Cell });
    }

    private static async Task MateAsync(Dofus2Mount a, Dofus2Mount b, DateTime now)
    {
        var (mother, father) = a.Sheet.Female ? (a, b) : (b, a);
        Mate(mother, father, now);
        Dofus2MountStore.Save(mother);
        Dofus2MountStore.Save(father);
        await Dofus2World.BroadcastAsync(mother.Map, new MountEmoteIconUsedOkMessage { MountId = Dofus2MountViews.ActorIdOf(mother), ReactionType = FemaleMates });
        await Dofus2World.BroadcastAsync(father.Map, new MountEmoteIconUsedOkMessage { MountId = Dofus2MountViews.ActorIdOf(father), ReactionType = MaleMates });
        Dofus2Log.Info(Tag, $"mounts {mother.Id} and {father.Id} mated");
    }
}
