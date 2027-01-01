using System;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// The installer's and the updater's texts, in the launcher's languages. Apart from
    /// <see cref="Textos"/> for the same reason that one is apart from <see cref="LauncherTexts"/>:
    /// only these screens use them.
    /// </summary>
    internal static class SetupTexts
    {
        private static string T(Language i, string es, string en, string fr, string pt, string ru) => i switch
        {
            Language.En => en,
            Language.Fr => fr,
            Language.Pt => pt,
            Language.Ru => ru,
            _ => es,
        };

        // ─── The steps ─────────────────────────────────────────────────────────

        public static string PublicPorts(Language i) => T(i,
            "Puertos públicos (vacío = predeterminado). No cambia los puertos internos.",
            "Public ports (empty = default). Internal ports stay unchanged.",
            "Ports publics (vide = valeur par défaut). Les ports internes restent inchangés.",
            "Portas públicas (vazio = padrão). As portas internas não mudam.",
            "Внешние порты (пусто = по умолчанию). Внутренние порты не меняются.");
        public static string GamePort(Language i) => T(i, "Juego / conexión", "Game / connection", "Jeu / connexion", "Jogo / conexão", "Игра / подключение");
        public static string ChatPort(Language i) => T(i, "Chat", "Chat", "Discussion", "Chat", "Чат");
        public static string InvalidPorts(Language i, string reason) => T(i,
            $"Puertos no válidos: {reason}", $"Invalid ports: {reason}",
            $"Ports invalides : {reason}", $"Portas inválidas: {reason}", $"Недопустимые порты: {reason}");

        public static string LocalServer(Language i) => T(i, "Servidor local", "Local server", "Serveur local", "Servidor local", "Локальный сервер");
        public static string ServerName(Language i) => T(i, "Nombre del servidor", "Server name", "Nom du serveur", "Nome do servidor", "Название сервера");
        public static string ServerNameRequired(Language i) => T(i, "Escribe un nombre para el servidor.", "Enter a server name.", "Saisis un nom de serveur.", "Digite um nome para o servidor.", "Введите название сервера.");
        public static string AddServer(Language i) => T(i, "Añadir", "Add", "Ajouter", "Adicionar", "Добавить");
        public static string DeleteServer(Language i) => T(i, "Eliminar", "Delete", "Supprimer", "Excluir", "Удалить");
        public static string UseServer(Language i) => T(i, "Conectar a este servidor", "Connect to this server", "Se connecter à ce serveur", "Conectar a este servidor", "Подключиться к этому серверу");
        public static string ActiveServer(Language i, string name) => T(i, $"Servidor activo: {name}", $"Active server: {name}", $"Serveur actif : {name}", $"Servidor ativo: {name}", $"Активный сервер: {name}");
        public static string KeepOneServer(Language i) => T(i, "Conserva al menos un servidor.", "Keep at least one server.", "Conserve au moins un serveur.", "Mantenha pelo menos um servidor.", "Оставьте хотя бы один сервер.");
        public static string ServerProfileSaved(Language i) => T(i, "Servidor guardado.", "Server saved.", "Serveur enregistré.", "Servidor salvo.", "Сервер сохранен.");
        public static string SaveServerFirst(Language i) => T(i, "Guarda los cambios antes de conectar.", "Save your edits before connecting.", "Enregistre les modifications avant de te connecter.", "Salve as alterações antes de conectar.", "Сохраните изменения перед подключением.");
        public static string ServerProfileHint(Language i) => T(i, "Guarda los cambios antes de elegir otro servidor. La conexión cambia sin reiniciar.", "Save edits before choosing another server. Switching does not restart the launcher.", "Enregistre avant de choisir un autre serveur. Le changement se fait sans redémarrage.", "Salve antes de escolher outro servidor. A troca não reinicia o launcher.", "Сохраните изменения, прежде чем выбрать другой сервер. Лаунчер не перезапускается.");
        public static string ServerSwitchBlocked(Language i) => T(i, "Cierra los clientes de juego abiertos por este launcher antes de cambiar de servidor.", "Close the game clients started by this launcher before changing servers.", "Ferme les clients de jeu lancés par ce launcher avant de changer de serveur.", "Feche os clientes de jogo abertos por este launcher antes de trocar de servidor.", "Прежде чем сменить сервер, закройте клиенты игры, открытые этим лаунчером.");
        public static string SwitchServerQuestion(Language i, string name) => T(i, $"¿Conectar a {name}? Cada servidor conserva sus propias cuentas.", $"Connect to {name}? Each server keeps its own accounts.", $"Se connecter à {name} ? Chaque serveur conserve ses propres comptes.", $"Conectar a {name}? Cada servidor mantém suas próprias contas.", $"Подключиться к {name}? У каждого сервера свои учетные записи.");
        public static string DeleteServerQuestion(Language i, string name) => T(i, $"¿Eliminar {name} y sus sesiones guardadas del launcher? No se borran cuentas ni personajes del servidor.", $"Delete {name} and its saved launcher sessions? Server accounts and characters are not deleted.", $"Supprimer {name} et ses sessions enregistrées dans le launcher ? Les comptes et personnages du serveur ne sont pas supprimés.", $"Excluir {name} e suas sessões salvas no launcher? Contas e personagens do servidor não são excluídos.", $"Удалить {name} и его сеансы, сохраненные в лаунчере? Учетные записи и персонажи на сервере останутся.");
        public static string AccountsSaveFailed(Language i, string reason) => T(i, $"No se han podido guardar las sesiones: {reason}", $"Could not save sessions: {reason}", $"Impossible d'enregistrer les sessions : {reason}", $"Não foi possível salvar as sessões: {reason}", $"Не удалось сохранить сеансы: {reason}");
        public static string AccountsLoadFailed(Language i, string reason) => T(i, $"No se han podido cargar las sesiones: {reason}", $"Could not load sessions: {reason}", $"Impossible de charger les sessions : {reason}", $"Não foi possível carregar as sessões: {reason}", $"Не удалось загрузить сеансы: {reason}");
        public static string ResetServerSessions(Language i) => T(i, "Cambiar la dirección, el modo o los puertos borra las sesiones guardadas de este servidor. Tendrás que identificarte de nuevo. ¿Continuar?", "Changing the address, mode or ports clears this server's saved sessions. You will need to sign in again. Continue?", "Modifier l'adresse, le mode ou les ports efface les sessions enregistrées de ce serveur. Tu devras te reconnecter. Continuer ?", "Alterar o endereço, o modo ou as portas apaga as sessões salvas deste servidor. Será necessário entrar novamente. Continuar?", "Если изменить адрес, режим или порты, сохраненные сеансы этого сервера будут удалены и вам придется войти заново. Продолжить?");

        public static string StepRelease(Language i) => T(i, "Buscar la última versión", "Find the latest version", "Chercher la dernière version", "Buscar a versão mais recente", "Поиск последней версии");
        public static string StepDotNet(Language i) => T(i, "Descargar .NET 10", "Download .NET 10", "Télécharger .NET 10", "Baixar o .NET 10", "Загрузка .NET 10");
        public static string StepSystem(Language i) => T(i, "Preparar la carpeta y los accesos directos", "Prepare the folder and shortcuts", "Préparer le dossier et les raccourcis", "Preparar a pasta e os atalhos", "Подготовка папки и ярлыков");
        public static string StepEmulator(Language i) => T(i, "Descargar el emulador", "Download the emulator", "Télécharger l'émulateur", "Baixar o emulador", "Загрузка эмулятора");
        public static string StepFiles(Language i) => T(i, "Instalar los archivos del emulador", "Install the emulator's files", "Installer les fichiers de l'émulateur", "Instalar os arquivos do emulador", "Установка файлов эмулятора");
        public static string StepClient(Language i) => T(i, "Comprobar el cliente de Dofus", "Check the Dofus client", "Vérifier le client Dofus", "Verificar o cliente do Dofus", "Проверка клиента Dofus");
        public static string StepClientDownload(Language i) => T(i, "Descargar el cliente de Dofus", "Download the Dofus client", "Télécharger le client Dofus", "Baixar o cliente do Dofus", "Загрузка клиента Dofus");
        public static string StepMelonLoader(Language i) => T(i, "Instalar MelonLoader", "Install MelonLoader", "Installer MelonLoader", "Instalar o MelonLoader", "Установка MelonLoader");
        public static string StepMods(Language i) => T(i, "Instalar los mods de Jondo", "Install Jondo's mods", "Installer les mods de Jondo", "Instalar os mods do Jondo", "Установка модов Jondo");
        public static string StepGeneration(Language i) => T(i, "Primera descompilación del cliente", "First decompilation of the client", "Première décompilation du client", "Primeira descompilação do cliente", "Первая декомпиляция клиента");
        public static string StepDatabase(Language i) => T(i, "Preparar la base de datos del mundo", "Prepare the world database", "Préparer la base de données du monde", "Preparar o banco de dados do mundo", "Подготовка базы данных мира");
        public static string StepFinish(Language i) => T(i, "Terminar", "Finish", "Terminer", "Concluir", "Завершение");
        public static string StepServer(Language i) => T(i, "Arrancar el servidor", "Start the server", "Démarrer le serveur", "Iniciar o servidor", "Запуск сервера");
        public static string ServerStarting(Language i)
            => T(i, "Cargando el mundo…", "Loading the world…", "Chargement du monde…", "Carregando o mundo…", "Загрузка мира…");
        public static string ServerOnline(Language i) => T(i, "En línea", "Online", "En ligne", "Online", "В сети");
        public static string ServerAlreadyRunning(Language i)
            => T(i, "ya estaba en marcha", "already running", "déjà en marche", "já estava rodando", "уже запущен");
        public static string ServerNoAnswer(Language i)
            => T(i, "El servidor no ha respondido en minuto y medio. Vuelve a intentarlo; el resto de la instalación ya está hecho.",
                    "The server did not answer within a minute and a half. Try again; the rest of the installation is done.",
                    "Le serveur n'a pas répondu en une minute et demie. Réessaie ; le reste de l'installation est fait.",
                    "O servidor não respondeu em um minuto e meio. Tente de novo; o resto da instalação já está feito.",
                    "Сервер не ответил за полторы минуты. Попробуйте еще раз: все остальное уже установлено.");
        public static string DoneOpening(Language i)
            => T(i, "Todo listo. Abriendo el launcher para que entres o crees tu cuenta…",
                    "All set. Opening the launcher so you can sign in or create your account…",
                    "Tout est prêt. Ouverture du lanceur pour te connecter ou créer ton compte…",
                    "Tudo pronto. Abrindo o launcher para você entrar ou criar a sua conta…",
                    "Все готово. Открываем лаунчер, чтобы вы вошли или создали учетную запись…");

        public static string StepCompare(Language i) => T(i, "Comparar con lo instalado", "Compare with what is installed", "Comparer avec l'installation", "Comparar com o que está instalado", "Сравнение с установленным");
        public static string StepStopServer(Language i) => T(i, "Detener el servidor", "Stop the server", "Arrêter le serveur", "Parar o servidor", "Остановка сервера");
        public static string StepDownloadUpdate(Language i) => T(i, "Descargar la actualización", "Download the update", "Télécharger la mise à jour", "Baixar a atualização", "Загрузка обновления");
        public static string StepApplyUpdate(Language i) => T(i, "Aplicar la actualización", "Apply the update", "Appliquer la mise à jour", "Aplicar a atualização", "Применение обновления");
        public static string StepVerify(Language i) => T(i, "Comprobar los archivos instalados", "Check the installed files", "Vérifier les fichiers installés", "Verificar os arquivos instalados", "Проверка установленных файлов");

        /// <summary>MelonLoader's first run, stage by stage, as its log goes.</summary>
        public static string GenerationStage(Language i, string stage) => stage switch
        {
            "starting" => T(i, "Arrancando el cliente con MelonLoader…", "Starting the client with MelonLoader…", "Démarrage du client avec MelonLoader…", "Iniciando o cliente com o MelonLoader…", "Запуск клиента с MelonLoader…"),
            "remoteapi" => T(i, "Consultando la versión de Unity del juego…", "Looking up the game's Unity version…", "Recherche de la version Unity du jeu…", "Consultando a versão do Unity do jogo…", "Определение версии Unity игры…"),
            "cpp2il-download" => T(i, "Descargando Cpp2IL…", "Downloading Cpp2IL…", "Téléchargement de Cpp2IL…", "Baixando o Cpp2IL…", "Загрузка Cpp2IL…"),
            "cpp2il-extract" => T(i, "Descomprimiendo Cpp2IL…", "Unpacking Cpp2IL…", "Décompression de Cpp2IL…", "Descompactando o Cpp2IL…", "Распаковка Cpp2IL…"),
            "plugin-download" => T(i, "Descargando el plugin de Cpp2IL…", "Downloading the Cpp2IL plugin…", "Téléchargement du plugin Cpp2IL…", "Baixando o plugin do Cpp2IL…", "Загрузка плагина Cpp2IL…"),
            "unity-download" => T(i, "Descargando las bibliotecas de Unity…", "Downloading Unity's libraries…", "Téléchargement des bibliothèques Unity…", "Baixando as bibliotecas do Unity…", "Загрузка библиотек Unity…"),
            "unity-extract" => T(i, "Descomprimiendo las bibliotecas de Unity…", "Unpacking Unity's libraries…", "Décompression des bibliothèques Unity…", "Descompactando as bibliotecas do Unity…", "Распаковка библиотек Unity…"),
            "checking" => T(i, "Comprobando GameAssembly.dll…", "Checking GameAssembly.dll…", "Vérification de GameAssembly.dll…", "Verificando o GameAssembly.dll…", "Проверка GameAssembly.dll…"),
            "cpp2il" => T(i, "Descompilando el juego con Cpp2IL (lo más largo)…", "Decompiling the game with Cpp2IL (the longest part)…", "Décompilation du jeu avec Cpp2IL (le plus long)…", "Descompilando o jogo com o Cpp2IL (a parte mais demorada)…", "Декомпиляция игры с помощью Cpp2IL (самый долгий этап)…"),
            "reading" => T(i, "Leyendo lo descompilado…", "Reading the decompiled code…", "Lecture du code décompilé…", "Lendo o código descompilado…", "Чтение декомпилированного кода…"),
            "interop" => T(i, "Generando los ensamblados de interoperabilidad…", "Generating the interop assemblies…", "Génération des assemblages d'interopérabilité…", "Gerando os assemblies de interoperabilidade…", "Создание сборок взаимодействия…"),
            "interop-done" => T(i, "Ensamblados generados", "Assemblies generated", "Assemblages générés", "Assemblies gerados", "Сборки созданы"),
            "cleaning" => T(i, "Limpiando…", "Cleaning up…", "Nettoyage…", "Limpando…", "Очистка…"),
            "generated" => T(i, "Descompilación terminada", "Decompilation finished", "Décompilation terminée", "Descompilação concluída", "Декомпиляция завершена"),
            "mods" => T(i, "Cargando los mods…", "Loading the mods…", "Chargement des mods…", "Carregando os mods…", "Загрузка модов…"),
            "done" => T(i, "Listo", "Ready", "Prêt", "Pronto", "Готово"),
            _ => stage,
        };

        // ─── What a step can say ───────────────────────────────────────────────

        public static string AlreadyThere(Language i) => T(i, "ya estaba", "already there", "déjà là", "já estava lá", "уже на месте");
        public static string Files(Language i) => T(i, "archivos", "files", "fichiers", "arquivos", "файлы");
        public static string NoManifest(Language i, string tag, string platform)
            => T(i, $"La versión {tag} no trae archivos para {platform}.",
                    $"Release {tag} has no files for {platform}.",
                    $"La version {tag} n'a pas de fichiers pour {platform}.",
                    $"A versão {tag} não traz arquivos para {platform}.",
                    $"В версии {tag} нет файлов для {platform}.");
        public static string ElevationRefused(Language i)
            => T(i, "Windows no dio permiso para crear la carpeta. Vuelve a intentarlo y acepta el aviso, o elige otra carpeta.",
                    "Windows did not allow creating the folder. Try again and accept the prompt, or choose another folder.",
                    "Windows n'a pas autorisé la création du dossier. Réessaie et accepte l'invite, ou choisis un autre dossier.",
                    "O Windows não deu permissão para criar a pasta. Tente de novo e aceite o aviso, ou escolha outra pasta.",
                    "Windows не разрешила создать папку. Попробуйте еще раз и подтвердите запрос или выберите другую папку.");
        public static string NoClientLink(Language i)
            => T(i, "El README del repositorio no tiene enlace al cliente. Indica dónde está tu Dofus.exe.",
                    "The repository's README has no client link. Point to your Dofus.exe instead.",
                    "Le README du dépôt n'a pas de lien vers le client. Indique où est ton Dofus.exe.",
                    "O README do repositório não tem link para o cliente. Indique onde está o seu Dofus.exe.",
                    "В README репозитория нет ссылки на клиент. Укажите, где находится ваш Dofus.exe.");
        public static string QuotaWait(Language i, DateTime until)
            => T(i, $"MEGA limita la descarga gratuita; se reanuda sola a las {until:HH:mm}.",
                    $"MEGA limits free downloads; it resumes by itself at {until:HH:mm}.",
                    $"MEGA limite les téléchargements gratuits ; reprise automatique à {until:HH:mm}.",
                    $"O MEGA limita o download gratuito; ele continua sozinho às {until:HH:mm}.",
                    $"MEGA ограничивает бесплатную загрузку; она возобновится сама в {until:HH:mm}.");
        public static string WrongClientVersion(Language i, string version)
            => T(i, $"Ese cliente es la versión {version}; el emulador necesita la 3.6.10.11 o la 3.6.10.10.",
                    $"That client is version {version}; the emulator needs 3.6.10.11 or 3.6.10.10.",
                    $"Ce client est la version {version} ; l'émulateur a besoin de la 3.6.10.11 ou de la 3.6.10.10.",
                    $"Esse cliente é a versão {version}; o emulador precisa da 3.6.10.11 ou da 3.6.10.10.",
                    $"Версия этого клиента — {version}; эмулятору нужна 3.6.10.11 или 3.6.10.10.");
        public static string ClientNotWritable(Language i)
            => T(i, "No se puede escribir en la carpeta del cliente. Muévelo a una carpeta tuya o deja que el instalador lo descargue.",
                    "The client's folder is not writable. Move it to a folder of yours or let the installer download it.",
                    "Le dossier du client n'est pas modifiable. Déplace-le dans un de tes dossiers ou laisse l'installateur le télécharger.",
                    "Não é possível gravar na pasta do cliente. Mova-o para uma pasta sua ou deixe o instalador baixá-lo.",
                    "В папку клиента нельзя записывать. Переместите его в свою папку или позвольте установщику скачать его.");
        public static string ClientNotFound(Language i)
            => T(i, "No se encuentra Dofus.exe en esa ruta.", "Dofus.exe is not at that path.", "Dofus.exe est introuvable à cet emplacement.",
                    "O Dofus.exe não está nesse caminho.",
                    "По этому пути нет Dofus.exe.");
        public static string SpaceNeeded(Language i, string needed)
            => T(i, $"Hacen falta unos {needed} libres en ese disco.",
                    $"It needs about {needed} free on that drive.",
                    $"Il faut environ {needed} libres sur ce disque.",
                    $"São necessários cerca de {needed} livres nesse disco.",
                    $"На этом диске нужно около {needed} свободного места.");
        public static string Drive(Language i, string root, string total)
            => T(i, $"Disco {root} · {total}", $"Drive {root} · {total}", $"Disque {root} · {total}", $"Disco {root} · {total}", $"Диск {root} · {total}");
        public static string DriveFree(Language i, string free) => T(i, $"{free} libres", $"{free} free", $"{free} libres", $"{free} livres", $"свободно {free}");
        public static string NotEnoughSpace(Language i, string needed, string free)
            => T(i, $"Hacen falta {needed} libres en ese disco; hay {free}.",
                    $"{needed} free are needed on that drive; there are {free}.",
                    $"Il faut {needed} libres sur ce disque ; il y en a {free}.",
                    $"São necessários {needed} livres nesse disco; há {free}.",
                    $"На этом диске нужно {needed} свободного места, а есть {free}.");

        // ─── A download that stops ─────────────────────────────────────────────

        /// <summary>Why a client's download stopped, and what the player can do about it.</summary>
        public static string DownloadStopped(Language i, Exception ex, string host)
        {
            int code = (int)(Setup.DownloadFailure.StatusOf(ex) ?? 0);
            return Setup.DownloadFailure.Of(ex) switch
            {
                Setup.DownloadFault.Dns => T(i,
                    $"No se encuentra la dirección de {host}: falla el DNS o no hay internet. Prueba con otro DNS (1.1.1.1 o 8.8.8.8).",
                    $"The address of {host} cannot be found: the DNS fails or there is no internet. Try another DNS (1.1.1.1 or 8.8.8.8).",
                    $"L'adresse de {host} est introuvable : le DNS ne répond pas ou il n'y a pas d'internet. Essaie un autre DNS (1.1.1.1 ou 8.8.8.8).",
                    $"Não foi possível encontrar o endereço de {host}: o DNS falha ou não há internet. Tente outro DNS (1.1.1.1 ou 8.8.8.8).",
                    $"Не удается найти адрес {host}: не работает DNS или нет интернета. Попробуйте другой DNS (1.1.1.1 или 8.8.8.8)."),
                Setup.DownloadFault.Proxy => T(i,
                    "El proxy de esta red no deja pasar la descarga. Quítalo o prueba en otra red.",
                    "This network's proxy does not let the download through. Turn it off or try another network.",
                    "Le proxy de ce réseau ne laisse pas passer le téléchargement. Désactive-le ou essaie un autre réseau.",
                    "O proxy desta rede não deixa o download passar. Desative-o ou tente outra rede.",
                    "Прокси этой сети не пропускает загрузку. Отключите его или попробуйте другую сеть."),
                Setup.DownloadFault.Secure => T(i,
                    $"No se ha podido abrir una conexión segura con {host}. Mira la fecha del equipo y si el antivirus analiza las conexiones HTTPS.",
                    $"A secure connection to {host} could not be opened. Check the computer's date and whether the antivirus inspects HTTPS connections.",
                    $"Impossible d'ouvrir une connexion sécurisée avec {host}. Vérifie la date de l'ordinateur et si l'antivirus analyse les connexions HTTPS.",
                    $"Não foi possível abrir uma conexão segura com {host}. Confira a data do computador e se o antivírus inspeciona conexões HTTPS.",
                    $"Не удалось установить безопасное соединение с {host}. Проверьте дату на компьютере и не проверяет ли антивирус соединения HTTPS."),
                Setup.DownloadFault.DiskFull => T(i,
                    "El disco se ha llenado. Libera sitio y reintenta.",
                    "The disk is full. Free some space and retry.",
                    "Le disque est plein. Libère de l'espace et réessaie.",
                    "O disco ficou cheio. Libere espaço e tente de novo.",
                    "Диск заполнен. Освободите место и повторите попытку."),
                Setup.DownloadFault.Disk => T(i,
                    "No se puede escribir en la carpeta del cliente: está protegida, la bloquea el antivirus o la usa otro programa.",
                    "The client's folder cannot be written to: it is protected, blocked by the antivirus or in use by another program.",
                    "Impossible d'écrire dans le dossier du client : il est protégé, bloqué par l'antivirus ou utilisé par un autre programme.",
                    "Não é possível gravar na pasta do cliente: ela está protegida, bloqueada pelo antivírus ou em uso por outro programa.",
                    "Не удается записать в папку клиента: она защищена, заблокирована антивирусом или занята другой программой."),
                Setup.DownloadFault.Refused => T(i,
                    $"{host} se niega a dar un archivo (HTTP {code}). Prueba en otra red o sin VPN.",
                    $"{host} refuses to give a file (HTTP {code}). Try another network or without a VPN.",
                    $"{host} refuse de donner un fichier (HTTP {code}). Essaie un autre réseau ou sans VPN.",
                    $"{host} se recusa a entregar um arquivo (HTTP {code}). Tente outra rede ou sem VPN.",
                    $"{host} отказывается отдать файл (HTTP {code}). Попробуйте другую сеть или отключите VPN."),
                Setup.DownloadFault.Busy => T(i,
                    $"{host} no puede atender ahora (HTTP {code}). Reintenta dentro de un rato.",
                    $"{host} cannot serve it right now (HTTP {code}). Retry in a while.",
                    $"{host} ne peut pas répondre pour le moment (HTTP {code}). Réessaie dans un moment.",
                    $"{host} não consegue atender agora (HTTP {code}). Tente de novo daqui a pouco.",
                    $"{host} сейчас не может ответить (HTTP {code}). Повторите попытку позже."),
                Setup.DownloadFault.Damaged => T(i,
                    $"Lo que llega de {host} no es lo que debería: puede que la red o el antivirus lo cambien.",
                    $"What arrives from {host} is not what it should be: the network or the antivirus may be changing it.",
                    $"Ce qui arrive de {host} n'est pas ce qui était attendu : le réseau ou l'antivirus le modifie peut-être.",
                    $"O que chega de {host} não é o que deveria: a rede ou o antivírus pode estar alterando.",
                    $"От {host} приходит не то, что нужно: возможно, данные меняет сеть или антивирус."),
                Setup.DownloadFault.NoAnswer => T(i,
                    $"{host} no contesta. Suele ser un cortafuegos, un antivirus, un proxy o una VPN: prueba sin ellos o en otra red.",
                    $"{host} does not answer. It is usually a firewall, an antivirus, a proxy or a VPN: try without them or on another network.",
                    $"{host} ne répond pas. C'est souvent un pare-feu, un antivirus, un proxy ou un VPN : essaie sans eux ou sur un autre réseau.",
                    $"{host} não responde. Costuma ser um firewall, um antivírus, um proxy ou uma VPN: tente sem eles ou em outra rede.",
                    $"{host} не отвечает. Обычно мешает брандмауэр, антивирус, прокси или VPN: попробуйте без них или в другой сети."),
                Setup.DownloadFault.Connection => T(i,
                    $"La conexión con {host} falla o se corta. Mira la red, el cortafuegos o la VPN.",
                    $"The connection to {host} fails or is cut. Check the network, the firewall or the VPN.",
                    $"La connexion avec {host} échoue ou est coupée. Vérifie le réseau, le pare-feu ou le VPN.",
                    $"A conexão com {host} falha ou cai. Confira a rede, o firewall ou a VPN.",
                    $"Соединение с {host} не устанавливается или обрывается. Проверьте сеть, брандмауэр или VPN."),
                _ => T(i, $"La descarga se ha parado: {ex.Message}", $"The download stopped: {ex.Message}",
                          $"Le téléchargement s'est arrêté : {ex.Message}", $"O download parou: {ex.Message}", $"Загрузка остановилась: {ex.Message}"),
            };
        }

        public static string DownloadLogIs(Language i, string path)
            => T(i, $"Si sigue igual, mándanos {path}.", $"If it goes on, send us {path}.",
                    $"Si ça continue, envoie-nous {path}.", $"Se continuar, envie-nos {path}.", $"Если это повторится, пришлите нам {path}.");

        public static string DownloadRetrying(Language i, Setup.DownloadRetry retry)
        {
            string why = Setup.DownloadFailure.Of(retry.Why) switch
            {
                Setup.DownloadFault.Dns => T(i, "el DNS no encuentra el servidor", "the DNS does not find the server", "le DNS ne trouve pas le serveur", "o DNS não encontra o servidor", "DNS не находит сервер"),
                Setup.DownloadFault.NoAnswer => T(i, "el servidor no contesta", "the server does not answer", "le serveur ne répond pas", "o servidor não responde", "сервер не отвечает"),
                Setup.DownloadFault.Busy => T(i, "el servidor está ocupado", "the server is busy", "le serveur est occupé", "o servidor está ocupado", "сервер занят"),
                Setup.DownloadFault.Damaged => T(i, "ha llegado dañado", "it arrived damaged", "reçu endommagé", "chegou danificado", "файл пришел поврежденным"),
                _ => T(i, "la conexión se ha cortado", "the connection was cut", "la connexion a été coupée", "a conexão caiu", "соединение прервано"),
            };
            return T(i, $"Reintentando ({retry.Attempt + 1} de {retry.Of}): {why}…", $"Retrying ({retry.Attempt + 1} of {retry.Of}): {why}…",
                        $"Nouvel essai ({retry.Attempt + 1} sur {retry.Of}) : {why}…", $"Tentando de novo ({retry.Attempt + 1} de {retry.Of}): {why}…", $"Повторная попытка ({retry.Attempt + 1} из {retry.Of}): {why}…");
        }

        // ─── The installer's page ──────────────────────────────────────────────

        public static string InstallTitle(Language i) => T(i, "Instalar Jondo Emulator", "Install Jondo Emulator", "Installer Jondo Emulator", "Instalar o Jondo Emulator", "Установка Jondo Emulator");
        public static string InstallIntro(Language i)
            => T(i, "Un clic y el instalador lo deja todo listo para jugar: el emulador, el cliente, MelonLoader y los mods.",
                    "One click and the installer gets everything ready to play: the emulator, the client, MelonLoader and the mods.",
                    "Un clic et l'installateur prépare tout pour jouer : l'émulateur, le client, MelonLoader et les mods.",
                    "Um clique e o instalador deixa tudo pronto para jogar: o emulador, o cliente, o MelonLoader e os mods.",
                    "Один щелчок — и установщик подготовит все для игры: эмулятор, клиент, MelonLoader и моды.");
        public static string Folder(Language i) => T(i, "Carpeta de instalación", "Installation folder", "Dossier d'installation", "Pasta de instalação", "Папка установки");
        public static string FolderNote(Language i)
            => T(i, "Windows pedirá permiso una sola vez para crearla.", "Windows will ask for permission once to create it.",
                    "Windows demandera l'autorisation une seule fois pour le créer.", "O Windows vai pedir permissão uma única vez para criá-la.", "Windows один раз попросит разрешения создать ее.");
        public static string ClientChoice(Language i) => T(i, "Cliente de Dofus 3.6", "Dofus 3.6 client", "Client Dofus 3.6", "Cliente do Dofus 3.6", "Клиент Dofus 3.6");
        public static string ClientDownload(Language i, string size)
            => T(i, $"Descargarlo ({size})", $"Download it ({size})", $"Le télécharger ({size})", $"Baixá-lo ({size})", $"Скачать ({size})");
        public static string ClientExisting(Language i) => T(i, "Ya lo tengo", "I already have it", "Je l'ai déjà", "Já tenho", "Уже есть");
        public static string ClientPick(Language i) => OperatingSystem.IsWindows()
            ? T(i, "Elegir Dofus.exe…", "Choose Dofus.exe…", "Choisir Dofus.exe…", "Escolher o Dofus.exe…", "Выбрать Dofus.exe…")
            : T(i, "Elegir Dofus.x64, zaap-start.sh o Dofus.exe…", "Choose Dofus.x64, zaap-start.sh or Dofus.exe…",
                   "Choisir Dofus.x64, zaap-start.sh ou Dofus.exe…", "Escolher o Dofus.x64, zaap-start.sh ou Dofus.exe…", "Выбрать Dofus.x64, zaap-start.sh или Dofus.exe…");
        public static string Connection(Language i) => T(i, "Servidor", "Server", "Serveur", "Servidor", "Сервер");
        public static string ConnectionLocal(Language i) => T(i, "En este equipo", "On this computer", "Sur cet ordinateur", "Neste computador", "На этом ПК");
        public static string ConnectionRemote(Language i)
            => T(i, "En otra máquina (VPS, LAN…)", "On another machine (VPS, LAN…)", "Sur une autre machine (VPS, LAN…)", "Em outra máquina (VPS, LAN…)", "На другом ПК (VPS, LAN…)");
        public static string ConnectionAddress(Language i) => T(i, "IP, nombre o URL HTTP(S)", "Server IP, name or HTTP(S) URL", "IP, nom ou URL HTTP(S)", "IP, nome ou URL HTTP(S)", "IP, имя или URL HTTP(S)");
        public static string ApiPortSync(Language i) => T(i, "Cambiar este puerto actualiza la URL HTTP(S). Vacío: puerto predeterminado del protocolo.", "Changing this port updates the HTTP(S) URL. Empty: protocol's default port.", "Modifier ce port met à jour l'URL HTTP(S). Vide : port par défaut du protocole.", "Alterar esta porta atualiza a URL HTTP(S). Vazio: porta padrão do protocolo.", "Если изменить этот порт, обновится и URL HTTP(S). Пусто: порт протокола по умолчанию.");
        public static string Repository(Language i) => T(i, "Repositorio de actualizaciones", "Update repository", "Dépôt des mises à jour", "Repositório de atualizações", "Репозиторий обновлений");
        public static string RepositoryNote(Language i)
            => T(i, "GitHub, Gitea o GitLab / Other (API compatible GitLab v4).",
                    "GitHub, Gitea, or GitLab / Other (GitLab v4-compatible API).",
                    "GitHub, Gitea ou GitLab / Other (API compatible GitLab v4).",
                    "GitHub, Gitea ou GitLab / Other (API compatível com GitLab v4).",
                    "GitHub, Gitea или GitLab / Other (API, совместимый с GitLab v4).");
        public static string RepositoryProvider(Language i)
            => T(i, "Proveedor", "Provider", "Fournisseur", "Provedor", "Сервис");
        /// <summary>The shape a repository is written in, shown in its empty field.</summary>
        public static string RepositoryShape(Language i) => T(i, "propietario/nombre", "owner/name", "propriétaire/nom", "dono/nome", "владелец/название");
        public static string Shortcuts(Language i)
            => T(i, "Accesos directos en el escritorio y el menú Inicio", "Desktop and Start menu shortcuts",
                    "Raccourcis sur le bureau et dans le menu Démarrer", "Atalhos na área de trabalho e no menu Iniciar", "Ярлыки на рабочем столе и в меню «Пуск»");
        public static string InstallButton(Language i) => T(i, "INSTALAR", "INSTALL", "INSTALLER", "INSTALAR", "УСТАНОВИТЬ");
        public static string Installing(Language i) => T(i, "Instalando", "Installing", "Installation", "Instalando", "Установка");
        public static string Updating(Language i) => T(i, "Actualizando", "Updating", "Mise à jour", "Atualizando", "Обновление");
        public static string Total(Language i) => T(i, "Total", "Overall", "Total", "Total", "Всего");
        /// <summary>A time with its units, which only Russian writes in its own letters.</summary>
        public static string Duration(Language i, TimeSpan? time)
        {
            string written = Setup.Format.Duration(time);
            return i == Language.Ru ? written.Replace(" min", " мин").Replace(" h", " ч").Replace(" s", " с") : written;
        }
        public static string Remaining(Language i, string time) => T(i, $"quedan {time}", $"{time} left", $"encore {time}", $"faltam {time}", $"осталось {time}");
        public static string Elapsed(Language i, string time) => T(i, $"duración: {time}", $"time taken: {time}", $"durée : {time}", $"duração: {time}", $"заняло {time}");
        public static string Retry(Language i) => T(i, "REINTENTAR", "RETRY", "RÉESSAYER", "TENTAR DE NOVO", "ПОВТОРИТЬ");
        public static string Cancel(Language i) => T(i, "Cancelar", "Cancel", "Annuler", "Cancelar", "Отмена");
        public static string Back(Language i) => T(i, "Volver", "Back", "Retour", "Voltar", "Назад");
        public static string Done(Language i) => T(i, "Todo listo", "All set", "Tout est prêt", "Tudo pronto", "Все готово");
        public static string DoneNote(Language i)
            => T(i, "El emulador está instalado. Ábrelo y crea tu cuenta para jugar.",
                    "The emulator is installed. Open it and create your account to play.",
                    "L'émulateur est installé. Ouvre-le et crée ton compte pour jouer.",
                    "O emulador está instalado. Abra-o e crie a sua conta para jogar.",
                    "Эмулятор установлен. Откройте его и создайте учетную запись, чтобы играть.");
        public static string OpenLauncher(Language i) => T(i, "ABRIR EL LAUNCHER", "OPEN THE LAUNCHER", "OUVRIR LE LANCEUR", "ABRIR O LAUNCHER", "ОТКРЫТЬ ЛАУНЧЕР");
        public static string Failed(Language i) => T(i, "La instalación se ha detenido", "The installation stopped", "L'installation s'est arrêtée", "A instalação parou", "Установка остановлена");
        public static string UpdateFailed(Language i) => T(i, "La actualización se ha detenido", "The update stopped", "La mise à jour s'est arrêtée", "A atualização parou", "Обновление остановлено");
        public static string FailedNote(Language i)
            => T(i, "Lo ya hecho se conserva: al reintentar se sigue donde se quedó.",
                    "What is done is kept: retrying carries on where it stopped.",
                    "Ce qui est fait est conservé : réessayer reprend là où ça s'est arrêté.",
                    "O que já foi feito é mantido: ao tentar de novo, continua de onde parou.",
                    "Сделанное сохраняется: при повторе работа продолжится с того же места.");
        public static string GenerationWarning(Language i)
            => T(i, "La primera vez, MelonLoader descompila el cliente en segundo plano durante unos minutos, sin abrir ninguna ventana.",
                    "The first time, MelonLoader decompiles the client in the background for a few minutes, without opening any window.",
                    "La première fois, MelonLoader décompile le client en arrière-plan pendant quelques minutes, sans ouvrir de fenêtre.",
                    "Na primeira vez, o MelonLoader descompila o cliente em segundo plano por alguns minutos, sem abrir nenhuma janela.",
                    "При первом запуске MelonLoader несколько минут декомпилирует клиент в фоне, не открывая окон.");

        // ─── Updates ───────────────────────────────────────────────────────────

        public static string UpdateButton(Language i, string version)
            => T(i, $"ACTUALIZAR A {version}", $"UPDATE TO {version}", $"METTRE À JOUR ({version})", $"ATUALIZAR PARA {version}", $"ОБНОВИТЬ ДО {version}");
        public static string PlayWithoutUpdating(Language i)
            => T(i, "Jugar sin actualizar", "Play without updating", "Jouer sans mettre à jour", "Jogar sem atualizar", "Играть без обновления");
        public static string UpdateAfterAll(Language i, string version)
            => T(i, $"Actualizar a {version}", $"Update to {version}", $"Mettre à jour ({version})", $"Atualizar para {version}", $"Обновить до {version}");
        public static string UpdateOffered(Language i, string installed, string latest)
            => T(i, $"Hay una versión nueva ({latest}; tienes la {installed}). Puedes actualizar ahora o jugar sin actualizar.",
                    $"A new version is out ({latest}; you have {installed}). You can update now or play without updating.",
                    $"Une nouvelle version est sortie ({latest} ; tu as la {installed}). Tu peux mettre à jour maintenant ou jouer sans mettre à jour.",
                    $"Há uma versão nova ({latest}; você tem a {installed}). Você pode atualizar agora ou jogar sem atualizar.",
                    $"Вышла новая версия ({latest}; у вас {installed}). Можно обновить сейчас или играть без обновления.");
        public static string UpdateSize(Language i, int files, string size, bool full)
            => full
                ? T(i, $"Actualización completa · {size}", $"Full update · {size}", $"Mise à jour complète · {size}", $"Atualização completa · {size}", $"Полное обновление · {size}")
                : T(i, $"{files} archivo(s) · {size}", $"{files} file(s) · {size}", $"{files} fichier(s) · {size}", $"{files} arquivo(s) · {size}", $"Файлов: {files} · {size}");
        public static string UpdateCheckFailed(Language i, string why)
            => T(i, $"No se pudo comprobar si hay actualizaciones: {why}", $"Could not check for updates: {why}",
                    $"Impossible de vérifier les mises à jour : {why}", $"Não foi possível verificar se há atualizações: {why}", $"Не удалось проверить наличие обновлений: {why}");
        public static string UpToDate(Language i, string version)
            => T(i, $"Al día ({version})", $"Up to date ({version})", $"À jour ({version})", $"Atualizado ({version})", $"Последняя версия ({version})");
        public static string Updated(Language i, string version)
            => T(i, $"Actualizado a {version}.", $"Updated to {version}.", $"Mis à jour vers {version}.", $"Atualizado para {version}.", $"Обновлено до {version}.");
        public static string ServerRunning(Language i)
            => T(i, "El servidor se detendrá para actualizar: los jugadores conectados saldrán del juego.",
                    "The server will stop to update: players in game will be disconnected.",
                    "Le serveur s'arrêtera pour la mise à jour : les joueurs en jeu seront déconnectés.",
                    "O servidor vai parar para atualizar: os jogadores conectados vão sair do jogo.",
                    "Для обновления сервер будет остановлен: игроки, которые сейчас в игре, будут отключены.");

        // ─── Settings ──────────────────────────────────────────────────────────

        public static string InstallationSection(Language i) => T(i, "Instalación", "Installation", "Installation", "Instalação", "Установка");
        public static string InstalledVersion(Language i, string version, string folder)
            => T(i, $"Versión {version} en {folder}", $"Version {version} in {folder}", $"Version {version} dans {folder}", $"Versão {version} em {folder}", $"Версия {version} в {folder}");
        public static string CheckUpdates(Language i) => T(i, "Buscar actualizaciones", "Check for updates", "Chercher des mises à jour", "Buscar atualizações", "Проверить обновления");
        public static string Repair(Language i) => T(i, "Reparar la instalación", "Repair the installation", "Réparer l'installation", "Reparar a instalação", "Восстановить установку");
        public static string Repairing(Language i) => T(i, "Reparando", "Repairing", "Réparation", "Reparando", "Восстановление");
        public static string Repaired(Language i) => T(i, "Instalación reparada", "Installation repaired", "Installation réparée", "Instalação reparada", "Установка восстановлена");
        public static string RepairedNote(Language i)
            => T(i, "Todo vuelve a estar en su sitio: los archivos, MelonLoader y los mods.",
                    "Everything is back in place: the files, MelonLoader and the mods.",
                    "Tout est de nouveau en place : les fichiers, MelonLoader et les mods.",
                    "Tudo voltou ao lugar: os arquivos, o MelonLoader e os mods.",
                    "Все снова на своих местах: файлы, MelonLoader и моды.");
        public static string BackToLauncher(Language i) => T(i, "VOLVER AL LAUNCHER", "BACK TO THE LAUNCHER", "RETOUR AU LANCEUR", "VOLTAR AO LAUNCHER", "ВЕРНУТЬСЯ В ЛАУНЧЕР");
        public static string Uninstall(Language i) => T(i, "Desinstalar", "Uninstall", "Désinstaller", "Desinstalar", "Удалить");
        public static string Save(Language i) => T(i, "Guardar", "Save", "Enregistrer", "Salvar", "Сохранить");
        public static string ConnectionSaved(Language i)
            => T(i, "Guardado. Conectado al servidor nuevo.",
                    "Saved. Connected to the new server.",
                    "Enregistré. Connexion au nouveau serveur effectuée.",
                    "Salvo. Conectado ao servidor novo.",
                    "Сохранено. Вы подключены к новому серверу.");
        public static string LocalServerStops(Language i, string host)
            => T(i, $"El servidor de este equipo se detendrá para conectarte a {host}: los jugadores conectados a él saldrán del juego.",
                    $"This computer's server will stop to connect you to {host}: players in game on it will be disconnected.",
                    $"Le serveur de cet ordinateur s'arrêtera pour te connecter à {host} : les joueurs en jeu dessus seront déconnectés.",
                    $"O servidor deste computador vai parar para conectar você a {host}: os jogadores conectados a ele vão sair do jogo.",
                    $"Сервер на этом компьютере будет остановлен, чтобы подключить вас к {host}: игроки, которые на нем играют, будут отключены.");
        public static string RelayFailed(Language i, string host, string why)
            => T(i, $"No se pudo preparar la conexión con {host} ({why}). Si hay un servidor abierto en este equipo, ciérralo o vuelve a «En este equipo» en Ajustes.",
                    $"The connection to {host} could not be set up ({why}). If a server is open on this computer, close it or go back to «On this computer» in Settings.",
                    $"La connexion à {host} n'a pas pu être préparée ({why}). Si un serveur est ouvert sur cet ordinateur, ferme-le ou reviens à « Sur cet ordinateur » dans les options.",
                    $"Não foi possível preparar a conexão com {host} ({why}). Se houver um servidor aberto neste computador, feche-o ou volte para «Neste computador» em Configurações.",
                    $"Не удалось подготовить подключение к {host} ({why}). Если на этом компьютере открыт сервер, закройте его или вернитесь к варианту «На этом ПК» в настройках.");
        public static string ConnectionUnchanged(Language i)
            => T(i, "La configuración del servidor no ha cambiado.",
                    "The server settings have not changed.",
                    "La configuration du serveur n'a pas changé.",
                    "A configuração do servidor não mudou.",
                    "Настройки сервера не изменились.");
        public static string ConnectionSaveFailed(Language i, string reason)
            => T(i, $"No se pudo guardar la configuración del servidor: {reason}",
                    $"Could not save the server settings: {reason}",
                    $"Impossible d'enregistrer la configuration du serveur : {reason}",
                    $"Não foi possível salvar a configuração do servidor: {reason}",
                    $"Не удалось сохранить настройки сервера: {reason}");
        public static string BadRepository(Language i)
            => T(i, "Para GitHub, escribe propietario/nombre; para Gitea o GitLab, la URL HTTPS del proyecto.",
                    "For GitHub, enter owner/name; for Gitea or GitLab, enter the project's HTTPS URL.",
                    "Pour GitHub, saisissez propriétaire/nom ; pour Gitea ou GitLab, l’URL HTTPS du projet.",
                    "Para GitHub, digite dono/nome; para Gitea ou GitLab, o URL HTTPS do projeto.",
                    "Для GitHub введите владелец/название; для Gitea или GitLab — URL HTTPS проекта.");
        public static string BadAddress(Language i)
            => T(i, "Escribe la IP, el nombre o la URL HTTP(S) del servidor.", "Enter the server's IP, name or HTTP(S) URL.", "Saisis l'IP, le nom ou l'URL HTTP(S) du serveur.",
                    "Digite o IP, o nome ou a URL HTTP(S) do servidor.",
                    "Введите IP, имя или URL HTTP(S) сервера.");

        public static string UninstallTitle(Language i)
            => T(i, "Desinstalar Jondo Emulator", "Uninstall Jondo Emulator", "Désinstaller Jondo Emulator", "Desinstalar o Jondo Emulator", "Удаление Jondo Emulator");
        public static string UninstallQuestion(Language i, string folder)
            => T(i, $"Se borrará {folder} con el emulador, sus bases de datos (cuentas y personajes) y los accesos directos. ¿Seguir?",
                    $"{folder} will be deleted with the emulator, its databases (accounts and characters) and the shortcuts. Continue?",
                    $"{folder} sera supprimé avec l'émulateur, ses bases de données (comptes et personnages) et les raccourcis. Continuer ?",
                    $"{folder} será apagado com o emulador, os bancos de dados (contas e personagens) e os atalhos. Continuar?",
                    $"Папка {folder} будет удалена вместе с эмулятором, его базами данных (учетные записи и персонажи) и ярлыками. Продолжить?");
        public static string UninstallClientToo(Language i)
            => T(i, "El cliente descargado también se borra.", "The downloaded client is deleted too.", "Le client téléchargé est supprimé aussi.",
                    "O cliente baixado também é apagado.",
                    "Скачанный клиент тоже будет удален.");

        // ─── The 2026 interface ────────────────────────────────────────────────

        public static string FolderDesc(Language i)
            => T(i, "Donde van el emulador, el servidor y sus datos.", "Where the emulator, the server and their data go.",
                    "Où vont l'émulateur, le serveur et leurs données.", "Onde ficam o emulador, o servidor e os dados deles.", "Здесь будут эмулятор, сервер и их данные.");
        public static string ClientDesc(Language i)
            => T(i, "El juego que abre el launcher.", "The game the launcher opens.", "Le jeu qu'ouvre le lanceur.", "O jogo que o launcher abre.", "Игра, которую открывает лаунчер.");
        public static string ClientExistingDesc(Language i)
            => T(i, "Usar un Dofus 3.6 que ya está en este equipo.", "Use a Dofus 3.6 already on this computer.",
                    "Utiliser un Dofus 3.6 déjà présent ici.", "Usar um Dofus 3.6 que já está neste computador.", "Использовать Dofus 3.6, который уже есть на этом компьютере.");
        public static string ClientDownloadDesc(Language i)
            => T(i, "Del CDN oficial de Ankama, la versión que usa el emulador.", "From Ankama's official CDN, the version the emulator uses.",
                    "Depuis le CDN officiel d'Ankama, la version qu'utilise l'émulateur.", "Do CDN oficial da Ankama, a versão que o emulador usa.", "Нужная версия с официального CDN Ankama.");
        public static string ClientDownloadReadmeDesc(Language i)
            => T(i, "Del enlace que da el README del repositorio.", "From the link in the repository's README.",
                    "Depuis le lien du README du dépôt.", "Do link que está no README do repositório.", "По ссылке из README репозитория.");
        public static string FromAnkama(Language i, string version, string platform)
            => T(i, $"Dofus {version} para {Platform(platform)} desde el CDN de Ankama", $"Dofus {version} for {Platform(platform)} from Ankama's CDN",
                    $"Dofus {version} pour {Platform(platform)} depuis le CDN d'Ankama", $"Dofus {version} para {Platform(platform)} do CDN da Ankama", $"Dofus {version} для {Platform(platform)} с CDN Ankama");
        public static string ReadingFileList(Language i, double fraction)
            => T(i, $"Leyendo la lista de archivos… {fraction:P0}", $"Reading the file list… {fraction:P0}",
                    $"Lecture de la liste des fichiers… {fraction:P0}", $"Lendo a lista de arquivos… {fraction:P0}", $"Чтение списка файлов… {fraction:P0}");
        public static string CheckingWhatIsThere(Language i, string part)
            => T(i, $"Revisando lo que ya hay: {part}", $"Checking what is already there: {part}",
                    $"Vérification de ce qui est déjà là : {part}", $"Conferindo o que já existe: {part}", $"Проверка того, что уже есть: {part}");
        public static string VerifyingPart(Language i, string part)
            => T(i, $"Comprobando {part}", $"Verifying {part}", $"Vérification de {part}", $"Verificando {part}", $"Проверка: {part}");
        public static string ConnectionRemoteShort(Language i) => T(i, "En otra máquina", "On another machine", "Sur une autre machine", "Em outra máquina", "На другом ПК");
        public static string ConnectionLocalDesc(Language i)
            => T(i, "El launcher arranca el servidor aquí.", "The launcher starts the server here.", "Le lanceur démarre le serveur ici.",
                    "O launcher inicia o servidor aqui.",
                    "Лаунчер запускает сервер здесь.");
        public static string ConnectionRemoteDesc(Language i)
            => T(i, "Un servidor ya gestionado, incluso en Docker en este equipo.",
                    "An externally managed server, including Docker on this computer.",
                    "Un serveur géré séparément, y compris Docker sur cet ordinateur.",
                    "Um servidor gerenciado separadamente, incluindo Docker neste computador.",
                    "Сервер, которым управляют отдельно, в том числе в Docker на этом компьютере.");

        // ─── The client's platform, and the client from Ankama's CDN in the settings ─────────

        /// <summary>A platform as the window names it: the CDN's «windows» and «linux».</summary>
        public static string Platform(string platform) => platform == Setup.ClientCdn.Windows ? "Windows" : "Linux";

        /// <summary>The selector's label: the Windows client on Linux runs through Wine, and says so.</summary>
        public static string PlatformChoice(string platform)
            => platform == Setup.ClientCdn.Windows && !OperatingSystem.IsWindows() ? "Windows (Wine)" : Platform(platform);

        /// <summary>What the chosen platform means on this machine, under the selector.</summary>
        public static string PlatformNote(Language i, string platform)
        {
            if (platform == Setup.ClientCdn.Windows)
                return OperatingSystem.IsWindows() ? ""
                    : T(i, "Se abre con Wine, como en Windows: es el que carga los mods de Jondo.",
                           "Opens through Wine, as on Windows: the one that loads Jondo's mods.",
                           "S'ouvre avec Wine, comme sous Windows : c'est celui qui charge les mods de Jondo.",
                           "Abre com o Wine, como no Windows: é o que carrega os mods do Jondo.",
                           "Открывается через Wine, как в Windows: именно он загружает моды Jondo.");
            return OperatingSystem.IsWindows()
                ? T(i, "Solo para llevarlo a un equipo con Linux: en Windows no se juega.",
                       "Only to take to a Linux computer: it does not play on Windows.",
                       "Seulement pour l'emporter sur un ordinateur sous Linux : il ne se joue pas sous Windows.",
                       "Só para levar a um computador com Linux: não roda no Windows.",
                       "Только чтобы перенести на компьютер с Linux: в Windows он не работает.")
                : T(i, "El cliente nativo de Linux, sin Wine.", "The native Linux client, without Wine.",
                       "Le client Linux natif, sans Wine.", "O cliente nativo do Linux, sem Wine.", "Родной клиент для Linux, без Wine.");
        }

        /// <summary>The tooltip of the Linux choice where it cannot be played: the installer on Windows.</summary>
        public static string LinuxOnlyOnLinux(Language i)
            => T(i, "El cliente de Linux solo se juega desde Linux. Desde Ajustes puedes descargarlo para otro equipo.",
                    "The Linux client only plays on Linux. From the settings you can download it for another computer.",
                    "Le client Linux ne se joue que sous Linux. Depuis les paramètres, tu peux le télécharger pour un autre ordinateur.",
                    "O cliente do Linux só roda no Linux. Nos ajustes você pode baixá-lo para outro computador.",
                    "Клиент для Linux работает только в Linux. В настройках его можно скачать для другого компьютера.");

        public static string ClientNotOnCdn(Language i, string version, string platform)
            => T(i, $"El CDN de Ankama ya no sirve Dofus {version} para {Platform(platform)}. Indica dónde está tu cliente.",
                    $"Ankama's CDN no longer serves Dofus {version} for {Platform(platform)}. Point to your client instead.",
                    $"Le CDN d'Ankama ne sert plus Dofus {version} pour {Platform(platform)}. Indique où est ton client.",
                    $"O CDN da Ankama não serve mais o Dofus {version} para {Platform(platform)}. Indique onde está o seu cliente.",
                    $"CDN Ankama больше не раздает Dofus {version} для {Platform(platform)}. Укажите, где находится ваш клиент.");

        public static string ClientCannotRunHere(Language i)
            => T(i, "Ese es el cliente de Linux y aquí solo se juega con el de Windows: elige Dofus.exe.",
                    "That is the Linux client, and only the Windows one plays here: choose Dofus.exe.",
                    "C'est le client Linux, et seul celui de Windows se joue ici : choisis Dofus.exe.",
                    "Esse é o cliente do Linux, e aqui só roda o do Windows: escolha o Dofus.exe.",
                    "Это клиент для Linux, а здесь работает только клиент для Windows: выберите Dofus.exe.");

        public static string CdnTitle(Language i)
            => T(i, "Descargar del CDN de Ankama", "Download from Ankama's CDN", "Télécharger depuis le CDN d'Ankama", "Baixar do CDN da Ankama", "Скачать с CDN Ankama");

        /// <summary>What the CDN button will do with the platform chosen.</summary>
        public static string CdnNote(Language i, string platform, string version, bool verifies, string folder)
            => verifies
                ? T(i, $"Comprueba Dofus {version} para {Platform(platform)} y baja solo lo que falte o esté dañado.",
                       $"Checks Dofus {version} for {Platform(platform)} and downloads only what is missing or damaged.",
                       $"Vérifie Dofus {version} pour {Platform(platform)} et ne télécharge que ce qui manque ou est abîmé.",
                       $"Confere o Dofus {version} para {Platform(platform)} e baixa só o que falta ou está danificado.",
                       $"Проверяет Dofus {version} для {Platform(platform)} и скачивает только то, чего не хватает или что повреждено.")
                : folder.Length > 0
                    ? T(i, $"Dofus {version} para {Platform(platform)}, en {folder}. Lo que ya esté se conserva.",
                           $"Dofus {version} for {Platform(platform)}, into {folder}. What is already there is kept.",
                           $"Dofus {version} pour {Platform(platform)}, dans {folder}. Ce qui est déjà là est conservé.",
                           $"Dofus {version} para {Platform(platform)}, em {folder}. O que já existe é mantido.",
                           $"Dofus {version} для {Platform(platform)}, в {folder}. То, что уже есть, сохранится.")
                    : T(i, $"Dofus {version} para {Platform(platform)}, en la carpeta que elijas.",
                           $"Dofus {version} for {Platform(platform)}, into the folder you choose.",
                           $"Dofus {version} pour {Platform(platform)}, dans le dossier de ton choix.",
                           $"Dofus {version} para {Platform(platform)}, na pasta que você escolher.",
                           $"Dofus {version} для {Platform(platform)}, в выбранную вами папку.");

        public static string CdnDownload(Language i) => T(i, "Descargar", "Download", "Télécharger", "Baixar", "Скачать");
        public static string CdnVerify(Language i) => T(i, "Comprobar", "Verify", "Vérifier", "Verificar", "Проверить");

        public static string CdnWhere(Language i, string platform)
            => T(i, $"¿Dónde guardar el cliente de {Platform(platform)}?", $"Where should the {Platform(platform)} client go?",
                    $"Où enregistrer le client {Platform(platform)} ?", $"Onde salvar o cliente do {Platform(platform)}?", $"Куда сохранить клиент для {Platform(platform)}?");

        public static string CdnDownloading(Language i, string platform)
            => T(i, $"Descargando el cliente de {Platform(platform)}", $"Downloading the {Platform(platform)} client",
                    $"Téléchargement du client {Platform(platform)}", $"Baixando o cliente do {Platform(platform)}", $"Загрузка клиента для {Platform(platform)}");

        public static string CdnVerifying(Language i, string platform)
            => T(i, $"Comprobando el cliente de {Platform(platform)}", $"Verifying the {Platform(platform)} client",
                    $"Vérification du client {Platform(platform)}", $"Verificando o cliente do {Platform(platform)}", $"Проверка клиента для {Platform(platform)}");

        public static string CdnReady(Language i) => T(i, "Cliente listo", "Client ready", "Client prêt", "Cliente pronto", "Клиент готов");

        public static string CdnReadyNote(Language i, string version, string platform, string folder, bool used)
            => used
                ? T(i, $"Dofus {version} para {Platform(platform)} está completo en {folder} y es el que abre el launcher.",
                       $"Dofus {version} for {Platform(platform)} is complete in {folder}, and the launcher opens it.",
                       $"Dofus {version} pour {Platform(platform)} est complet dans {folder}, et c'est lui qu'ouvre le lanceur.",
                       $"O Dofus {version} para {Platform(platform)} está completo em {folder} e é o que o launcher abre.",
                       $"Dofus {version} для {Platform(platform)} полностью скачан в {folder}, и лаунчер открывает именно его.")
                : T(i, $"Dofus {version} para {Platform(platform)} está completo en {folder}. Cópialo al equipo donde vayas a jugar.",
                       $"Dofus {version} for {Platform(platform)} is complete in {folder}. Copy it to the computer you will play on.",
                       $"Dofus {version} pour {Platform(platform)} est complet dans {folder}. Copie-le sur l'ordinateur où tu joueras.",
                       $"O Dofus {version} para {Platform(platform)} está completo em {folder}. Copie-o para o computador onde vai jogar.",
                       $"Dofus {version} для {Platform(platform)} полностью скачан в {folder}. Скопируйте его на компьютер, где будете играть.");

        public static string CdnBusy(Language i)
            => T(i, "Espera a que termine la descarga del pack.", "Wait for the pack's download to finish.",
                    "Attends la fin du téléchargement du pack.", "Espere terminar o download do pack.", "Дождитесь окончания загрузки пакета.");

        public static string CdnModsMissing(Language i)
            => T(i, "Le faltan MelonLoader y los mods de Jondo: «Reparar» los instala.",
                    "It lacks MelonLoader and Jondo's mods: «Repair» installs them.",
                    "Il lui manque MelonLoader et les mods de Jondo : « Réparer » les installe.",
                    "Faltam o MelonLoader e os mods do Jondo: «Reparar» os instala.",
                    "Не хватает MelonLoader и модов Jondo: их установит кнопка «Восстановить».");

        public static string RepairShort(Language i) => T(i, "Reparar", "Repair", "Réparer", "Reparar", "Восстановить");

        public static string StepOf(Language i, int n, int total)
            => T(i, $"PASO {n} DE {total}", $"STEP {n} OF {total}", $"ÉTAPE {n} SUR {total}", $"ETAPA {n} DE {total}", $"ШАГ {n} ИЗ {total}");
        public static string StepsDone(Language i, int done, int total)
            => T(i, $"{done} de {total} pasos", $"{done} of {total} steps", $"{done} étapes sur {total}", $"{done} de {total} etapas", $"Шагов: {done} из {total}");
        public static string NextStep(Language i, string title) => T(i, $"A continuación: {title}", $"Next: {title}", $"Ensuite : {title}", $"A seguir: {title}", $"Далее: {title}");
        public static string LastStep(Language i) => T(i, "Es el último paso.", "This is the last step.", "C'est la dernière étape.", "É a última etapa.", "Это последний шаг.");
        public static string StateRunning(Language i) => T(i, "EN CURSO", "RUNNING", "EN COURS", "EM ANDAMENTO", "ВЫПОЛНЯЕТСЯ");
        public static string StateDone(Language i) => T(i, "HECHO", "DONE", "TERMINÉ", "CONCLUÍDO", "ГОТОВО");
        public static string StateSkipped(Language i) => T(i, "OMITIDO", "SKIPPED", "IGNORÉ", "IGNORADO", "ПРОПУЩЕНО");
        public static string StatePending(Language i) => T(i, "PENDIENTE", "PENDING", "EN ATTENTE", "PENDENTE", "ОЖИДАЕТ");
        public static string StateFailed(Language i) => T(i, "DETENIDO", "STOPPED", "ARRÊTÉ", "PARADO", "ОСТАНОВЛЕНО");
        public static string SkippedDetail(Language i) => T(i, "No hacía falta.", "Not needed.", "Pas nécessaire.", "Não era necessário.", "Не потребовалось.");
        public static string PendingDetail(Language i)
            => T(i, "Empieza cuando termine el anterior.", "Starts when the previous one ends.", "Commence quand la précédente se termine.",
                    "Começa quando a anterior terminar.",
                    "Начнется, когда закончится предыдущий.");
    }
}
