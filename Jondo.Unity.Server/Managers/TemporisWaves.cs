using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Network;

namespace Jondo.Unity.Server.Managers;

/// <summary>One earned objective per boss and victory. Never backfill wins from a locked week.</summary>
internal static class TemporisWaves
{
    internal sealed record Route(int[] Bosses, int[] Achievements, int[] Objectives);

    // From the supplied 3.6 achievement descriptions, French names and dungeon boss lists.
    // 7949/8420 say Kardorim in their short labels, but both achievements specify Dantinea.
    internal static readonly Route[] Routes =
    [
        new([797], [2308, 2687, 2792], [6917, 7676, 8481]), // Scarabosse Doré
        new([2995], [2309, 2683, 2788], [6919, 7703, 8013]), // Kwakwa
        new([792], [2310, 2681, 2794], [6921, 7691, 8037]), // Bworkette
        new([800], [2311, 2686, 2793], [6923, 7679, 8033]), // Batofu
        new([147], [2312, 2679, 2790], [6925, 7673, 8021]), // Bouftou Royal
        new([928], [2313, 2677, 2786], [6927, 7670, 8005]), // Mob l'Eponge
        new([3238], [2314, 2680, 2781], [6929, 7685, 7985]), // Chafer Rōnin
        new([2975], [2315, 2682, 2789], [6931, 7682, 8017]), // Boostache
        new([4051], [2316, 2676, 2783], [6933, 7446, 7993]), // Kardorim
        new([1027], [2317, 2684, 2787], [6935, 7700, 8009]), // Corailleur Magistral
        new([3945], [2318, 2685, 2782], [6937, 7688, 7989]), // Kankreblath
        new([457], [2319, 2689, 2791], [6939, 7697, 8025]), // Shin Larve
        new([252], [2320, 2678, 2785], [6941, 7694, 8001]), // Coffre des Forgerons
        new([799], [2321, 2688, 2784], [6943, 7666, 7997]), // Tournesol Affamé
        new([3460], [2322, 2694, 2804], [6945, 7742, 8080]), // Wa Wobot
        new([113], [2323, 2703, 2803], [6947, 7760, 8076]), // Dragon Cochon
        new([85], [2324, 2692, 2806], [6949, 7721, 8088]), // Gelée Royale Menthe
        new([86], [2324, 2692, 2806], [6950, 7722, 8089]), // Gelée Royale Fraise
        new([430], [2324, 2692, 2806], [6951, 7723, 8090]), // Gelée Royale Citron
        new([58], [2324, 2692, 2806], [6952, 7724, 8091]), // Gelée Royale Bleue
        new([1187], [2325, 2695, 2796], [6954, 7715, 8045]), // Blop Reinette Royal
        new([1186], [2325, 2695, 2796], [6955, 7716, 8046]), // Blop Indigo Royal
        new([1185], [2325, 2695, 2796], [6956, 7717, 8047]), // Blop Griotte Royal
        new([1184], [2325, 2695, 2796], [6957, 7718, 8048]), // Blop Coco Royal
        new([6256], [2326, 2705, 2797], [6959, 7739, 8052]), // Nagate
        new([4621], [2327, 2701, 2795], [6961, 7745, 8041]), // Mantiscore
        new([180], [2328, 2696, 2810], [6963, 7709, 8107]), // Wa Wabbit
        new([6326], [2329, 2693, 2805], [6965, 7706, 8084]), // Damadrya
        new([1051], [2330, 2702, 2807], [6967, 7730, 8095]), // Gourlo le Terrible
        new([3100], [2331, 2699, 2800], [6969, 7727, 8064]), // Nelween
        new([4860], [2332, 2698, 2801], [6971, 7757, 8068]), // Choudini
        new([230], [2333, 2697, 2799], [6973, 7754, 8060]), // Le Chouque
        new([173], [2334, 2704, 2808], [6975, 7751, 8099]), // Abraknyde Ancestral
        new([3996], [2335, 2700, 2809], [6977, 7748, 8103]), // Reine Nyée
        new([2960], [2336, 2690, 2811], [6979, 7712, 8111]), // Kanniboul Ebil
        new([669], [2337, 2691, 2798], [6981, 7733, 8056]), // Craqueleur Légendaire
        new([939], [2339, 2719, 2826], [6985, 7790, 8171]), // Rat Noir
        new([232], [2340, 2713, 2818], [6987, 7766, 8139]), // Meulou
        new([3652], [2341, 2718, 2821], [6989, 7775, 8151]), // Malléfisk
        new([3476], [2342, 2714, 2820], [6991, 7772, 8147]), // Maître des Pantins
        new([289], [2343, 2720, 2824], [6993, 7784, 8163]), // Maître Corbac
        new([226], [2344, 2715, 2819], [6995, 7769, 8143]), // Moon
        new([3852], [2345, 2708, 2835], [6997, 7817, 8207]), // Fraktale
        new([854], [2346, 2725, 2833], [6999, 7811, 8199]), // Crocabulia
        new([6218], [2347, 2717, 2831], [7001, 7805, 8191]), // Tanukouï San
        new([670], [2348, 2724, 2817], [7003, 7763, 8135]), // Koulosse
        new([1188], [2349, 2710, 2828], [7005, 7796, 8179]), // Blop Multicolore Royal
        new([382], [2350, 2722, 2832], [7007, 7808, 8195]), // Tofu Royal
        new([121], [2351, 2723, 2829], [7009, 7799, 8183]), // Minotoror
        new([4278], [2352, 2711, 2827], [7011, 7793, 8175]), // Pounicheur
        new([1071], [2353, 2712, 2823], [7013, 7781, 8159]), // Silf le Rasboul Majeur
        new([780], [2354, 2709, 2834], [7015, 7814, 8203]), // Skeunk
        new([940], [2355, 2716, 2825], [7017, 7787, 8167]), // Rat Blanc
        new([3556], [2369, 2726, 2860], [7043, 7862, 8307]), // Kanigroula
        new([827], [2370, 2740, 2856], [7045, 7856, 8291]), // Minotot
        new([4264], [2371, 2737, 2863], [7047, 7865, 8319]), // Ush Galesh
        new([2877], [2372, 2733, 2843], [7049, 7844, 8239]), // Ben le Ripate
        new([6204, 6212], [2373, 2728, 2837], [7051, 7820, 8215]), // Hanshi et Shihan
        new([3234], [2374, 2745, 2873], [7053, 7895, 8359]), // Fuji Givrefoux Nourricière
        new([2967], [2375, 2742, 2858], [7055, 7868, 8299]), // Tengu Givrefoux
        new([4726], [2376, 2738, 2854], [7057, 7871, 8283]), // Père Ver
        new([423], [2377, 2759, 2861], [7059, 7880, 8311]), // Kralamoure Géant
        new([2968], [2378, 2755, 2855], [7061, 7877, 8287]), // Korriandre
        new([1159], [2379, 2758, 2866], [7063, 7886, 8331]), // Ougah
        new([1072, 1085, 1086, 1087], [2380, 2732, 2841], [7065, 7838, 8231]), // Tynril
        new([6249], [2381, 2730, 2845], [7067, 7832, 8247]), // Founoroshi
        new([3618], [2382, 2735, 2840], [7069, 7823, 8227]), // Haute Truche
        new([3651], [2383, 2729, 2842], [7071, 7850, 8235]), // Phossile
        new([3849], [2384, 2751, 2859], [7073, 7874, 8303]), // XLII
        new([1045], [2385, 2736, 2857], [7075, 7853, 8295]), // Kimbo
        new([3752], [2386, 2746, 2871], [7077, 7889, 8351]), // Toxoliath
        new([2848], [2387, 2739, 2846], [7079, 7841, 8537]), // Mansot Royal
        new([257], [2388, 2743, 2844], [7081, 7835, 8243]), // Chêne Mou
        new([478], [2389, 2757, 2872], [7083, 7883, 8355]), // Bworker
        new([3753], [2390, 2727, 2838], [7085, 7829, 8219]), // Capitaine Ekarlatte
        new([4609], [2391, 2741, 2839], [7087, 7826, 8223]), // El Piko
        new([943], [2392, 2734, 2836], [7089, 7847, 8211]), // Sphincter Cell
        new([2924], [2393, 2731, 2862], [7091, 7859, 8315]), // Obsidiantre
        new([2986], [2394, 2752, 2868], [7093, 7892, 8339]), // Kolosso
        new([4882], [2395, 2778, 2892], [7095, 7955, 8432]), // Anerice la Shushess
        new([3835], [2396, 2772, 2874], [7097, 7937, 8363]), // Vortex
        new([2864], [2397, 2744, 2864], [7099, 7901, 8323]), // Glourséleste
        new([3534], [2398, 2747, 2879], [7101, 7925, 8383]), // Merkator
        new([3384], [2399, 2753, 2880], [7103, 7916, 8387]), // Klime
        new([4967], [2400, 2774, 2895], [7105, 7958, 8444]), // Ilyzaelle
        new([3828], [2401, 2765, 2881], [7107, 7934, 8391]), // Protozorreur
        new([3391], [2402, 2760, 2867], [7109, 7910, 8335]), // Missiz Frizz
        new([3726], [2403, 2780, 2876], [7111, 7931, 8371]), // Reine des Voleurs
        new([4803], [2404, 2754, 2869], [7113, 7907, 8343]), // Comte Razof
        new([5110], [2405, 2766, 2896], [7115, 7964, 8448]), // Bethel Akarna
        new([3648], [2406, 2776, 2877], [7117, 7928, 8375]), // Roi Nidas
        new([2942], [2407, 2761, 2870], [7119, 7898, 8347]), // Grolloum
        new([4263], [2408, 2773, 2883], [7121, 7940, 8399]), // Chalœil
        new([4460], [2409, 2764, 2894], [7123, 7943, 8440]), // Capitaine Meno
        new([5319], [2410, 2771, 2897], [7125, 7967, 8452]), // Dazak Martegel
        new([4453], [2411, 2767, 2891], [7127, 7946, 8428]), // Larve de Koutoulou
        new([2854], [2413, 2721, 2830], [7131, 7802, 8187]), // Royalmouth
        new([3564], [2414, 2749, 2865], [7133, 7904, 8327]), // Ombre
        new([3409], [2415, 2750, 2878], [7135, 7913, 8379]), // Sylargh
        new([3397], [2416, 2756, 2882], [7137, 7919, 8395]), // Nileza
        new([3416], [2417, 2748, 2875], [7139, 7922, 8367]), // Comte Harebourg
        new([4444], [2418, 2775, 2889], [7141, 7949, 8420]), // Dantinéa
        new([4744], [2419, 2762, 2893], [7143, 7952, 8436]), // Tal Kasha
        new([5100], [2420, 2777, 2890], [7145, 7961, 8424]), // Solar
        new([5806], [2421, 2763, 2898], [7147, 7970, 8456]), // Torkélonia
        new([6026], [2422, 2770, 2901], [7149, 7973, 8468]), // Corruption
        new([6014], [2423, 2779, 2900], [7151, 7976, 8464]), // Guerre
        new([5955], [2424, 2768, 2899], [7153, 7979, 8460]), // Servitude
        new([5990], [2425, 2769, 2902], [7155, 7982, 8472]), // Misère
        new([5823], [2426, 2706, 2802], [7157, 7736, 8072]), // Draegnerys
        new([5819], [2427, 2707, 2822], [7159, 7778, 8155]), // Kharnozor
        new([6394], [5048, 5053, 5057], [10862, 10876, 10894]), // Koumiho
        new([6388], [5049, 5052, 5056], [10864, 10872, 10889]), // Shogun Tofugawa
        new([6472], [5050, 5054, 5058], [10866, 10880, 10899]), // Roi Imagami
        new([6478], [5051, 5055, 5059], [10868, 10884, 10904]), // Reine Amirukam
        new([107], [5234, 5235, 5236], [11312, 11316, 11321]), // Hell Mina
        new([6792], [5239, 5700, 5701], [11325, 11786, 11791]), // L'Éternel Conflit
        new([6903], [5702, 5703, 5704], [11793, 11797, 11802]), // Directeur Grunob
        new([6654], [5796, 5797, 5798], [12560, 12564, 12569]), // Kabahal
        new([7197], [7768, 7769, 7770], [15885, 15889, 15894]), // Rakoopeur
        new([7219], [7771, 7772, 7773], [15896, 15900, 15905]), // Barbéryl Clochecuivre
        new([7210], [7774, 7775, 7776], [15907, 15911, 15916]), // Belladone
    ];

    private static readonly Dictionary<int, Route> ByBoss =
        Routes.SelectMany(r => r.Bosses.Select(id => (id, r))).ToDictionary(t => t.id, t => t.r);
    private static readonly HashSet<int> Badges = Routes.SelectMany(r => r.Achievements).ToHashSet();
    internal static bool IsBadge(int id) => Badges.Contains(id);
    private static readonly HashSet<int> Objectives = Routes.SelectMany(r => r.Objectives).ToHashSet();
    private static readonly Lazy<DateTimeOffset> Opened = new(() =>
        Opening(Path.Combine(Paths.Root, "bases", "temporis-opening.utc"), DateTimeOffset.UtcNow));

    internal static DateTimeOffset Opening(string file, DateTimeOffset now)
    {
        if (!File.Exists(file))
        {
            using var stream = new FileStream(file, FileMode.CreateNew, FileAccess.Write);
            using var writer = new StreamWriter(stream);
            writer.WriteLine(now.ToUniversalTime().ToString("O", CultureInfo.InvariantCulture));
            return now;
        }
        return DateTimeOffset.ParseExact(File.ReadAllText(file).Trim(), "O", CultureInfo.InvariantCulture);
    }

    internal static void Start()
    {
        if (OsatopiaSeason.Enabled)
            Console.WriteLine($"[Temporis] Dungeon waves start at {Opened.Value:O}.");
    }

    internal static int Wave(DateTimeOffset opened, DateTimeOffset now)
        => (now - opened).TotalDays switch { < 0 => 0, < 7 => 1, < 14 => 2, _ => 3 };

    internal static int Current => OsatopiaSeason.Enabled ? Wave(Opened.Value, DateTimeOffset.UtcNow) : 0;

    internal static string Resolve(int id, string original) => original switch
    {
        "BI=1" when Objectives.Contains(id) => $"Tw={id}",
        // Two third-wave rows duplicate the first requirement instead of checking the second.
        "OA=2346" when id == 8525 => "OA=2725",
        "OA=2423" when id == 8584 => "OA=2779",
        _ => original
    };

    internal static IEnumerable<(int Achievement, int Objective)> Credits(
        int wave, IEnumerable<int> guardians, IReadOnlyDictionary<int, int> beaten, Func<int, bool> earned)
    {
        if (wave is < 1 or > 3) yield break;
        foreach (int boss in guardians)
        {
            if (!ByBoss.TryGetValue(boss, out var route) || route.Bosses[0] != boss ||
                !route.Bosses.All(id => beaten.TryGetValue(id, out int n) && n > 0)) continue;
            for (int i = 0; i < wave; i++)
            {
                if (earned(route.Achievements[i])) continue;
                yield return (route.Achievements[i], route.Objectives[i]);
                break;
            }
        }
    }

    internal static void Won(long map, IReadOnlyDictionary<int, int> beaten)
    {
        if (!OsatopiaSeason.Enabled || Achievements.Log is not { } log ||
            DungeonManager.OfRoom(map) is not { } dungeon) return;
        foreach (var (achievement, objective) in Credits(Current, dungeon.Bosses, beaten,
                     id => log.Has(id) && !log.ByAnother(id)))
        {
            if (Achievements.Tally("Tw", objective) == 0) Achievements.SetTally("Tw", objective, 1);
            SessionContext.State.AchievementsPending.Add(achievement);
        }
    }
}
