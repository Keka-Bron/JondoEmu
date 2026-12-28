using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Pets;

/// <summary>What becomes of a pet with what it is given and with the days that go by.</summary>
public static class PetCare
{
    /// <summary>A pet that is well and awake: only then it helps, and only then a mount can be ridden.</summary>
    public static bool IsFit(PetSheet pet) => pet.Health > 0 && pet.AsleepWith == 0;

    /// <summary>Gives it something so many times.</summary>
    /// <param name="levels">The levels the food gives by itself, if it is of those that do.</param>
    /// <param name="healing">The health it gives by itself.</param>
    /// <returns>How it is then and how many it has taken; null when it does not want it.</returns>
    public static (PetSheet Pet, int Taken)? Give(PetKind kind, PetSheet pet, int food, int quantity, int levels, int healing, DateTimeOffset now)
    {
        if (quantity <= 0)
            return null;
        pet = Later(kind, pet, now);
        if (kind.Sleeps.ContainsKey(food))
            return pet.AsleepWith != 0 ? null : (pet with { AsleepWith = food, AsleepSince = now.ToUnixTimeMilliseconds() }, 1);
        if (pet.AsleepWith != 0)
            return null;
        if (healing == 0)
            healing = kind.Remedies.GetValueOrDefault(food);
        if (healing != 0)
        {
            int missing = kind.Health - pet.Health;
            if (missing <= 0)
                return null;
            int taken = healing < 0 ? 1 : (int)Math.Min(quantity, ((long)missing + healing - 1) / healing);
            return (pet with { Health = healing < 0 ? kind.Health : (int)Math.Min(kind.Health, pet.Health + (long)healing * taken) }, taken);
        }

        if (levels > 0)
        {
            long more = (long)levels * kind.LevelExperience, missing = kind.MostExperience - pet.Experience;
            if (missing <= 0 || more <= 0)
                return null;
            int taken = (int)Math.Min(quantity, (missing + more - 1) / more);
            return (pet with { Experience = (int)Math.Min(kind.MostExperience, pet.Experience + more * taken) }, taken);
        }

        if (!kind.Meals.Contains(food))
            return null;
        // It eats once each day; more does it no good.
        if (pet.LastMeal != 0 && World.GameCalendar.Day(DateTimeOffset.FromUnixTimeMilliseconds(pet.LastMeal)) >= World.GameCalendar.Day(now))
            return (Harm(kind, pet, PetHarm.TooSoon), 1);
        return (pet with { Experience = Math.Min(kind.MostExperience, pet.Experience + kind.MealExperience), LastMeal = now.ToUnixTimeMilliseconds(), LastHungry = now.ToUnixTimeMilliseconds() }, 1);
    }

    public static PetSheet Harm(PetKind kind, PetSheet pet, PetHarm harm, int times = 1) =>
        pet with { Health = (int)Math.Max(0, pet.Health - (long)kind.Harms.GetValueOrDefault(harm) * times) };

    /// <summary>How it is after some time with its master: it wakes up, and it is worse for each time it has gone too long without a meal.</summary>
    public static PetSheet Later(PetKind kind, PetSheet pet, DateTimeOffset now)
    {
        if (pet.AsleepWith != 0)
        {
            DateTimeOffset wakes = DateTimeOffset.FromUnixTimeMilliseconds(pet.AsleepSince) + kind.Sleeps.GetValueOrDefault(pet.AsleepWith);
            if (wakes > now)
                return pet;
            pet = pet with { AsleepWith = 0, AsleepSince = 0, LastHungry = Math.Max(pet.LastHungry, wakes.ToUnixTimeMilliseconds()) };
        }

        long since = Math.Max(pet.LastMeal, pet.LastHungry), longest = (long)kind.Longest.TotalMilliseconds;
        if (since == 0 || longest <= 0 || now.ToUnixTimeMilliseconds() - since < longest)
            return pet;
        long times = (now.ToUnixTimeMilliseconds() - since) / longest;
        return Harm(kind, pet, PetHarm.TooLate, (int)Math.Min(times, int.MaxValue)) with { LastHungry = since + times * longest };
    }
}
