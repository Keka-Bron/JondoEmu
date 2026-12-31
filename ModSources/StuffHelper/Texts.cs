using System;
using System.Collections.Generic;
using System.Globalization;
using StuffHelper.Core;

namespace StuffHelper
{
    internal static class Texts
    {

        /// <summary>The client's own language, as the launcher started it.</summary>
        private static string Language => JondoFix.ModLanguage.Code;

        private static string[] L(string es, string en, string fr, string ru) => new[] { es, en, fr, ru };

        private static readonly Dictionary<string, string[]> All = new Dictionary<string, string[]>
        {
            ["tab.stuff"] = L("Equipamiento", "Equipment", "Équipement", "Снаряжение"),
            ["tab.craft"] = L("Recursos", "Resources", "Ressources", "Материалы"),
            ["tab.search"] = L("Buscar", "Search", "Rechercher", "Поиск"),
            ["tab.import"] = L("Importar", "Import", "Importer", "Импорт"),
            ["world"] = L("Entra en el mundo con un personaje.", "Enter the world with a character.", "Entre dans le monde avec un personnage.", "Войдите в мир персонажем."),
            ["unreachable"] = L("No se puede hablar con el servidor.", "The server cannot be reached.", "Le serveur est injoignable.", "Сервер недоступен."),
            ["off"] = L("El servidor no tiene activado StuffHelper.", "The server has StuffHelper off.", "Le serveur n'a pas activé StuffHelper.", "StuffHelper на этом сервере выключен."),
            ["loading"] = L("Cargando...", "Loading...", "Chargement...", "Загрузка..."),
            ["none"] = L("Este personaje no tiene equipamiento elegido. Ve a «Buscar».", "This character has no set chosen. Go to \"Search\".",
                         "Ce personnage n'a pas d'équipement choisi. Va dans « Rechercher ».",
                         "Для этого персонажа снаряжение не выбрано. Перейдите в «Поиск»."),
            ["empty"] = L("Pulsa una casilla para elegir un objeto, o ve a «Buscar».", "Click a slot to choose an item, or go to \"Search\".",
                          "Clique sur une case pour choisir un objet, ou va dans « Rechercher ».",
                          "Нажмите на ячейку, чтобы выбрать предмет, или перейдите в «Поиск»."),
            ["pick"] = L("Elegir un objeto", "Choose an item", "Choisir un objet", "Выбрать предмет"),
            ["pick.hint"] = L("Nombre del objeto", "Item name", "Nom de l'objet", "Название предмета"),
            ["pick.back"] = L("Volver", "Back", "Retour", "Назад"),
            ["pick.level"] = L("{0} (nivel {1})", "{0} (level {1})", "{0} (niveau {1})", "{0} (уровень {1})"),
            ["pick.none"] = L("Ningún objeto con ese nombre.", "No item with that name.", "Aucun objet avec ce nom.", "Предметов с таким названием нет."),
            ["pick.more"] = L("Y {0} más: precisa el nombre.", "And {0} more: type more of the name.", "Et {0} de plus : précise le nom.", "И еще {0}: уточните название."),
            ["unnamed"] = L("Equipamiento actual", "Current equipment", "Équipement actuel", "Текущее снаряжение"),
            ["owned"] = L("{0} equipados · {1} guardados · {2} faltan", "{0} worn · {1} stored · {2} missing", "{0} équipés · {1} en stock · {2} manquants", "надето: {0} · в запасе: {1} · не хватает: {2}"),
            ["page"] = L("Abrir en Dofusbook", "Open on Dofusbook", "Ouvrir sur Dofusbook", "Открыть на Dofusbook"),
            ["forget"] = L("Quitar", "Remove", "Retirer", "Убрать"),
            ["totals"] = L("Bonus del equipamiento", "Equipment bonuses",
                           "Bonus de l'équipement",
                           "Бонусы снаряжения"),
            ["place.Worn"] = L("equipado", "worn", "équipé", "надето"),
            ["place.Bag"] = L("en el inventario", "in the bag", "dans l'inventaire", "в сумке"),
            ["place.HavenBag"] = L("en el merkasako", "in the haven bag", "dans le havre-sac", "в сумке-убежище"),
            ["place.Bank"] = L("en el banco", "in the bank", "en banque", "в банке"),
            ["place.Missing"] = L("falta", "missing", "manquant", "не хватает"),
            ["place.ToCraft"] = L("por fabricar", "to craft", "à fabriquer", "изготовить"),
            ["sub"] = L("Subrecetas", "Sub-recipes", "Sous-recettes", "Вложенные рецепты"),
            ["byitem"] = L("Separado por objeto a fabricar", "Split by item to craft", "Séparé par item à fabriquer", "По изготавливаемым предметам"),
            ["missing"] = L("Solo lo que falta", "Missing only", "Manquant uniquement", "Только недостающее"),
            ["nothing"] = L("No hay nada que fabricar.", "There is nothing to craft.", "Il n'y a rien à fabriquer.", "Изготавливать нечего."),
            ["norecipe"] = L("Sin receta, hay que conseguirlos de otro modo:", "No recipe, to be found some other way:", "Sans recette, à obtenir autrement :", "Без рецепта, нужно добыть иначе:"),
            ["encyclopedia"] = L("«{0}» no tiene página en la enciclopedia.", "\"{0}\" has no page in the encyclopedia.", "« {0} » n'a pas de page dans l'encyclopédie.", "Для «{0}» нет страницы в энциклопедии."),
            ["byid"] = L("Dofusbook, por id o dirección (se abre en el navegador)", "Dofusbook, by id or address (opens in the browser)", "Dofusbook, par id ou adresse (s'ouvre dans le navigateur)", "Dofusbook, по id или адресу (откроется в браузере)"),
            ["byid.hint"] = L("p. ej. 17922892-sadi-terre-pvm-50", "e.g. 17922892-sadi-terre-pvm-50", "ex. 17922892-sadi-terre-pvm-50", "напр. 17922892-sadi-terre-pvm-50"),
            ["byid.go"] = L("Cargar", "Load", "Charger", "Загрузить"),
            ["byid.bad"] = L("Eso no es el id ni la dirección de un equipamiento de Dofusbook.", "That is neither the id nor the address of a Dofusbook set.",
                             "Ce n'est ni l'id ni l'adresse d'un équipement Dofusbook.",
                             "Это не id и не адрес комплекта на Dofusbook."),
            ["library"] = L("Equipamientos de Huz (huzounet.fr)", "Huz's sets (huzounet.fr)", "Équipements de Huz (huzounet.fr)", "Комплекты Huz (huzounet.fr)"),
            ["levels"] = L("Niveles", "Levels", "Niveaux", "Уровни"),
            ["search"] = L("Buscar", "Search", "Rechercher", "Найти"),
            ["reset"] = L("Según mi personaje", "From my character", "Selon mon personnage", "По моему персонажу"),
            ["waiting"] = L("En la página del equipamiento: Ctrl+A y Ctrl+C. Se carga solo al volver al juego.",
                            "On the set's page: Ctrl+A then Ctrl+C. It loads by itself when you are back in the game.",
                            "Sur la page de l'équipement : Ctrl+A puis Ctrl+C. Il se charge tout seul au retour en jeu.",
                            "На странице комплекта: Ctrl+A, затем Ctrl+C. Он загрузится сам, когда вы вернетесь в игру."),
            ["import"] = L("Importar del portapapeles", "Import from the clipboard", "Importer depuis le presse-papiers", "Импорт из буфера обмена"),
            ["import.none"] = L("No hay ningún objeto reconocido. Copia la página entera de un equipamiento, en el idioma del juego.",
                                "No item recognised. Copy the whole page of one set, in the game's language.",
                                "Aucun objet reconnu. Copie la page entière d'un équipement, dans la langue du jeu.",
                                "Предметы не распознаны. Скопируйте всю страницу одного комплекта на языке игры."),
            ["import.busy"] = L("El portapapeles está ocupado: prueba otra vez.", "The clipboard is busy: try again.", "Le presse-papiers est occupé : réessaie.", "Буфер обмена занят: попробуйте еще раз."),
            ["imported"] = L("{0} objetos cargados.", "{0} items loaded.", "{0} objets chargés.", "Загружено предметов: {0}."),
            ["left"] = L("Sin sitio libre: {0}.", "No free slot for: {0}.", "Sans emplacement libre : {0}.", "Нет свободной ячейки: {0}."),
            ["browser"] = L("No se pudo abrir el navegador.", "The browser could not be opened.", "Le navigateur n'a pas pu s'ouvrir.", "Не удалось открыть браузер."),
            ["save"] = L("No se pudo guardar el equipamiento.", "The set could not be saved.", "L'équipement n'a pas pu être enregistré.", "Не удалось сохранить комплект."),
            ["key"] = L("Atajo: {0}", "Shortcut: {0}", "Raccourci : {0}", "Клавиши: {0}"),
            ["key.press"] = L("Pulsa una tecla F, o Ctrl/Alt con una letra o cifra (Esc: cancelar)", "Press an F key, or Ctrl/Alt with a letter or digit (Esc: cancel)",
                              "Appuie sur une touche F, ou Ctrl/Alt avec une lettre ou un chiffre (Échap : annuler)",
                              "Нажмите клавишу F или Ctrl/Alt с буквой или цифрой (Esc: отмена)"),
            ["tag.terre"] = L("Tierra", "Earth", "Terre", "Земля"), ["tag.feu"] = L("Fuego", "Fire", "Feu", "Огонь"),
            ["tag.eau"] = L("Agua", "Water", "Eau", "Вода"), ["tag.air"] = L("Aire", "Air", "Air", "Воздух"),
            ["tag.multi"] = L("Multi", "Multi", "Multi", "Мульти"), ["tag.tank"] = L("Tanque", "Tank", "Tank", "Танк"),
            ["tag.doPou"] = L("Do Pou", "Do Pou", "Do Pou", "Do Pou"), ["tag.pp"] = L("Prospección", "Prospecting", "Prospection", "Обыск"),
            ["budget"] = L("Presupuesto", "Budget", "Budget", "Бюджет"),
            ["budget.low"] = L("Asequible", "Affordable", "Abordable", "Доступно"), ["budget.mid"] = L("Confort", "Comfort", "Confort", "Комфорт"),
            ["budget.high"] = L("Prestigio", "Prestige", "Prestige", "Престиж"), ["budget.legendary"] = L("Definitivo", "Ultimate", "Ultime", "Предел"),
            ["searching"] = L("Buscando...", "Searching...", "Recherche...", "Поиск..."),
            ["search.failed"] = L("huzounet.fr no contesta.", "huzounet.fr does not answer.", "huzounet.fr ne répond pas.", "huzounet.fr не отвечает."),
            ["search.none"] = L("Ningún equipamiento con estos filtros.", "No set with these filters.", "Aucun équipement avec ces filtres.", "Комплектов с такими фильтрами нет."),
            ["search.found"] = L("{0} equipamientos. Pasa el ratón por el nombre para ver las características.", "{0} sets. Hover a name to see its characteristics.",
                                 "{0} équipements. Survole un nom pour voir ses stats.",
                                 "Комплектов: {0}. Наведите курсор на название, чтобы увидеть характеристики."),
            ["more"] = L("Ver más", "Show more", "Voir plus", "Показать еще"),
            ["choose"] = L("Elegir", "Choose", "Choisir", "Выбрать"),
            ["unknown"] = L("No están en este cliente: {0}.", "Not in this client: {0}.", "Absents de ce client : {0}.", "Нет в этом клиенте: {0}."),
        };

        public static string T(string key, params object[] values)
        {
            if (!All.TryGetValue(key, out var words)) return key;
            string text = Pick(words);
            return values.Length == 0 ? text : string.Format(CultureInfo.InvariantCulture, text, values);
        }

        /// <summary>One of es, en, fr, ru, in that order.</summary>
        public static string Pick(string[] words) => words[Language == "fr" ? 2 : Language == "ru" ? 3 : Language == "es" ? 0 : 1];

        public static string Of(Place place) => T("place." + place);
    }
}
