using Jondo.Unity.Server.Handlers;
using Jondo.Unity.Server.Managers;
using Jondo.Unity.Server.Network;

namespace DofusQoL.Modules.UniversalWorkbench;

internal static class UniversalWorkbenchCatalog
{
    internal sealed record Entry(
        int SkillId,
        int JobId,
        string Category,
        string JobKey,
        string ActionKey);

    private static readonly Entry[] CuratedEntries =
    [
        // Craft workshops (18)
        new(23, 26, "craft", "alchemist", "potion"),
        new(101, 2, "craft", "lumberjack", "saw"),
        new(32, 24, "craft", "miner", "smelt"),
        new(48, 24, "craft", "miner", "polish_stone"),
        new(27, 28, "craft", "farmer", "bake_bread"),
        new(47, 28, "craft", "farmer", "grind"),
        new(135, 36, "craft", "fisherman", "prepare_fish"),
        new(134, 41, "craft", "hunter", "prepare_meat"),
        new(20, 11, "craft", "smith", "forge"),
        new(15, 13, "craft", "carver", "carve"),
        new(13, 15, "craft", "shoemaker", "leatherwork"),
        new(12, 16, "craft", "jeweller", "craft_jewel"),
        new(63, 27, "craft", "tailor", "sew"),
        new(156, 60, "craft", "artificer", "forge_shield"),
        new(201, 60, "craft", "artificer", "forge_trophy"),
        new(380, 60, "craft", "artificer", "craft_prysmaradite"),
        new(171, 65, "craft", "handyman", "handicraft"),
        new(422, 79, "craft", "breeder", "breeding_gear"),

        // Smithmagic tables (6)
        new(113, 44, "smithmagic", "smithmagus", "smithmagic_weapon"),
        new(118, 48, "smithmagic", "carvmagus", "carvmagic_weapon"),
        new(164, 62, "smithmagic", "shoemagus", "shoemagic"),
        new(168, 63, "smithmagic", "jewelmagus", "jewelmagic"),
        new(166, 64, "smithmagic", "costumagus", "costumagic"),
        new(351, 74, "smithmagic", "artificemagus", "shieldmagic"),

        // Crusher & rune fusion (2)
        new(121, 1, "crusher", "base_runes", "fuse_runes"),
        new(181, 1, "crusher", "base_crusher", "break_items")
    ];

    private static readonly Dictionary<int, Entry> BySkill = CuratedEntries.ToDictionary(e => e.SkillId);

    public static bool IsSupportedSkill(int skillId)
    {
        if (!BySkill.ContainsKey(skillId))
            return false;

        if (skillId == Breaking.Skill)
            return true;

        if (!SkillManager.TryGet(skillId, out var skill))
            return false;

        return skill.IsForgemagus || RecipeManager.ForSkill(skillId).Count > 0;
    }

    public static object[] GetFunctionalStations(GameSession? session)
    {
        var result = new List<object>(CuratedEntries.Length);
        foreach (var entry in CuratedEntries)
        {
            bool isBreaker = entry.SkillId == Breaking.Skill;
            bool isForgemagus = false;
            int recipeCount = 0;

            if (!isBreaker)
            {
                if (!SkillManager.TryGet(entry.SkillId, out var skill))
                    continue;

                isForgemagus = skill.IsForgemagus;
                if (!isForgemagus)
                {
                    recipeCount = RecipeManager.ForSkill(entry.SkillId).Count;
                    if (recipeCount <= 0)
                        continue;
                }
            }

            int jobLevel = entry.JobId == WorkshopHandler.BaseJob || session == null
                ? 0
                : session.State.JobLevel(entry.JobId);

            int iconId = JobManager.TryGet(entry.JobId, out var job) ? job.IconId : -1;

            result.Add(new
            {
                skillId = entry.SkillId,
                jobId = entry.JobId,
                category = entry.Category,
                jobKey = "dofus_qol.workbench.job." + entry.JobKey,
                actionKey = "dofus_qol.workbench.action." + entry.ActionKey,
                jobLevel,
                recipeCount,
                isForgemagus,
                isBreaker,
                iconId
            });
        }

        return result.ToArray();
    }
}
