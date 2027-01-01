using System.Globalization;

namespace Heroes.Server;

internal static class HeroQuestTexts
{
    internal static string Get(string language, string key, params object[] args)
    {
        var texts = language.Trim().ToLowerInvariant() switch { "es" => Spanish, "fr" => French, "pt" => Portuguese, "ru" => Russian, _ => English };
        return string.Format(CultureInfo.InvariantCulture, texts[key], args);
    }

    private static readonly Dictionary<string, string> Spanish = new()
    {
        ["hero.quest.behind"] = "{0} no ha seguido tu misión: {1}. El detalle está en el botón de misiones de la ventana de héroes.",
        ["hero.quest.why.elsewhere"] = "no estaba en tu mapa",
        ["hero.quest.why.infight"] = "estaba en combate",
        ["hero.quest.why.notinthefight"] = "no ganó ese combate contigo",
        ["hero.quest.why.missingitems"] = "le faltan {0} de los objetos pedidos",
        ["hero.quest.why.notshared"] = "este paso es de cada uno (se paga en kamas, o es un cambio, una elección o un viaje propio): toma el control de ese héroe y habla con el PNJ",
        ["hero.quest.why.notstarted"] = "no tiene esta misión",
        ["hero.quest.why.behind"] = "no estaba en el mismo paso",
        ["hero.quest.why.requirements"] = "no cumple las condiciones de la misión",
        ["hero.quest.teamshort"] = "Nadie avanza en la misión: a tu equipo le faltan {0} de los objetos pedidos para todos. Desactiva el reparto de misiones de un héroe para avanzar sin él.",
        ["hero.follow.on"] = "Tus héroes te siguen otra vez y vienen contigo.",
        ["hero.follow.off"] = "Tus héroes se quedan donde están. Al combate y a la mazmorra solo entran los que estén en tu mapa. Escribe .hfollow on para que vuelvan contigo.",
        ["hero.follow.ison"] = "Tus héroes te siguen. Escribe .hfollow off para que se queden donde están.",
        ["hero.follow.isoff"] = "Tus héroes se quedan donde están. Escribe .hfollow on para que vuelvan contigo.",
        ["hero.follow.storage"] = "No se pudo guardar el ajuste. Inténtalo de nuevo.",
    };

    private static readonly Dictionary<string, string> English = new()
    {
        ["hero.quest.behind"] = "{0} did not follow your quest: {1}. The details are on the quests button of the heroes window.",
        ["hero.quest.why.elsewhere"] = "not on your map",
        ["hero.quest.why.infight"] = "in a fight",
        ["hero.quest.why.notinthefight"] = "not among the winners of that fight",
        ["hero.quest.why.missingitems"] = "{0} of the items asked for are missing",
        ["hero.quest.why.notshared"] = "this step is for each one to do (it is paid in kamas, or is a trade, a choice or a trip of your own): play that hero and talk to the NPC",
        ["hero.quest.why.notstarted"] = "the quest is not started",
        ["hero.quest.why.behind"] = "not on the same step",
        ["hero.quest.why.requirements"] = "the quest's conditions are not met",
        ["hero.quest.teamshort"] = "Nobody moves on in the quest: your team lacks {0} of the items asked for everyone. Turn a hero's quest sharing off to go on without him.",
        ["hero.follow.on"] = "Your heroes follow you again and come to you.",
        ["hero.follow.off"] = "Your heroes stay where they are. Only those on your map join a fight or go into a dungeon. Type .hfollow on to have them back.",
        ["hero.follow.ison"] = "Your heroes follow you. Type .hfollow off to have them stay where they are.",
        ["hero.follow.isoff"] = "Your heroes stay where they are. Type .hfollow on to have them back.",
        ["hero.follow.storage"] = "The setting could not be saved. Try again.",
    };

    private static readonly Dictionary<string, string> French = new()
    {
        ["hero.quest.behind"] = "{0} n'a pas suivi ta quête : {1}. Le détail est sur le bouton des quêtes de la fenêtre des héros.",
        ["hero.quest.why.elsewhere"] = "il n'était pas sur ta carte",
        ["hero.quest.why.infight"] = "il était en combat",
        ["hero.quest.why.notinthefight"] = "il n'a pas gagné ce combat avec toi",
        ["hero.quest.why.missingitems"] = "il lui manque {0} des objets demandés",
        ["hero.quest.why.notshared"] = "cette étape est à faire par chacun (elle se paie en kamas, ou c'est un échange, un choix ou un voyage personnel) : joue ce héros et parle au PNJ",
        ["hero.quest.why.notstarted"] = "il n'a pas cette quête",
        ["hero.quest.why.behind"] = "il n'était pas à la même étape",
        ["hero.quest.why.requirements"] = "il ne remplit pas les conditions de la quête",
        ["hero.quest.teamshort"] = "Personne n'avance dans la quête : il manque à ton équipe {0} des objets demandés pour tout le monde. Coupe le partage des quêtes d'un héros pour avancer sans lui.",
        ["hero.follow.on"] = "Vos héros vous suivent à nouveau et vous rejoignent.",
        ["hero.follow.off"] = "Vos héros restent où ils sont. Seuls ceux qui sont sur votre carte entrent en combat ou en donjon. Tapez .hfollow on pour les faire revenir.",
        ["hero.follow.ison"] = "Vos héros vous suivent. Tapez .hfollow off pour qu'ils restent où ils sont.",
        ["hero.follow.isoff"] = "Vos héros restent où ils sont. Tapez .hfollow on pour les faire revenir.",
        ["hero.follow.storage"] = "Le réglage n'a pas pu être enregistré. Réessayez.",
    };

    private static readonly Dictionary<string, string> Portuguese = new()
    {
        ["hero.quest.behind"] = "{0} não acompanhou a sua missão: {1}. Os detalhes estão no botão de missões da janela de heróis.",
        ["hero.quest.why.elsewhere"] = "não estava no seu mapa",
        ["hero.quest.why.infight"] = "estava em combate",
        ["hero.quest.why.notinthefight"] = "não venceu esse combate com você",
        ["hero.quest.why.missingitems"] = "faltam {0} dos itens pedidos",
        ["hero.quest.why.notshared"] = "esta etapa é de cada um (paga-se em kamas, ou é uma troca, uma escolha ou uma viagem própria): jogue com esse herói e fale com o NPC",
        ["hero.quest.why.notstarted"] = "não tem esta missão",
        ["hero.quest.why.behind"] = "não estava na mesma etapa",
        ["hero.quest.why.requirements"] = "não cumpre as condições da missão",
        ["hero.quest.teamshort"] = "Ninguém avança na missão: faltam à sua equipe {0} dos itens pedidos para todos. Desative o compartilhamento de missões de um herói para seguir sem ele.",
        ["hero.follow.on"] = "Seus heróis seguem você de novo e vêm até você.",
        ["hero.follow.off"] = "Seus heróis ficam onde estão. Só os que estiverem no seu mapa entram em combate ou na masmorra. Digite .hfollow on para trazê-los de volta.",
        ["hero.follow.ison"] = "Seus heróis seguem você. Digite .hfollow off para que fiquem onde estão.",
        ["hero.follow.isoff"] = "Seus heróis ficam onde estão. Digite .hfollow on para trazê-los de volta.",
        ["hero.follow.storage"] = "Não foi possível salvar a configuração. Tente novamente.",
    };

    private static readonly Dictionary<string, string> Russian = new()
    {
        ["hero.quest.behind"] = "Герою {0} ваше задание не засчитано: {1}. Подробности — на кнопке заданий в окне героев.",
        ["hero.quest.why.elsewhere"] = "нет на вашей карте",
        ["hero.quest.why.infight"] = "в бою",
        ["hero.quest.why.notinthefight"] = "нет среди победителей этого боя",
        ["hero.quest.why.missingitems"] = "не хватает нужных предметов: {0}",
        ["hero.quest.why.notshared"] = "этот шаг каждый делает сам (он стоит кам либо это обмен, выбор или личное перемещение): возьмите этого героя под управление и поговорите с NPC",
        ["hero.quest.why.notstarted"] = "задание не начато",
        ["hero.quest.why.behind"] = "на другом этапе",
        ["hero.quest.why.requirements"] = "не выполнены условия задания",
        ["hero.quest.teamshort"] = "Задание не продвигается ни у кого: вашей команде не хватает предметов на всех, еще {0}. Чтобы продолжить без одного из героев, отключите ему общие задания.",
        ["hero.follow.on"] = "Герои снова следуют за вами и идут к вам.",
        ["hero.follow.off"] = "Герои остаются на месте. В бой и в подземелье попадают только те, кто на вашей карте. Введите .hfollow on, чтобы вернуть их.",
        ["hero.follow.ison"] = "Герои следуют за вами. Введите .hfollow off, чтобы они остались на месте.",
        ["hero.follow.isoff"] = "Герои остаются на месте. Введите .hfollow on, чтобы вернуть их.",
        ["hero.follow.storage"] = "Не удалось сохранить настройку. Попробуйте еще раз.",
    };

}
