using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Jondo.Dofus2.Data;
using Jondo.Dofus2.Protocol;
using Jondo.Unity.Launcher;
using Jondo.Unity.Server.Dofus2;
using Jondo.Unity.Server.Managers;
using Xunit;

namespace Jondo.Unity.Tests.Dofus2;

/// <summary>The rules of the 2.7.6 jobs and the messages that tell them, with the client's own data.</summary>
public sealed class Dofus2JobsTests
{
    private const int Lumberjack = 2, SwordSmith = 11, Baker = 25, Miner = 24, Farmer = 28, SwordMagus = 44, Hunter = 41;

    private static bool Open()
    {
        if (Dofus2Maps.FindClient() is not { } client) return false;
        Dofus2Maps.Open(client);
        Dofus2Items.Open(client);
        Dofus2Interactives.Open(client);
        Dofus2JobData.Open(client);
        return true;
    }

    private static Dofus2KnownJob At(int job, int level) => new() { Job = job, Experience = Dofus2JobData.FloorOf(level) };

    // ----- levels, slots and chances --------------------------------------------------------------------------

    [Theory]
    [InlineData(0, 1)]
    [InlineData(49, 1)]
    [InlineData(50, 2)]
    [InlineData(581_686, 99)]
    [InlineData(581_687, 100)]
    [InlineData(9_000_000, 100)]
    public void Experience_gives_the_level(long experience, int level) => Assert.Equal(level, Dofus2JobData.LevelOf(experience));

    [Fact]
    public void Every_level_starts_at_its_floor()
    {
        for (int level = 1; level <= Dofus2JobData.MaxLevel; level++)
        {
            Assert.Equal(level, Dofus2JobData.LevelOf(Dofus2JobData.FloorOf(level)));
            if (level > 1) Assert.Equal(level - 1, Dofus2JobData.LevelOf(Dofus2JobData.FloorOf(level) - 1));
        }
        Assert.Equal(Dofus2JobData.FloorOf(100), Dofus2JobData.NextOf(100));
    }

    [Theory]
    [InlineData(1, 2)]
    [InlineData(9, 2)]
    [InlineData(10, 3)]
    [InlineData(19, 3)]
    [InlineData(20, 4)]
    [InlineData(40, 5)]
    [InlineData(60, 6)]
    [InlineData(80, 7)]
    [InlineData(99, 7)]
    [InlineData(100, 8)]
    public void The_level_gives_the_slots(int level, int slots) => Assert.Equal(slots, Dofus2JobData.SlotsAt(level));

    [Fact]
    public void Two_free_slots_make_a_recipe_certain()
    {
        Assert.Equal(50, Dofus2JobData.Chance(1, 2));
        Assert.Equal(50, Dofus2JobData.Chance(1, 1));
        Assert.Equal(100, Dofus2JobData.Chance(10, 1));
        Assert.Equal(99, Dofus2JobData.Chance(100, 8));
        Assert.Equal(100, Dofus2JobData.Chance(100, 6));
    }

    [Fact]
    public void An_easy_recipe_teaches_nothing()
    {
        Assert.Equal(1, Dofus2JobData.CraftExperience(39, 1));
        Assert.Equal(0, Dofus2JobData.CraftExperience(40, 1));
        Assert.Equal(1000, Dofus2JobData.CraftExperience(100 - 1, 8));
    }

    [Fact]
    public void A_better_gatherer_takes_more_in_less_time()
    {
        Assert.Equal((1, 2), Dofus2JobData.Harvest(1, 1));
        Assert.True(Dofus2JobData.Harvest(100, 1).Max > Dofus2JobData.Harvest(50, 1).Max);
        Assert.True(Dofus2JobData.GatheringTime(100) < Dofus2JobData.GatheringTime(1));
        Assert.Equal(20, Dofus2JobData.GatheringTime(100));
    }

    // ----- learning and forgetting ----------------------------------------------------------------------------

    [Fact]
    public void Three_jobs_and_no_more()
    {
        if (!Open()) return;
        Assert.Null(Dofus2Jobs.Refusal([], Farmer));
        Assert.Equal(11, Dofus2Jobs.Refusal([At(Farmer, 1)], Farmer)?.Message);
        Assert.Equal(8, Dofus2Jobs.Refusal([At(Farmer, 29)], Baker)?.Message);
        Assert.Null(Dofus2Jobs.Refusal([At(Farmer, 30)], Baker));
        Assert.Equal(9, Dofus2Jobs.Refusal([At(Farmer, 100), At(Baker, 100), At(Miner, 100)], Lumberjack)?.Message);
    }

    [Fact]
    public void A_smithmagus_is_first_a_good_smith()
    {
        if (!Open()) return;
        Assert.NotNull(Dofus2Jobs.Refusal([], SwordMagus));
        Assert.NotNull(Dofus2Jobs.Refusal([At(SwordSmith, 64)], SwordMagus));
        Assert.Null(Dofus2Jobs.Refusal([At(SwordSmith, 65)], SwordMagus));
        // The specialisations have room of their own.
        Assert.Null(Dofus2Jobs.Refusal([At(SwordSmith, 65), At(Farmer, 100), At(Baker, 100)], SwordMagus));
    }

    [Fact]
    public void A_job_is_not_forgotten_under_its_specialisation()
    {
        if (!Open()) return;
        Assert.False(Dofus2Jobs.CanForget([], Farmer));
        Assert.True(Dofus2Jobs.CanForget([At(Farmer, 1)], Farmer));
        Assert.False(Dofus2Jobs.CanForget([At(SwordSmith, 65), At(SwordMagus, 1)], SwordSmith));
        Assert.True(Dofus2Jobs.CanForget([At(SwordSmith, 65), At(SwordMagus, 1)], SwordMagus));
    }

    // ----- what the grimoire is told --------------------------------------------------------------------------

    [Fact]
    public void The_grimoire_gets_the_jobs_and_then_their_experience()
    {
        if (!Open()) return;
        var sent = Dofus2Jobs.ListOf([At(Farmer, 1), At(SwordSmith, 100)]);
        int described = Array.FindIndex(sent, m => m is JobDescriptionMessage), counted = Array.FindIndex(sent, m => m is JobExperienceMultiUpdateMessage);
        // The description empties the client's list, so the experience has to come after it.
        Assert.True(described >= 0 && described < counted);
        Assert.Equal([(uint)Farmer, (uint)SwordSmith], ((JobDescriptionMessage)sent[described]).JobsDescription.Select(j => j.JobId));
        var smith = ((JobExperienceMultiUpdateMessage)sent[counted]).ExperiencesUpdate.Single(e => e.JobId == SwordSmith);
        Assert.Equal(100u, smith.JobLevel);
        Assert.Equal(Dofus2JobData.FloorOf(100), (int)smith.JobXP);
    }

    [Fact]
    public void A_description_has_only_the_skills_of_the_level()
    {
        if (!Open()) return;
        var beginner = Dofus2Jobs.Describe(Farmer, 1).Skills;
        var master = Dofus2Jobs.Describe(Farmer, 100).Skills;
        Assert.NotEmpty(beginner);
        Assert.True(beginner.Count < master.Count);
        Assert.Contains(master, s => s is SkillActionDescriptionCollect);
        Assert.All(master.OfType<SkillActionDescriptionCollect>(), s => Assert.Equal((uint)Dofus2JobData.GatheringTime(100), s.Time));
        var crafts = Dofus2Jobs.Describe(SwordSmith, 100).Skills.OfType<SkillActionDescriptionCraft>().ToList();
        Assert.NotEmpty(crafts);
        Assert.All(crafts, s => Assert.Equal(8u, s.MaxSlots));
    }

    // ----- items ----------------------------------------------------------------------------------------------

    [Fact]
    public void A_recipe_wants_exactly_its_ingredients()
    {
        if (!Open()) return;
        var skill = Dofus2JobData.SkillsOf(SwordSmith).First(s => s.IsWorkshop && s.Crafts.Count > 0);
        int found = 0;
        foreach (int gid in skill.Crafts)
        {
            // The recipe is asked back with its own ingredients, one too many and one stranger.
            if (RecipeOf(skill, gid) is not { } recipe) continue;
            found++;
            var ingredients = recipe.Ingredients.ToDictionary(i => i.Key, i => i.Value);
            Assert.NotNull(Dofus2JobData.RecipeFor(skill, ingredients));
            ingredients[ingredients.Keys.First()]++;
            Assert.NotEqual(gid, Dofus2JobData.RecipeFor(skill, ingredients)?.Result);
        }
        Assert.True(found > 0);
    }

    internal static Dofus2Recipe? RecipeOf(Dofus2Skill skill, int gid) =>
        Dofus2JobData.RecipesOf(gid).FirstOrDefault(r => Dofus2Items.Exists(r.Result) && r.Ingredients.Keys.All(Dofus2Items.Exists));

    [Theory]
    [InlineData(1, 1)]
    [InlineData(100, 50)]
    [InlineData(200, 100)]
    public void The_item_asks_for_half_its_level(int item, int level) => Assert.Equal(level, Dofus2Jobs.MagusLevelFor(item));

    [Fact]
    public void A_better_magus_or_potion_changes_the_element_more_often()
    {
        Assert.True(Dofus2Jobs.PotionOdds(100, 100, 1) > Dofus2Jobs.PotionOdds(50, 100, 1));
        Assert.True(Dofus2Jobs.PotionOdds(100, 50, 1) > Dofus2Jobs.PotionOdds(100, 200, 1));
        for (int job = 1; job <= 100; job += 33)
            for (int item = 1; item <= 200; item += 33)
                Assert.InRange(Dofus2Jobs.PotionOdds(job, item, 25), 0, 1);
    }

    // ----- the map ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Interactive types no map of this version draws: the potato table, the skills 110, 151, 152 and 209 of the old
    /// events, and the strange shadow.
    /// </summary>
    private static readonly int[] Undrawn = [49, 88, 99, 103, 104];

    [Fact]
    public void Every_skill_has_somewhere_to_be_used()
    {
        if (!Open()) return;
        var used = new HashSet<int>();
        foreach (long map in Maps())
            foreach (var element in Dofus2Interactives.On(map))
                used.UnionWith(element.Skills.Select(s => s.Skill));
        var unused = Dofus2JobData.Skills.Values
            .Where(s => Dofus2Jobs.IsOurs(s.Id) && !used.Contains(s.Id) && !Undrawn.Contains(s.Interactive))
            .Select(s => $"{s.Id} (type {s.Interactive})").ToList();
        Assert.True(unused.Count == 0, "skills without an element: " + string.Join(", ", unused));
    }

    private static IEnumerable<long> Maps() => D2oFile.Open(Path.Combine(Dofus2Maps.FindClient()!, "data", "common", "MapPositions.d2o"))
        .ReadAll().Select(p => Convert.ToInt64(p["id"])).Where(Dofus2Maps.Exists);

    /// <summary>Every warp starts at something its map has, and nobody lands in a wall or on the way back.</summary>
    [Fact]
    public void Every_door_leads_somewhere_one_can_stand()
    {
        if (!Open()) return;
        using var file = JsonDocument.Parse(File.ReadAllText(Paths.ContentFile("dofus2/teleporters.json")));
        var wrong = new List<string>();
        foreach (var warp in Entries(file.RootElement, "warps"))
        {
            long map = warp.GetProperty("map").GetInt64();
            int element = warp.GetProperty("element").GetInt32();
            if (Dofus2Interactives.On(map).All(e => e.Id != element)) wrong.Add($"{map}: no element {element}");
            Landing(warp);
        }
        foreach (var floor in Entries(file.RootElement, "floor")) Landing(floor);
        Assert.True(wrong.Count == 0, string.Join("; ", wrong.Take(20)));

        void Landing(JsonElement entry)
        {
            long to = entry.GetProperty("toMap").GetInt64();
            int cell = entry.GetProperty("toCell").GetInt32();
            if (!Dofus2Maps.Exists(to) || !Dofus2Maps.IsWalkable(to, cell)) wrong.Add($"{to}: cannot stand on {cell}");
        }
    }

    private static IEnumerable<JsonElement> Entries(JsonElement root, string name) =>
        root.TryGetProperty(name, out var list) ? list.EnumerateArray() : [];

    [Theory]
    [InlineData(10, 0, 0.0, 10)]
    [InlineData(10, 25, 0.6, 12)]
    [InlineData(10, 25, 0.4, 13)]
    public void Conquests_add_to_a_harvest(int quantity, int percent, double roll, int expected) =>
        Assert.Equal(expected, Dofus2Jobs.WithBonus(quantity, percent, roll));
}
