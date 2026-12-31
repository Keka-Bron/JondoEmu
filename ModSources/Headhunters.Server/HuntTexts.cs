using System.Globalization;

namespace Headhunters.Server;

internal static class HuntTexts
{
    private static readonly Dictionary<string, string> Es = new()
    {
        ["hunt.expired"] = "Tu orden de caza contra {0} ha caducado.",
        ["hunt.escaped"] = "{0} ha desaparecido del mundo: la caza se cierra por ahora.",
        ["hunt.closed"] = "Se acabó el tiempo: {0} se te escapa por ahora. La caza volverá a abrirse más tarde.",
        ["hunt.respite"] = "Los cazacabezas te dan un respiro: ya puedes ocultar tus alas.",
        ["hunt.open"] = "¡{0} ha aparecido! La caza está abierta durante {1} minutos.",
        ["hunt.hunted"] = "¡Un cazacabezas ha puesto precio a tu cabeza! Durante {0} minutos no podrás ocultar tus alas.",
        ["hunt.seen"] = "Han visto a {0} en {1}.",
        ["hunt.seen.fighting"] = "Han visto a {0} combatiendo en {1}.",
        ["hunt.held"] = "Un cazacabezas te sigue la pista: mientras dure la caza no puedes {0}.",
        ["hunt.held.fight"] = "combatir contra nadie más que tu cazador",
        ["hunt.held.koliseo"] = "entrar en el Koliseo",
        ["hunt.held.merkasako"] = "entrar en un Merkasako",
        ["hunt.held.dungeon"] = "entrar en una mazmorra",
        ["hunt.held.house"] = "entrar en una casa",
        ["hunt.taken"] = "Un cazacabezas va tras {0}: mientras dure la caza, solo su cazador puede combatir con él.",
        ["hunt.away"] = "{0} está fuera del mapa del mundo: en el Koliseo, una instancia o una casa.",
        ["hunt.away.last"] = "{0} está fuera del mapa del mundo (en el Koliseo, una instancia o una casa). Lo vieron por última vez en {1}.",
        ["hunt.killed"] = "¡Has cazado a {0}! Cobras {1} chapeuvepés.",
        ["hunt.fallen"] = "El cazacabezas {0} se ha cobrado tu cabeza.",
        ["hunt.survived"] = "Ganas {0} chapeuvepé y {1} puntos de honor por sobrevivir a la caza.",
        ["hunt.failed"] = "{0} ha sobrevivido a tu caza. Tendrás que esperar una hora para otra orden.",
    };

    private static readonly Dictionary<string, string> En = new()
    {
        ["hunt.expired"] = "Your hunt order on {0} has run out.",
        ["hunt.escaped"] = "{0} has left the world: the hunt closes for now.",
        ["hunt.closed"] = "Time is up: {0} gets away for now. The hunt will open again later.",
        ["hunt.respite"] = "The head hunters give you a respite: you may fold your wings again.",
        ["hunt.open"] = "{0} has turned up! The hunt is open for {1} minutes.",
        ["hunt.hunted"] = "A head hunter has put a price on your head! For {0} minutes you cannot fold your wings.",
        ["hunt.seen"] = "{0} was seen at {1}.",
        ["hunt.seen.fighting"] = "{0} was seen fighting at {1}.",
        ["hunt.held"] = "A head hunter is on your trail: while the hunt lasts you cannot {0}.",
        ["hunt.held.fight"] = "fight anybody but your hunter",
        ["hunt.held.koliseo"] = "go into the Kolizeum",
        ["hunt.held.merkasako"] = "go into a havenbag",
        ["hunt.held.dungeon"] = "go into a dungeon",
        ["hunt.held.house"] = "go into a house",
        ["hunt.taken"] = "A head hunter is after {0}: while the hunt lasts, only the hunter may fight them.",
        ["hunt.away"] = "{0} is away from the world map: in the Kolizeum, an instance or a house.",
        ["hunt.away.last"] = "{0} is away from the world map (in the Kolizeum, an instance or a house). Last seen at {1}.",
        ["hunt.killed"] = "You hunted {0} down! You collect {1} chapeuvepés.",
        ["hunt.fallen"] = "The head hunter {0} has taken your head.",
        ["hunt.survived"] = "You earn {0} chapeuvepé and {1} honour points for surviving the hunt.",
        ["hunt.failed"] = "{0} survived your hunt. You will have to wait an hour for another order.",
    };

    private static readonly Dictionary<string, string> Fr = new()
    {
        ["hunt.expired"] = "Ton ordre de traque contre {0} a expiré.",
        ["hunt.escaped"] = "{0} a quitté le monde : la traque se ferme pour l'instant.",
        ["hunt.closed"] = "Le temps est écoulé : {0} t'échappe pour l'instant. La traque rouvrira plus tard.",
        ["hunt.respite"] = "Les chasseurs de têtes t'accordent un répit : tu peux à nouveau replier tes ailes.",
        ["hunt.open"] = "{0} est apparu ! La traque est ouverte pendant {1} minutes.",
        ["hunt.hunted"] = "Un chasseur de têtes a mis ta tête à prix ! Pendant {0} minutes tu ne pourras pas replier tes ailes.",
        ["hunt.seen"] = "{0} a été vu en {1}.",
        ["hunt.seen.fighting"] = "{0} a été vu en plein combat en {1}.",
        ["hunt.held"] = "Un chasseur de têtes est sur ta piste : tant que dure la chasse, tu ne peux pas {0}.",
        ["hunt.held.fight"] = "combattre qui que ce soit d'autre que ton chasseur",
        ["hunt.held.koliseo"] = "entrer au Kolizéum",
        ["hunt.held.merkasako"] = "entrer dans un havre-sac",
        ["hunt.held.dungeon"] = "entrer dans un donjon",
        ["hunt.held.house"] = "entrer dans une maison",
        ["hunt.taken"] = "Un chasseur de têtes traque {0} : tant que dure la chasse, seul son chasseur peut le combattre.",
        ["hunt.away"] = "{0} n'est plus sur la carte du monde : au Kolizéum, dans une instance ou une maison.",
        ["hunt.away.last"] = "{0} n'est plus sur la carte du monde (au Kolizéum, dans une instance ou une maison). Vu pour la dernière fois en {1}.",
        ["hunt.killed"] = "Tu as eu {0} ! Tu touches {1} pévétons.",
        ["hunt.fallen"] = "Le chasseur de têtes {0} a eu ta tête.",
        ["hunt.survived"] = "Tu gagnes {0} pévéton et {1} points d'honneur pour avoir survécu à la traque.",
        ["hunt.failed"] = "{0} a survécu à ta traque. Tu devras attendre une heure pour un autre ordre.",
    };

    private static readonly Dictionary<string, string> Pt = new()
    {
        ["hunt.expired"] = "Sua ordem de caça contra {0} expirou.",
        ["hunt.escaped"] = "{0} saiu do mundo: a caça se fecha por enquanto.",
        ["hunt.closed"] = "O tempo acabou: {0} escapou por enquanto. A caça vai reabrir mais tarde.",
        ["hunt.respite"] = "Os caçadores de cabeças dão uma trégua: você já pode esconder suas asas.",
        ["hunt.open"] = "{0} apareceu! A caça está aberta por {1} minutos.",
        ["hunt.hunted"] = "Um caçador de cabeças colocou a sua a prêmio! Durante {0} minutos você não poderá esconder suas asas.",
        ["hunt.seen"] = "{0} foi visto em {1}.",
        ["hunt.seen.fighting"] = "{0} foi visto combatendo em {1}.",
        ["hunt.held"] = "Um caçador de cabeças está na sua pista: enquanto a caça durar, você não pode {0}.",
        ["hunt.held.fight"] = "combater ninguém além do seu caçador",
        ["hunt.held.koliseo"] = "entrar no Koliseu",
        ["hunt.held.merkasako"] = "entrar em um Saco de Viagem",
        ["hunt.held.dungeon"] = "entrar em um calabouço",
        ["hunt.held.house"] = "entrar em uma casa",
        ["hunt.taken"] = "Um caçador de cabeças persegue {0}: enquanto a caça durar, só o caçador pode combater com ele.",
        ["hunt.away"] = "{0} está fora do mapa do mundo: no Koliseu, em uma instância ou em uma casa.",
        ["hunt.away.last"] = "{0} está fora do mapa do mundo (no Koliseu, em uma instância ou em uma casa). Visto pela última vez em {1}.",
        ["hunt.killed"] = "Você caçou {0}! Recebe {1} chapeuvepés.",
        ["hunt.fallen"] = "O caçador de cabeças {0} levou a sua.",
        ["hunt.survived"] = "Você ganha {0} chapeuvepé e {1} pontos de honra por sobreviver à caça.",
        ["hunt.failed"] = "{0} sobreviveu à sua caça. Você terá que esperar uma hora por outra ordem.",
    };

    private static readonly Dictionary<string, string> Ru = new()
    {
        ["hunt.expired"] = "Срок вашего заказа на {0} истек.",
        ["hunt.escaped"] = "{0} больше не в мире: охота пока закрыта.",
        ["hunt.closed"] = "Время вышло: {0} пока ускользает от вас. Позже охота откроется снова.",
        ["hunt.respite"] = "Охотники за головами дают вам передышку: вы снова можете сложить крылья.",
        ["hunt.open"] = "{0} в поле зрения! Охота открыта, минут: {1}.",
        ["hunt.hunted"] = "Охотник назначил цену за вашу голову! Вы не сможете сложить крылья {0} мин.",
        ["hunt.seen"] = "{0}: последний раз на глазах в точке {1}.",
        ["hunt.seen.fighting"] = "{0}: бой в точке {1}.",
        ["hunt.held"] = "Охотник за головами идет по вашему следу: пока длится охота, вы не можете {0}.",
        ["hunt.held.fight"] = "сражаться ни с кем, кроме своего охотника",
        ["hunt.held.koliseo"] = "войти в Колизей",
        ["hunt.held.merkasako"] = "войти в сумку-убежище",
        ["hunt.held.dungeon"] = "войти в подземелье",
        ["hunt.held.house"] = "войти в дом",
        ["hunt.taken"] = "За {0} идет охотник за головами: пока длится охота, сражаться с этой добычей может только он.",
        ["hunt.away"] = "{0} не на карте мира: в Колизее, в отдельной зоне или в доме.",
        ["hunt.away.last"] = "{0} не на карте мира (в Колизее, в отдельной зоне или в доме). Последний раз на глазах в точке {1}.",
        ["hunt.killed"] = "Добыча поймана: {0}! Получено побезнаков: {1}.",
        ["hunt.fallen"] = "Охотник за головами {0} получает вашу голову.",
        ["hunt.survived"] = "Вы пережили охоту. Побезнаков: {0}, славы: {1}.",
        ["hunt.failed"] = "{0} избегает вашей охоты. Следующий заказ — через час.",
    };

    internal static string Get(string language, string key, params object[] values)
    {
        var catalog = language.Trim().ToLowerInvariant() switch
        {
            "en" => En,
            "pt" => Pt,
            "ru" => Ru,
            "fr" => Fr,
            _ => Es,
        };
        return values.Length == 0 ? catalog[key] : string.Format(CultureInfo.InvariantCulture, catalog[key], values);
    }
}
