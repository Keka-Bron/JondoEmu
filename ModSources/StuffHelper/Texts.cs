using System;
using System.Collections.Generic;
using System.Globalization;
using StuffHelper.Core;

namespace StuffHelper
{
    internal static class Texts
    {
        private static string _language;

        /// <summary>The client's own language, as the launcher started it.</summary>
        private static string Language
        {
            get
            {
                if (_language != null) return _language;
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < args.Length; i++)
                    if (string.Equals(args[i], "--langCode", StringComparison.OrdinalIgnoreCase))
                        return _language = args[i + 1].Trim().ToLowerInvariant();
                return _language = "es";
            }
        }

        private static string[] L(string es, string en, string fr) => new[] { es, en, fr };

        private static readonly Dictionary<string, string[]> All = new Dictionary<string, string[]>
        {
            ["tab.stuff"] = L("Equipamiento", "Equipment", "Équipement"),
            ["tab.craft"] = L("Recursos", "Resources", "Ressources"),
            ["tab.search"] = L("Buscar", "Search", "Rechercher"),
            ["tab.import"] = L("Importar", "Import", "Importer"),
            ["world"] = L("Entra en el mundo con un personaje.", "Enter the world with a character.", "Entre dans le monde avec un personnage."),
            ["unreachable"] = L("No se puede hablar con el servidor.", "The server cannot be reached.", "Le serveur est injoignable."),
            ["off"] = L("El servidor no tiene activado StuffHelper.", "The server has StuffHelper off.", "Le serveur n'a pas activé StuffHelper."),
            ["loading"] = L("Cargando...", "Loading...", "Chargement..."),
            ["none"] = L("Este personaje no tiene equipamiento elegido. Ve a «Buscar».", "This character has no set chosen. Go to \"Search\".",
                         "Ce personnage n'a pas d'équipement choisi. Va dans « Rechercher »."),
            ["empty"] = L("Pulsa una casilla para elegir un objeto, o ve a «Buscar».", "Click a slot to choose an item, or go to \"Search\".",
                          "Clique sur une case pour choisir un objet, ou va dans « Rechercher »."),
            ["pick"] = L("Elegir un objeto", "Choose an item", "Choisir un objet"),
            ["pick.hint"] = L("Nombre del objeto", "Item name", "Nom de l'objet"),
            ["pick.back"] = L("Volver", "Back", "Retour"),
            ["pick.level"] = L("{0} (nivel {1})", "{0} (level {1})", "{0} (niveau {1})"),
            ["pick.none"] = L("Ningún objeto con ese nombre.", "No item with that name.", "Aucun objet avec ce nom."),
            ["pick.more"] = L("Y {0} más: precisa el nombre.", "And {0} more: type more of the name.", "Et {0} de plus : précise le nom."),
            ["unnamed"] = L("Equipamiento actual", "Current equipment", "Équipement actuel"),
            ["owned"] = L("{0} equipados · {1} guardados · {2} faltan", "{0} worn · {1} stored · {2} missing", "{0} équipés · {1} en stock · {2} manquants"),
            ["page"] = L("Abrir en Dofusbook", "Open on Dofusbook", "Ouvrir sur Dofusbook"),
            ["forget"] = L("Quitar", "Remove", "Retirer"),
            ["totals"] = L("Bonus del equipamiento", "Equipment bonuses",
                           "Bonus de l'équipement"),
            ["place.Worn"] = L("equipado", "worn", "équipé"),
            ["place.Bag"] = L("en el inventario", "in the bag", "dans l'inventaire"),
            ["place.HavenBag"] = L("en el merkasako", "in the haven bag", "dans le havre-sac"),
            ["place.Bank"] = L("en el banco", "in the bank", "en banque"),
            ["place.Missing"] = L("falta", "missing", "manquant"),
            ["place.ToCraft"] = L("por fabricar", "to craft", "à fabriquer"),
            ["sub"] = L("Subrecetas", "Sub-recipes", "Sous-recettes"),
            ["byitem"] = L("Separado por objeto a fabricar", "Split by item to craft", "Séparé par item à fabriquer"),
            ["missing"] = L("Solo lo que falta", "Missing only", "Manquant uniquement"),
            ["nothing"] = L("No hay nada que fabricar.", "There is nothing to craft.", "Il n'y a rien à fabriquer."),
            ["norecipe"] = L("Sin receta, hay que conseguirlos de otro modo:", "No recipe, to be found some other way:", "Sans recette, à obtenir autrement :"),
            ["encyclopedia"] = L("«{0}» no tiene página en la enciclopedia.", "\"{0}\" has no page in the encyclopedia.", "« {0} » n'a pas de page dans l'encyclopédie."),
            ["byid"] = L("Dofusbook, por id o dirección (se abre en el navegador)", "Dofusbook, by id or address (opens in the browser)", "Dofusbook, par id ou adresse (s'ouvre dans le navigateur)"),
            ["byid.hint"] = L("p. ej. 17922892-sadi-terre-pvm-50", "e.g. 17922892-sadi-terre-pvm-50", "ex. 17922892-sadi-terre-pvm-50"),
            ["byid.go"] = L("Cargar", "Load", "Charger"),
            ["byid.bad"] = L("Eso no es el id ni la dirección de un equipamiento de Dofusbook.", "That is neither the id nor the address of a Dofusbook set.",
                             "Ce n'est ni l'id ni l'adresse d'un équipement Dofusbook."),
            ["library"] = L("Equipamientos de Huz (huzounet.fr)", "Huz's sets (huzounet.fr)", "Équipements de Huz (huzounet.fr)"),
            ["levels"] = L("Niveles", "Levels", "Niveaux"),
            ["search"] = L("Buscar", "Search", "Rechercher"),
            ["reset"] = L("Según mi personaje", "From my character", "Selon mon personnage"),
            ["waiting"] = L("En la página del equipamiento: Ctrl+A y Ctrl+C. Se carga solo al volver al juego.",
                            "On the set's page: Ctrl+A then Ctrl+C. It loads by itself when you are back in the game.",
                            "Sur la page de l'équipement : Ctrl+A puis Ctrl+C. Il se charge tout seul au retour en jeu."),
            ["import"] = L("Importar del portapapeles", "Import from the clipboard", "Importer depuis le presse-papiers"),
            ["import.none"] = L("No hay ningún objeto reconocido. Copia la página entera de un equipamiento, en el idioma del juego.",
                                "No item recognised. Copy the whole page of one set, in the game's language.",
                                "Aucun objet reconnu. Copie la page entière d'un équipement, dans la langue du jeu."),
            ["import.busy"] = L("El portapapeles está ocupado: prueba otra vez.", "The clipboard is busy: try again.", "Le presse-papiers est occupé : réessaie."),
            ["imported"] = L("{0} objetos cargados.", "{0} items loaded.", "{0} objets chargés."),
            ["left"] = L("Sin sitio libre: {0}.", "No free slot for: {0}.", "Sans emplacement libre : {0}."),
            ["browser"] = L("No se pudo abrir el navegador.", "The browser could not be opened.", "Le navigateur n'a pas pu s'ouvrir."),
            ["save"] = L("No se pudo guardar el equipamiento.", "The set could not be saved.", "L'équipement n'a pas pu être enregistré."),
            ["key"] = L("Atajo: {0}", "Shortcut: {0}", "Raccourci : {0}"),
            ["key.press"] = L("Pulsa una tecla F, o Ctrl/Alt con una letra o cifra (Esc: cancelar)", "Press an F key, or Ctrl/Alt with a letter or digit (Esc: cancel)",
                              "Appuie sur une touche F, ou Ctrl/Alt avec une lettre ou un chiffre (Échap : annuler)"),
            ["tag.terre"] = L("Tierra", "Earth", "Terre"), ["tag.feu"] = L("Fuego", "Fire", "Feu"),
            ["tag.eau"] = L("Agua", "Water", "Eau"), ["tag.air"] = L("Aire", "Air", "Air"),
            ["tag.multi"] = L("Multi", "Multi", "Multi"), ["tag.tank"] = L("Tanque", "Tank", "Tank"),
            ["tag.doPou"] = L("Do Pou", "Do Pou", "Do Pou"), ["tag.pp"] = L("Prospección", "Prospecting", "Prospection"),
            ["budget"] = L("Presupuesto", "Budget", "Budget"),
            ["budget.low"] = L("Asequible", "Affordable", "Abordable"), ["budget.mid"] = L("Confort", "Comfort", "Confort"),
            ["budget.high"] = L("Prestigio", "Prestige", "Prestige"), ["budget.legendary"] = L("Definitivo", "Ultimate", "Ultime"),
            ["searching"] = L("Buscando...", "Searching...", "Recherche..."),
            ["search.failed"] = L("huzounet.fr no contesta.", "huzounet.fr does not answer.", "huzounet.fr ne répond pas."),
            ["search.none"] = L("Ningún equipamiento con estos filtros.", "No set with these filters.", "Aucun équipement avec ces filtres."),
            ["search.found"] = L("{0} equipamientos. Pasa el ratón por el nombre para ver las características.", "{0} sets. Hover a name to see its characteristics.",
                                 "{0} équipements. Survole un nom pour voir ses stats."),
            ["more"] = L("Ver más", "Show more", "Voir plus"),
            ["choose"] = L("Elegir", "Choose", "Choisir"),
            ["unknown"] = L("No están en este cliente: {0}.", "Not in this client: {0}.", "Absents de ce client : {0}."),
        };

        public static string T(string key, params object[] values)
        {
            if (!All.TryGetValue(key, out var words)) return key;
            string text = Pick(words);
            return values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
        }

        /// <summary>One of es, en, fr, in that order.</summary>
        public static string Pick(string[] words) => words[Language == "fr" ? 2 : Language == "es" ? 0 : 1];

        public static string Of(Place place) => T("place." + place);
    }
}
