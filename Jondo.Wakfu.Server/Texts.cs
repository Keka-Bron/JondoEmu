namespace Jondo.Wakfu.Server;

/// <summary>What the server itself says, in the languages of the client; English for any other.</summary>
internal static class Texts
{
    public static string CarryRelic(string language) => In(language,
        "Carry the artifact to the museum crate.", "Lleva el artefacto a la caja del museo.",
        "Apporte l’artéfact à la caisse du musée.", "Leve o artefato ao caixote do museu.");

    public static string DroppedRelic(string language) => In(language,
        "The artifact broke. Pick up another one.", "El artefacto se rompió. Recoge otro.",
        "L’artéfact s’est brisé. Retourne en chercher un autre.", "O artefato quebrou. Pegue outro.");

    public static string InPrison(string language) => In(language,
        "You cannot leave the prison until you have served your time.", "No puedes salir de la prisión hasta cumplir tu condena.",
        "Vous ne pouvez pas quitter la prison avant d'avoir purgé votre peine.", "Você não pode sair da prisão até cumprir sua pena.");

    public static string NoPointsForLaws(string language, int price) => In(language,
        $"You need {price} Citizenship Points to change the laws again.", $"Necesitas {price} puntos de ciudadanía para volver a cambiar las leyes.",
        $"Il vous faut {price} points de citoyenneté pour changer à nouveau les lois.", $"Você precisa de {price} pontos de cidadania para mudar as leis de novo.");

    public static string NoPlayer(string language) => In(language,
        "Player offline", "Jugador desconectado", "Joueur hors ligne", "Jogador desconectado");

    public static string StaffUsage(string language) => In(language,
        "Commands: .goto WORLD [X Y] · .staff on|off · .lion · .whois / .join / .kick <name> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Comandos: .goto MUNDO [X Y] · .staff on|off · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Commandes : .goto MONDE [X Y] · .staff on|off · .lion · .whois / .join / .kick <nom> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Comandos: .goto MUNDO [X Y] · .staff on|off · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .moderation");

    /// <summary>The client only takes the rights of the staff when it comes in, so what is asked for holds from the next time.</summary>
    public static string Moderation(string language, bool on) => on
        ? In(language, "Moderation tools: on the next time you connect, and only for that time.", "Herramientas de moderación: activas la próxima vez que te conectes, y solo esa vez.",
            "Outils de modération : actifs à votre prochaine connexion, et seulement pour celle-ci.", "Ferramentas de moderação: ativas na próxima vez que você se conectar, e só nessa vez.")
        : In(language, "Moderation tools: off the next time you connect.", "Herramientas de moderación: desactivadas la próxima vez que te conectes.",
            "Outils de modération : désactivés à votre prochaine connexion.", "Ferramentas de moderação: desativadas na próxima vez que você se conectar.");

    public static string StaffMode(string language, bool on) => on
        ? In(language, "Staff mode on: nobody can invite you.", "Modo staff activado: nadie puede invitarte.", "Mode staff activé : personne ne peut vous inviter.", "Modo staff ativado: ninguém pode convidar você.")
        : In(language, "Staff mode off.", "Modo staff desactivado.", "Mode staff désactivé.", "Modo staff desativado.");

    public static string StaffLook(string language, bool on) => on
        ? In(language, "Moderator look on.", "Aspecto de moderador activado.", "Apparence de modérateur activée.", "Aparência de moderador ativada.")
        : In(language, "Moderator look off.", "Aspecto de moderador desactivado.", "Apparence de modérateur désactivée.", "Aparência de moderador desativada.");

    public static string NotNow(string language) => In(language,
        "Not now: finish the fight or the journey first.", "Ahora no: termina antes el combate o el viaje.",
        "Pas maintenant : terminez d'abord le combat ou le voyage.", "Agora não: termine antes o combate ou a viagem.");

    public static string RewardsKey(string language) => In(language,
        "Shift + R opens your rewards.", "Mayús + R abre tus recompensas.", "Maj + R ouvre vos récompenses.", "Shift + R abre suas recompensas.");

    public static string PresentGiven(string language) => In(language,
        "It is among their rewards.", "Ya está entre sus recompensas.", "C'est parmi ses récompenses.", "Já está entre as recompensas.");

    public static string PresentUsage(string language) => In(language,
        "Command: .present ITEM N NAME (somebody online)", "Comando: .present OBJETO N NOMBRE (de alguien conectado)",
        "Commande : .present OBJET N NOM (d'un joueur en ligne)", "Comando: .present ITEM N NOME (de alguém conectado)");

    public static string NoShop(string language) => In(language,
        "The shop is off on this server.", "La tienda está desactivada en este servidor.", "La boutique est désactivée sur ce serveur.", "A loja está desativada neste servidor.");

    public static string OgrinesUsage(string language) => In(language,
        "Command: .ogrines [N] [name of somebody online]", "Comando: .ogrines [N] [nombre de alguien conectado]",
        "Commande : .ogrines [N] [nom d'un joueur en ligne]", "Comando: .ogrines [N] [nome de alguém conectado]");

    public static string TooManyOgrines(string language, int most) => In(language,
        $"Nobody can have more than {most} Ogrines.", $"Nadie puede tener más de {most} ogrinas.", $"Personne ne peut avoir plus de {most} Ogrines.", $"Ninguém pode ter mais de {most} ogrines.");

    public static string NoGround(string language) => In(language,
        "There is nowhere to stand there.", "Ahí no hay suelo donde ponerse.", "Il n'y a pas de sol à cet endroit.", "Não há chão nesse lugar.");

    public static string NoWayBack(string language) => In(language,
        "That place has no way back yet, so it stays closed.", "Ese sitio aún no tiene vuelta, así que sigue cerrado.",
        "Cet endroit n'a pas encore de retour, il reste donc fermé.", "Esse lugar ainda não tem volta, por isso continua fechado.");

    public static string RoomNotDone(string language) => In(language,
        "The way stays closed until the monsters of this room are beaten.", "El paso sigue cerrado hasta que se venza a los monstruos de esta sala.",
        "Le passage reste fermé tant que les monstres de cette salle ne sont pas vaincus.", "A passagem fica fechada até que os monstros desta sala sejam vencidos.");

    public static string LowerRanksFirst(string language) => In(language,
        "Finish the contracts of the lower ranks of this board first.", "Acaba antes los contratos de los rangos inferiores de este tablón.",
        "Terminez d'abord les contrats des rangs inférieurs de ce panneau.", "Termine antes os contratos dos níveis inferiores deste quadro.");

    public static string CannotAttack(string language, string who) => In(language,
        $"You cannot attack {who}: both of you need a pact, you cannot be in one group, and its level cannot be far above yours.",
        $"No puedes atacar a {who}: hace falta que los dos tengáis un pacto, que no vayáis en el mismo grupo y que su nivel no sea muy superior al tuyo.",
        $"Vous ne pouvez pas attaquer {who} : il faut un pacte des deux côtés, des groupes différents et un niveau pas trop supérieur au vôtre.",
        $"Você não pode atacar {who}: os dois precisam de um pacto, de grupos diferentes e de um nível não muito superior ao seu.");

    public static string NotNow(string language, string who) => In(language,
        $"{who} cannot fight now.", $"{who} no puede combatir ahora.", $"{who} ne peut pas combattre maintenant.", $"{who} não pode lutar agora.");

    public static string Reported(string language, string by, string who) => In(language,
        $"{by} says that {who} is played by a machine.", $"{by} dice que a {who} lo juega una máquina.", $"{by} dit que {who} est joué par une machine.", $"{by} diz que {who} é jogado por uma máquina.");

    public static string NoHeroes(string language) => In(language,
        "No hero of yours is with you.", "No tienes ningún héroe contigo.", "Aucun de vos héros n'est avec vous.", "Nenhum herói seu está com você.");

    public static string HeroUsage(string language, string names) => In(language,
        $"Command: .hero NAME. With you: {names}", $"Comando: .hero NOMBRE. Contigo: {names}", $"Commande : .hero NOM. Avec vous : {names}", $"Comando: .hero NOME. Com você: {names}");

    internal static string In(string language, string en, string es, string fr, string pt) => language switch
    {
        "es" => es,
        "fr" => fr,
        "pt" => pt,
        _ => en,
    };
}
