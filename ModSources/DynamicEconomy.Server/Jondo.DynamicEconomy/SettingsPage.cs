using System.Globalization;
using System.Net;
using System.Text;

namespace Jondo.DynamicEconomy;

/// <summary>
/// Page HTML en lecture seule des réglages FM et du stock, écrite dans le dossier du plugin (parametres.html).
/// Elle ne modifie rien : les réglages se changent dans la fenêtre Mods du serveur.
/// </summary>
public static class SettingsPage
{
    public sealed record ObjectiveRow(ExternalFmSimulator.Objective Objective, long InSale, long Target, long Cap);

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static string E(object? value) => WebUtility.HtmlEncode(Convert.ToString(value, Fr) ?? "");
    private static string N(long value) => value.ToString("#,0", Fr);

    public static string StatLabel(string? stat) => stat switch
    {
        null => "choisie par le kit",
        "vita" => "Vitalité",
        "res_neutre" => "résistance Neutre %",
        "res_terre" => "résistance Terre %",
        "res_feu" => "résistance Feu %",
        "res_eau" => "résistance Eau %",
        "res_air" => "résistance Air %",
        "pct_do_arme" => "% dommages d'armes",
        "pct_do_melee" => "% dommages mêlée",
        "pct_do_sort" => "% dommages aux sorts",
        "pct_do_distance" => "% dommages distance",
        "pct_res_distance" => "% résistance distance",
        "pct_res_melee" => "% résistance mêlée",
        "pa" => "PA",
        "pm" => "PM",
        "po" => "PO",
        "invoc" => "Invocation",
        "initiative" => "Initiative",
        _ => stat
    };

    private static string TypeLabel(int type) => type switch { 9 => "Anneau", 82 => "Bouclier", _ => $"type {type}" };

    public static string Render(EquipmentFamilyStock.Settings stock, ExternalFmSimulator.Settings cfg, IReadOnlyList<ObjectiveRow> rows,
        int listings, long craft, long forged, long target, int regenQueue, string activity, string lastReload, Diagnostics diagnostics, string extraHtml = "")
    {
        var html = new StringBuilder();
        html.Append("""
<!doctype html><html lang="fr"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width,initial-scale=1">
<title>Paramètres FM — DynamicEconomy</title>
<style>
:root{--bg:#f7f7f5;--card:#fff;--ink:#1d1d1b;--muted:#6b6b66;--line:#e2e1dc;--ok:#2f7d4f;--warn:#a46a00;--todo:#8a3b3b}
@media (prefers-color-scheme:dark){:root{--bg:#18181a;--card:#222225;--ink:#ecebe6;--muted:#9a9993;--line:#34343a;--ok:#6fc28f;--warn:#e0b04f;--todo:#e58c8c}}
body{margin:0;background:var(--bg);color:var(--ink);font:15px/1.45 system-ui,"Segoe UI",sans-serif}
main{max-width:1180px;margin:0 auto;padding:28px 20px 60px}
h1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 10px}
.muted{color:var(--muted)}.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px;margin-top:16px}
.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px}.card b{display:block;font-size:22px;font-variant-numeric:tabular-nums}
table{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:10px;overflow:hidden}
th,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line);vertical-align:top}th{font-size:13px;color:var(--muted);font-weight:600}
td.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}tr:last-child td{border-bottom:0}
.tag{display:inline-block;padding:1px 8px;border-radius:999px;font-size:12px;border:1px solid currentColor}
.ok{color:var(--ok)}.warn{color:var(--warn)}.todo{color:var(--todo)}
code{font-size:13px}.note{margin-top:8px;font-size:13px}
</style></head><body><main>
""");
        html.Append($"<h1>Paramètres FM — HDV des équipements</h1><p class=\"muted\">Page générée le {E(DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", Fr))} · politique : {E(lastReload)} · kit {E(cfg.Version)}</p>");
        html.Append("<p class=\"note muted\">Lecture seule. Pour modifier : fenêtre Mods du serveur, Économie dynamique, Réglages (appliqués aussitôt). En jeu : <code>.economy regen equipment</code> pour tout régénérer aux nouveaux prix.</p>");
        html.Append("<div class=\"cards\">");
        void Card(string label, string value) => html.Append($"<div class=\"card\"><span class=\"muted\">{E(label)}</span><b>{value}</b></div>");
        Card("Annonces", N(listings)); Card("Jets craft", N(craft)); Card("Jets FM", N(forged)); Card("Cible estimée", N(target));
        Card("Plafond", N(stock.MaxTotalListings)); Card("File de régénération", N(regenQueue));
        html.Append($"</div><p class=\"note\"><b>Activité :</b> {E(activity)}</p>");

        html.Append("<h2>Objectifs FM</h2><table><tr><th>Objectif</th><th>Exemplaires</th><th>Niveaux</th><th>Types</th><th>Exceptions (GID)</th><th>Profils</th><th>Part / plafond</th><th>Rotation</th><th class=\"n\">En vente</th><th class=\"n\">Visé</th><th>Statut</th></tr>");
        foreach (var row in rows)
        {
            var o = row.Objective;
            string status = string.IsNullOrWhiteSpace(o.Status) ? "provisoire" : o.Status;
            string css = status.StartsWith("valid", StringComparison.OrdinalIgnoreCase) ? "ok" : status.Contains("réfléch", StringComparison.OrdinalIgnoreCase) || status.Contains("defin", StringComparison.OrdinalIgnoreCase) || status.Contains("défin", StringComparison.OrdinalIgnoreCase) ? "todo" : "warn";
            string cap = o.Share > 0 ? $"{(o.Share * 100).ToString("0.#", Fr)} % des objets" : "";
            if (o.MaxListings > 0) cap += (cap.Length > 0 ? ", " : "") + $"max {N(o.MaxListings)}";
            if (row.Cap > 0) cap += $" (soit {N(row.Cap)})";
            html.Append($"<tr><td>{E(o.Mode)} {E(StatLabel(o.Stat))}{(o.Secondary ? " + second extra" : "")}</td><td class=\"n\">{E(o.Count)}{(o.Secondary ? " (avec second extra)" : "")}</td><td>{E(o.MinLevel)} – {E(o.MaxLevel)}{(o.NaturalMaxBelow > 0 ? $" ; ligne naturelle < {o.NaturalMaxBelow}" : "")}</td>" +
                $"<td>{(o.ItemTypes.Length == 0 ? "tous" : E(string.Join(", ", o.ItemTypes.Select(TypeLabel))))}</td><td>{(o.IncludeGids.Length == 0 ? "—" : E(string.Join(", ", o.IncludeGids)))}</td>" +
                $"<td>{(o.Profiles.Length == 0 ? "tous" : E(string.Join(", ", o.Profiles)))}</td><td>{(cap.Length == 0 ? "—" : E(cap))}</td>" +
                $"<td>{(o.MaxAgeHours > 0 ? E($"{o.MaxAgeHours} h") : cfg.MaxListingAgeHours > 0 ? E($"{cfg.MaxListingAgeHours} h (général)") : "aucune")}</td>" +
                $"<td class=\"n\">{N(row.InSale)}</td><td class=\"n\">{N(row.Target)}</td><td><span class=\"tag {css}\">{E(status)}</span></td></tr>");
        }
        html.Append("</table>");

        var p = cfg.Pricing;
        html.Append($"<h2>Prix</h2><p class=\"muted\">Prix d'une annonce = coût de craft + supplément de sa catégorie la plus haute. Supplément = pourcentage du coût de craft, ramené entre le minimum et le maximum. Les catégories vont de la moins chère à la plus chère, et la configuration est refusée si cet ordre n'est pas respecté. Statut : <span class=\"tag warn\">{E(string.IsNullOrWhiteSpace(p.Status) ? "provisoire" : p.Status)}</span></p>");
        html.Append("<table><tr><th>Catégorie</th><th class=\"n\">% du craft</th><th class=\"n\">Minimum</th><th class=\"n\">Maximum</th></tr>");
        foreach (string category in ExternalFmSimulator.PricingSettings.Order)
            if (p.Categories.TryGetValue(category, out var band))
                html.Append($"<tr><td>{E(CategoryLabel(category, p))}</td><td class=\"n\">{E(band.Percent.ToString("0.##", Fr))} %</td><td class=\"n\">{N(band.Min)}</td><td class=\"n\">{N(band.Max)}</td></tr>");
        html.Append($"<tr><td>{E($"Jet exceptionnel (over Vitalité ≥ +{p.Exceptional.VitaBonus}, exo résistance ≥ {p.Exceptional.ResBonus} %, exo en pourcentage ≥ {p.Exceptional.PercentBonus} %) : montant ajouté")}</td><td class=\"n\">{E(p.Exceptional.Percent.ToString("0.##", Fr))} %</td><td class=\"n\">+{N(p.Exceptional.Fixed)}</td><td class=\"n\">—</td></tr>");
        html.Append($"</table><p class=\"note muted\">Facteur de qualité : le prix est majoré de 0 à {E(p.QualityBonusPercent.ToString("0.##", Fr))} % selon la qualité du jet, pour qu'au sein d'un même type les annonces se trient du moins bon au meilleur. Plafond par annonce : {N(p.MaxPrice)} kamas. Une annonce qui cumule plusieurs catégories (exo PM + Vitalité, socle parfait + exo de résistance) prend la plus haute.</p>");

        html.Append("<h3>Exemples de prix (qualité moyenne)</h3><table><tr><th>Jet</th>");
        long[] crafts = { 10_000, 100_000, 1_000_000, 4_000_000 };
        foreach (long c in crafts) html.Append($"<th class=\"n\">craft {N(c)}</th>");
        html.Append("</tr>");
        void Example(string label, int level, string mode, string? stat, int? q, ExternalFmSimulator.Extra? second = null, decimal? bonus = null)
        {
            html.Append($"<tr><td>{E(label)}</td>");
            foreach (long c in crafts) html.Append($"<td class=\"n\">{N(p.Price(c, level, mode, stat, q, second, 0.5m, bonus))}</td>");
            html.Append("</tr>");
        }
        Example("Jet craft", 200, "Natural", null, null);
        Example("Over ou exo Vitalité", 150, "Over", "vita", 8);
        Example("Exo résistance %, niveau 200", 200, "Exo", "res_feu", 8);
        Example("Exo % dommages, niveau 200", 200, "Exo", "pct_do_arme", 8);
        Example("Exo % dommages à 2 % (exceptionnel), niveau 200", 200, "Exo", "pct_do_arme", 8, null, 2);
        Example("Over +150 Vitalité (exceptionnel)", 200, "Over", "vita", 8, null, 150);
        Example("Exo Invocation", 200, "Exo", "invoc", 8);
        Example("Exo PO", 200, "Exo", "po", 8);
        Example("Presque parfait (2 points manquants) + exo résistance, niveau 200", 200, "Exo", "res_feu", 2);
        Example("Exo PM ou PA", 200, "Exo", "pm", 8);
        Example("Exo PM + 50 Vitalité", 200, "Exo", "pm", 8, new("vita", "Over", 50));
        Example("Socle parfait, niveau 200", 200, "Exo", "res_feu", 0);
        html.Append("</table>");

        html.Append($"<h2>Refus et erreurs</h2><p class=\"muted\">Depuis le dernier chargement de la politique ({E(diagnostics.Since.ToString("dd/MM HH:mm:ss", Fr))}). Un refus lié à la fiche n'est pas redemandé avant le prochain rechargement ; un refus « aucun jet pour cette seed » est retenté avec d'autres seeds, cinq fois au plus. Le but est que cette section reste vide, sauf pour les règles assumées.</p>");
        if (diagnostics.Refusals.Count == 0 && diagnostics.Failures.Count == 0) html.Append("<p class=\"ok\">Aucun refus ni erreur.</p>");
        else
        {
            html.Append("<table><tr><th>Nature</th><th>Code</th><th>Objectif</th><th class=\"n\">Nombre</th><th>Objets (GID)</th><th>Explication</th></tr>");
            foreach (var ((code, objective), (count, gids)) in diagnostics.Refusals.OrderByDescending(x => x.Value.Count))
            {
                var (nature, css, why) = Explain(code);
                html.Append($"<tr><td><span class=\"tag {css}\">{E(nature)}</span></td><td><code>{E(code)}</code></td><td>{E(objective)}</td><td class=\"n\">{N(count)}</td><td>{E(Gids(gids))}</td><td class=\"muted\">{E(why)}</td></tr>");
            }
            foreach (var (message, (count, gids)) in diagnostics.Failures.OrderByDescending(x => x.Value.Count))
                html.Append($"<tr><td><span class=\"tag todo\">Erreur du plugin ou du serveur</span></td><td><code>{E(message)}</code></td><td></td><td class=\"n\">{N(count)}</td><td>{E(Gids(gids))}</td><td class=\"muted\">Construction ou publication échouée : à corriger.</td></tr>");
            html.Append("</table>");
        }

        html.Append("<h2>Réglages généraux</h2><table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
        void Setting(string key, object value, string role) => html.Append($"<tr><td><code>{E(key)}</code></td><td>{E(value)}</td><td class=\"muted\">{E(role)}</td></tr>");
        Setting("craftStock", cfg.CraftStock, "Nombre de jets craft (jets Jondo sans forgemagie) gardés en vente pour chaque objet.");
        Setting("minFmListingsPerItem", cfg.MinFmListingsPerItem, "Jets FM minimaux par objet : si les objectifs n'y suffisent pas, des jets FM simples (sans exo ni over) complètent, répartis entre les profils ; un objet non forgemageable reçoit des jets craft jusqu'à ce minimum (0 = pas de minimum).");
        Setting("profiles", string.Join(", ", cfg.Profiles), "Profils produits ; un profil spécialisé (Soigneur, Tank...) seulement si l'objet porte sa ligne.");
        Setting("minFmLevel", cfg.MinFmLevel, "Niveau minimal d'un objet pour recevoir de la forgemagie. En dessous, il n'a que des jets craft, sauf s'il est cité dans les exceptions d'un objectif (Gelano, Bouclier du Bûcheron). 1 = tous les niveaux.");
        Setting("maxListingAgeHours", cfg.MaxListingAgeHours, "Rotation générale : nombre d'heures avant qu'une annonce soit retirée et remplacée par un nouveau jet. 0 = jamais : une annonce reste jusqu'à son achat, puis elle est remplacée.");
        Setting("tuning.vitaExceptionalChance", $"{(cfg.Tuning.VitaExceptionalChance * 100).ToString("0.###", Fr)} %", "Chance qu'un over Vitalité sur une grosse Vitalité (300 ou plus) tire le palier exceptionnel +150 au lieu de +100.");
        Setting("tuning.percentRareChance", $"{(cfg.Tuning.PercentRareChance * 100).ToString("0.###", Fr)} %", "Chance qu'un exo en pourcentage (dommages armes, mêlée, sorts, distance ; résistance mêlée, distance) vaille 2 % au lieu de 1 %.");
        Setting("tuning.resRareChance", $"{(cfg.Tuning.ResRareChance * 100).ToString("0.###", Fr)} %", "Chance qu'un exo de résistance sur un objet à PA ou PM vaille 4 % au lieu de 3 %.");
        Setting("regenerateOnStartup", cfg.RegenerateOnStartup, "Au démarrage du serveur : tout retirer et tout régénérer (environ 3 minutes d'HDV partiellement vide). Sinon, seules les annonces inconnues du plugin (lot coupé par un arrêt brutal) sont retirées. Pris en compte au redémarrage.");
        html.Append("</table><p class=\"note muted\">Règles fixes, non configurables : pas de forgemagie sur les Trophées, les Dofus et les Prysmaradites ; une annonce que la politique n'autorise plus (après un changement de configuration) est toujours remplacée.</p>");
        html.Append("<h3>Réglages techniques</h3><table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
        Setting("maxAddsPerCycle", stock.MaxAddsPerCycle, "Taille d'un lot : nombre d'annonces créées, ou retirées, en une passe. Plus grand = régénération plus rapide.");
        Setting("maxTotalListings", stock.MaxTotalListings, "Garde-fou : nombre maximal d'annonces du plugin dans l'HDV.");
        html.Append("</table>");
        html.Append(extraHtml);
        html.Append("</main></body></html>");
        return html.ToString();
    }

    private static string Gids(SortedSet<int> gids) => string.Join(", ", gids.Take(12)) + (gids.Count > 12 ? $"… ({gids.Count} objets)" : "");

    private static string CategoryLabel(string category, ExternalFmSimulator.PricingSettings p) => category switch
    {
        "craft" => "Jet craft",
        "vita" => "Over ou exo Vitalité",
        "res" => "Exo résistance % (élémentaires, mêlée, distance)",
        "pctDamage" => "Exo % dommages (armes, mêlée, sorts, distance)",
        "invoc" => "Exo Invocation",
        "po" => "Exo PO",
        "nearPerfect" => $"Socle presque parfait : 1 à {p.NearPerfectMaxMissingPoints} points manquants (niveau ≥ {p.QualityMinLevel})",
        "paPm" => "Exo PA ou PM",
        "perfect" => $"Socle parfait : aucun point manquant (niveau ≥ {p.QualityMinLevel})",
        _ => category
    };

    /// <summary>Nature et explication d'un code de refus du kit.</summary>
    public static (string Nature, string Css, string Why) Explain(string code) => code switch
    {
        "AUCUN_BONUS_VITALITE_ADMISSIBLE" => ("Règle du kit, question ouverte", "warn",
            "Vitalité naturelle d'au moins 300 et plus assez de place sur la ligne pour un palier +100 : la règle actuelle refuse l'over Vitalité (cas du Chagrin). À trancher : autoriser la formule ordinaire jusqu'à la limite technique ?"),
        "SOURCE_PUITS_VITALITE_NON_MODELISEE" => ("Limite du kit", "warn", "Objet dont la seule ligne est la Vitalité : le kit ne sait pas calculer son over."),
        "DOMAINE_OVER_EXO_VIDE" or "DOMAINE_NORMAL_VIDE" => ("Anomalie du kit", "todo", "Aucun jet trouvé pour cette seed. Corrigé en V0.9.26 (fenêtre hors d'atteinte) : ne devrait plus apparaître."),
        "OVER_EXO_INCOMPATIBLE_AVEC_FICHE" => ("Erreur du plugin", "todo", "Over sur une ligne absente ou exo sur une ligne présente : le plugin aurait dû l'écarter."),
        "OBJECTIF_HORS_NIVEAU" => ("Erreur de configuration", "todo", "Objectif hors des niveaux permis par le kit (par exemple une résistance sous le niveau 190)."),
        "AUCUNE_RESISTANCE_ADMISSIBLE" => ("Règle du kit", "ok", "Toutes les résistances visées sont déjà sur l'objet."),
        "SECOND_EXTRA_IMPOSSIBLE" => ("Règle du kit", "ok", "Aucun second extra n'entre dans le plafond de 101 (Vitalité déjà au maximum technique, résistance avant 190...)."),
        _ => ("À analyser", "todo", "Code inconnu de la page : voir le journal.")
    };

    /// <summary>Refus et erreurs depuis le dernier chargement de la politique (fil du plugin uniquement).</summary>
    public sealed class Diagnostics
    {
        public DateTime Since { get; } = DateTime.Now;
        public Dictionary<(string Code, string Objective), (int Count, SortedSet<int> Gids)> Refusals { get; } = new();
        public Dictionary<string, (int Count, SortedSet<int> Gids)> Failures { get; } = new();
        public void Refusal(string code, string objective, int gid)
        {
            var key = (code, objective);
            var (count, gids) = Refusals.GetValueOrDefault(key, (0, new SortedSet<int>()));
            gids.Add(gid); Refusals[key] = (count + 1, gids);
        }
        public void Failure(string message, string objective, int gid)
        {
            var (count, gids) = Failures.GetValueOrDefault(message, (0, new SortedSet<int>()));
            gids.Add(gid); Failures[message] = (count + 1, gids);
        }
    }
}
