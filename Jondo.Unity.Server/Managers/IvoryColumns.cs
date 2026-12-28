using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>Optional 3.6 replay. The later columns, rune and light items have no client
/// records here. Joris acts as the interaction and reports the character's saved tallies.</summary>
internal static class IvoryColumns
{
    internal const int Season = 709, Joris = 2978, Threshold = 120;
    internal const long Dragons = 240123904, Portal = 88213273;
    internal const int MapGiven = 99070901, Notes = 99070902, Plan = 99017969,
        Glow = 99018010, Spark = 99017971, Light = 99018011;
    internal static readonly (long Map, string Name, string Position)[] Places =
    [
        (88085250, "Amakna", "[10,21]"),
        (156501510, "Moon", "[32,12]"),
        (99614978, "Wabbit", "[24,-12]"),
        (156169, "Otomaï", "[-49,9]")
    ];
    internal static int Seen(int index) => 99070910 + index;
    internal static int Lit(int index) => 99070920 + index;
    internal static bool Active(DateTimeOffset now) =>
        EventSettings.Current.IvoryUntil is { } end && now < end;

    internal static int Area(int subarea) => subarea switch
    {
        // Each dungeon has its own subarea, distinct from the map at its entrance.
        4 or 103 or 528 => 0, // Amakna and Blacksmith Dungeon
        166 or 700 => 1,      // Moon and Kanniball Village
        164 or 537 => 2,      // Wabbit and Wa Wabbit's Castle
        453 or 460 => 3,      // Otomai and Grotto Hesque
        _ => -1
    };

    internal static int Stage(long map, IReadOnlySet<int> marks, Func<int,long> balance)
    {
        if (map == Dragons && !marks.Contains(MapGiven)) return MapGiven;
        if (!marks.Contains(MapGiven)) return 0;
        if (map == Portal)
        {
            if (!marks.Contains(Notes)) return Notes;
            return !marks.Contains(Light) && All(marks, Lit) ? Light : 0;
        }
        int i = Array.FindIndex(Places, p => p.Map == map);
        if (!marks.Contains(Notes) || i < 0) return 0;
        if (!marks.Contains(Seen(i))) return Seen(i);
        return marks.Contains(Plan) && !marks.Contains(Lit(i)) && balance(i) >= Threshold ? Lit(i) : 0;
    }

    private static bool All(IReadOnlySet<int> marks, Func<int,int> key)
        => Enumerable.Range(0, Places.Length).All(i => marks.Contains(key(i)));

    private static long Balance(int i) => Achievements.Tally("Iv", i + 1);

    internal static int Lights(IReadOnlyDictionary<int,int> defeated, Func<int,bool> boss,
        double bonusPercent, Func<double> roll)
    {
        int amount = defeated.Where(p => p.Key > 0 && p.Value > 0 && !boss(p.Key)).Sum(p => p.Value);
        if (amount > 0 && bonusPercent is > 0 and <= 100 && roll() * 100 < bonusPercent)
            amount += 10;
        return amount;
    }

    internal static void Won(long map, IReadOnlyDictionary<int,int> defeated)
    {
        if (!Active(DateTimeOffset.UtcNow)) return;
        int i = Area(MapManager.GetMapInfo(map)?.SubAreaId ?? 0);
        if (i < 0 || !SessionContext.State.ElementsUsed.Contains(Plan)) return;
        int amount = Lights(defeated, DungeonManager.IsBoss, EventSettings.Current.IvoryBonusPercent,
            Random.Shared.NextDouble);
        if (amount > 0) Achievements.SetTally("Iv", i + 1, Balance(i) + amount);
    }

    private static async Task Mark(GameSession session, int id)
    {
        if (id == 0 || !session.State.ElementsUsed.Add(id)) return;
        DatabaseManager.RememberElement(session.CharacterId, id);
        await Achievements.AfterMarkAsync(session, id);
    }

    internal static async Task Arrived(GameSession session, int subarea)
    {
        if (!Active(DateTimeOffset.UtcNow) || !session.State.ElementsUsed.Contains(Plan)) return;
        if (!session.State.ElementsUsed.Contains(Glow) && Enumerable.Range(0, Places.Length).Sum(Balance) >= 2)
            await Mark(session, Glow);
        int i = Area(subarea);
        if (i >= 0 && !session.State.ElementsUsed.Contains(Lit(i)))
            await session.SendAsync(InfoMessages.Notice(Handlers.CommandTexts.Get(session.State.Language, "ivory.balance",
                (object)Places[i].Name, Balance(i), Threshold)));
    }

    internal static async Task<bool> Talk(GameSession session, long map)
    {
        if (!Active(DateTimeOffset.UtcNow) ||
            map != Portal && map != Dragons && !Places.Any(p => p.Map == map)) return false;
        using var context = SessionContext.Push(session);
        var marks = session.State.ElementsUsed;
        int next = Stage(map, marks, Balance);
        await Mark(session, next);
        if (All(marks, Seen)) await Mark(session, Plan);
        if (Enumerable.Range(0, Places.Length).Any(i => marks.Contains(Lit(i)))) await Mark(session, Spark);
        string Said(string key) => Handlers.CommandTexts.Get(session.State.Language, key);
        string hint;
        if (marks.Contains(Light)) hint = Said("ivory.ready");
        else if (!marks.Contains(Notes)) hint = Said("ivory.to_portal");
        else if (All(marks, Lit)) hint = Said("ivory.all_lit");
        else
        {
            bool plan = marks.Contains(Plan);
            var clues = Places.Select((p, i) => (p, i)).Where(t => !marks.Contains(plan ? Lit(t.i) : Seen(t.i)))
                .Select(t => $"{t.p.Name} {t.p.Position}" + (plan ? $" ({Balance(t.i)}/{Threshold})" : ""));
            hint = Said(plan ? "ivory.beat" : "ivory.examine") + string.Join(", ", clues);
        }
        if (EventSettings.Current.IvoryTrials && marks.Contains(Plan) && IvoryTrial.RegionAt(map) >= 0)
            hint += " Expédition de l’Éveil en solo • .eveil 75, .eveil 130 ou .eveil 200.";
        await session.SendAsync(InfoMessages.Notice($"Joris • {hint}"));
        return true;
    }
}
