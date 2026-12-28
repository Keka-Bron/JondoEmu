using Jondo.Wakfu.Server.Data;

namespace Jondo.Wakfu.Server.Characters;

/// <summary>What a character learns faster for there being others of its account that know more; the player can do without it.</summary>
public sealed class SecondaryBonus(IWakfuCharacters characters, IWakfuTraits traits)
{
    /// <summary>By how many of the account are of a higher level, as the client shows it to an account like ours, that has everything paid.</summary>
    private static readonly float[] Factors = [1, 2, 3, 4, 5, 6];

    /// <summary>The breed that has no such bonus.</summary>
    private const int Bellaphone = 20;

    private const string Refused = "no secondary bonus";

    public void AddTo(Dictionary<string, WakfuHandler> handlers) => handlers["SecondaryBonusRequest"] = (client, body) =>
    {
        (long who, bool wanted) = (body.Long(), body.Bool());
        if (client.Account is { } account && characters.Of(account.Id).Any(each => each.Id == who))
            traits.Set(who, Refused, wanted ? 0 : 1);
        return Task.CompletedTask;
    };

    public bool IsWanted(long character) => traits.Of(character, Refused) is not 1;

    /// <summary>How many times over a character learns.</summary>
    public float Of(WakfuCharacter character) => Of(character, []);

    // A reward already delivered to a teammate must not increase the bonus
    // of the next hero receiving that same reward.
    internal float Of(WakfuCharacter character, IReadOnlyList<WakfuCharacter> before)
    {
        if (character.Breed == Bellaphone || !IsWanted(character.Id))
            return 1;
        int Level(WakfuCharacter who) => Experience.LevelAt(
            before.FirstOrDefault(prior => prior.Id == who.Id)?.Experience ?? who.Experience);
        int level = Level(character);
        return Factors[Math.Min(Factors.Length - 1, characters.Of(character.AccountId).Count(each => Level(each) > level))];
    }
}
