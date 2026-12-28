namespace Jondo.Wakfu.Server;

/// <summary>What the server itself says, in the languages of the client; English for any other.</summary>
internal static class Texts
{
    public static string NoPlayer(string language) => In(language,
        "Player offline", "Jugador desconectado", "Joueur hors ligne", "Jogador desconectado");

    public static string StaffUsage(string language) => In(language,
        "Commands: .goto WORLD [X Y] · .lion · .whois / .join / .kick <name> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Comandos: .goto MUNDO [X Y] · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Commandes : .goto MONDE [X Y] · .lion · .whois / .join / .kick <nom> · .item ID [N] · .kamas N · .strength N · .battle · .moderation", "Comandos: .goto MUNDO [X Y] · .lion · .whois / .join / .kick <nick> · .item ID [N] · .kamas N · .strength N · .battle · .moderation");

    /// <summary>The client only takes the rights of the staff when it comes in, so what is asked for holds from the next time.</summary>
    public static string Moderation(string language, bool on) => on
        ? In(language, "Moderation tools: on the next time you connect, and only for that time.", "Herramientas de moderación: activas la próxima vez que te conectes, y solo esa vez.",
            "Outils de modération : actifs à votre prochaine connexion, et seulement pour celle-ci.", "Ferramentas de moderação: ativas na próxima vez que você se conectar, e só nessa vez.")
        : In(language, "Moderation tools: off the next time you connect.", "Herramientas de moderación: desactivadas la próxima vez que te conectes.",
            "Outils de modération : désactivés à votre prochaine connexion.", "Ferramentas de moderação: desativadas na próxima vez que você se conectar.");

    public static string NoGround(string language) => In(language,
        "There is nowhere to stand there.", "Ahí no hay suelo donde ponerse.", "Il n'y a pas de sol à cet endroit.", "Não há chão nesse lugar.");

    public static string NoWayBack(string language) => In(language,
        "That place has no way back yet, so it stays closed.", "Ese sitio aún no tiene vuelta, así que sigue cerrado.",
        "Cet endroit n'a pas encore de retour, il reste donc fermé.", "Esse lugar ainda não tem volta, por isso continua fechado.");

    public static string RoomNotDone(string language) => In(language,
        "The way stays closed until the monsters of this room are beaten.", "El paso sigue cerrado hasta que se venza a los monstruos de esta sala.",
        "Le passage reste fermé tant que les monstres de cette salle ne sont pas vaincus.", "A passagem fica fechada até que os monstros desta sala sejam vencidos.");

    public static string CannotAttack(string language, string who) => In(language,
        $"You cannot attack {who}: both of you need a pact, you cannot be in one group, and its level cannot be far above yours.",
        $"No puedes atacar a {who}: hace falta que los dos tengáis un pacto, que no vayáis en el mismo grupo y que su nivel no sea muy superior al tuyo.",
        $"Vous ne pouvez pas attaquer {who} : il faut un pacte des deux côtés, des groupes différents et un niveau pas trop supérieur au vôtre.",
        $"Você não pode atacar {who}: os dois precisam de um pacto, de grupos diferentes e de um nível não muito superior ao seu.");

    public static string NotNow(string language, string who) => In(language,
        $"{who} cannot fight now.", $"{who} no puede combatir ahora.", $"{who} ne peut pas combattre maintenant.", $"{who} não pode lutar agora.");

    public static string Reported(string language, string by, string who) => In(language,
        $"{by} says that {who} is played by a machine.", $"{by} dice que a {who} lo juega una máquina.", $"{by} dit que {who} est joué par une machine.", $"{by} diz que {who} é jogado por uma máquina.");

    internal static string In(string language, string en, string es, string fr, string pt) => language switch
    {
        "es" => es,
        "fr" => fr,
        "pt" => pt,
        _ => en,
    };
}
