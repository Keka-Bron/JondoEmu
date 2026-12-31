namespace Jondo.Unity.Launcher.UI
{
    /// <summary>The texts of choosing a version of the game, in the launcher's languages.</summary>
    internal static class VersionTexts
    {
        private static string T(Language i, string es, string en, string fr, string pt, string ru) => i switch
        {
            Language.En => en,
            Language.Fr => fr,
            Language.Pt => pt,
            Language.Ru => ru,
            _ => es,
        };

        public static string Label(Language i) => T(i, "Versión del juego", "Game version", "Version du jeu", "Versão do jogo", "Версия игры");

        public static string Name(Language i, GameVersion game) => game == GameVersion.Stable
            ? T(i, "Estable", "Stable", "Stable", "Estável", "Стабильная")
            : game.IsWakfu ? "Wakfu"
            : game.IsFlash ? T(i, "Clásica", "Classic", "Classique", "Clássica", "Классическая")
            : T(i, "Experimental", "Experimental", "Expérimentale", "Experimental", "Экспериментальная");

        /// <summary>What it is in two words, beside its number.</summary>
        public static string Tagline(Language i, GameVersion game) => game == GameVersion.Stable
            ? T(i, "la más completa", "the most complete", "la plus complète", "a mais completa", "самая полная")
            : game.IsWakfu ? T(i, "otro juego, misma cuenta", "another game, same account", "un autre jeu, même compte", "outro jogo, mesma conta", "другая игра, та же учетная запись")
            : game.IsFlash ? T(i, "el cliente Flash", "the Flash client", "le client Flash", "o cliente Flash", "клиент на Flash")
            : T(i, "nueva raza y mapas", "new class and maps", "nouvelle classe et cartes", "nova classe e mapas", "новый класс и карты");

        /// <summary>The call beside the dropdown while the newer version has never been set up.</summary>
        public static string Novelty(Language i, GameVersion game)
            => T(i, $"NUEVO: prueba la {game.Client}", $"NEW: try {game.Client}", $"NOUVEAU : essaie la {game.Client}", $"NOVO: teste a {game.Client}", $"НОВИНКА: попробуйте {game.Client}");

        /// <summary>What to know before choosing it; empty for the usual one.</summary>
        public static string Note(Language i, GameVersion game) => game == GameVersion.Stable ? "" :
            game.IsFlash ? T(i, "En construcción: hay PNJ, misiones, monstruos, mazmorras, combates, zaaps, tiendas, grupos e intercambios; aún falta contenido. Tus cuentas son las mismas; los personajes van aparte. El cliente pide tu cuenta y contraseña.",
                                "Under construction: NPCs, quests, monsters, dungeons, fights, zaaps, shops, parties and trades are in; some content is still missing. Your accounts are the same; the characters are separate. The client asks for your account and password.",
                                "En construction : PNJ, quêtes, monstres, donjons, combats, zaaps, boutiques, groupes et échanges sont là ; il manque encore du contenu. Tes comptes sont les mêmes ; les personnages sont à part. Le client demande ton compte et ton mot de passe.",
                                "Em construção: já há NPCs, missões, monstros, masmorras, combates, zaaps, lojas, grupos e trocas; ainda falta conteúdo. Suas contas são as mesmas; os personagens são separados. O cliente pede sua conta e senha.",
                                "В разработке: есть NPC, задания, монстры, подземелья, бои, заапы, лавки, отряды и обмен; часть контента еще не готова. Учетные записи те же, персонажи отдельные. Клиент попросит ваш логин и пароль.") :
            game.IsWakfu ? T(i, "Versión experimental básica: personajes, Incarnam y el resto de mundos, zaaps, algunos PNJ, monstruos, combates por turnos con hechizos y experiencia; aún no hay misiones, objetos, oficios ni mazmorras. Tus cuentas son las mismas; los personajes van aparte.",
                                "A basic experimental version: characters, Incarnam and the other worlds, zaaps, a few NPCs, monsters, turn-based fights with spells and experience; there are no quests, items, professions or dungeons yet. Your accounts are the same; the characters are separate.",
                                "Version expérimentale de base : personnages, Incarnam et les autres mondes, zaaps, quelques PNJ, monstres, combats au tour par tour avec sorts et expérience ; pas encore de quêtes, d'objets, de métiers ni de donjons. Tes comptes sont les mêmes ; les personnages sont à part.",
                                "Versão experimental básica: personagens, Incarnam e os outros mundos, zaaps, alguns NPCs, monstros, combates por turnos com feitiços e experiência; ainda não há missões, itens, profissões nem masmorras. Suas contas são as mesmas; os personagens são separados.",
                                "Базовая экспериментальная версия: персонажи, Инкарнам и другие миры, заапы, несколько NPC, монстры, пошаговые бои с заклинаниями и опытом; заданий, предметов, ремесел и подземелий пока нет. Учетные записи те же, персонажи отдельные.") :
            T(i, "En pruebas: algunas cosas pueden fallar. Tus cuentas son las mismas; los personajes van aparte.",
                 "Being tried out: some things may fail. Your accounts are the same; the characters are separate.",
                 "En test : certaines choses peuvent échouer. Tes comptes sont les mêmes ; les personnages sont à part.",
                 "Em testes: algumas coisas podem falhar. Suas contas são as mesmas; os personagens são separados.",
                 "Пробная версия: что-то может не работать. Учетные записи те же, персонажи отдельные.");

        /// <summary>What the card says while the Flash client is not pointed at: Ankama no longer serves it.</summary>
        public static string FlashClientHow(Language i) => T(i,
            "Ankama ya no lo sirve. El botón abre en tu navegador la copia de archivo de la comunidad (MediaFire, 2017; no es de Ankama): descarga Release_2.7.6.rar y vuelve a pulsarlo. Cada fichero se comprueba antes de instalarlo. Si ya tienes el cliente o el .rar, elígelo con «Ya lo tengo».",
            "Ankama no longer serves it. The button opens the community's archived copy in your browser (MediaFire, 2017; not Ankama's): download Release_2.7.6.rar and press it again. Every file is checked before it is installed. If you already have the client or the .rar, choose it with «I have it».",
            "Ankama ne le distribue plus. Le bouton ouvre dans ton navigateur la copie archivée par la communauté (MediaFire, 2017 ; pas celle d'Ankama) : télécharge Release_2.7.6.rar et appuie de nouveau. Chaque fichier est vérifié avant l'installation. Si tu as déjà le client ou le .rar, choisis-le avec « Je l'ai ».",
            "A Ankama não o distribui mais. O botão abre no navegador a cópia arquivada pela comunidade (MediaFire, 2017; não é da Ankama): baixe Release_2.7.6.rar e aperte de novo. Cada arquivo é verificado antes de ser instalado. Se você já tem o cliente ou o .rar, escolha com «Já tenho».",
            "Ankama его больше не раздает. Кнопка открывает в браузере архивную копию сообщества (MediaFire, 2017; не от Ankama): скачайте Release_2.7.6.rar и нажмите кнопку еще раз. Перед установкой проверяется каждый файл. Если у вас уже есть клиент или .rar, выберите его кнопкой «Уже есть».");

        /// <summary>The card once the archive is in the downloads folder.</summary>
        public static string FlashArchiveFound(Language i, string size) => T(i,
            $"Release_2.7.6.rar está en Descargas: pulsa el botón para comprobarlo e instalarlo ({size}).",
            $"Release_2.7.6.rar is in Downloads: press the button to check and install it ({size}).",
            $"Release_2.7.6.rar est dans Téléchargements : appuie sur le bouton pour le vérifier et l'installer ({size}).",
            $"Release_2.7.6.rar está em Downloads: aperte o botão para verificá-lo e instalá-lo ({size}).",
            $"Release_2.7.6.rar лежит в «Загрузках»: нажмите кнопку, чтобы проверить и установить его ({size}).");

        /// <summary>Said once the page is open in the browser.</summary>
        public static string FlashDownloadInBrowser(Language i) => T(i,
            "Descarga Release_2.7.6.rar en el navegador y vuelve a pulsar el botón.",
            "Download Release_2.7.6.rar in the browser and press the button again.",
            "Télécharge Release_2.7.6.rar dans le navigateur et appuie de nouveau sur le bouton.",
            "Baixe Release_2.7.6.rar no navegador e aperte o botão de novo.",
            "Скачайте Release_2.7.6.rar в браузере и нажмите кнопку еще раз.");

        /// <summary>The card's title while the AIR it runs on is missing.</summary>
        public static string FlashRuntimeMissing(Language i) => T(i, "Falta el motor del cliente Flash", "The Flash client's engine is missing",
            "Il manque le moteur du client Flash", "Falta o motor do cliente Flash", "Не хватает движка клиента Flash");

        public static string FlashRuntimeHow(Language i) => T(i,
            "El lanzador descarga AIR (8 MB) para que no tengas que instalar nada.",
            "The launcher downloads AIR (8 MB) so that you do not have to install anything.",
            "Le lanceur télécharge AIR (8 Mo) pour que tu n'aies rien à installer.",
            "O launcher baixa o AIR (8 MB) para que você não precise instalar nada.",
            "Лаунчер скачает AIR (8 МБ), чтобы вам не пришлось ничего устанавливать.");

        public static string FlashRunsOnlyOnWindows(Language i) => T(i,
            "Por ahora el cliente 2.07 solo se juega en Windows.", "For now the 2.07 client plays only on Windows.",
            "Pour l'instant le client 2.07 ne se joue que sous Windows.", "Por enquanto o cliente 2.07 só roda no Windows.", "Пока клиент 2.07 работает только в Windows.");

        public static string StepFlashRuntime(Language i) => T(i, "Motor del cliente Flash (AIR)", "Flash client engine (AIR)",
            "Moteur du client Flash (AIR)", "Motor do cliente Flash (AIR)", "Движок клиента Flash (AIR)");

        public static string Ready(Language i) => T(i, "Lista", "Ready", "Prête", "Pronta", "Готова");
        public static string ToDownload(Language i) => T(i, "Por descargar", "To download", "À télécharger", "Para baixar", "Нужно скачать");
        public static string ToPrepare(Language i) => T(i, "Por preparar", "To set up", "À préparer", "Para preparar", "Нужно подготовить");
        public static string ToUpdate(Language i) => T(i, "Por actualizar", "To update", "À mettre à jour", "Para atualizar", "Нужно обновить");

        // ─── What it lacks ─────────────────────────────────────────────────────

        public static string NoClient(Language i, string version)
            => T(i, $"No encuentro el cliente {version}", $"The {version} client was not found",
                    $"Client {version} introuvable", $"Cliente {version} não encontrado", $"Клиент {version} не найден");

        public static string HalfClient(Language i, string version)
            => T(i, $"La descarga del cliente {version} no terminó", $"The {version} client's download did not finish",
                    $"Le téléchargement du client {version} n'est pas terminé", $"O download do cliente {version} não terminou", $"Загрузка клиента {version} не завершена");

        public static string AnotherClient(Language i, string found, string wanted)
            => T(i, $"El cliente indicado es el {found}, no el {wanted}", $"The client chosen is {found}, not {wanted}",
                    $"Le client indiqué est le {found}, pas le {wanted}", $"O cliente indicado é o {found}, não o {wanted}", $"Указан клиент {found}, а не {wanted}");

        public static string NoServer(Language i, string version)
            => T(i, $"Falta preparar la {version}", $"{version} is not set up yet",
                    $"La {version} n'est pas encore prête", $"Falta preparar a {version}", $"Версия {version} еще не подготовлена");

        public static string OldServer(Language i, string version)
            => T(i, $"Hay que actualizar la {version}", $"{version} needs an update",
                    $"La {version} doit être mise à jour", $"É preciso atualizar a {version}", $"Версию {version} нужно обновить");

        /// <param name="size">The client's size, «12,4 GB», or empty while it is not known.</param>
        public static string ClientHow(Language i, string size, string folder)
        {
            string how = size.Length > 0 ? $" ({size})" : "";
            string where = folder.Length == 0 ? "" : T(i, $", en {folder}", $", into {folder}", $", dans {folder}", $", em {folder}", $", в {folder}");
            return T(i, $"Se descarga de los servidores de Ankama{how}{where}. Si ya lo tienes, dime dónde está.",
                        $"It is downloaded from Ankama's servers{how}{where}. If you already have it, show me where it is.",
                        $"Il se télécharge depuis les serveurs d'Ankama{how}{where}. Si tu l'as déjà, indique-moi où il est.",
                        $"Ele é baixado dos servidores da Ankama{how}{where}. Se você já o tem, me diga onde está.",
                        $"Скачивается с серверов Ankama{how}{where}. Если он у вас уже есть, укажите, где он.");
        }

        public static string ServerHow(Language i)
            => T(i, "Se instala su servidor junto al de siempre, sin tocar tus partidas. Tarda alrededor de un minuto.",
                    "Its server is installed beside the usual one, and your saves are left alone. It takes about a minute.",
                    "Son serveur s'installe à côté de l'habituel, sans toucher à tes parties. Cela prend environ une minute.",
                    "O servidor dela é instalado ao lado do de sempre, sem mexer nas suas partidas. Leva cerca de um minuto.",
                    "Ее сервер установится рядом с обычным и не затронет ваши игры. Это займет около минуты.");

        public static string Download(Language i, string version)
            => T(i, $"DESCARGAR LA {version}", $"DOWNLOAD {version}", $"TÉLÉCHARGER LA {version}", $"BAIXAR A {version}", $"СКАЧАТЬ {version}");
        public static string Prepare(Language i, string version)
            => T(i, $"PREPARAR LA {version}", $"SET UP {version}", $"PRÉPARER LA {version}", $"PREPARAR A {version}", $"ПОДГОТОВИТЬ {version}");
        public static string Update(Language i, string version)
            => T(i, $"ACTUALIZAR LA {version}", $"UPDATE {version}", $"METTRE À JOUR LA {version}", $"ATUALIZAR A {version}", $"ОБНОВИТЬ {version}");

        public static string IHaveIt(Language i)
            => T(i, "Ya lo tengo: indicar dónde está", "I already have it: show where", "Je l'ai déjà : indiquer où", "Já tenho: indicar onde está", "Уже есть: указать, где он");

        public static string AnkamasOwn(Language i)
            => T(i, "Ese es el cliente del launcher de Ankama. Si lo usara, dejaría de entrar en los servidores oficiales. Descarga uno aparte, o copia esa carpeta en otro sitio e indícame la copia.",
                    "That is the Ankama launcher's own client. Using it here would take it out of the official servers. Download a separate one, or copy that folder elsewhere and show me the copy.",
                    "C'est le client du launcher d'Ankama. L'utiliser ici le ferait sortir des serveurs officiels. Télécharges-en un à part, ou copie ce dossier ailleurs et indique-moi la copie.",
                    "Esse é o cliente do launcher da Ankama. Se eu o usasse, ele deixaria de entrar nos servidores oficiais. Baixe um separado, ou copie essa pasta para outro lugar e me indique a cópia.",
                    "Это клиент из лаунчера Ankama. Если использовать его здесь, он перестанет заходить на официальные серверы. Скачайте отдельный или скопируйте эту папку в другое место и укажите копию.");

        // ─── Getting it and changing to it ─────────────────────────────────────

        public static string Preparing(Language i, string version)
            => T(i, $"Preparando la {version}", $"Setting up {version}", $"Préparation de la {version}", $"Preparando a {version}", $"Подготовка {version}");
        public static string StepFiles(Language i, string version)
            => T(i, $"Servidor y datos de la {version}", $"Server and data of {version}", $"Serveur et données de la {version}", $"Servidor e dados da {version}", $"Сервер и данные {version}");
        public static string Prepared(Language i, string version)
            => T(i, $"La {version} está lista", $"{version} is ready", $"La {version} est prête", $"A {version} está pronta", $"Версия {version} готова");

        public static string NoMod(Language i)
            => T(i, "No hace falta en esta versión", "Not needed in this version", "Pas nécessaire dans cette version", "Não é necessário nesta versão", "В этой версии не требуется");
        public static string ModFailed(Language i)
            => T(i, "No se pudo instalar: se juega igual, sin el chat de amigos ni los mods", "It could not be installed: you can still play, without the friends' chat or the mods",
                    "Installation impossible : tu peux jouer quand même, sans le chat des amis ni les mods", "Não foi possível instalar: dá para jogar mesmo assim, sem o chat de amigos nem os mods", "Не удалось установить: играть можно, но без чата друзей и модов");

        public static string NotInRelease(Language i, string tag, string version)
            => T(i, $"La versión {tag} del emulador no trae la {version} para este sistema.",
                    $"Release {tag} of the emulator has no {version} for this system.",
                    $"La version {tag} de l'émulateur n'apporte pas la {version} pour ce système.",
                    $"A versão {tag} do emulador não traz a {version} para este sistema.",
                    $"В выпуске {tag} эмулятора нет {version} для этой системы.");

        public static string Opening(Language i, string version)
            => T(i, $"Abriendo el servidor de la {version}…", $"Opening the {version} server…",
                    $"Ouverture du serveur de la {version}…", $"Abrindo o servidor da {version}…", $"Запуск сервера {version}…");
        public static string ServerDidNotOpen(Language i, string version)
            => T(i, $"El servidor de la {version} no ha respondido. Si hay otro servidor abierto, ciérralo y vuelve a intentarlo.",
                    $"The {version} server did not answer. If another server is open, close it and try again.",
                    $"Le serveur de la {version} n'a pas répondu. Si un autre serveur est ouvert, ferme-le et réessaie.",
                    $"O servidor da {version} não respondeu. Se houver outro servidor aberto, feche-o e tente de novo.",
                    $"Сервер {version} не ответил. Если открыт другой сервер, закройте его и попробуйте еще раз.");

        public static string ChangeTitle(Language i) => T(i, "Cambiar de versión", "Change version", "Changer de version", "Mudar de versão", "Смена версии");
        public static string ChangeQuestion(Language i, string version, int playing)
            => T(i, $"Para jugar a la {version} se cierra el servidor abierto, y hay {playing} personaje(s) dentro. ¿Seguir?",
                    $"Playing {version} closes the server now open, with {playing} character(s) inside. Go on?",
                    $"Jouer à la {version} ferme le serveur ouvert, avec {playing} personnage(s) dedans. Continuer ?",
                    $"Para jogar a {version} o servidor aberto é fechado, e há {playing} personagem(ns) nele. Continuar?",
                    $"Чтобы играть в {version}, открытый сервер будет закрыт. Персонажей на нем: {playing}. Продолжить?");
        public static string Change(Language i) => T(i, "Cambiar", "Change", "Changer", "Mudar", "Сменить");
    }
}
