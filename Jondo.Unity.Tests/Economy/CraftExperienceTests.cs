using System.Collections.Generic;
using Xunit;
using JobExperience = Jondo.Unity.Server.Managers.JobExperience;

namespace Jondo.Unity.Tests.Economy;

/// <summary>
/// Pure tests for the craft experience rules: the per-type XP ratio, the per-craft formula and the
/// batch calculation that works out each craft at the level reached by the previous ones
/// </summary>
public sealed class CraftExperienceTests
{
    /// <summary>Identity bonus: no Almanax or server bonus.</summary>
    private static long NoBonus(long xp) => xp;

    // ─── CraftCoefficient: which ratio a recipe uses ─────────────────────────────────────────

    /// <summary>
    /// A ratio set on the recipe itself (zero or more) is used as is and the item type is ignored,
    /// including 0, which means "gives no experience".
    /// </summary>
    [Theory]
    [InlineData(50, 12, 50)]    // hardcoded ratio of 50 on a potion
    [InlineData(100, 33, 100)]  // hardcoded ratio of 100 on bread
    [InlineData(0, 12, 0)]      // hardcoded ratio of 0
    public void An_explicit_ratio_wins_over_the_item_type(int ratio, int typeId, int expected)
        => Assert.Equal(expected, JobExperience.CraftCoefficient(ratio, typeId));

    /// <summary>
    /// With a ratio of -1 the coefficient comes from the item type's table.
    /// </summary>
    [Theory]
    [InlineData(12, 5)]     // potion
    [InlineData(33, 5)]     // bread
    [InlineData(60, 2)]     // oil
    [InlineData(40, 30)]    // alloy
    [InlineData(84, 60)]    // key
    [InlineData(151, 300)]  // trophy
    public void A_missing_ratio_falls_back_to_the_item_type(int typeId, int expected)
        => Assert.Equal(expected, JobExperience.CraftCoefficient(-1, typeId));

    /// <summary>
    /// A type that is not in the table (equipment, for instance) uses the default of 100%.
    /// </summary>
    [Theory]
    [InlineData(1)]    // amulet-like type not in the table
    [InlineData(9999)]
    public void An_unlisted_type_uses_the_default_ratio(int typeId)
        => Assert.Equal(JobExperience.DefaultCraftXpRatio, JobExperience.CraftCoefficient(-1, typeId));

    // ─── Craft: one craft ────────────────────────────────────────────────────────────────────

    /// <summary>
    /// The case seen in the real client: a level 43 job crafting a level 30 bread (ratio 5) is shown
    /// 11 XP. With the old formula the same craft paid 223.
    /// </summary>
    [Fact]
    public void A_low_ratio_consumable_matches_the_value_the_client_displays()
        => Assert.Equal(11, JobExperience.Craft(43, 30, 5));

    /// <summary>
    /// At the recipe's own level the XP is the recipe level times ratio / 5: 100% gives a whole job
    /// level (600 at level 30), the other ratios scale it linearly.
    /// </summary>
    [Theory]
    [InlineData(100, 600)]
    [InlineData(5, 30)]
    [InlineData(300, 1800)]
    [InlineData(60, 360)]
    public void At_the_same_level_the_ratio_scales_the_experience_linearly(int ratio, int expected)
        => Assert.Equal(expected, JobExperience.Craft(30, 30, ratio));

    /// <summary>
    /// A ratio of zero (or below) or a recipe without a level gives nothing.
    /// </summary>
    [Theory]
    [InlineData(30, 30, 0)]
    [InlineData(30, 30, -1)]
    [InlineData(30, 0, 100)]
    public void No_ratio_or_no_recipe_level_gives_nothing(int job, int recipe, int ratio)
        => Assert.Equal(0, JobExperience.Craft(job, recipe, ratio));

    /// <summary>
    /// A job below the recipe's level has no fall-off: it is treated as a gap of zero, not a negative one.
    /// </summary>
    [Fact]
    public void A_job_below_the_recipe_level_has_no_penalty()
        => Assert.Equal(JobExperience.Craft(30, 30), JobExperience.Craft(10, 30));

    /// <summary>
    /// For the same recipe, the more the job outlevels it the less each craft gives, never more.
    /// </summary>
    [Fact]
    public void Experience_never_rises_as_the_job_outlevels_the_recipe()
    {
        int previous = int.MaxValue;
        foreach (int job in new[] { 30, 31, 32, 40, 60, 100, 130, 200 })
        {
            int xp = JobExperience.Craft(job, 30);
            Assert.True(xp <= previous, $"job {job} gave {xp}, more than the previous {previous}");
            previous = xp;
        }
    }

    /// <summary>
    /// The cutoff boundary: a gap of exactly 100 levels still pays, 101 pays nothing. The first row is
    /// the guide's own example (a level 125 job gets nothing from recipes under level 25).
    /// </summary>
    [Theory]
    [InlineData(125, 25, true)]   // gap 100
    [InlineData(125, 24, false)]  // gap 101
    [InlineData(200, 100, true)]  // gap 100
    [InlineData(200, 99, false)]  // gap 101
    [InlineData(130, 30, true)]   // gap 100
    [InlineData(131, 30, false)]  // gap 101
    public void A_recipe_more_than_one_hundred_levels_below_the_job_gives_nothing(int job, int recipe, bool pays)
    {
        int xp = JobExperience.Craft(job, recipe);
        if (pays) Assert.True(xp > 0, $"job {job} on recipe {recipe} should still pay, gave {xp}");
        else Assert.Equal(0, xp);
    }

    /// <summary>
    /// Values on both sides of the 100-level boundary, to pin the formula and the cutoff together.
    /// </summary>
    [Theory]
    [InlineData(125, 25, 29)]
    [InlineData(200, 100, 118)]
    [InlineData(130, 30, 35)]
    public void The_last_paying_gap_still_follows_the_formula(int job, int recipe, int expected)
        => Assert.Equal(expected, JobExperience.Craft(job, recipe));

    /// <summary>
    /// The cutoff is the gap, so it also holds for a low-ratio recipe and for any ratio, even a
    /// trophy's 300%.
    /// </summary>
    [Theory]
    [InlineData(5)]
    [InlineData(100)]
    [InlineData(300)]
    public void The_cutoff_holds_whatever_the_ratio(int ratio)
        => Assert.Equal(0, JobExperience.Craft(151, 50, ratio)); // gap 150

    /// <summary>
    /// Values measured away from the recipe's level, checked by hand against the formula.
    /// </summary>
    [Theory]
    [InlineData(31, 545)]
    [InlineData(32, 494)]
    [InlineData(40, 265)]
    [InlineData(60, 115)]
    [InlineData(100, 51)]
    [InlineData(130, 35)]
    public void The_fall_off_follows_the_formula(int jobLevel, int expected)
        => Assert.Equal(expected, JobExperience.Craft(jobLevel, 30));

    // ─── CraftBatch: several crafts in a row ─────────────────────────────────────────────────

    /// <summary>
    /// An empty batch gives nothing and never asks for a bonus.
    /// </summary>
    [Fact]
    public void An_empty_batch_gives_nothing()
    {
        int calls = 0;
        long total = JobExperience.CraftBatch(JobExperience.Floor(43), 30, 5, 0, xp => { calls++; return xp; });
        Assert.Equal(0, total);
        Assert.Equal(0, calls);
    }

    /// <summary>
    /// A batch that stays within one job level is simply the single craft times the count.
    /// </summary>
    [Fact]
    public void A_batch_inside_one_level_is_the_single_craft_times_the_count()
    {
        long start = JobExperience.Floor(43); // 18,060; level 44 starts at 18,920
        long total = JobExperience.CraftBatch(start, 30, 5, 10, NoBonus);
        Assert.Equal(10 * JobExperience.Craft(43, 30, 5), total); // 10 x 11
        Assert.Equal(110, total);
        Assert.Equal(43, JobExperience.LevelOf(start + total));
    }

    /// <summary>
    /// The fix for the bug seen in play: crossing a level-up inside a batch must lower the XP of
    /// the crafts after it, so the total is below "starting level x count".
    /// Five level-30 crafts from level 30: 600, 545, 545, 494, 449 = 2633, where the old
    /// calculation paid 5 x 600 = 3000.
    /// </summary>
    [Fact]
    public void A_batch_that_levels_up_pays_the_lower_rate_after_each_level()
    {
        long start = JobExperience.Floor(30);
        long total = JobExperience.CraftBatch(start, 30, 100, 5, NoBonus);

        Assert.Equal(2633, total);
        Assert.True(total < 5 * JobExperience.Craft(30, 30));
        Assert.Equal(34, JobExperience.LevelOf(start + total));
    }

    /// <summary>
    /// The batch is exactly what crafting one at a time would have given: grant each craft's
    /// experience through <c>JobExperience.Add</c>, as the server does, and compare the total.
    /// </summary>
    [Theory]
    [InlineData(30, 30, 100, 5)]
    [InlineData(10, 10, 100, 4)]
    [InlineData(43, 30, 5, 50)]
    [InlineData(1, 1, 50, 20)]
    [InlineData(100, 90, 300, 12)]
    public void A_batch_equals_the_same_crafts_one_by_one(int jobLevel, int recipeLevel, int ratio, int count)
    {
        long start = JobExperience.Floor(jobLevel);
        long batch = JobExperience.CraftBatch(start, recipeLevel, ratio, count, NoBonus);

        var jobs = new Dictionary<int, JobExperience.Progress>
        {
            [1] = new JobExperience.Progress { JobId = 1, Experience = start }
        };
        long oneByOne = 0;
        for (int i = 0; i < count; i++)
        {
            int level = jobs[1].Level;
            long gain = JobExperience.Craft(level, recipeLevel, ratio);
            JobExperience.Add(jobs, 1, gain, out _);
            oneByOne += gain;
        }

        Assert.Equal(oneByOne, batch);
    }

    /// <summary>
    /// The bonus is applied to every craft, before the level is worked out, so a doubling bonus
    /// makes the job level up faster and the later crafts fall off sooner.
    /// Same five crafts as above with x2: 1200, 1090, 898, 822, 698 = 4708 (not 2 x 2633 = 5266).
    /// </summary>
    [Fact]
    public void The_bonus_applies_per_craft_and_feeds_the_next_level()
    {
        long total = JobExperience.CraftBatch(JobExperience.Floor(30), 30, 100, 5, xp => xp * 2);
        Assert.Equal(4708, total);
        Assert.NotEqual(2 * 2633, total);
    }

    /// <summary>
    /// The bonus function is called once per craft actually done, not once for the batch.
    /// </summary>
    [Fact]
    public void The_bonus_is_asked_once_per_craft()
    {
        int calls = 0;
        JobExperience.CraftBatch(JobExperience.Floor(20), 20, 100, 7, xp => { calls++; return xp; });
        Assert.Equal(7, calls);
    }

    /// <summary>
    /// A ratio of zero makes every craft of the batch worth nothing, and the batch total too.
    /// </summary>
    [Fact]
    public void A_zero_ratio_batch_gives_nothing()
        => Assert.Equal(0, JobExperience.CraftBatch(JobExperience.Floor(30), 30, 0, 10, NoBonus));

    /// <summary>
    /// Near the level cap the batch stops at the cap: the last craft is cut to what is left, and
    /// nothing is paid beyond the maximum experience.
    /// </summary>
    [Fact]
    public void A_batch_never_pays_beyond_the_level_cap()
    {
        long cap = JobExperience.Floor(JobExperience.MaxLevel);

        long total = JobExperience.CraftBatch(cap - 100, 200, 100, 3, NoBonus);
        Assert.Equal(100, total);
    }

    /// <summary>
    /// A job already at the cap earns nothing, and the bonus is not even asked.
    /// </summary>
    [Fact]
    public void A_job_at_the_cap_earns_nothing()
    {
        int calls = 0;
        long cap = JobExperience.Floor(JobExperience.MaxLevel);

        long total = JobExperience.CraftBatch(cap, 200, 100, 3, xp => { calls++; return xp; });

        Assert.Equal(0, total);
        Assert.Equal(0, calls);
    }

    /// <summary>
    /// The level-1 recipe at 50% ratio (the tutorial-style recipes): first craft pays 10, which is
    /// half of the 20 needed for level 2, so two crafts are needed to level up.
    /// </summary>
    [Fact]
    public void A_level_one_recipe_at_half_ratio_needs_two_crafts_to_level_up()
    {
        Assert.Equal(10, JobExperience.CraftBatch(0, 1, 50, 1, NoBonus));
        long twoCrafts = JobExperience.CraftBatch(0, 1, 50, 2, NoBonus);
        Assert.Equal(20, twoCrafts);
        Assert.Equal(2, JobExperience.LevelOf(twoCrafts));
    }

    /// <summary>
    /// A batch can cross the cutoff by levelling up. A level 101 job crafting a level 1 recipe is
    /// exactly at the last paying gap (100). With a x1000 bonus the first craft gives 3,000, which
    /// takes the job to level 102, a gap of 101, so the other four crafts give nothing.
    /// Without the cutoff this batch would have paid 15,000.
    /// </summary>
    [Fact]
    public void A_batch_stops_paying_once_levelling_up_puts_the_recipe_past_the_cutoff()
    {
        long start = JobExperience.Floor(101);
        long total = JobExperience.CraftBatch(start, 1, 300, 5, xp => xp * 1000);

        Assert.Equal(3000, total);
        Assert.Equal(102, JobExperience.LevelOf(start + total));
    }

    /// <summary>
    /// A batch of recipes already past the cutoff gives nothing, and does not stop the batch from running.
    /// </summary>
    [Fact]
    public void A_batch_of_recipes_far_below_the_job_gives_nothing()
        => Assert.Equal(0, JobExperience.CraftBatch(JobExperience.Floor(125), 24, 100, 10, xp => xp));

    // ─── Corrections on top: the client's data and arithmetic ──────────────────────────────

    /// <summary>
    /// The type ratios come from the client's ItemTypeData (datos/item_types_3.6.10.11.json), not
    /// from a list by hand: rough stones 10, seeds 3, and the two types the client sets to 0 (maps,
    /// guarantees) were missing from the list the server first had.
    /// </summary>
    [Theory]
    [InlineData(51, 10)]
    [InlineData(58, 3)]
    [InlineData(174, 0)]
    [InlineData(197, 0)]
    public void Every_type_ratio_of_the_client_data_is_used(int typeId, int expected)
        => Assert.Equal(expected, JobExperience.CraftCoefficient(-1, typeId));

    /// <summary>
    /// The client divides the ratio by 100 in single precision before it multiplies (divss, then
    /// cvtps2pd): 2 % is 0.0199999996 there, so a level-50 oil at job level 50 shows 19, not 20.
    /// </summary>
    [Fact]
    public void The_ratio_is_taken_in_single_precision_as_the_client_does()
    {
        Assert.Equal(19, JobExperience.Craft(50, 50, 2));
        Assert.Equal(1000, JobExperience.Craft(50, 50, 100));
    }
    }