using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Net;
using System.Text;

namespace Jondo.DynamicEconomy;

public static class SettingsPage
{
	public sealed record ObjectiveRow(ExternalFmSimulator.Objective Objective, long InSale, long Target, long Cap);

	public sealed class Diagnostics
	{
		public DateTime Since { get; } = DateTime.Now;

		public Dictionary<(string Code, string Objective), (int Count, SortedSet<int> Gids)> Refusals { get; } = new Dictionary<(string, string), (int, SortedSet<int>)>();

		public Dictionary<string, (int Count, SortedSet<int> Gids)> Failures { get; } = new Dictionary<string, (int, SortedSet<int>)>();

		public void Refusal(string code, string objective, int gid)
		{
			(string, string) key = (code, objective);
			var (num, sortedSet) = Refusals.GetValueOrDefault(key, (0, new SortedSet<int>()));
			sortedSet.Add(gid);
			Refusals[key] = (num + 1, sortedSet);
		}

		public void Failure(string message, string objective, int gid)
		{
			var (num, sortedSet) = Failures.GetValueOrDefault(message, (0, new SortedSet<int>()));
			sortedSet.Add(gid);
			Failures[message] = (num + 1, sortedSet);
		}
	}

	private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

	private static string E(object? value)
	{
		return WebUtility.HtmlEncode(Convert.ToString(value, Fr) ?? "");
	}

	private static string N(long value)
	{
		return value.ToString("#,0", Fr);
	}

	public static string StatLabel(string? stat)
	{
		return stat switch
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
			_ => stat, 
		};
	}

	private static string TypeLabel(int type)
	{
		return type switch
		{
			9 => "Anneau", 
			82 => "Bouclier", 
			_ => $"type {type}", 
		};
	}

	public static string Render(EquipmentFamilyStock.Settings stock, ExternalFmSimulator.Settings cfg, IReadOnlyList<ObjectiveRow> rows, int listings, long craft, long forged, long target, int regenQueue, string activity, string lastReload, Diagnostics diagnostics, string extraHtml = "")
	{
		StringBuilder html = new StringBuilder();
		html.Append("<!doctype html><html lang=\"fr\"><head><meta charset=\"utf-8\"><meta name=\"viewport\" content=\"width=device-width,initial-scale=1\">\r\n<title>Paramètres FM — DynamicEconomy</title>\r\n<style>\r\n:root{--bg:#f7f7f5;--card:#fff;--ink:#1d1d1b;--muted:#6b6b66;--line:#e2e1dc;--ok:#2f7d4f;--warn:#a46a00;--todo:#8a3b3b}\r\n@media (prefers-color-scheme:dark){:root{--bg:#18181a;--card:#222225;--ink:#ecebe6;--muted:#9a9993;--line:#34343a;--ok:#6fc28f;--warn:#e0b04f;--todo:#e58c8c}}\r\nbody{margin:0;background:var(--bg);color:var(--ink);font:15px/1.45 system-ui,\"Segoe UI\",sans-serif}\r\nmain{max-width:1180px;margin:0 auto;padding:28px 20px 60px}\r\nh1{font-size:22px;margin:0 0 4px}h2{font-size:17px;margin:28px 0 10px}\r\n.muted{color:var(--muted)}.cards{display:grid;grid-template-columns:repeat(auto-fit,minmax(170px,1fr));gap:12px;margin-top:16px}\r\n.card{background:var(--card);border:1px solid var(--line);border-radius:10px;padding:12px 14px}.card b{display:block;font-size:22px;font-variant-numeric:tabular-nums}\r\ntable{width:100%;border-collapse:collapse;background:var(--card);border:1px solid var(--line);border-radius:10px;overflow:hidden}\r\nth,td{text-align:left;padding:7px 10px;border-bottom:1px solid var(--line);vertical-align:top}th{font-size:13px;color:var(--muted);font-weight:600}\r\ntd.n{text-align:right;font-variant-numeric:tabular-nums;white-space:nowrap}tr:last-child td{border-bottom:0}\r\n.tag{display:inline-block;padding:1px 8px;border-radius:999px;font-size:12px;border:1px solid currentColor}\r\n.ok{color:var(--ok)}.warn{color:var(--warn)}.todo{color:var(--todo)}\r\ncode{font-size:13px}.note{margin-top:8px;font-size:13px}\r\n</style></head><body><main>");
		StringBuilder stringBuilder = html;
		StringBuilder stringBuilder2 = stringBuilder;
		StringBuilder.AppendInterpolatedStringHandler handler = new StringBuilder.AppendInterpolatedStringHandler(103, 3, stringBuilder);
		handler.AppendLiteral("<h1>Paramètres FM — HDV des équipements</h1><p class=\"muted\">Page générée le ");
		handler.AppendFormatted(E(DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", Fr)));
		handler.AppendLiteral(" · politique : ");
		handler.AppendFormatted(E(lastReload));
		handler.AppendLiteral(" · kit ");
		handler.AppendFormatted(E(cfg.Version));
		handler.AppendLiteral("</p>");
		stringBuilder2.Append(ref handler);
		html.Append("<p class=\"note muted\">Lecture seule. Pour modifier : fenêtre Mods du serveur, Économie dynamique, Réglages (appliqués aussitôt). En jeu : <code>.economy regen equipment</code> pour tout régénérer aux nouveaux prix.</p>");
		html.Append("<div class=\"cards\">");
		Card("Annonces", N(listings));
		Card("Jets craft", N(craft));
		Card("Jets FM", N(forged));
		Card("Cible estimée", N(target));
		Card("Plafond", N(stock.MaxTotalListings));
		Card("File de régénération", N(regenQueue));
		stringBuilder = html;
		StringBuilder stringBuilder3 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(44, 1, stringBuilder);
		handler.AppendLiteral("</div><p class=\"note\"><b>Activité :</b> ");
		handler.AppendFormatted(E(activity));
		handler.AppendLiteral("</p>");
		stringBuilder3.Append(ref handler);
		html.Append("<h2>Objectifs FM</h2><table><tr><th>Objectif</th><th>Exemplaires</th><th>Niveaux</th><th>Types</th><th>Exceptions (GID)</th><th>Profils</th><th>Part / plafond</th><th>Rotation</th><th class=\"n\">En vente</th><th class=\"n\">Visé</th><th>Statut</th></tr>");
		foreach (ObjectiveRow row in rows)
		{
			ExternalFmSimulator.Objective objective = row.Objective;
			string text = (string.IsNullOrWhiteSpace(objective.Status) ? "provisoire" : objective.Status);
			string value = (text.StartsWith("valid", StringComparison.OrdinalIgnoreCase) ? "ok" : ((text.Contains("réfléch", StringComparison.OrdinalIgnoreCase) || text.Contains("defin", StringComparison.OrdinalIgnoreCase) || text.Contains("défin", StringComparison.OrdinalIgnoreCase)) ? "todo" : "warn"));
			string text2 = ((objective.Share > 0m) ? ((objective.Share * 100m).ToString("0.#", Fr) + " % des objets") : "");
			if (objective.MaxListings > 0)
			{
				text2 = text2 + ((text2.Length > 0) ? ", " : "") + "max " + N(objective.MaxListings);
			}
			if (row.Cap > 0)
			{
				text2 = text2 + " (soit " + N(row.Cap) + ")";
			}
			stringBuilder = html;
			StringBuilder stringBuilder4 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(168, 17, stringBuilder);
			handler.AppendLiteral("<tr><td>");
			handler.AppendFormatted(E(objective.Mode));
			handler.AppendLiteral(" ");
			handler.AppendFormatted(E(StatLabel(objective.Stat)));
			handler.AppendFormatted(objective.Secondary ? " + second extra" : "");
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(E(objective.Count));
			handler.AppendFormatted(objective.Secondary ? " (avec second extra)" : "");
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted(E(objective.MinLevel));
			handler.AppendLiteral(" – ");
			handler.AppendFormatted(E(objective.MaxLevel));
			handler.AppendFormatted((objective.NaturalMaxBelow > 0) ? $" ; ligne naturelle < {objective.NaturalMaxBelow}" : "");
			handler.AppendLiteral("</td>");
			handler.AppendLiteral("<td>");
			handler.AppendFormatted((objective.ItemTypes.Length == 0) ? "tous" : E(string.Join(", ", objective.ItemTypes.Select(TypeLabel))));
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted((objective.IncludeGids.Length == 0) ? "—" : E(string.Join(", ", objective.IncludeGids)));
			handler.AppendLiteral("</td>");
			handler.AppendLiteral("<td>");
			handler.AppendFormatted((objective.Profiles.Length == 0) ? "tous" : E(string.Join(", ", objective.Profiles)));
			handler.AppendLiteral("</td><td>");
			handler.AppendFormatted((text2.Length == 0) ? "—" : E(text2));
			handler.AppendLiteral("</td>");
			handler.AppendLiteral("<td>");
			handler.AppendFormatted((objective.MaxAgeHours > 0) ? E($"{objective.MaxAgeHours} h") : ((cfg.MaxListingAgeHours > 0) ? E($"{cfg.MaxListingAgeHours} h (général)") : "aucune"));
			handler.AppendLiteral("</td>");
			handler.AppendLiteral("<td class=\"n\">");
			handler.AppendFormatted(N(row.InSale));
			handler.AppendLiteral("</td><td class=\"n\">");
			handler.AppendFormatted(N(row.Target));
			handler.AppendLiteral("</td><td><span class=\"tag ");
			handler.AppendFormatted(value);
			handler.AppendLiteral("\">");
			handler.AppendFormatted(E(text));
			handler.AppendLiteral("</span></td></tr>");
			stringBuilder4.Append(ref handler);
		}
		html.Append("</table>");
		ExternalFmSimulator.PricingSettings p = cfg.Pricing;
		stringBuilder = html;
		StringBuilder stringBuilder5 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(354, 1, stringBuilder);
		handler.AppendLiteral("<h2>Prix</h2><p class=\"muted\">Prix d'une annonce = coût de craft + supplément de sa catégorie la plus haute. Supplément = pourcentage du coût de craft, ramené entre le minimum et le maximum. Les catégories vont de la moins chère à la plus chère, et la configuration est refusée si cet ordre n'est pas respecté. Statut : <span class=\"tag warn\">");
		handler.AppendFormatted(E(string.IsNullOrWhiteSpace(p.Status) ? "provisoire" : p.Status));
		handler.AppendLiteral("</span></p>");
		stringBuilder5.Append(ref handler);
		html.Append("<table><tr><th>Catégorie</th><th class=\"n\">% du craft</th><th class=\"n\">Minimum</th><th class=\"n\">Maximum</th></tr>");
		string[] order = ExternalFmSimulator.PricingSettings.Order;
		foreach (string text3 in order)
		{
			if (p.Categories.TryGetValue(text3, out ExternalFmSimulator.PriceBand value2))
			{
				stringBuilder = html;
				StringBuilder stringBuilder6 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(77, 4, stringBuilder);
				handler.AppendLiteral("<tr><td>");
				handler.AppendFormatted(E(CategoryLabel(text3, p)));
				handler.AppendLiteral("</td><td class=\"n\">");
				handler.AppendFormatted(E(value2.Percent.ToString("0.##", Fr)));
				handler.AppendLiteral(" %</td><td class=\"n\">");
				handler.AppendFormatted(N(value2.Min));
				handler.AppendLiteral("</td><td class=\"n\">");
				handler.AppendFormatted(N(value2.Max));
				handler.AppendLiteral("</td></tr>");
				stringBuilder6.Append(ref handler);
			}
		}
		stringBuilder = html;
		StringBuilder stringBuilder7 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(79, 3, stringBuilder);
		handler.AppendLiteral("<tr><td>");
		handler.AppendFormatted(E($"Jet exceptionnel (over Vitalité ≥ +{p.Exceptional.VitaBonus}, exo résistance ≥ {p.Exceptional.ResBonus} %, exo en pourcentage ≥ {p.Exceptional.PercentBonus} %) : montant ajouté"));
		handler.AppendLiteral("</td><td class=\"n\">");
		handler.AppendFormatted(E(p.Exceptional.Percent.ToString("0.##", Fr)));
		handler.AppendLiteral(" %</td><td class=\"n\">+");
		handler.AppendFormatted(N(p.Exceptional.Fixed));
		handler.AppendLiteral("</td><td class=\"n\">—</td></tr>");
		stringBuilder7.Append(ref handler);
		stringBuilder = html;
		StringBuilder stringBuilder8 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(338, 2, stringBuilder);
		handler.AppendLiteral("</table><p class=\"note muted\">Facteur de qualité : le prix est majoré de 0 à ");
		handler.AppendFormatted(E(p.QualityBonusPercent.ToString("0.##", Fr)));
		handler.AppendLiteral(" % selon la qualité du jet, pour qu'au sein d'un même type les annonces se trient du moins bon au meilleur. Plafond par annonce : ");
		handler.AppendFormatted(N(p.MaxPrice));
		handler.AppendLiteral(" kamas. Une annonce qui cumule plusieurs catégories (exo PM + Vitalité, socle parfait + exo de résistance) prend la plus haute.</p>");
		stringBuilder8.Append(ref handler);
		html.Append("<h3>Exemples de prix (qualité moyenne)</h3><table><tr><th>Jet</th>");
		long[] crafts = new long[4] { 10000L, 100000L, 1000000L, 4000000L };
		long[] array = crafts;
		foreach (long value3 in array)
		{
			stringBuilder = html;
			StringBuilder stringBuilder9 = stringBuilder;
			handler = new StringBuilder.AppendInterpolatedStringHandler(25, 1, stringBuilder);
			handler.AppendLiteral("<th class=\"n\">craft ");
			handler.AppendFormatted(N(value3));
			handler.AppendLiteral("</th>");
			stringBuilder9.Append(ref handler);
		}
		html.Append("</tr>");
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
		Example("Exo PM + 50 Vitalité", 200, "Exo", "pm", 8, new ExternalFmSimulator.Extra("vita", "Over", 50));
		Example("Socle parfait, niveau 200", 200, "Exo", "res_feu", 0);
		html.Append("</table>");
		stringBuilder = html;
		StringBuilder stringBuilder10 = stringBuilder;
		handler = new StringBuilder.AppendInterpolatedStringHandler(334, 1, stringBuilder);
		handler.AppendLiteral("<h2>Refus et erreurs</h2><p class=\"muted\">Depuis le dernier chargement de la politique (");
		handler.AppendFormatted(E(diagnostics.Since.ToString("dd/MM HH:mm:ss", Fr)));
		handler.AppendLiteral("). Un refus lié à la fiche n'est pas redemandé avant le prochain rechargement ; un refus « aucun jet pour cette seed » est retenté avec d'autres seeds, cinq fois au plus. Le but est que cette section reste vide, sauf pour les règles assumées.</p>");
		stringBuilder10.Append(ref handler);
		if (diagnostics.Refusals.Count == 0 && diagnostics.Failures.Count == 0)
		{
			html.Append("<p class=\"ok\">Aucun refus ni erreur.</p>");
		}
		else
		{
			html.Append("<table><tr><th>Nature</th><th>Code</th><th>Objectif</th><th class=\"n\">Nombre</th><th>Objets (GID)</th><th>Explication</th></tr>");
			(int, SortedSet<int>) value5;
			foreach (KeyValuePair<(string, string), (int, SortedSet<int>)> item10 in diagnostics.Refusals.OrderByDescending<KeyValuePair<(string, string), (int, SortedSet<int>)>, int>((KeyValuePair<(string Code, string Objective), (int Count, SortedSet<int> Gids)> x) => x.Value.Count))
			{
				item10.Deconstruct(out var key, out var value4);
				(string, string) tuple = key;
				value5 = value4;
				string item = tuple.Item1;
				string item2 = tuple.Item2;
				int item3 = value5.Item1;
				SortedSet<int> item4 = value5.Item2;
				(string Nature, string Css, string Why) tuple2 = Explain(item);
				string item5 = tuple2.Nature;
				string item6 = tuple2.Css;
				string item7 = tuple2.Why;
				stringBuilder = html;
				StringBuilder stringBuilder11 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(126, 7, stringBuilder);
				handler.AppendLiteral("<tr><td><span class=\"tag ");
				handler.AppendFormatted(item6);
				handler.AppendLiteral("\">");
				handler.AppendFormatted(E(item5));
				handler.AppendLiteral("</span></td><td><code>");
				handler.AppendFormatted(E(item));
				handler.AppendLiteral("</code></td><td>");
				handler.AppendFormatted(E(item2));
				handler.AppendLiteral("</td><td class=\"n\">");
				handler.AppendFormatted(N(item3));
				handler.AppendLiteral("</td><td>");
				handler.AppendFormatted(E(Gids(item4)));
				handler.AppendLiteral("</td><td class=\"muted\">");
				handler.AppendFormatted(E(item7));
				handler.AppendLiteral("</td></tr>");
				stringBuilder11.Append(ref handler);
			}
			foreach (KeyValuePair<string, (int, SortedSet<int>)> item11 in diagnostics.Failures.OrderByDescending<KeyValuePair<string, (int, SortedSet<int>)>, int>((KeyValuePair<string, (int Count, SortedSet<int> Gids)> x) => x.Value.Count))
			{
				item11.Deconstruct(out var key2, out value5);
				(int, SortedSet<int>) tuple3 = value5;
				string value6 = key2;
				int item8 = tuple3.Item1;
				SortedSet<int> item9 = tuple3.Item2;
				stringBuilder = html;
				StringBuilder stringBuilder12 = stringBuilder;
				handler = new StringBuilder.AppendInterpolatedStringHandler(209, 3, stringBuilder);
				handler.AppendLiteral("<tr><td><span class=\"tag todo\">Erreur du plugin ou du serveur</span></td><td><code>");
				handler.AppendFormatted(E(value6));
				handler.AppendLiteral("</code></td><td></td><td class=\"n\">");
				handler.AppendFormatted(N(item8));
				handler.AppendLiteral("</td><td>");
				handler.AppendFormatted(E(Gids(item9)));
				handler.AppendLiteral("</td><td class=\"muted\">Construction ou publication échouée : à corriger.</td></tr>");
				stringBuilder12.Append(ref handler);
			}
			html.Append("</table>");
		}
		html.Append("<h2>Réglages généraux</h2><table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
		Setting("craftStock", cfg.CraftStock, "Nombre de jets craft (jets Jondo sans forgemagie) gardés en vente pour chaque objet.");
		Setting("minFmListingsPerItem", cfg.MinFmListingsPerItem, "Jets FM minimaux par objet : si les objectifs n'y suffisent pas, des jets FM simples (sans exo ni over) complètent, répartis entre les profils ; un objet non forgemageable reçoit des jets craft jusqu'à ce minimum (0 = pas de minimum).");
		Setting("profiles", string.Join(", ", cfg.Profiles), "Profils produits ; un profil spécialisé (Soigneur, Tank...) seulement si l'objet porte sa ligne.");
		Setting("minFmLevel", cfg.MinFmLevel, "Niveau minimal d'un objet pour recevoir de la forgemagie. En dessous, il n'a que des jets craft, sauf s'il est cité dans les exceptions d'un objectif (Gelano, Bouclier du Bûcheron). 1 = tous les niveaux.");
		Setting("maxListingAgeHours", cfg.MaxListingAgeHours, "Rotation générale : nombre d'heures avant qu'une annonce soit retirée et remplacée par un nouveau jet. 0 = jamais : une annonce reste jusqu'à son achat, puis elle est remplacée.");
		Setting("tuning.vitaExceptionalChance", (cfg.Tuning.VitaExceptionalChance * 100.0).ToString("0.###", Fr) + " %", "Chance qu'un over Vitalité sur une grosse Vitalité (300 ou plus) tire le palier exceptionnel +150 au lieu de +100.");
		Setting("tuning.percentRareChance", (cfg.Tuning.PercentRareChance * 100.0).ToString("0.###", Fr) + " %", "Chance qu'un exo en pourcentage (dommages armes, mêlée, sorts, distance ; résistance mêlée, distance) vaille 2 % au lieu de 1 %.");
		Setting("tuning.resRareChance", (cfg.Tuning.ResRareChance * 100.0).ToString("0.###", Fr) + " %", "Chance qu'un exo de résistance sur un objet à PA ou PM vaille 4 % au lieu de 3 %.");
		Setting("regenerateOnStartup", cfg.RegenerateOnStartup, "Au démarrage du serveur : tout retirer et tout régénérer (environ 3 minutes d'HDV partiellement vide). Sinon, seules les annonces inconnues du plugin (lot coupé par un arrêt brutal) sont retirées. Pris en compte au redémarrage.");
		html.Append("</table><p class=\"note muted\">Règles fixes, non configurables : pas de forgemagie sur les Trophées, les Dofus et les Prysmaradites ; une annonce que la politique n'autorise plus (après un changement de configuration) est toujours remplacée.</p>");
		html.Append("<h3>Réglages techniques</h3><table><tr><th>Réglage</th><th>Valeur</th><th>Ce que ça fait</th></tr>");
		Setting("maxAddsPerCycle", stock.MaxAddsPerCycle, "Taille d'un lot : nombre d'annonces créées, ou retirées, en une passe. Plus grand = régénération plus rapide.");
		Setting("maxTotalListings", stock.MaxTotalListings, "Garde-fou : nombre maximal d'annonces du plugin dans l'HDV.");
		html.Append("</table>");
		html.Append(extraHtml);
		html.Append("</main></body></html>");
		return html.ToString();
		void Card(string label, string value7)
		{
			StringBuilder stringBuilder13 = html;
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(58, 2, stringBuilder13);
			handler2.AppendLiteral("<div class=\"card\"><span class=\"muted\">");
			handler2.AppendFormatted(E(label));
			handler2.AppendLiteral("</span><b>");
			handler2.AppendFormatted(value7);
			handler2.AppendLiteral("</b></div>");
			stringBuilder13.Append(ref handler2);
		}
		void Example(string label, int level, string mode, string? stat, int? q, ExternalFmSimulator.Extra? second = null, decimal? bonus = null)
		{
			StringBuilder stringBuilder13 = html;
			StringBuilder stringBuilder14 = stringBuilder13;
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(13, 1, stringBuilder13);
			handler2.AppendLiteral("<tr><td>");
			handler2.AppendFormatted(E(label));
			handler2.AppendLiteral("</td>");
			stringBuilder14.Append(ref handler2);
			long[] array2 = crafts;
			foreach (long craft2 in array2)
			{
				stringBuilder13 = html;
				StringBuilder stringBuilder15 = stringBuilder13;
				handler2 = new StringBuilder.AppendInterpolatedStringHandler(19, 1, stringBuilder13);
				handler2.AppendLiteral("<td class=\"n\">");
				handler2.AppendFormatted(N(p.Price(craft2, level, mode, stat, q, second, 0.5m, bonus)));
				handler2.AppendLiteral("</td>");
				stringBuilder15.Append(ref handler2);
			}
			html.Append("</tr>");
		}
		void Setting(string value7, object value8, string role)
		{
			StringBuilder stringBuilder13 = html;
			StringBuilder.AppendInterpolatedStringHandler handler2 = new StringBuilder.AppendInterpolatedStringHandler(63, 3, stringBuilder13);
			handler2.AppendLiteral("<tr><td><code>");
			handler2.AppendFormatted(E(value7));
			handler2.AppendLiteral("</code></td><td>");
			handler2.AppendFormatted(E(value8));
			handler2.AppendLiteral("</td><td class=\"muted\">");
			handler2.AppendFormatted(E(role));
			handler2.AppendLiteral("</td></tr>");
			stringBuilder13.Append(ref handler2);
		}
	}

	private static string Gids(SortedSet<int> gids)
	{
		return string.Join(", ", gids.Take(12)) + ((gids.Count > 12) ? $"… ({gids.Count} objets)" : "");
	}

	private static string CategoryLabel(string category, ExternalFmSimulator.PricingSettings p)
	{
		return category switch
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
			_ => category, 
		};
	}

	public static (string Nature, string Css, string Why) Explain(string code)
	{
		switch (code)
		{
		case "AUCUN_BONUS_VITALITE_ADMISSIBLE":
			return (Nature: "Règle du kit, question ouverte", Css: "warn", Why: "Vitalité naturelle d'au moins 300 et plus assez de place sur la ligne pour un palier +100 : la règle actuelle refuse l'over Vitalité (cas du Chagrin). À trancher : autoriser la formule ordinaire jusqu'à la limite technique ?");
		case "SOURCE_PUITS_VITALITE_NON_MODELISEE":
			return (Nature: "Limite du kit", Css: "warn", Why: "Objet dont la seule ligne est la Vitalité : le kit ne sait pas calculer son over.");
		case "DOMAINE_OVER_EXO_VIDE":
		case "DOMAINE_NORMAL_VIDE":
			return (Nature: "Anomalie du kit", Css: "todo", Why: "Aucun jet trouvé pour cette seed. Corrigé en V0.9.26 (fenêtre hors d'atteinte) : ne devrait plus apparaître.");
		case "OVER_EXO_INCOMPATIBLE_AVEC_FICHE":
			return (Nature: "Erreur du plugin", Css: "todo", Why: "Over sur une ligne absente ou exo sur une ligne présente : le plugin aurait dû l'écarter.");
		case "OBJECTIF_HORS_NIVEAU":
			return (Nature: "Erreur de configuration", Css: "todo", Why: "Objectif hors des niveaux permis par le kit (par exemple une résistance sous le niveau 190).");
		case "AUCUNE_RESISTANCE_ADMISSIBLE":
			return (Nature: "Règle du kit", Css: "ok", Why: "Toutes les résistances visées sont déjà sur l'objet.");
		case "SECOND_EXTRA_IMPOSSIBLE":
			return (Nature: "Règle du kit", Css: "ok", Why: "Aucun second extra n'entre dans le plafond de 101 (Vitalité déjà au maximum technique, résistance avant 190...).");
		default:
			return (Nature: "À analyser", Css: "todo", Why: "Code inconnu de la page : voir le journal.");
		}
	}
}
