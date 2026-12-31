using System.Globalization;

namespace Jondo.Wakfu.Server.Shop;

/// <summary>
/// The words of the shop in the language that its client asks for, which is the first part of the address (<c>/{language}/shops/...</c>). What gives an item is
/// called as the client calls that item; the packs, the services and the boosters, that are no item, by names of ours after the French ones.
/// </summary>
/// <param name="names">What an item is called in a language; null with no client to ask.</param>
internal sealed class ShopWords(string language, Func<int, string, string>? names)
{
    public string Language => language;

    private static readonly string[] Known = ["en", "es", "fr", "pt", "ru"];

    public static readonly ShopWords French = new("fr", null);

    public static ShopWords For(string? asked, Func<int, string, string>? names)
    {
        string two = asked is { Length: >= 2 } ? asked[..2].ToLowerInvariant() : "";
        return new ShopWords(Known.Contains(two) ? two : "en", names);
    }

    private string Say(string en, string es, string fr, string pt, string ru) => Texts.In(language, en, es, fr, pt, ru);

    private string Number(int number) => number.ToString("#,0", new NumberFormatInfo { NumberGroupSeparator = language == "en" ? "," : language is "fr" or "ru" ? " " : "." });

    /// <summary>What an item is called, or what the French catalogue says where nobody knows.</summary>
    public string Item(int item, string otherwise) => names?.Invoke(item, language) is { Length: > 0 } name ? name : otherwise;

    public string Category(PreviewCatalog.Category category) => category.Id switch
    {
        "2" => Say("Packs", "Packs", "Packs", "Pacotes", "Наборы"),
        "3" => Say("Services", "Servicios", "Services", "Serviços", "Услуги"),
        "4" => Say("Boosters", "Beneficios", "Boosters", "Bônus", "Бустеры"),
        "5" => Say("Consumables", "Consumibles", "Consommables", "Consumíveis", "Расходники"),
        "6" => Say("Runs", "Carreras", "Courses", "Corridas", "Бег"),
        "7" => Say("Emotes", "Actitudes", "Attitudes", "Atitudes", "Действия"),
        "8" => Say("Sidekicks", "Compañeros", "Compagnons", "Companheiros", "Спутники"),
        "9" => Say("Costumes", "Trajes", "Costumes", "Trajes", "Костюмы"),
        "10" => Say("Pets", "Mascotas", "Familiers", "Mascotes", "Питомцы"),
        "11" => Say("Finishers", "Remates", "Finishers", "Finalizações", "Добивающие приемы"),
        "12" => Say("Current Offers", "Ofertas del momento", "Ventes du moment", "Ofertas do momento", "Сейчас в продаже"),
        "13" => Say("Mounts", "Monturas", "Montures", "Montarias", "Скакуны"),
        "14" => Say("Storage", "Almacenamiento", "Stockage", "Armazenamento", "Хранилище"),
        "1" when language == "ru" => "Огрины",
        _ => category.Name,
    };

    public string Name(PreviewCatalog.Offer offer)
    {
        if (language == "fr")
            return offer.DisplayName;
        if (offer.Reload > 0)
            return $"{Number(offer.Reload)} {Say("Ogrines", "ogrinas", "Ogrines", "ogrinas", "огринов")} · 0 €";
        if (Special(offer.Key) is { } special)
            return special;
        if (offer.Contents is not [var first, ..])
            return offer.DisplayName;
        string name = Item(first[0], offer.Name);
        return first[1] > 1 ? $"{name} x{first[1]}" : name;
    }

    /// <summary>Those that are more than one item, or none.</summary>
    private string? Special(string key) => key switch
    {
        PreviewCatalog.SeedKey => Say("Ascension Seed", "Semilla de ascensión", "Graine d’ascension", "Semente de ascensão", "Семя вознесения"),
        "packs0" => Say("Sentai Pack", "Pack Sentai", "", "Pacote Sentai", "Набор «Сентай»"),
        "packs1" => Say("Desert Sands Pack", "Pack de las arenas", "", "Pacote das Areias", "Набор пустынных песков"),
        "packs2" => Say("Bellaphone Surface Pack", "Pack Bellaphone de la Superficie", "", "Pacote Bellaphone da Superfície", "Набор беллафона: поверхность"),
        "packs3" => Say("Bellaphone Depths Pack", "Pack Bellaphone de las Profundidades", "", "Pacote Bellaphone das Profundezas", "Набор беллафона: глубины"),
        "packs4" => Say("Bellaphone Abyss Pack", "Pack Bellaphone de los Abismos", "", "Pacote Bellaphone dos Abismos", "Набор беллафона: бездна"),
        "packs5" => Say("Ebony Pack", "Pack Ébano", "", "Pacote Ébano", "Набор «Эбен»"),
        "packs6" => Say("Fungopack", "Fungopack", "", "Fungopacote", "Грибонабор"),
        "packs7" => Say("Fungipack", "Fungipack", "", "Fungipacote", "Грибной набор"),
        "packs8" => Say("Nova Pack (6 months)", "Pack Nova (6 meses)", "", "Pacote Nova (6 meses)", "Набор «Нова» (6 месяцев)"),
        "packs9" => Say("Supernova Pack (1 year)", "Pack Supernova (1 año)", "", "Pacote Supernova (1 ano)", "Набор «Супернова» (1 год)"),
        "packs10" => Say("Starter Pack", "Pack de inicio", "", "Pacote Inicial", "Набор новичка"),
        "packs11" => Say("Social Megapack", "Megapack Social", "", "Megapacote Social", "Социальный меганабор"),
        "packs12" => Say("Freedom Pack", "Pack Libertad", "", "Pacote Liberdade", "Набор свободы"),
        "packs13" => Say("Kindness Pack", "Pack Amabilidad", "", "Pacote Amabilidade", "Набор доброты"),
        "packs14" => Say("Seeker Pack", "Pack Buscador", "", "Pacote Explorador", "Набор искателя"),
        "packs15" => Say("Emotions Pack", "Pack Emociones", "", "Pacote Emoções", "Набор эмоций"),
        "og5" => Say("Kama Stone x5", "Acuñadora de kamas x5", "", "Pedra de Kamas x5", "Камы-камень x5"),
        "og6" => Say("Kama Stone", "Acuñadora de kamas", "", "Pedra de Kamas", "Камы-камень"),
        "services3" => Say("Guild Name and Emblem Change", "Cambio de nombre y blasón de gremio", "", "Mudança de nome e brasão da guilda", "Смена названия и герба гильдии"),
        "services4" => Say("One More Character Slot (Max. 35)", "Una plaza de personaje más (máx. 35)", "", "Mais uma vaga de personagem (máx. 35)", "Дополнительная ячейка персонажа (не больше 35)"),
        "boost0" => Say("Booster, 7 Days", "Paquete de beneficios, 7 días", "", "Pacote Bônus, 7 dias", "Бустер на 7 дней"),
        "boost1" => Say("Booster, 30 Days", "Paquete de beneficios, 30 días", "", "Pacote Bônus, 30 dias", "Бустер на 30 дней"),
        "storage0" => Say("Account Chest Tab", "Pestaña del cofre de cuenta", "", "Aba do baú da conta", "Вкладка сундука учетной записи"),
        "cons5" => PreviewCatalog.Find(key) is { } set ? $"{Say("Invisible Set", "Conjunto invisible", "", "Conjunto invisível", "Невидимый комплект")} + {set.Quantity} {Item(set.Item, "")}" : null,
        _ => null,
    };

    public string Describe(PreviewCatalog.Offer offer) => string.Join(" · ", Details(offer));

    private IEnumerable<string> Details(PreviewCatalog.Offer offer)
    {
        if (offer.Key == PreviewCatalog.SeedKey)
            yield return Say(
                "Level 245, equipment, mount, pet and sidekick. Take the seed from Gift Items (Wakfuli Seed); it is then among the account items. Write .ascension with the character of your choice.",
                "Nivel 245, equipo, montura, mascota y compañero. Recoge la semilla en Objetos de regalo (Semilla de Wakfuli); después está entre los objetos de cuenta. Escribe .ascension con el personaje que elijas.",
                "Niveau 245, équipement, monture, familier et compagnon. Récupérez la graine dans Objets cadeau (Graine de Wakfuli), puis retrouvez-la dans les objets du compte. Tapez .ascension sur le personnage choisi.",
                "Nível 245, equipamento, montaria, mascote e companheiro. Pegue a semente em Itens de presente (Semente de Wakfuli); depois ela fica entre os itens da conta. Escreva .ascension com o personagem que escolher.", "Уровень 245, снаряжение, скакун, питомец и спутник. Заберите семя из подарочных предметов («Зернышко вакфулии»): после этого оно будет среди предметов учетной записи. Напишите .ascension за выбранного персонажа.");
        if (offer.Reload > 0)
            yield return Say("Free: no real payment", "Gratis: sin ningún pago real", "Gratuit : aucun paiement réel", "Grátis: nenhum pagamento real", "Бесплатно: без настоящей оплаты");
        if (offer.Bonus > 0)
            yield return $"{Number(offer.Bonus)} {Say("Ogrines", "ogrinas", "ogrines", "ogrinas", "огринов")}";
        if (offer.Days > 0)
            yield return Say($"Booster for {offer.Days} days", $"Paquete de beneficios durante {offer.Days} días", $"Booster {offer.Days} jours", $"Pacote Bônus por {offer.Days} dias", $"Бустер, дней: {offer.Days}");
        if (offer.Stones > 0)
            yield return Say($"{offer.Stones} × {Number(3000)} Ogrines to exchange for kamas", $"{offer.Stones} × {Number(3000)} ogrinas para cambiar por kamas",
                $"{offer.Stones} × {Number(3000)} ogrines à échanger contre des kamas", $"{offer.Stones} × {Number(3000)} ogrinas para trocar por kamas", $"{offer.Stones} × {Number(3000)} огринов для обмена на камы");
        if (offer.Vault > 0)
            yield return Say($"Extra chest tabs: {offer.Vault}", $"Pestañas de cofre adicionales: {offer.Vault}", $"Onglets de coffre supplémentaires : {offer.Vault}", $"Abas de baú adicionais: {offer.Vault}", $"Дополнительные вкладки сундука: {offer.Vault}");
        if (offer.Slots > 0)
            yield return Name(offer);
        if (offer.Contents.Length > 0)
            yield return Say("Waiting for you in Gifts and Rewards, on the Gift Items tab", "Se recoge en Regalos y recompensas, pestaña Objetos de regalo",
                "À récupérer dans Cadeaux et récompenses, onglet Objets cadeau", "Para retirar em Presentes e recompensas, aba Itens de presente", "Ждет вас в «Подарках и наградах», на вкладке «Подарочные предметы»");
    }
}
