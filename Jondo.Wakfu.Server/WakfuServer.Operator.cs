using System.Globalization;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server;

/// <summary>A territory with the environmental quests that can come up in it.</summary>
public sealed record ChallengeLand(int Id, string Name, long World, IReadOnlyList<ChallengeChoice> Challenges);

/// <summary>What whoever runs the server does from its window or its web page, without being in the game.</summary>
public sealed partial class WakfuServer
{
    private Func<long, int, int, Task<bool>> _send = (_, _, _) => Task.FromResult(false);
    private readonly IWakfuCharacters _characters;
    private ItemNames? _landNames;

    /// <summary>
    /// The items that somebody means: the one with that number, those called so in any language of the client or, when there is none, those with it in
    /// their name. The names come in one language. None before the client has been read.
    /// </summary>
    public IReadOnlyList<(int Id, string Name)> ItemsCalled(string text, string language)
    {
        text = text.Trim();
        if (text.Length == 0 || _items.Book is not { } book || _items.Names is not { } names)
            return [];
        (int, string) One(int id) => (id, names.Of(id, language) is { Length: > 0 } name ? name : $"{id}");
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int number))
            return book.Items.ContainsKey(number) ? [One(number)] : [];
        const int languages = 4;
        List<int> Those(bool whole) => [.. book.Items.Keys.Where(id => Enumerable.Range(0, languages).Any(each => names.Matches(id, each, text, whole))).Order()];
        return [.. (Those(whole: true) is { Count: > 0 } exact ? exact : Those(whole: false)).Select(One)];
    }

    /// <summary>Leaves an item among the gifts of an account, for any of its characters to take, now or when it comes.</summary>
    /// <returns>False when there is no such item, or none can be kept.</returns>
    public Task<bool> SendGiftAsync(long account, int item, int quantity) => _send(account, item, quantity);

    /// <summary>The account that a character is of; null when nobody is called so.</summary>
    public long? AccountOf(string character) => _characters.Called(character.Trim())?.AccountId;

    /// <summary>The territories with the environmental quests of each.</summary>
    public IReadOnlyList<ChallengeLand> ChallengeLands(string language) =>
        [.. _challenges.Lands(language).Select(each => new ChallengeLand(each.Protector.Id, _landNames?.Of(each.Protector.Zone, language) ?? "", each.World, each.Choices))];

    /// <summary>Begins one of them now; false when that territory does not have it.</summary>
    public Task<bool> BeginChallengeAsync(int land, int challenge) => _challenges.BeginAsync(land, challenge);
}
