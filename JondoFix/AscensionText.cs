namespace Jondo.Ascension;

internal static class AscensionText
{
    internal const int Gid = 51051, Icon = 9251051, NameKey = 9051051, DescriptionKey = 9051052;
    internal const string ArticleId = "29551";
    internal static string Locale(string language) => language?.Split('-')[0] switch
    {
        "fr" => "fr", "es" => "es", "de" => "de", "pt" => "pt", "ru" => "ru", _ => "en"
    };

    internal static (string Name, string Description, string Refused) For(string language) => Locale(language) switch
    {
        "fr" => ("Graine d’ascension",
            "Certains arrosent leurs graines. Celle-ci préfère les aventuriers. Croquez-la hors combat avant le niveau 200 pour l’atteindre aussitôt. Votre équipement et vos sorts s’adaptent à votre classe. Votre ancien équipement rejoint le sac avec une dragodinde, un familier et un compagnon surprise.",
            "Cette graine ne pousse qu’au calme, sur un personnage de niveau inférieur à 200."),
        "es" => ("Semilla de ascensión",
            "Unas semillas piden agua. Esta prefiere aventureros. Si aún no has alcanzado el nivel 200, cómetela fuera de combate para llegar de golpe. Recibirás equipo y hechizos para tu clase. Tu equipo anterior irá a la bolsa junto con un dragopavo, una mascota y un compañero sorpresa.",
            "Esta semilla solo brota en calma y por debajo del nivel 200."),
        "pt" => ("Semente de ascensão",
            "Algumas sementes pedem água. Esta prefere aventureiros. Se ainda não chegou ao nível 200, coma-a fora de combate para chegar lá num instante. Você recebe equipamentos e feitiços para sua classe. O equipamento antigo vai para a mochila junto com um Dragoperu, um mascote e um companheiro surpresa.",
            "Esta semente só brota em paz e abaixo do nível 200."),
        "ru" => ("Семя вознесения",
            "Одни семена поливают водой. Это предпочитает искателей приключений. Если вы еще не достигли уровня 200, съешьте его вне боя — и сразу окажетесь там. Снаряжение и заклинания подберутся под ваш класс. Прежнее снаряжение окажется в сумке вместе с дракиндюком, питомцем и спутником-сюрпризом.",
            "Это семя прорастает только в покое и ниже уровня 200."),
        "de" => ("Samen des Aufstiegs",
            "Andere Samen brauchen Wasser. Dieser hier bevorzugt Abenteurer. Iss ihn außerhalb eines Kampfes, um sofort Stufe 200 zu erreichen. Du erhältst passende Ausrüstung und Zauber für deine Klasse. Deine alte Ausrüstung wandert mit einem Dracotruter, einem Vertrauten und einem zufälligen Begleiter in die Tasche.",
            "Dieser Samen keimt nur in Ruhe und unter Stufe 200."),
        _ => ("Seed of Ascension",
            "Most seeds like water. This one prefers adventurers. Eat it outside combat before level 200 to reach it instantly. Gear and spells are fitted to your class. Your previous gear goes in your bag with a Dragoturkey, a pet and a surprise sidekick.",
            "This seed only sprouts in peace and below level 200.")
    };
}
