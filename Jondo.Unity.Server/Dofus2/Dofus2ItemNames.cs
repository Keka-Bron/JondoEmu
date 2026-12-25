using System.Text.RegularExpressions;
using Jondo.Dofus2.Data;

namespace Jondo.Unity.Server.Dofus2;

/// <summary>
/// What an item says only in its texts: the potions that forget a spell or a trade, and the wrapped gifts, have no
/// effect at all in the 2.7.6 data, but their names (or their description) give the spell, the trade or the item.
/// </summary>
internal static class Dofus2ItemNames
{
    private const int ForgetSpellType = 43, ForgetJobType = 44, GiftType = 89, ImprovementPotion = 116, ImprovementTablet = 122,
        PetSuperType = 12, TransformationType = 31;

    private static readonly Regex Quoted = new("[«\"“](.+?)\\s*[»\"”«]"), AfterColon = new(@":\s*(.+?)\s*$"),
        Gift = new(@"^Regalo\s*: ?(.*)$"), ForPet = new(@"^P[oó]cima de mejora (?:de|para) (.+)$"), PetCriterion = new(@"PO=(\d+)");

    private static Dictionary<int, HashSet<int>> _spells = [], _pets = [];
    private static Dictionary<int, Dofus2EffectLine> _lines = [];
    private static HashSet<int> _endAtFight = [], _takeFragments = [];

    public static void Open(string clientFolder)
    {
        string common = Path.Combine(clientFolder, "data", "common");
        string file = Path.Combine(clientFolder, "data", "i18n", "i18n_es.d2i");
        if (!File.Exists(file)) return;
        var texts = D2iFile.Open(file);
        string Text(object? id) => texts.GetText(Convert.ToInt32(id))?.Trim() ?? "";
        ILookup<string, int> Names(string table) => NamesIn(table, texts);
        ILookup<string, int> NamesIn(string table, D2iFile language) => D2oFile.Open(Path.Combine(common, table)).ReadAll()
            .ToLookup(r => language.GetText(Convert.ToInt32(r["nameId"]))?.Trim() ?? "", r => Convert.ToInt32(r["id"]), StringComparer.OrdinalIgnoreCase);

        ILookup<string, int> spells = Names("Spells.d2o"), jobs = Names("Jobs.d2o");
        // Eight potions call their spell by a name the Spanish spell list no longer has; the other languages kept both alike.
        var others = new[] { "fr", "en" }.Select(l => Path.Combine(clientFolder, "data", "i18n", $"i18n_{l}.d2i")).Where(File.Exists)
            .Select(f => D2iFile.Open(f)).Select(t => (Texts: t, Spells: NamesIn("Spells.d2o", t))).ToList();
        List<int> SpellsSaid(Dofus2ItemTemplate item, D2iFile language, ILookup<string, int> named)
        {
            string name = language.GetText(item.NameId)?.Trim() ?? "", told = language.GetText(item.DescriptionId)?.Trim() ?? "";
            return new[] { Quoted.Match(told), Quoted.Match(name), AfterColon.Match(name) }.Where(m => m.Success)
                .Select(m => named[m.Groups[1].Value.Trim()].ToList()).FirstOrDefault(s => s.Count > 0) ?? [];
        }
        var items = Dofus2Items.All.ToLookup(t => Text(t.NameId), t => t.Id, StringComparer.OrdinalIgnoreCase);
        var forgets = new Dictionary<int, HashSet<int>>();
        var pets = new Dictionary<int, HashSet<int>>();
        bool IsPet(int gid) => Dofus2Items.Template(gid)?.SuperType == PetSuperType;
        var lines = new Dictionary<int, Dofus2EffectLine>();
        // The items write some monsters with other apostrophes and commas.
        static string Plain(string name) => name.Replace('’', '\'').Replace(",", "").Trim();
        var monsters = Names("Monsters.d2o").SelectMany(g => g.Select(id => (Name: Plain(g.Key), Id: id)))
            .ToLookup(m => m.Name, m => m.Id, StringComparer.OrdinalIgnoreCase);
        var endAtFight = new HashSet<int>();
        var takeFragments = new HashSet<int>();
        foreach (var item in Dofus2Items.All)
        {
            string name = Text(item.NameId);
            if (item.TypeId == TransformationType && Text(item.DescriptionId).Contains("combate", StringComparison.OrdinalIgnoreCase)) endAtFight.Add(item.Id);
            if (Text(item.DescriptionId).Contains("arma es una fab'hurista", StringComparison.OrdinalIgnoreCase)) takeFragments.Add(item.Id);
            switch (item.TypeId)
            {
                case ForgetSpellType:
                    var said = SpellsSaid(item, texts, spells);
                    if (said.Count == 0) said = others.Select(o => SpellsSaid(item, o.Texts, o.Spells)).FirstOrDefault(s => s.Count > 0) ?? [];
                    if (said.Count == 0) break;
                    forgets[item.Id] = [.. said];
                    lines[item.Id] = new Dofus2EffectLine(Dofus2ItemUseEffects.ForgetSpell, 0, 0, item.Id);
                    break;
                case ForgetJobType:
                    if (AfterColon.Match(name) is { Success: true } job && jobs[job.Groups[1].Value].ToList() is [var one])
                        lines[item.Id] = new Dofus2EffectLine(Dofus2ItemUseEffects.ForgetJob, 0, 0, one);
                    break;
                case ImprovementPotion or ImprovementTablet:
                    // The pets it may be given to are its criterion (the bag must hold one), or its name's.
                    var named = PetCriterion.Matches(item.Criteria).Select(m => int.Parse(m.Groups[1].Value)).Where(IsPet).ToHashSet();
                    if (named.Count == 0 && ForPet.Match(name) is { Success: true } pet) named = [.. items[pet.Groups[1].Value].Where(IsPet)];
                    if (named.Count == 0) break;
                    pets[item.Id] = named;
                    lines[item.Id] = new Dofus2EffectLine(Dofus2ItemUseEffects.ImprovePet, 0, 0, item.Id);
                    break;
                case GiftType:
                    if (Gift.Match(name) is { Success: true } gift && items[gift.Groups[1].Value].Where(i => i != item.Id).ToList() is [var inside])
                        lines[item.Id] = new Dofus2EffectLine(209, 0, 1, inside);
                    break;
            }
            if (Dofus2ItemUseMore.Masteries.TryGetValue(item.Id, out var masteries)) forgets[item.Id] = [.. masteries];
            if (!lines.ContainsKey(item.Id) && Dofus2ItemUseMore.Named(item, Plain(name), monsters) is { } more) lines[item.Id] = more;
        }
        (_spells, _pets, _lines, _endAtFight, _takeFragments) = (forgets, pets, lines, endAtFight, takeFragments);
    }

    /// <summary>A transformation whose description says a fight ends it.</summary>
    public static bool EndsAtFight(int gid) => _endAtFight.Contains(gid);

    /// <summary>A weapon whose description says it takes the fragments of Shushu souls.</summary>
    public static bool TakesFragments(int gid) => _takeFragments.Contains(gid);

    public static Dofus2EffectLine? LineOf(int gid) => _lines.TryGetValue(gid, out var line) ? line : null;

    /// <summary>Whether an improvement potion is for this pet.</summary>
    public static bool IsPetOf(int pet, int potion) => _pets.TryGetValue(potion, out var named) && named.Contains(pet);

    /// <summary>Whether a potion that forgets names this spell (several spells may share a name).</summary>
    public static bool IsSpell(int spell, int potion) => _spells.TryGetValue(potion, out var named) && named.Contains(spell);
}
