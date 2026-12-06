using System.Security.Cryptography;
using System.Text.Json;

namespace Jondo.DynamicEconomy;

/// <summary>
/// Classement des effets Jondo vers les catégories du kit FM (special, tolerance, protected, sacrifice).
/// Le kit ne classe pas les effets du jeu : ce fichier est la règle d'adaptation du serveur.
/// </summary>
public sealed class FmEffectClasses
{
    public sealed record EffectClass(int Id, string Key, string Category, string Family = "");
    private sealed class FileModel
    {
        public string Version { get; set; } = "";
        public string Kit { get; set; } = "";
        public int[] TechnicalEffects { get; set; } = Array.Empty<int>();
        public EffectClass[] Effects { get; set; } = Array.Empty<EffectClass>();
    }
    private static readonly HashSet<string> Categories = new() { "special", "tolerance", "protected", "sacrifice" };
    private static readonly HashSet<string> Sinks = new() { "pa", "pm", "po", "invoc" };
    // Familles de sacrifice reconnues par le kit (RANKED_FAMILIES, V0.9.23).
    private static readonly HashSet<string> Families = new() { "piege", "pods", "renvoi", "soins", "esquive", "res_pou", "do_pou", "tacle", "retrait", "res_fixe", "res_crit", "fuite", "initiative", "pp", "sag" };

    public string Version { get; }
    public string Kit { get; }
    public string Fingerprint { get; }
    public IReadOnlyDictionary<int, EffectClass> Effects { get; }
    public IReadOnlySet<int> TechnicalEffects { get; }

    private FmEffectClasses(string version, string kit, string fingerprint, Dictionary<int, EffectClass> effects, HashSet<int> technical)
        => (Version, Kit, Fingerprint, Effects, TechnicalEffects) = (version, kit, fingerprint, effects, technical);

    public static FmEffectClasses Load(string path) => Load(File.ReadAllBytes(path));

    internal static FmEffectClasses LoadEmbedded()
    {
        using var stream = typeof(FmEffectClasses).Assembly.GetManifestResourceStream("Jondo.DynamicEconomy.FmEffectClasses.json")
            ?? throw new InvalidDataException("Le classement des effets FM est absent.");
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return Load(buffer.ToArray());
    }

    private static FmEffectClasses Load(byte[] bytes)
    {
        var model = JsonSerializer.Deserialize<FileModel>(bytes, new JsonSerializerOptions { PropertyNameCaseInsensitive = true })
            ?? throw new InvalidDataException("Invalid FM effect classes.");
        if (string.IsNullOrWhiteSpace(model.Version) || string.IsNullOrWhiteSpace(model.Kit) || model.Effects == null || model.Effects.Length == 0 || model.TechnicalEffects == null)
            throw new InvalidDataException("FM effect classes require version, kit, effects and technicalEffects.");
        var effects = new Dictionary<int, EffectClass>();
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var e in model.Effects)
        {
            string family = e.Family ?? "";
            if (e.Id <= 0 || string.IsNullOrWhiteSpace(e.Key) || !Categories.Contains(e.Category) ||
                (e.Category == "special") != Sinks.Contains(e.Key) ||
                (e.Category == "sacrifice" ? !Families.Contains(family) : family.Length != 0) ||
                !effects.TryAdd(e.Id, e with { Family = family }) || !keys.Add(e.Key))
                throw new InvalidDataException($"Invalid FM effect class {e.Id}/{e.Key}.");
        }
        var technical = model.TechnicalEffects.ToHashSet();
        if (technical.Any(id => id <= 0 || effects.ContainsKey(id))) throw new InvalidDataException("Invalid technical FM effects.");
        return new(model.Version, model.Kit, Convert.ToHexString(SHA256.HashData(bytes))[..16], effects, technical);
    }
}
