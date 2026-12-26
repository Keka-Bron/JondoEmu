namespace Jondo.Wakfu.Server;

/// <summary>What the server itself says, in the languages of the client; English for any other.</summary>
internal static class Texts
{
    public static string StaffUsage(string language) => In(language,
        "Commands: .goto WORLD [X Y]", "Comandos: .goto MUNDO [X Y]", "Commandes : .goto MONDE [X Y]", "Comandos: .goto MUNDO [X Y]");

    public static string NoGround(string language) => In(language,
        "There is nowhere to stand there.", "Ahí no hay suelo donde ponerse.", "Il n'y a pas de sol à cet endroit.", "Não há chão nesse lugar.");

    public static string NoWayBack(string language) => In(language,
        "That place has no way back yet, so it stays closed.", "Ese sitio aún no tiene vuelta, así que sigue cerrado.",
        "Cet endroit n'a pas encore de retour, il reste donc fermé.", "Esse lugar ainda não tem volta, por isso continua fechado.");

    public static string Reported(string language, string by, string who) => In(language,
        $"{by} says that {who} is played by a machine.", $"{by} dice que a {who} lo juega una máquina.", $"{by} dit que {who} est joué par une machine.", $"{by} diz que {who} é jogado por uma máquina.");

    private static string In(string language, string en, string es, string fr, string pt) => language switch
    {
        "es" => es,
        "fr" => fr,
        "pt" => pt,
        _ => en,
    };
}
