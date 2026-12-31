namespace Jondo.Unity.Server.Dofus2;

/// <summary>What the simulated players of the 2.x world say, in the language of whoever they say it to.</summary>
internal static class Dofus2BotTexts
{
    private static readonly Dictionary<string, (string Es, string En, string Fr, string Pt, string Ru)> Words = new()
    {
        ["party"] = ("¡Gracias por la invitación! Prefiero seguir por mi cuenta.", "Thanks for the invitation! I'd rather go on by myself.",
            "Merci pour l'invitation ! Je préfère continuer en solo.", "Obrigado pelo convite! Prefiro continuar por minha conta.",
            "Спасибо за приглашение! Но мне больше нравится играть в одиночку."),
        ["guild"] = ("¡Gracias! De momento no busco gremio.", "Thank you! I'm not looking for a guild for now.",
            "Merci ! Je ne cherche pas de guilde pour l'instant.", "Obrigado! Por enquanto não procuro guilda.",
            "Спасибо! Пока что гильдия мне не нужна."),
        ["trade"] = ("Lo siento, no tengo nada que intercambiar.", "Sorry, I have nothing to trade.",
            "Désolé, je n'ai rien à échanger.", "Desculpe, não tenho nada para trocar.",
            "Извините, мне нечего предложить на обмен."),
        ["craft"] = ("Gracias, pero ahora no necesito ningún artesano.", "Thanks, but I need no craftsman right now.",
            "Merci, mais je n'ai pas besoin d'artisan pour le moment.", "Obrigado, mas agora não preciso de nenhum artesão.",
            "Спасибо, но услуги ремесленника мне сейчас не нужны."),
        ["online"] = ("Además, {0} jugadores simulados.", "Besides, {0} simulated players.",
            "Et {0} joueurs simulés.", "Além disso, {0} jogadores simulados.",
            "Кроме того, виртуальных игроков: {0}."),
    };

    internal static IEnumerable<string> Keys => Words.Keys;

    public static string Get(string language, string key)
    {
        var (es, en, fr, pt, ru) = Words[key];
        return language switch { "en" => en, "fr" => fr, "pt" => pt, "ru" => ru, _ => es };
    }
}
