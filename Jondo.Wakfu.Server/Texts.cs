namespace Jondo.Wakfu.Server;

/// <summary>What the server itself says, in the languages of the client and in Russian, which the launcher gives it; English for any other.</summary>
internal static class Texts
{
    public static string CarryRelic(string language) => In(language,
        "Carry the artifact to the museum crate.", "Lleva el artefacto a la caja del museo.",
        "Apporte l’artéfact à la caisse du musée.", "Leve o artefato ao caixote do museu.",
        "Отнесите артефакт к ящику музея.");

    public static string DroppedRelic(string language) => In(language,
        "The artifact broke. Pick up another one.", "El artefacto se rompió. Recoge otro.",
        "L’artéfact s’est brisé. Retourne en chercher un autre.", "O artefato quebrou. Pegue outro.",
        "Артефакт разбился. Возьмите другой.");

    public static string InPrison(string language) => In(language,
        "You cannot leave the prison until you have served your time.", "No puedes salir de la prisión hasta cumplir tu condena.",
        "Vous ne pouvez pas quitter la prison avant d'avoir purgé votre peine.", "Você não pode sair da prisão até cumprir sua pena.",
        "Из тюрьмы нельзя выйти, пока вы не отбыли наказание.");

    public static string NoPointsForLaws(string language, int price) => In(language,
        $"You need {price} Citizenship Points to change the laws again.", $"Necesitas {price} puntos de ciudadanía para volver a cambiar las leyes.",
        $"Il vous faut {price} points de citoyenneté pour changer à nouveau les lois.", $"Você precisa de {price} pontos de cidadania para mudar as leis de novo.",
        $"Чтобы снова изменить законы, нужны очки гражданства: {price}.");

    public static string NoPlayer(string language) => In(language,
        "Player offline", "Jugador desconectado", "Joueur hors ligne", "Jogador desconectado",
        "Игрок не в сети");

    public static string StaffUsage(string language) => In(language,
        "Commands: .goto WORLD [X Y] · .staff on|off · .lion · .whois / .join / .kick <name> · .item ID [N] · .kamas N · .strength N · .battle · .challenge · .moderation", "Comandos: .goto MUNDO [X Y] · .staff on|off · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .challenge · .moderation", "Commandes : .goto MONDE [X Y] · .staff on|off · .lion · .whois / .join / .kick <nom> · .item ID [N] · .kamas N · .strength N · .battle · .challenge · .moderation", "Comandos: .goto MUNDO [X Y] · .staff on|off · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .challenge · .moderation",
        "Команды: .goto МИР [X Y] · .staff on|off · .lion · .whois / .join / .kick <имя> · .item ID [N] · .kamas N · .strength N · .battle · .challenge · .moderation");

    /// <summary>The client only takes the rights of the staff when it comes in, so what is asked for holds from the next time.</summary>
    public static string Moderation(string language, bool on) => on
        ? In(language, "Moderation tools: on the next time you connect, and only for that time.", "Herramientas de moderación: activas la próxima vez que te conectes, y solo esa vez.",
            "Outils de modération : actifs à votre prochaine connexion, et seulement pour celle-ci.", "Ferramentas de moderação: ativas na próxima vez que você se conectar, e só nessa vez.",
        "Инструменты модератора включатся при следующем входе, и только на этот вход.")
        : In(language, "Moderation tools: off the next time you connect.", "Herramientas de moderación: desactivadas la próxima vez que te conectes.",
            "Outils de modération : désactivés à votre prochaine connexion.", "Ferramentas de moderação: desativadas na próxima vez que você se conectar.",
        "Инструменты модератора выключатся при следующем входе.");

    public static string StaffMode(string language, bool on) => on
        ? In(language, "Staff mode on: nobody can invite you.", "Modo staff activado: nadie puede invitarte.", "Mode staff activé : personne ne peut vous inviter.", "Modo staff ativado: ninguém pode convidar você.",
        "Режим персонала включен: вас никто не может пригласить.")
        : In(language, "Staff mode off.", "Modo staff desactivado.", "Mode staff désactivé.", "Modo staff desativado.",
        "Режим персонала выключен.");

    public static string StaffLook(string language, bool on) => on
        ? In(language, "Moderator look on.", "Aspecto de moderador activado.", "Apparence de modérateur activée.", "Aparência de moderador ativada.",
        "Облик модератора включен.")
        : In(language, "Moderator look off.", "Aspecto de moderador desactivado.", "Apparence de modérateur désactivée.", "Aparência de moderador desativada.",
        "Облик модератора выключен.");

    public static string NotNow(string language) => In(language,
        "Not now: finish the fight or the journey first.", "Ahora no: termina antes el combate o el viaje.",
        "Pas maintenant : terminez d'abord le combat ou le voyage.", "Agora não: termine antes o combate ou a viagem.",
        "Не сейчас: сначала закончите бой или поездку.");

    public static string RewardsKey(string language) => In(language,
        "Shift + R opens your rewards.", "Mayús + R abre tus recompensas.", "Maj + R ouvre vos récompenses.", "Shift + R abre suas recompensas.",
        "Shift + R открывает ваши награды.");

    public static string PresentGiven(string language) => In(language,
        "It is among their rewards.", "Ya está entre sus recompensas.", "C'est parmi ses récompenses.", "Já está entre as recompensas.",
        "Уже среди наград игрока.");

    public static string PresentUsage(string language) => In(language,
        "Command: .present ITEM N NAME (somebody online)", "Comando: .present OBJETO N NOMBRE (de alguien conectado)",
        "Commande : .present OBJET N NOM (d'un joueur en ligne)", "Comando: .present ITEM N NOME (de alguém conectado)",
        "Команда: .present ПРЕДМЕТ N ИМЯ (игрок должен быть в сети)");

    public static string RiftWants(string language, int have, int need) => In(language,
        $"The rift needs {need} players: {have} so far.", $"La falla necesita {need} jugadores: van {have}.",
        $"La faille demande {need} joueurs : {have} pour l'instant.", $"A fenda precisa de {need} jogadores: {have} até agora.",
        $"Для разлома нужно игроков: {need}. Пока их {have}.");

    public static string NoChallengesHere(string language) => In(language,
        "This land has no environmental quests.", "Este lugar no tiene misiones ambientales.",
        "Ce lieu n'a pas de quêtes environnementales.", "Este lugar não tem missões ambientais.",
        "В этом краю нет экологических заданий.");

    public static string ChallengeUsage(string language) => In(language,
        "Command: .challenge NUMBER, or the beginning of its name. Those of this territory:", "Comando: .challenge NÚMERO, o el principio del nombre. Las de este territorio:",
        "Commande : .challenge NUMÉRO, ou le début de son nom. Celles de ce territoire :", "Comando: .challenge NÚMERO, ou o começo do nome. As deste território:",
        "Команда: .challenge НОМЕР или начало названия. Задания этой территории:");

    public static string ChallengeBegun(string language, string name, bool suits) => In(language, $"It begins: {name}.", $"Empieza: {name}.", $"Elle commence : {name}.", $"Começa: {name}.",
        $"Начинается: {name}.")
        + (suits ? "" : " " + In(language, "It is not for your level, and your client does not show it.", "No es de tu nivel y tu cliente no la muestra.",
            "Elle n'est pas de votre niveau et votre client ne l'affiche pas.", "Não é do seu nível e seu cliente não a mostra.",
        "Оно не для вашего уровня, и ваш клиент его не показывает."));

    public static string NoShop(string language) => In(language,
        "The shop is off on this server.", "La tienda está desactivada en este servidor.", "La boutique est désactivée sur ce serveur.", "A loja está desativada neste servidor.",
        "На этом сервере магазин отключен.");

    public static string ShopPage(string language) => In(language,
        "Nothing is paid for on this server, and no real money is ever asked of you. The Ogrines are free: in the game, open the shop and take a pack in its Ogrines category.",
        "En este servidor no se paga nada, y nunca se te pide dinero real. Las ogrinas son gratis: en el juego, abre la tienda y coge un paquete en su categoría Ogrinas.",
        "Rien ne se paie sur ce serveur et aucun argent réel ne vous est jamais demandé. Les ogrines sont gratuites : dans le jeu, ouvrez la boutique et prenez un pack dans sa catégorie Ogrines.",
        "Nada se paga neste servidor, e nunca se pede dinheiro real. As ogrines são grátis: no jogo, abra a loja e pegue um pacote na categoria Ogrines.",
        "На этом сервере ни за что не платят, и настоящих денег у вас никогда не попросят. Огрины бесплатны: откройте в игре магазин и возьмите набор в разделе огринов.");

    public static string ShopShutPage(string language) => In(language,
        "Nothing is paid for on this server, and no real money is ever asked of you. Its shop is off.",
        "En este servidor no se paga nada, y nunca se te pide dinero real. Su tienda está desactivada.",
        "Rien ne se paie sur ce serveur et aucun argent réel ne vous est jamais demandé. Sa boutique est désactivée.",
        "Nada se paga neste servidor, e nunca se pede dinheiro real. A loja está desativada.",
        "На этом сервере ни за что не платят, и настоящих денег у вас никогда не попросят. Магазин отключен.");

    public static string AccountPage(string language) => In(language,
        "Your account of this server is made and changed in the Jondo launcher.", "Tu cuenta de este servidor se crea y se cambia en el lanzador de Jondo.",
        "Votre compte de ce serveur se crée et se modifie dans le lanceur Jondo.", "Sua conta deste servidor é criada e alterada no lançador do Jondo.",
        "Учетная запись этого сервера создается и меняется в лаунчере Jondo.");

    public static string Bought(string language) => In(language,
        "From the shop, for any character of the account.", "De la tienda, para cualquier personaje de la cuenta.",
        "De la boutique, pour n'importe quel personnage du compte.", "Da loja, para qualquer personagem da conta.",
        "Из магазина, для любого персонажа учетной записи.");

    public static string Sent(string language) => In(language,
        "A gift from the server", "Un regalo del servidor", "Un cadeau du serveur", "Um presente do servidor",
        "Подарок от сервера");

    /// <summary>With the names that the client has for its window and that part of it.</summary>
    public static string SentWaits(string language) => In(language,
        "A gift from the server waits for you: Shift + R, Gift Items.", "Te espera un regalo del servidor: Mayús + R, Objetos de regalo.",
        "Un cadeau du serveur vous attend : Maj + R, Objets cadeau.", "Um presente do servidor espera por você: Shift + R, Itens de Presente.",
        "Вас ждет подарок от сервера: Shift + R, «Подарочные предметы».");

    public static string SentWords(string language) => In(language,
        "For any character of the account.", "Para cualquier personaje de la cuenta.", "Pour n'importe quel personnage du compte.", "Para qualquer personagem da conta.",
        "Для любого персонажа учетной записи.");

    public static string NoSeed(string language) => In(language,
        "This account has no ascension seed.", "Esta cuenta no tiene ninguna semilla de ascensión.",
        "Aucune graine d’ascension disponible sur ce compte.", "Esta conta não tem nenhuma semente de ascensão.",
        "На этой учетной записи нет семян вознесения.");

    // The client draws a seed with the picture and the name of its Wakfuli Seed.
    public static string SeedInRewards(string language) => In(language,
        "Take your ascension seed from the gift items first (it is drawn as a Wakfuli Seed), and then write .ascension.",
        "Recoge antes tu semilla de ascensión en los objetos de regalo (se ve como una Semilla de Wakfuli) y escribe .ascension.",
        "Récupérez votre graine d’ascension dans les objets cadeau (icône Graine de Wakfuli), puis tapez .ascension.",
        "Pegue antes a sua semente de ascensão nos itens de presente (aparece como Semente de Wakfuli) e escreva .ascension.",
        "Сначала заберите семя вознесения из подарков (оно называется «Зернышко вакфулии»), а затем напишите .ascension.");

    public static string SeedsClaimed(string language, int seeds) => In(language,
        $"Ascension seeds taken: {seeds}. They are in Inventory > Account items (Wakfuli Seed). Write .ascension on the character that is to use one.",
        $"Semillas de ascensión recogidas: {seeds}. Están en Inventario > Objetos de cuenta (Semilla de Wakfuli). Escribe .ascension con el personaje que vaya a usarla.",
        $"Graine(s) d’ascension récupérée(s) : {seeds}. Inventaire > Objets du compte (Graine de Wakfuli). Tapez .ascension sur le personnage à faire progresser.",
        $"Sementes de ascensão recebidas: {seeds}. Estão em Inventário > Itens da conta (Semente de Wakfuli). Escreva .ascension com o personagem que vai usá-la.",
        $"Получено семян вознесения: {seeds}. Они в инвентаре, среди предметов учетной записи («Зернышко вакфулии»). Напишите .ascension за того персонажа, который его использует.");

    public static string Ogrines(string language, long ogrines) => In(language,
        $"Shared by the account: {ogrines} ogrines.", $"Saldo compartido de la cuenta: {ogrines} ogrinas.",
        $"Solde partagé du compte : {ogrines} ogrines.", $"Saldo compartilhado da conta: {ogrines} ogrines.",
        $"Общий счет учетной записи, огрины: {ogrines}.");

    /// <param name="pending">Those that are still among the gifts.</param>
    public static string SeedsLeft(string language, long seeds, int pending) => In(language,
        $"Ascension seeds: {seeds}, {pending} of them still among the gift items; the others, among the account items (Wakfuli Seed). Write .ascension on the character of your choice.",
        $"Semillas de ascensión: {seeds}, {pending} de ellas aún en los objetos de regalo; las demás, entre los objetos de cuenta (Semilla de Wakfuli). Escribe .ascension con el personaje que elijas.",
        $"Graine(s) d’ascension : {seeds}, dont {pending} à récupérer dans Objets cadeau ; les autres sont dans les objets du compte (Graine de Wakfuli). Tapez .ascension sur le personnage choisi.",
        $"Sementes de ascensão: {seeds}, {pending} delas ainda nos itens de presente; as demais, entre os itens da conta (Semente de Wakfuli). Escreva .ascension com o personagem que escolher.",
        $"Семян вознесения: {seeds}, из них еще в подарках: {pending}; остальные среди предметов учетной записи («Зернышко вакфулии»). Напишите .ascension за выбранного персонажа.");

    public static string SeedAsks(string language, long seeds, string who, int level) => In(language,
        $"Seeds: {seeds}. {who} goes to level {level} for good, and the active deck and equipment are replaced. Write .ascension confirm to accept.",
        $"Semillas: {seeds}. {who} pasa para siempre al nivel {level}, y se cambian el mazo y el equipo activos. Escribe .ascension confirmar para aceptar.",
        $"{seeds} graine(s). Passage définitif de {who} au niveau {level}, remplacement du deck et de l’équipement actif. Tapez .ascension confirmer pour accepter.",
        $"Sementes: {seeds}. {who} passa definitivamente para o nível {level}, e o baralho e o equipamento ativos são substituídos. Escreva .ascension confirmar para aceitar.",
        $"Семян: {seeds}. {who} навсегда получит уровень {level}, а текущие колода и снаряжение будут заменены. Чтобы согласиться, напишите .ascension подтвердить (или confirm).");

    public static string SeedNotNow(string language) => In(language,
        "Come back out of fights and exchanges, with your build of your real level.", "Vuelve fuera de combate y de intercambios, con tu build de nivel real.",
        "Revenez hors combat et hors échange, sur votre build de niveau réel.", "Volte fora de combate e de trocas, com a sua build de nível real.",
        "Вернитесь вне боя и обмена, со сборкой вашего настоящего уровня.");

    public static string SeedAtTop(string language) => In(language,
        "This character already has the highest level.", "Este personaje ya tiene el nivel máximo.",
        "Ce personnage a déjà atteint le niveau maximum.", "Este personagem já tem o nível máximo.",
        "У этого персонажа уже наивысший уровень.");

    public static string SeedNeedsRoom(string language, int places) => In(language,
        $"Free {places} places in your bags for your items and rewards.", $"Deja libres {places} huecos en tus bolsas para tus objetos y recompensas.",
        $"Libérez {places} places dans vos sacs pour vos objets et vos récompenses.", $"Libere {places} espaços nas suas bolsas para seus itens e recompensas.",
        $"Освободите места в сумках для предметов и наград: {places}.");

    public static string SeedDoesNotFit(string language) => In(language,
        "The equipment does not fit this character. You keep the seed.", "El equipo no es compatible con este personaje. Conservas la semilla.",
        "Équipement incompatible. La graine est conservée.", "O equipamento não é compatível com este personagem. Você fica com a semente.",
        "Снаряжение не подходит этому персонажу. Семя остается у вас.");

    public static string SeedChanged(string language) => In(language,
        "The bags or the experience changed meanwhile. Look at your character before you try again.", "Las bolsas o la experiencia han cambiado mientras tanto. Mira tu personaje antes de volver a intentarlo.",
        "Inventaire ou progression modifiés. Vérifiez votre personnage avant de réessayer.", "As bolsas ou a experiência mudaram nesse meio-tempo. Verifique seu personagem antes de tentar de novo.",
        "Тем временем сумки или опыт изменились. Проверьте персонажа, прежде чем пробовать снова.");

    public static string SeedDone(string language, string who, int level) => In(language,
        $"{who} is now level {level}. The points are yours to give out.", $"{who} ya es de nivel {level}. Te quedan los puntos por repartir.",
        $"{who} a atteint le niveau {level}. Vos points restent à répartir.", $"{who} agora é de nível {level}. Os pontos ficam para você distribuir.",
        $"{who}: теперь уровень {level}. Очки можете распределить сами.");

    public static string OgrinesUsage(string language) => In(language,
        "Command: .ogrines [N] [name of somebody online]", "Comando: .ogrines [N] [nombre de alguien conectado]",
        "Commande : .ogrines [N] [nom d'un joueur en ligne]", "Comando: .ogrines [N] [nome de alguém conectado]",
        "Команда: .ogrines [N] [имя игрока в сети]");

    public static string TooManyOgrines(string language, int most) => In(language,
        $"Nobody can have more than {most} Ogrines.", $"Nadie puede tener más de {most} ogrinas.", $"Personne ne peut avoir plus de {most} Ogrines.", $"Ninguém pode ter mais de {most} ogrines.",
        $"Больше {most} огринов иметь нельзя.");

    public static string NoGround(string language) => In(language,
        "There is nowhere to stand there.", "Ahí no hay suelo donde ponerse.", "Il n'y a pas de sol à cet endroit.", "Não há chão nesse lugar.",
        "Там негде встать.");

    public static string NoWorld(string language) => In(language,
        "The game no longer opens that world: it is from an older version.", "El juego ya no abre ese mundo: es de una versión anterior.",
        "Le jeu n'ouvre plus ce monde : il vient d'une ancienne version.", "O jogo já não abre esse mundo: é de uma versão anterior.",
        "Игра больше не открывает этот мир: он остался от старой версии.");

    public static string OnlyInBattle(string language) => In(language,
        "That is a battlefield: one only goes in through a battle.", "Eso es un campo de batalla: solo se entra con una batalla.",
        "C'est un champ de bataille : on n'y entre que par une bataille.", "Isso é um campo de batalha: só se entra com uma batalha.",
        "Это поле битвы: попасть туда можно только во время битвы.");

    public static string NoWayBack(string language) => In(language,
        "That place has no way back yet, so it stays closed.", "Ese sitio aún no tiene vuelta, así que sigue cerrado.",
        "Cet endroit n'a pas encore de retour, il reste donc fermé.", "Esse lugar ainda não tem volta, por isso continua fechado.",
        "Оттуда пока нет обратной дороги, поэтому туда не попасть.");

    public static string RiftLevel(string language, int level) => In(language,
        $"This rift is for level {level} and above.", $"Esta brecha es para nivel {level} o superior.",
        $"Cette brèche est réservée aux niveaux {level} et plus.", $"Esta fenda é para nível {level} ou superior.",
        $"Этот разлом — для уровня {level} и выше.");

    public static string RiftFull(string language, int most) => In(language,
        $"No more than {most} fighters fit in a rift, heroes and companions included.", $"En una brecha no caben más de {most} combatientes, contando héroes y compañeros.",
        $"Une brèche accueille au plus {most} combattants, héros et compagnons compris.", $"Numa fenda cabem no máximo {most} combatentes, contando heróis e companheiros.",
        $"В разлом входят самое большее {most} бойцов, считая героев и спутников.");

    /// <param name="why">What is missing, said with one of those below.</param>
    public static string QuietDoor(string language, string door, string why) => door.Length == 0 ? why : In(language, $"{door}: {why}", $"{door}: {why}", $"{door} : {why}", $"{door}: {why}",
        $"{door}: {why}");

    public static string DoorAsksForQuest(string language, string quest, bool done) => done
        ? In(language, $"it stays closed until you have finished the quest \"{quest}\".", $"sigue cerrado hasta que termines la misión «{quest}».",
            $"le passage reste fermé tant que vous n'avez pas terminé la quête « {quest} ».", $"continua fechado até você terminar a missão \"{quest}\".",
        $"закрыто, пока вы не выполните задание «{quest}».")
        : In(language, $"it only opens during the quest \"{quest}\".", $"solo se abre durante la misión «{quest}».",
            $"le passage ne s'ouvre que pendant la quête « {quest} ».", $"só abre durante a missão \"{quest}\".",
        $"открыто только во время задания «{quest}».");

    public static string DoorAsksForItem(string language, string item) => In(language,
        $"it only opens to whoever carries this: {item}.", $"solo se abre a quien lleve esto: {item}.",
        $"le passage ne s'ouvre qu'à qui porte ceci : {item}.", $"só abre para quem leva isto: {item}.",
        $"откроется только тому, у кого есть это: {item}.");

    public static string ShopHome(string language) => In(language, "Home", "Inicio", "Accueil", "Início",
        "Главная");

    public static string Shop(string language) => In(language, "Shop", "Tienda", "Boutique", "Loja",
        "Магазин");

    public static string DoorNotYet(string language) => In(language,
        "You cannot go through here yet.", "Aún no puedes pasar por aquí.", "Vous ne pouvez pas encore passer par ici.", "Você ainda não pode passar por aqui.",
        "Здесь пока не пройти.");

    public static string RoomNotDone(string language) => In(language,
        "The way stays closed until the monsters of this room are beaten.", "El paso sigue cerrado hasta que se venza a los monstruos de esta sala.",
        "Le passage reste fermé tant que les monstres de cette salle ne sont pas vaincus.", "A passagem fica fechada até que os monstros desta sala sejam vencidos.",
        "Проход закрыт, пока не побеждены монстры этого зала.");

    /// <summary>A door that only opens for a thing, by the name that the client has for it.</summary>
    public static string DoorAsks(string language, string item) => string.Format(In(language,
        "This door is shut. What opens it: {0}.", "Esta puerta está cerrada. Lo que la abre: {0}.", "Cette porte est fermée. Ce qui l'ouvre : {0}.",
        "Esta porta está fechada. O que a abre: {0}.", "Эта дверь закрыта. Её открывает: {0}."), item);

    public static string NoGroundToFight(string language) => In(language,
        "There is no open ground between the two of you to fight on. Come nearer, or try from another side.",
        "No hay terreno despejado entre los dos para combatir. Acércate más o prueba desde otro lado.",
        "Il n'y a pas de terrain dégagé entre vous deux pour combattre. Approchez-vous, ou essayez d'un autre côté.",
        "Não há terreno livre entre os dois para lutar. Chegue mais perto ou tente de outro lado.",
        "Между вами нет свободного места для боя. Подойдите ближе или попробуйте с другой стороны.");

    public static string LowerRanksFirst(string language) => In(language,
        "Finish the contracts of the lower ranks of this board first.", "Acaba antes los contratos de los rangos inferiores de este tablón.",
        "Terminez d'abord les contrats des rangs inférieurs de ce panneau.", "Termine antes os contratos dos níveis inferiores deste quadro.",
        "Сначала выполните контракты низших рангов на этой доске.");

    public static string CannotAttack(string language, string who) => In(language,
        $"You cannot attack {who}: both of you need a pact, you cannot be in one group, and its level cannot be far above yours.",
        $"No puedes atacar a {who}: hace falta que los dos tengáis un pacto, que no vayáis en el mismo grupo y que su nivel no sea muy superior al tuyo.",
        $"Vous ne pouvez pas attaquer {who} : il faut un pacte des deux côtés, des groupes différents et un niveau pas trop supérieur au vôtre.",
        $"Você não pode atacar {who}: os dois precisam de um pacto, de grupos diferentes e de um nível não muito superior ao seu.",
        $"Нельзя напасть на игрока {who}: нужен договор у вас обоих, вы не должны быть в одном отряде, а уровень противника не должен быть намного выше вашего.");

    public static string NotNow(string language, string who) => In(language,
        $"{who} cannot fight now.", $"{who} no puede combatir ahora.", $"{who} ne peut pas combattre maintenant.", $"{who} não pode lutar agora.",
        $"{who} сейчас не может сражаться.");

    public static string Reported(string language, string by, string who) => In(language,
        $"{by} says that {who} is played by a machine.", $"{by} dice que a {who} lo juega una máquina.", $"{by} dit que {who} est joué par une machine.", $"{by} diz que {who} é jogado por uma máquina.",
        $"{by} сообщает, что за {who} играет программа.");

    public static string NoHeroes(string language) => In(language,
        "No hero of yours is with you.", "No tienes ningún héroe contigo.", "Aucun de vos héros n'est avec vous.", "Nenhum herói seu está com você.",
        "С вами нет ни одного вашего героя.");

    public static string HeroUsage(string language, string names) => In(language,
        $"A click on a portrait leads three of your characters. For any of them write .hero and its name or number: {names}",
        $"Con un clic en su retrato se llevan tres de tus personajes. Para cualquiera de ellos escribe .hero y su nombre o número: {names}",
        $"Un clic sur un portrait dirige trois de vos personnages. Pour n'importe lequel, tapez .hero et son nom ou son numéro : {names}",
        $"Um clique no retrato conduz três dos seus personagens. Para qualquer um, escreva .hero e o nome ou número: {names}",
        $"Щелчок по портрету ведет троих ваших персонажей. Для любого из них напишите .hero и его имя или номер: {names}");

    public static string ScoreNeeded(string language, long least) => In(language,
        $"To win this fight you need a score of at least {Grouped(least, ",")}.", $"Para ganar este combate necesitas una puntuación de al menos {Grouped(least, ".")}.",
        $"Pour gagner ce combat, il vous faut un score d'au moins {Grouped(least, " ")}.", $"Para vencer este combate, você precisa de uma pontuação de pelo menos {Grouped(least, ".")}.",
        $"Чтобы победить в этом бою, нужно набрать не меньше {Grouped(least, " ")} очков.");

    public static string ScoreMissed(string language, long least, long score) => In(language,
        $"The fight is lost: the score was {Grouped(score, ",")}, and it takes at least {Grouped(least, ",")}.",
        $"Combate perdido: la puntuación fue de {Grouped(score, ".")} y hacen falta al menos {Grouped(least, ".")}.",
        $"Combat perdu : le score était de {Grouped(score, " ")}, et il en faut au moins {Grouped(least, " ")}.",
        $"Combate perdido: a pontuação foi de {Grouped(score, ".")} e são necessários pelo menos {Grouped(least, ".")}.",
        $"Бой проигран: набрано {Grouped(score, " ")} очков, а нужно не меньше {Grouped(least, " ")}.");

    private static string Grouped(long number, string by) => number.ToString("N0", System.Globalization.CultureInfo.InvariantCulture).Replace(",", by);

    internal static string In(string language, string en, string es, string fr, string pt, string ru) => language switch
    {
        "es" => es,
        "fr" => fr,
        "pt" => pt,
        "ru" => ru,
        _ => en,
    };
}
