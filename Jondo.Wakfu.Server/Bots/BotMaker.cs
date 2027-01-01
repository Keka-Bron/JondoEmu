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
    private const int Best = 18, LevelsPerRarity = 12;

    private static readonly WornAt[] Dressed =
    [
        WornAt.Head, WornAt.Shoulders, WornAt.Neck, WornAt.Chest, WornAt.LeftHand, WornAt.RightHand, WornAt.Belt, WornAt.Legs, WornAt.Back,
        WornAt.FirstWeapon, WornAt.SecondWeapon,
    ];

    private readonly Lazy<ILookup<int, BreedLook>> _looks = new(() => BreedLook.All(clientFolder).ToLookup(look => look.Breed));
    private readonly Lazy<ILookup<WornAt, Item>> _wardrobe = new(() => WardrobeOf(items.Book!));

    private readonly Lazy<Dictionary<CosmeticKind, int[]>> _styles = new(() => items.Book!.Items.Values
        .Where(kind => !kind.IsForQuests && !kind.IsForAccountQuests)
        .SelectMany(kind => kind.Actions.Where(action => action.Kind == ItemUses.Use.Cosmetic)
            .Select(action => (Type: (CosmeticKind)ItemUses.NumbersOf(action).FirstOrDefault(), kind.Id)))
        .GroupBy(each => each.Type).ToDictionary(group => group.Key, group => group.Select(each => each.Id).Distinct().Order().ToArray()));

    private readonly System.Collections.Concurrent.ConcurrentDictionary<int, (int[] Sets, Dictionary<WornAt, Item[]> Pieces)> _levels = new();

    private (int[], Dictionary<WornAt, Item[]>) Choices(int level)
    {
        var pieces = Dressed.ToDictionary(at => at, at => _wardrobe.Value[at]
            .Where(item => item.Level <= level && item.Level >= level - Under)
            .OrderByDescending(item => item.Level + LevelsPerRarity * item.Rarity).ToArray());
        var sets = pieces.Values.SelectMany(group => group).Where(item => item.Set > 0)
            .DistinctBy(item => item.Id).GroupBy(item => item.Set).Where(group => group.Count() >= 3)
            .Select(group => group.Key).ToArray();
        return (sets, pieces);
    }

    private void Outfit(WakfuCharacter character, Random dice)
    {
        var worn = new Dictionary<CosmeticKind, IReadOnlyList<CosmeticPiece>>();
        long number = character.AccountId - SimulatedAccounts.First;
        void Wear(CosmeticKind kind)
        {
            if (_styles.Value.GetValueOrDefault(kind) is not { Length: > 0 } choices)
                return;
            int id = choices[kind == CosmeticKind.Costume ? (int)((ulong)number % (ulong)choices.Length) : dice.Next(choices.Length)];
            storage.Looks.Learn(character.AccountId, Lesson.Cosmetic + (int)kind, id);
            worn[kind] = [new(id)];
        }
        // Keep some sets visible. Vary trails and auras independently from the costume.
        if (number < 10000 || dice.Next(4) != 0)
            Wear(CosmeticKind.Costume);
        if (dice.Next(3) == 0)
            Wear(CosmeticKind.Aura);
        if (dice.Next(2) == 0 || worn.Count == 0)
            Wear(CosmeticKind.Sprint);
        if (worn.Count == 0)
            Wear(CosmeticKind.Costume);
        var preset = new CosmeticPreset(1, -1, "Adventure") { Worn = worn };
        storage.Looks.Save(character.AccountId, preset);
        storage.Looks.Use(character.AccountId, character.Id, preset.Id);
    }

    /// <summary>The character of an account, made now if it has none; null when no name was free.</summary>
    public WakfuCharacter? Of(long account, Place place, Random dice, int? atLevel = null, int? ofBreed = null)
    {
        if (storage.Characters.Of(account).FirstOrDefault() is { } known)
            return known;
        IGrouping<int, BreedLook>[] breeds = [.. _looks.Value];
        IGrouping<int, BreedLook> breed = ofBreed is { } own ? breeds.Single(each => each.Key == own) : breeds[dice.Next(breeds.Length)];
        BreedLook look = breed.ElementAt(dice.Next(breed.Count()));
        int level = atLevel ?? (CitizenProfile.FieldWorker(account) ? dice.Next(75, 96) : dice.Next(CitizenProfile.Delegate(account) ? 80 : 1, WakfuRules.MostLevel + 1));
        for (int left = Tries; left > 0; left--)
            if (storage.Characters.Add(new WakfuCharacter(0, account, (account - SimulatedAccounts.First >= 10000 ? CharacterNames.MakeUp(dice) + "-" : "") + CharacterNames.MakeUp(dice), breed.Key, LookOf(look, dice), place) { Experience = Experience.Of(level), IsNew = false }) is { } made)
            {
                Dress(made, level, dice);
                Outfit(made, dice);
                // Model established citizens at creation only. A spent campaign budget
                // or lost citizenship is never restored by reconnecting.
                if (CitizenProfile.FieldWorker(account))
                    foreach (int craft in new[] { 64, 71, 72 })
                        storage.Crafts.Add(account, craft, Crafts.CraftExperience.Of(level));
                // Two of the eight founders have a record. Never renew a served sentence.
                if (CitizenProfile.FieldWorker(account) && CitizenProfile.For(account) is { Job: Vocation.Poacher } wanted)
                    storage.Nations.AddScore(made.Id, wanted.Nation, -60);
                if (CitizenProfile.Delegate(account))
                {
                    var resident = CitizenProfile.For(account);
                    storage.Nations.AddScore(made.Id, resident.Nation, resident.Ambition >= 80 ? 1100 : 150);
                    if (resident.Ambition >= 80) storage.Items.Pay(account, 3300);
                }
                // One starter consignment per permanent shopkeeper at creation, never on login.
                if (CitizenProfile.Merchant(account) && items.Of(made) is { } bag)
                {
                    storage.Items.Pay(account, 900);
                    var staples = Trade.MarketHandler.Staples;
                    for (int i = 0; i < 3; i++)
                        bag.Add(staples[(int)((account + 3 * i) % staples.Length)].Kind, dice.Next(12, 31), out _);
                }
                return made;
            }

        return null;
    }

    internal IReadOnlyList<int> Breeds => [.. _looks.Value.Select(each => each.Key).Order()];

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
        var (sets, pieces) = _levels.GetOrAdd(level, Choices);
        int theme = sets.Length == 0 ? 0 : sets[dice.Next(sets.Length)];
        foreach (WornAt at in Dressed.Where(at => !blocked.Contains(at)))
        {
            var available = pieces[at].Where(kind => worn.All(other => other.Kind != kind.Id));
            Item[] fit = theme == 0 ? [] : [.. available.Where(kind => kind.Set == theme)];
            if (fit.Length == 0)
                fit = [.. available.Take(Best)];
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
