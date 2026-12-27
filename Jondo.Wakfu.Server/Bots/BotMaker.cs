using Jondo.Wakfu.Protocol.Messages;
using Jondo.Wakfu.Server.Builds;
using Jondo.Wakfu.Server.Characters;
using Jondo.Wakfu.Server.Data;
using Jondo.Wakfu.Server.Fights;
using Jondo.Wakfu.Server.Items;
using Jondo.Wakfu.Server.Looks;
using Jondo.Wakfu.Server.World;

namespace Jondo.Wakfu.Server.Bots;

/// <summary>
/// Makes the characters of the simulated players: any breed, looks, level and name, dressed as somebody of that level
/// would be. They are kept as those of the people are, and an account goes on with the one it has.
/// </summary>
internal sealed class BotMaker(string clientFolder, WakfuStorage storage, ItemHandler items, AbilityBook abilities, FightHandler fights)
{
    /// <summary>How many names it tries before it gives up: another character may have each of them.</summary>
    private const int Tries = 50;

    /// <summary>What they wear is at most this many levels under their own, and neither old nor the hardest to get.</summary>
    private const int Under = 20, LowestRarity = 1, HighestRarity = Item.Legendary;

    /// <summary>How many of the best for its level it chooses from, and how many levels each rarity is worth for that.</summary>
    private const int Best = 10, LevelsPerRarity = 12;

    private static readonly WornAt[] Dressed =
    [
        WornAt.Head, WornAt.Shoulders, WornAt.Neck, WornAt.Chest, WornAt.LeftHand, WornAt.RightHand, WornAt.Belt, WornAt.Legs, WornAt.Back,
        WornAt.FirstWeapon, WornAt.SecondWeapon,
    ];

    private readonly Lazy<ILookup<int, BreedLook>> _looks = new(() => BreedLook.All(clientFolder).ToLookup(look => look.Breed));
    private readonly Lazy<ILookup<WornAt, Item>> _wardrobe = new(() => WardrobeOf(items.Book!));

    private readonly Lazy<int[]> _costumes = new(() => [.. items.Book!.Items.Values
        .Where(kind => !kind.IsForQuests && !kind.IsForAccountQuests && kind.Actions.Any(action =>
            action.Kind == ItemUses.Use.Cosmetic && ItemUses.NumbersOf(action).FirstOrDefault() == (int)CosmeticKind.Costume))
        .Select(kind => kind.Id)]);

    private void Outfit(WakfuCharacter character, Random dice)
    {
        if (_costumes.Value is not { Length: > 0 } choices)
            return;
        int costume = choices[dice.Next(choices.Length)];
        var preset = new CosmeticPreset(1, -1, "Adventure")
        {
            Worn = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>> { [CosmeticKind.Costume] = [new(costume)] },
        };
        storage.Looks.Learn(character.AccountId, Lesson.Cosmetic + (int)CosmeticKind.Costume, costume);
        storage.Looks.Save(character.AccountId, preset);
        storage.Looks.Use(character.AccountId, character.Id, preset.Id);
    }

    /// <summary>The character of an account, made now if it has none; null when no name was free.</summary>
    public WakfuCharacter? Of(long account, Place place, Random dice, int? atLevel = null)
    {
        if (storage.Characters.Of(account).FirstOrDefault() is { } known)
            return known;
        IGrouping<int, BreedLook>[] breeds = [.. _looks.Value];
        IGrouping<int, BreedLook> breed = breeds[dice.Next(breeds.Length)];
        BreedLook look = breed.ElementAt(dice.Next(breed.Count()));
        int level = atLevel ?? dice.Next(1, WakfuRules.MostLevel + 1);
        for (int left = Tries; left > 0; left--)
            if (storage.Characters.Add(new WakfuCharacter(0, account, CharacterNames.MakeUp(dice), breed.Key, LookOf(look, dice), place) { Experience = Experience.Of(level), IsNew = false }) is { } made)
            {
                Dress(made, level, dice);
                Outfit(made, dice);
                return made;
            }

        return null;
    }

    public int HealthOf(WakfuCharacter character) => fights.Challengers?.HealthOf(character, items.BuildsOf(character, items.Of(character))) ?? 0;

    /// <summary>The colours are those the creation screen begins with, for its breed or for others.</summary>
    private byte[] LookOf(BreedLook look, Random dice)
    {
        IReadOnlyDictionary<int, int> Colours(BreedLook of) => of.Clothes[dice.Next(of.Clothes.Count)];
        BreedLook[] all = [.. _looks.Value.SelectMany(each => each)];
        int clothes = dice.Next(look.Clothes.Count);
        IReadOnlyDictionary<int, int> own = look.Clothes[clothes], hair = Colours(all[dice.Next(all.Length)]), eyes = Colours(all[dice.Next(all.Length)]),
            costume = dice.Next(2) == 0 ? own : Colours(all[dice.Next(all.Length)]);
        return look.Pack(clothes, dice.Next(look.Heads), part => (part switch
        {
            BreedLook.Skin => own,
            BreedLook.Hair => hair,
            BreedLook.Pupils => eyes,
            _ => costume,
        }).TryGetValue(part, out int colour) ? colour : own.GetValueOrDefault(part, -1));
    }

    private void Dress(WakfuCharacter character, int level, Random dice)
    {
        List<OwnedItem> worn = [];
        Dictionary<int, long> places = [];
        HashSet<WornAt> blocked = [];
        Element[] elements = [.. ItemEffects.Four];
        dice.Shuffle(elements);                          // the ones it is good at, whatever it wears
        foreach (WornAt at in Dressed.Where(at => !blocked.Contains(at)))
        {
            Item[] fit = [.. _wardrobe.Value[at].Where(kind => kind.Level <= level && kind.Level >= level - Under && worn.All(other => other.Kind != kind.Id))
                .OrderByDescending(kind => kind.Level + LevelsPerRarity * kind.Rarity).Take(Best)];
            if (fit.Length == 0)
                continue;
            Item kind = fit[dice.Next(fit.Length)];
            int Marks(int action) => elements.Take(items.Effects!.ElementsOf(kind, action)).Sum(element => 1 << (int)element);
            var item = new OwnedItem(storage.Items.NextUid(), character.Id, kind.Id)
            {
                Bag = OwnedItem.Worn, Damage = Marks(Bonuses.SomeMastery), Resistance = Marks(Bonuses.SomeResistance),
                Sockets = kind.MostSockets == 0 ? [] : [.. Enumerable.Range(0, SocketRolls.Count(kind, dice)).Select(_ => new Socket(SocketRolls.Colour(dice)))],
            };
            worn.Add(item);
            places[(int)at] = item.Uid;
            blocked.UnionWith(items.Book!.Types[kind.Type].Blocks);
        }

        storage.Items.Save(worn, []);
        storage.Builds.Save(character.Id, new Build(0, character.Name) { Worn = places, Points = PointsAt(level, dice) });
    }

    /// <summary>What most people put their points in first: health, mastery and action points; and how many of each hundred.</summary>
    private static readonly int[] Usual = [1, 23, 2];
    private const int ForUsual = 70;

    /// <summary>Puts all the points it has: most of them where everybody does, and the others anywhere.</summary>
    private Dictionary<int, int> PointsAt(int level, Random dice)
    {
        Dictionary<int, int> points = [];
        foreach (AbilityCategory category in abilities.Categories)
            for (int left = category.PointsAt(level); left > 0; left--)
            {
                Ability[] open = [.. abilities.Abilities.Values.Where(each => each.Category == category.Id && (each.Max == 0 || points.GetValueOrDefault(each.Id) < each.Max))];
                if (open.Length == 0)
                    break;
                int chosen = open.FirstOrDefault(each => Usual.Contains(each.Id) && dice.Next(100) < ForUsual)?.Id ?? open[dice.Next(open.Length)].Id;
                points[chosen] = points.GetValueOrDefault(chosen) + 1;
            }

        return points;
    }

    /// <summary>What anybody could wear in each place, of what does something and asks for nothing.</summary>
    private static ILookup<WornAt, Item> WardrobeOf(ItemBook book) =>
        book.Items.Values.Where(kind => kind is { Rarity: >= LowestRarity and <= HighestRarity, Effects.Count: > 0, IsForQuests: false, IsForAccountQuests: false }
                && !kind.Criteria.Chunk(2).Any(each => each is ["EQUIP", _]) && book.Types.ContainsKey(kind.Type))
            .SelectMany(kind => book.Types[kind.Type].Positions.Select(at => (at, kind))).ToLookup(each => each.at, each => each.kind);
}
