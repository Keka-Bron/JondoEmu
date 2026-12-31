using System.Text.Json;
using Jondo.Unity.Launcher.UI;

namespace Jondo.Unity.Launcher;

/// <summary>
/// How the server is with a game whose maps, spells and people it reads from the client's own files: the
/// <c>datos</c> of <c>estado</c>, by <see cref="GameVersion.Key"/>.
/// </summary>
public static class GameData
{
    public const string Ready = "ready";
    public const string Loading = "loading";
    /// <summary>It has not found the client.</summary>
    public const string Missing = "missing";
    /// <summary>It has found one it cannot read.</summary>
    public const string Failed = "failed";
    /// <summary>The server does not play that game.</summary>
    public const string Off = "off";

    /// <summary>What a server says of a game; empty for one of before this was told.</summary>
    public static string Of(JsonElement? status, GameVersion game)
        => status is { ValueKind: JsonValueKind.Object } body && body.TryGetProperty("datos", out var games)
           && games.ValueKind == JsonValueKind.Object && games.TryGetProperty(game.Key, out var state) ? state.GetString() ?? "" : "";

    /// <summary>
    /// Waits for the server to have a game's data, and says how it is in the end: a server just opened takes some seconds
    /// to read it. One that does not have the client is given time to look again.
    /// </summary>
    public static string WaitFor(Func<string> state, Action<TimeSpan> wait, TimeSpan missing, TimeSpan loading)
    {
        TimeSpan each = TimeSpan.FromMilliseconds(500), waited = TimeSpan.Zero;
        while (true)
        {
            string now = state();
            TimeSpan most = now == Loading ? loading : now is Missing or Failed ? missing : TimeSpan.Zero;
            if (waited >= most) return now;
            wait(each);
            waited += each;
        }
    }
}

/// <summary>Why a game cannot be played yet, in the languages of the launcher and of the server's window.</summary>
public static class GameDataTexts
{
    private static string T(Language i, string es, string en, string fr, string pt, string ru) => i switch
    {
        Language.En => en,
        Language.Fr => fr,
        Language.Pt => pt,
        Language.Ru => ru,
        _ => es,
    };

    public static string Missing(Language i, string game) => T(i,
        $"El servidor no encuentra el cliente de {game}, o aún se está descargando: de él salen los mapas, los hechizos y los PNJ, y sin ellos no deja entrar a nadie. Elige {game} en el lanzador y descarga su cliente o señala el que tengas.",
        $"The server cannot find the {game} client, or it is still being downloaded: the maps, the spells and the NPCs come from it, and without them nobody is let in. Choose {game} in the launcher and download its client or point at yours.",
        $"Le serveur ne trouve pas le client de {game}, ou il est encore en cours de téléchargement : les cartes, les sorts et les PNJ en viennent, et sans eux personne ne peut entrer. Choisis {game} dans le lanceur et télécharge son client ou indique le tien.",
        $"O servidor não encontra o cliente de {game}, ou ele ainda está sendo baixado: dele vêm os mapas, os feitiços e os NPCs, e sem eles ninguém entra. Escolha {game} no launcher e baixe o cliente ou aponte o seu.",
        $"Сервер не находит клиент {game}, или он еще скачивается: из него берутся карты, заклинания и NPC, и без них никто не может войти. Выберите {game} в лаунчере и скачайте клиент или укажите свой.");

    /// <summary>To whoever plays on the server of somebody else, who can do nothing about it.</summary>
    public static string NotHere(Language i, string game) => T(i,
        $"Este servidor no tiene los datos de {game}, así que aún no se puede jugar en él. Díselo a quien lo administra.",
        $"This server does not have the data of {game}, so it cannot be played there yet. Tell whoever runs it.",
        $"Ce serveur n'a pas les données de {game} : on ne peut pas encore y jouer. Dis-le à la personne qui l'administre.",
        $"Este servidor não tem os dados de {game}, então ainda não dá para jogar nele. Avise quem o administra.",
        $"На этом сервере нет данных {game}, поэтому играть в нее здесь пока нельзя. Сообщите об этом владельцу сервера.");

    public static string Failed(Language i, string game, string folder) => T(i,
        $"El servidor no puede leer el cliente de {game}{In(folder)}, y no deja entrar a nadie hasta que pueda. Pulsa «Comprobar» en los ajustes del lanzador para repararlo.",
        $"The server cannot read the {game} client{In(folder)}, and nobody is let in until it can. Press «Check» in the launcher's settings to repair it.",
        $"Le serveur ne peut pas lire le client de {game}{In(folder)}, et personne ne peut entrer tant que c'est le cas. Appuie sur « Vérifier » dans les réglages du lanceur pour le réparer.",
        $"O servidor não consegue ler o cliente de {game}{In(folder)}, e ninguém entra até que consiga. Aperte «Verificar» nas configurações do launcher para repará-lo.",
        $"Сервер не может прочитать клиент {game}{In(folder)}, и пока это так, никто не может войти. Чтобы исправить его, нажмите «Проверить» в настройках лаунчера.");

    public static string Loading(Language i, string game) => T(i,
        $"El servidor aún está cargando los mundos de {game}. Prueba otra vez dentro de un momento.",
        $"The server is still loading the worlds of {game}. Try again in a moment.",
        $"Le serveur charge encore les mondes de {game}. Réessaie dans un instant.",
        $"O servidor ainda está carregando os mundos de {game}. Tente de novo daqui a pouco.",
        $"Сервер еще загружает миры {game}. Попробуйте чуть позже.");

    private static string In(string folder) => folder.Length > 0 ? $" ({folder})" : "";
}
