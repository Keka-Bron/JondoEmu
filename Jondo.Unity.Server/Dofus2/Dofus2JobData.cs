using System.Collections;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Unity.Launcher;

namespace Jondo.Unity.Server.Dofus2;

internal sealed record Dofus2Job(int Id, int SpecialisationOf, IReadOnlySet<int> Tools);

/// <summary>What a skill of Skills.d2o does: it gathers an item, makes some, or changes one.</summary>
internal sealed record Dofus2Skill(int Id, int Job, int Interactive, int LevelMin, int Gathers, IReadOnlySet<int> Crafts,
    bool Forgemagus, bool Repair, int Modifies, string Animation)
{
    /// <summary>The skills of the base job: anyone uses them, without a tool, a level or experience.</summary>
    public bool IsForAll => Job == Dofus2JobData.BaseJob;

    public bool IsGathering => Gathers > 0 && (!(IsForAll && Interactive == Dofus2JobData.EventElement) || Dofus2InteractiveTypes.IsFind(Id));
    public bool IsSmithmagic => Forgemagus || Repair;
    public bool IsCrushing => Id == Dofus2JobData.CrushItem;
    public bool IsWorkshop => Crafts.Count > 0 || IsSmithmagic || IsCrushing || Id == Dofus2JobData.WrapGift;
}

internal sealed record Dofus2Recipe(int Result, IReadOnlyDictionary<int, int> Ingredients);

/// <summary>
/// The jobs of the 2.07: their tables, read from the client (Jobs, Skills, Recipes), and the rules it does not carry.
/// Those rules are the ones the game had up to its 2.x job overhaul: levels to 100, a slot more every twenty levels,
/// a chance that depends on the slots a recipe leaves free, and experience by the number of slots.
/// </summary>
internal static class Dofus2JobData
{
    public const int BaseJob = 1, MaxLevel = 100, MaxJobs = 3;
    public const int CrushItem = 181, WrapGift = 209, ConsultDirectory = 170;

    /// <summary>The Frosteez, whose type the elements of six events share: only the farmer's skill is for its drawing.</summary>
    public const int EventElement = 134;

    /// <summary>The level every job must have before the fourth lesson is asked for, and a job before its smithmagic.</summary>
    public const int LevelForAnother = 30, LevelForSpecialisation = 65;

    public static IReadOnlyDictionary<int, Dofus2Job> Jobs { get; private set; } = new Dictionary<int, Dofus2Job>();
    public static IReadOnlyDictionary<int, Dofus2Skill> Skills { get; private set; } = new Dictionary<int, Dofus2Skill>();
    private static Dictionary<int, List<Dofus2Recipe>> _recipes = [];

    public static void Open(string clientFolder)
    {
        string common = Path.Combine(clientFolder, "data", "common");
        IEnumerable<Dictionary<string, object?>> Read(string file) => D2oFile.Open(Path.Combine(common, file)).ReadAll();
        static int Int(object? value) => Convert.ToInt32(value);
        static List<int> Ints(object? value) => (value as IList ?? Array.Empty<object>()).Cast<object?>().Select(Int).ToList();

        Jobs = Read("Jobs.d2o").Select(j => new Dofus2Job(Int(j["id"]), Int(j["specializationOfId"]), Ints(j["toolIds"]).ToHashSet()))
            .ToDictionary(j => j.Id);
        Skills = Read("Skills.d2o").Select(s => new Dofus2Skill(Int(s["id"]), Int(s["parentJobId"]), Int(s["interactiveId"]),
                Int(s["levelMin"]), Int(s["gatheredRessourceItem"]), Ints(s["craftableItemIds"]).ToHashSet(),
                s["isForgemagus"] is true, s["isRepair"] is true, Int(s["modifiableItemType"]), s["useAnimation"] as string ?? ""))
            .ToDictionary(s => s.Id);
        _recipes = Read("Recipes.d2o").Select(r => new Dofus2Recipe(Int(r["resultId"]),
                Ints(r["ingredientIds"]).Zip(Ints(r["quantities"])).GroupBy(p => p.First).ToDictionary(g => g.Key, g => g.Sum(p => p.Second))))
            .GroupBy(r => r.Result).ToDictionary(g => g.Key, g => g.ToList());
        Complete();
        Dofus2Log.Info("jobs", $"{Jobs.Count} jobs, {Skills.Count} skills, {_recipes.Count} recipes");
    }

    /// <summary>What the client's files lack: content/dofus2/jobs.json.</summary>
    private static void Complete()
    {
        var root = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/jobs.json"))).RootElement;
        var skills = Skills.ToDictionary(s => s.Key, s => s.Value);
        foreach (var row in root.GetProperty("recipes").EnumerateArray())
        {
            int item = row.GetProperty("item").GetInt32(), skill = row.GetProperty("skill").GetInt32();
            var ingredients = row.GetProperty("ingredients").EnumerateArray().ToDictionary(i => i[0].GetInt32(), i => i[1].GetInt32());
            if (!_recipes.TryGetValue(item, out var known)) _recipes[item] = known = [];
            known.Add(new Dofus2Recipe(item, ingredients));
            skills[skill] = skills[skill] with { Crafts = skills[skill].Crafts.Append(item).ToHashSet() };
        }
        foreach (var row in root.GetProperty("gathers").EnumerateArray())
        {
            int skill = row.GetProperty("skill").GetInt32();
            skills[skill] = skills[skill] with { Gathers = row.GetProperty("item").GetInt32() };
        }
        Skills = skills;
    }

    public static bool IsSpecialisation(int job) => Jobs.TryGetValue(job, out var j) && j.SpecialisationOf > 0;

    public static IEnumerable<Dofus2Skill> SkillsOf(int job) => Skills.Values.Where(s => s.Job == job).OrderBy(s => s.Id);

    public static IReadOnlyList<Dofus2Recipe> RecipesOf(int gid) => _recipes.GetValueOrDefault(gid) ?? [];

    /// <summary>The recipe of a skill made of exactly these ingredients.</summary>
    public static Dofus2Recipe? RecipeFor(Dofus2Skill skill, IReadOnlyDictionary<int, int> ingredients) => skill.Crafts
        .SelectMany(RecipesOf)
        .FirstOrDefault(r => r.Ingredients.Count == ingredients.Count
                             && r.Ingredients.All(i => ingredients.GetValueOrDefault(i.Key) == i.Value));

    // ----- levels ---------------------------------------------------------------------------------------------

    /// <summary>The experience each level of a job asks for (level 1 first).</summary>
    private static readonly int[] Floors =
    [
        0, 50, 140, 271, 441, 653, 905, 1199, 1543, 1911, 2330, 2792, 3297, 3840, 4439, 5078, 5762, 6493, 7280, 8097,
        8980, 9898, 10875, 11903, 12985, 14122, 15315, 16564, 17873, 19242, 20672, 22166, 23726, 25353, 27048, 28815,
        30656, 32572, 34566, 36641, 38800, 41044, 43378, 45804, 48325, 50946, 53669, 56498, 59437, 62491, 65664, 68960,
        72385, 75943, 79640, 83482, 87475, 91624, 95937, 100421, 105082, 109930, 114971, 120215, 125671, 131348, 137256,
        143407, 149811, 156481, 163429, 170669, 178214, 186080, 194283, 202839, 211765, 221082, 230808, 240964, 251574,
        262660, 274248, 286364, 299037, 312297, 326175, 340705, 355924, 371870, 388582, 406106, 424486, 443772, 464016,
        485274, 507604, 531071, 555541, 581687,
    ];

    public static int FloorOf(int level) => Floors[Math.Clamp(level, 1, MaxLevel) - 1];

    /// <summary>The next level's floor; the last level has none, and its own is given again.</summary>
    public static int NextOf(int level) => FloorOf(level + 1);

    public static int LevelOf(long experience)
    {
        int index = Array.BinarySearch(Floors, (int)Math.Clamp(experience, 0, Floors[^1]));
        return index >= 0 ? index + 1 : ~index;
    }

    // ----- gathering ------------------------------------------------------------------------------------------

    /// <summary>The tenths of a second a gathering takes: twelve seconds, a tenth less per level.</summary>
    public static int GatheringTime(int level) => 120 - Math.Clamp(level, 1, MaxLevel);

    /// <summary>What a resource gives: one or two units more every five levels above its own.</summary>
    public static (int Min, int Max) Harvest(int jobLevel, int levelMin)
    {
        int over = Math.Max(0, jobLevel - levelMin) / 5;
        return (1 + over, 2 + over);
    }

    public static int GatheringExperience(int levelMin) => levelMin <= 1 ? 10 : 10 + levelMin / 2;

    // ----- crafting -------------------------------------------------------------------------------------------

    /// <summary>The slots of a workshop: two, three from level 10, and one more at 20, 40, 60, 80 and 100.</summary>
    public static int SlotsAt(int level) => level < 10 ? 2 : level < 20 ? 3 : 3 + level / 20;

    /// <summary>The chance (%) of a recipe that uses every slot, or all but one: 50 to 99 with the level.</summary>
    public static int ChanceAt(int level) => level < 10 ? 50 : 54 + (level / 10 - 1) * 5;

    /// <summary>A recipe that leaves two slots free never fails.</summary>
    public static int Chance(int level, int slots) => slots <= SlotsAt(level) - 2 ? 100 : ChanceAt(level);

    /// <summary>The experience of a made item by the slots of its recipe; one that is too easy teaches nothing.</summary>
    public static int CraftExperience(int level, int slots)
    {
        (int experience, int until) = slots switch
        {
            1 => (1, 40), 2 => (10, 60), 3 => (25, 80), 4 => (50, 100), 5 => (100, 100), 6 => (250, 100), 7 => (500, 100),
            >= 8 => (1000, 100), _ => (0, 0),
        };
        return level < until ? experience : 0;
    }
}
