using System;
using System.Collections.Generic;
using System.IO;

namespace Jondo.Unity.Launcher.UI
{
    /// <summary>Languages offered by the selector in the top bar.</summary>
    public enum Language
    {
        Es,
        En,
        Fr,
        /// <summary>Brazilian Portuguese, the variant the Dofus client's pt pack is written in.</summary>
        Pt,
        Ru
    }

    /// <summary>
    /// Interface texts in the languages of the launcher (they began as the i18n object of the web
    /// one's index.html), plus the chosen language, which is remembered across sessions the way
    /// localStorage used to.
    /// </summary>
    public sealed class LauncherTexts
    {
        public string LoginTab { get; init; } = "";
        public string RegisterTab { get; init; } = "";
        public string UsernameLabel { get; init; } = "";
        public string PasswordLabel { get; init; } = "";
        public string NewUsernameLabel { get; init; } = "";
        public string NewPasswordLabel { get; init; } = "";
        public string NicknameLabel { get; init; } = "";
        public string ConnectButton { get; init; } = "";
        public string CreateButton { get; init; } = "";
        public string Welcome { get; init; } = "";
        public string Subscription { get; init; } = "";
        public string PlayButton { get; init; } = "";
        public string LogOutButton { get; init; } = "";
        public string AddAccountButton { get; init; } = "";
        public string TeamAccountsFormat { get; init; } = "";
        public string TeamTitle { get; init; } = "";
        public string SelectAll { get; init; } = "";
        public string DeselectAll { get; init; } = "";
        public string LaunchSelected { get; init; } = "";
        public string RemoveSelected { get; init; } = "";
        public string MaxAccountsError { get; init; } = "";
        public string SelectAccountError { get; init; } = "";
        public string BackToTeam { get; init; } = "";
        public string TeamSummaryFormat { get; init; } = "";
        public string InGame { get; init; } = "";
        public string StatusChecking { get; init; } = "";
        public string StatusOnline { get; init; } = "";
        public string StatusOffline { get; init; } = "";
        public string AccountCreatedMessage { get; init; } = "";
        public string DialogAccept { get; init; } = "Aceptar";
        public string ClientStartedMessage { get; init; } = "";
        public string ClearButton { get; init; } = "";
        public string MusicOn { get; init; } = "";
        public string MusicOff { get; init; } = "";
        public string UsernamePlaceholder { get; init; } = "";
        public string NewUsernamePlaceholder { get; init; } = "";
        public string NicknamePlaceholder { get; init; } = "";
        public string AutoScroll { get; init; } = "";
        public string GenericError { get; init; } = "";

        // The notices of launching a client. They were written in French inside LauncherService and
        // ClientLaunchRegistry, so they came out in French with the launcher set to Spanish or
        // English. Here is where the language lives.
        public string SessionExpiredError { get; init; } = "";
        public string ClientStartFailed { get; init; } = "";
        public string AccountAlreadyRunning { get; init; } = "";
        public string MaxClientsError { get; init; } = "";
        public string ClientNotFound { get; init; } = "";
        public string AccountCreated { get; init; } = "";
        public string ServidorSinResponder { get; init; } = "";
        public string PermissionDenied { get; init; } = "";

        // The server window. The launcher does not use them, but the catalogue is a single one: that way both
        // speak the same languages without two tables getting out of sync.
        public string StatPlayers { get; init; } = "";
        public string StatClients { get; init; } = "";
        public string StatFights { get; init; } = "";
        public string StatMaps { get; init; } = "";
        public string StatMemory { get; init; } = "";
        public string StatUptime { get; init; } = "";
        public string StopServer { get; init; } = "";
        public string ServerSettingsButton { get; init; } = "";
        public string StopServerConfirm { get; init; } = "";
        public string StopServerWithPlayers { get; init; } = "";

        // The blocks of the server's figures column, and the new figures.
        public string GroupWorld { get; init; } = "";
        public string GroupNetwork { get; init; } = "";
        public string GroupMachine { get; init; } = "";
        public string GroupLoaded { get; init; } = "";
        public string StatInWorld { get; init; } = "";
        public string StatSent { get; init; } = "";
        public string StatReceived { get; init; } = "";
        public string StatRate { get; init; } = "";
        public string StatCpu { get; init; } = "";
        public string StatThreads { get; init; } = "";
        public string StatWorldMaps { get; init; } = "";
        public string StatWorldGroups { get; init; } = "";
        public string StatWorldNpcs { get; init; } = "";

        private static readonly Dictionary<Language, LauncherTexts> Catalog = new()
        {
            [Language.Es] = new LauncherTexts
            {
                LoginTab = "INICIAR SESIÓN",
                RegisterTab = "CREAR CUENTA",
                UsernameLabel = "Usuario",
                PasswordLabel = "Contraseña",
                NewUsernameLabel = "Nuevo Usuario",
                NewPasswordLabel = "Contraseña",
                NicknameLabel = "Apodo",
                ConnectButton = "ENTRAR Y CONECTAR",
                CreateButton = "CREAR CUENTA",
                Welcome = "¡BIENVENIDO,",
                Subscription = "★ Abono Indefinido ★",
                PlayButton = "JUGAR",
                LogOutButton = "Cerrar Sesión",
                AddAccountButton = "+ AÑADIR OTRA CUENTA",
                TeamAccountsFormat = "★ Equipo: {0} cuenta(s) ★",
                TeamTitle = "EQUIPO ({0}/8)",
                SelectAll = "SELECCIONAR TODO",
                DeselectAll = "DESELECCIONAR TODO",
                LaunchSelected = "LANZAR SELECCIÓN ({0})",
                RemoveSelected = "Eliminar selección",
                MaxAccountsError = "El equipo ya contiene el máximo de 8 cuentas.",
                SelectAccountError = "Selecciona al menos una cuenta.",
                BackToTeam = "← VOLVER AL EQUIPO",
                TeamSummaryFormat = "{0} seleccionado(s) · {1} activo(s)",
                InGame = "EN JUEGO",
                StatusChecking = "COMPROBANDO ESTADO...",
                StatusOnline = "SERVIDOR DE JUEGO: EN LÍNEA",
                StatusOffline = "SERVIDOR DE JUEGO: FUERA DE LÍNEA",
                AccountCreatedMessage = "¡Cuenta creada exitosamente! Ya puedes iniciar sesión.",
                DialogAccept = "ACEPTAR",
                ClientStartedMessage = "¡Cliente iniciado exitosamente!",
                ClearButton = "LIMPIAR",
                MusicOn = "MÚSICA: ON",
                MusicOff = "MÚSICA: OFF",
                UsernamePlaceholder = "nombre de usuario",
                NewUsernamePlaceholder = "3-32 caracteres",
                NicknamePlaceholder = "Apodo",
                AutoScroll = "Auto-Scroll",
                GenericError = "Error.",
                SessionExpiredError = "La sesión de esta cuenta ha caducado. Vuelve a conectarla antes de jugar.",
                ClientStartFailed = "No se ha podido arrancar el cliente de Dofus.",
                AccountAlreadyRunning = "Esta cuenta ya tiene un cliente abierto.",
                MaxClientsError = "Ya hay 8 clientes abiertos, que es el máximo.",
                ClientNotFound = "No se encuentra el ejecutable del cliente de Dofus. Elige dónde está con el botón de la ruta del cliente.",
                AccountCreated = "Cuenta creada.",
                ServidorSinResponder = "El servidor no responde. Espera a que termine de arrancar o vuelve a abrirlo.",
                PermissionDenied = "Esta cuenta no tiene permiso para realizar esta operación.",
                StatPlayers = "Jugadores",
                StatClients = "Clientes",
                StatFights = "Combates",
                StatMaps = "Mapas",
                StatMemory = "Memoria",
                StatUptime = "En marcha",
                StopServer = "DETENER EL SERVIDOR",
                ServerSettingsButton = "AJUSTES",
                StopServerConfirm = "¿Parar el servidor?",
                StopServerWithPlayers = "Hay {0} jugador(es) conectado(s) y perderán la conexión.\n\n¿Parar el servidor?",
                GroupWorld = "MUNDO",
                GroupNetwork = "RED",
                GroupMachine = "MÁQUINA",
                GroupLoaded = "CARGADO",
                StatInWorld = "En el mapa",
                StatSent = "Enviado",
                StatReceived = "Recibido",
                StatRate = "Ahora mismo",
                StatCpu = "CPU",
                StatThreads = "Hilos",
                StatWorldMaps = "Mapas",
                StatWorldGroups = "Grupos",
                StatWorldNpcs = "NPCs"
            },
            [Language.En] = new LauncherTexts
            {
                LoginTab = "LOG IN",
                RegisterTab = "REGISTER",
                UsernameLabel = "Username",
                PasswordLabel = "Password",
                NewUsernameLabel = "New Username",
                NewPasswordLabel = "Password",
                NicknameLabel = "Nickname",
                ConnectButton = "LOG IN & CONNECT",
                CreateButton = "CREATE ACCOUNT",
                Welcome = "WELCOME,",
                Subscription = "★ Unlimited Subscription ★",
                PlayButton = "PLAY",
                LogOutButton = "Log Out",
                AddAccountButton = "+ ADD ANOTHER ACCOUNT",
                TeamAccountsFormat = "★ Team: {0} account(s) ★",
                TeamTitle = "TEAM ({0}/8)",
                SelectAll = "SELECT ALL",
                DeselectAll = "DESELECT ALL",
                LaunchSelected = "LAUNCH SELECTED ({0})",
                RemoveSelected = "Remove selected",
                MaxAccountsError = "The team already contains the maximum of 8 accounts.",
                SelectAccountError = "Select at least one account.",
                BackToTeam = "← BACK TO TEAM",
                TeamSummaryFormat = "{0} selected · {1} active",
                InGame = "IN GAME",
                StatusChecking = "CHECKING STATUS...",
                StatusOnline = "GAME SERVER: ONLINE",
                StatusOffline = "GAME SERVER: OFFLINE",
                AccountCreatedMessage = "Account created successfully! You can now log in.",
                DialogAccept = "ACCEPT",
                ClientStartedMessage = "Game client started successfully!",
                ClearButton = "CLEAR",
                MusicOn = "MUSIC: ON",
                MusicOff = "MUSIC: OFF",
                UsernamePlaceholder = "username",
                NewUsernamePlaceholder = "3-32 characters",
                NicknamePlaceholder = "Nickname",
                AutoScroll = "Auto-Scroll",
                GenericError = "Error.",
                SessionExpiredError = "This account's session has expired. Log it in again before playing.",
                ClientStartFailed = "The Dofus client could not be started.",
                AccountAlreadyRunning = "This account already has a client running.",
                MaxClientsError = "There are already 8 clients running, which is the maximum.",
                ClientNotFound = "The Dofus client executable was not found. Select it with the client path button.",
                AccountCreated = "Account created.",
                ServidorSinResponder = "The server is not responding. Wait for it to finish starting, or open it again.",
                PermissionDenied = "This account does not have permission for this operation.",
                StatPlayers = "Players",
                StatClients = "Clients",
                StatFights = "Fights",
                StatMaps = "Maps",
                StatMemory = "Memory",
                StatUptime = "Uptime",
                StopServer = "STOP THE SERVER",
                ServerSettingsButton = "SETTINGS",
                StopServerConfirm = "Stop the server?",
                StopServerWithPlayers = "{0} player(s) are connected and will lose their connection.\n\nStop the server?",
                GroupWorld = "WORLD",
                GroupNetwork = "NETWORK",
                GroupMachine = "MACHINE",
                GroupLoaded = "LOADED",
                StatInWorld = "On a map",
                StatSent = "Sent",
                StatReceived = "Received",
                StatRate = "Right now",
                StatCpu = "CPU",
                StatThreads = "Threads",
                StatWorldMaps = "Maps",
                StatWorldGroups = "Groups",
                StatWorldNpcs = "NPCs"
            },
            [Language.Fr] = new LauncherTexts
            {
                LoginTab = "CONNEXION",
                RegisterTab = "S'INSCRIRE",
                UsernameLabel = "Nom d'utilisateur",
                PasswordLabel = "Mot de passe",
                NewUsernameLabel = "Nouveau compte",
                NewPasswordLabel = "Mot de passe",
                NicknameLabel = "Pseudo",
                ConnectButton = "SE CONNECTER",
                CreateButton = "CRÉER UN COMPTE",
                Welcome = "BIENVENUE,",
                Subscription = "★ Abonnement Illimité ★",
                PlayButton = "JOUER",
                LogOutButton = "Déconnexion",
                AddAccountButton = "+ AJOUTER UN AUTRE COMPTE",
                TeamAccountsFormat = "★ Équipe : {0} compte(s) ★",
                TeamTitle = "ÉQUIPE ({0}/8)",
                SelectAll = "TOUT SÉLECTIONNER",
                DeselectAll = "TOUT DÉSÉLECTIONNER",
                LaunchSelected = "LANCER LA SÉLECTION ({0})",
                RemoveSelected = "Supprimer la sélection",
                MaxAccountsError = "L’équipe contient déjà le maximum de 8 comptes.",
                SelectAccountError = "Sélectionnez au moins un compte.",
                BackToTeam = "← RETOUR À L’ÉQUIPE",
                TeamSummaryFormat = "{0} sélectionné(s) · {1} actif(s)",
                InGame = "EN JEU",
                StatusChecking = "VÉRIFICATION DU STATUT...",
                StatusOnline = "SERVEUR DE JEU: EN LIGNE",
                StatusOffline = "SERVEUR DE JEU: HORS LIGNE",
                AccountCreatedMessage = "Compte créé avec succès! Vous pouvez maintenant vous connecter.",
                DialogAccept = "ACCEPTER",
                ClientStartedMessage = "Client de jeu démarré avec succès!",
                ClearButton = "EFFACER",
                MusicOn = "MUSIQUE: ON",
                MusicOff = "MUSIQUE: OFF",
                UsernamePlaceholder = "nom d'utilisateur",
                NewUsernamePlaceholder = "3-32 caractères",
                NicknamePlaceholder = "Pseudo",
                AutoScroll = "Auto-Scroll",
                GenericError = "Erreur.",
                SessionExpiredError = "La session de ce compte a expiré. Reconnecte-le avant de jouer.",
                ClientStartFailed = "Le client Dofus n'a pas pu démarrer.",
                AccountAlreadyRunning = "Ce compte possède déjà un client actif.",
                MaxClientsError = "Il y a déjà 8 clients actifs, ce qui est le maximum.",
                ClientNotFound = "L'exécutable du client Dofus est introuvable. Indique son emplacement avec le bouton du chemin du client.",
                AccountCreated = "Compte créé.",
                ServidorSinResponder = "Le serveur ne répond pas. Attends la fin du démarrage ou relance-le.",
                PermissionDenied = "Ce compte n'a pas l'autorisation d'effectuer cette opération.",
                StatPlayers = "Joueurs",
                StatClients = "Clients",
                StatFights = "Combats",
                StatMaps = "Cartes",
                StatMemory = "Mémoire",
                StatUptime = "En ligne",
                StopServer = "ARRÊTER LE SERVEUR",
                ServerSettingsButton = "RÉGLAGES",
                StopServerConfirm = "Arrêter le serveur ?",
                StopServerWithPlayers = "{0} joueur(s) sont connectés et perdront leur connexion.\n\nArrêter le serveur ?",
                GroupWorld = "MONDE",
                GroupNetwork = "RÉSEAU",
                GroupMachine = "MACHINE",
                GroupLoaded = "CHARGÉ",
                StatInWorld = "Sur une carte",
                StatSent = "Envoyé",
                StatReceived = "Reçu",
                StatRate = "En ce moment",
                StatCpu = "CPU",
                StatThreads = "Threads",
                StatWorldMaps = "Cartes",
                StatWorldGroups = "Groupes",
                StatWorldNpcs = "PNJ"
            },
            [Language.Pt] = new LauncherTexts
            {
                LoginTab = "ENTRAR",
                RegisterTab = "CRIAR CONTA",
                UsernameLabel = "Usuário",
                PasswordLabel = "Senha",
                NewUsernameLabel = "Novo usuário",
                NewPasswordLabel = "Senha",
                NicknameLabel = "Apelido",
                ConnectButton = "ENTRAR E CONECTAR",
                CreateButton = "CRIAR CONTA",
                Welcome = "BEM-VINDO,",
                Subscription = "★ Assinatura ilimitada ★",
                PlayButton = "JOGAR",
                LogOutButton = "Sair",
                AddAccountButton = "+ ADICIONAR OUTRA CONTA",
                TeamAccountsFormat = "★ Equipe: {0} conta(s) ★",
                TeamTitle = "EQUIPE ({0}/8)",
                SelectAll = "SELECIONAR TUDO",
                DeselectAll = "DESMARCAR TUDO",
                LaunchSelected = "INICIAR SELEÇÃO ({0})",
                RemoveSelected = "Remover seleção",
                MaxAccountsError = "A equipe já tem o máximo de 8 contas.",
                SelectAccountError = "Selecione pelo menos uma conta.",
                BackToTeam = "← VOLTAR À EQUIPE",
                TeamSummaryFormat = "{0} marcada(s) · {1} já no jogo",
                InGame = "NO JOGO",
                StatusChecking = "VERIFICANDO STATUS...",
                StatusOnline = "SERVIDOR DE JOGO: ON-LINE",
                StatusOffline = "SERVIDOR DE JOGO: OFF-LINE",
                AccountCreatedMessage = "Conta criada com sucesso! Agora você já pode entrar.",
                DialogAccept = "OK",
                ClientStartedMessage = "Cliente do jogo iniciado com sucesso!",
                ClearButton = "LIMPAR",
                MusicOn = "MÚSICA: LIGADA",
                MusicOff = "MÚSICA: DESLIGADA",
                UsernamePlaceholder = "usuário",
                NewUsernamePlaceholder = "3-32 caracteres",
                NicknamePlaceholder = "Apelido",
                AutoScroll = "Rolagem automática",
                GenericError = "Erro.",
                SessionExpiredError = "A sessão desta conta expirou. Entre com ela de novo antes de jogar.",
                ClientStartFailed = "Não foi possível iniciar o cliente do Dofus.",
                AccountAlreadyRunning = "Esta conta já tem um cliente aberto.",
                MaxClientsError = "Já há 8 clientes abertos, que é o máximo.",
                ClientNotFound = "O executável do cliente do Dofus não foi encontrado. Selecione-o com o botão do caminho do cliente.",
                AccountCreated = "Conta criada.",
                ServidorSinResponder = "O servidor não responde. Espere ele terminar de iniciar ou abra-o de novo.",
                PermissionDenied = "Esta conta não tem permissão para esta operação.",
                StatPlayers = "Jogadores",
                StatClients = "Clientes",
                StatFights = "Combates",
                StatMaps = "Mapas",
                StatMemory = "Memória",
                StatUptime = "Tempo ligado",
                StopServer = "PARAR O SERVIDOR",
                ServerSettingsButton = "CONFIGURAÇÕES",
                StopServerConfirm = "Parar o servidor?",
                StopServerWithPlayers = "{0} jogador(es) conectado(s) vão perder a conexão.\n\nParar o servidor?",
                GroupWorld = "MUNDO",
                GroupNetwork = "REDE",
                GroupMachine = "MÁQUINA",
                GroupLoaded = "CARREGADO",
                StatInWorld = "Em um mapa",
                StatSent = "Enviado",
                StatReceived = "Recebido",
                StatRate = "Agora",
                StatCpu = "CPU",
                StatThreads = "Threads",
                StatWorldMaps = "Mapas",
                StatWorldGroups = "Grupos",
                StatWorldNpcs = "NPCs"
            },
            [Language.Ru] = new LauncherTexts
            {
                LoginTab = "ВХОД",
                RegisterTab = "РЕГИСТРАЦИЯ",
                UsernameLabel = "Логин",
                PasswordLabel = "Пароль",
                NewUsernameLabel = "Новый логин",
                NewPasswordLabel = "Пароль",
                NicknameLabel = "Ник",
                ConnectButton = "ВОЙТИ И ПОДКЛЮЧИТЬСЯ",
                CreateButton = "СОЗДАТЬ УЧЕТНУЮ ЗАПИСЬ",
                Welcome = "ДОБРО ПОЖАЛОВАТЬ,",
                Subscription = "★ Неограниченная подписка ★",
                PlayButton = "ИГРАТЬ",
                LogOutButton = "Выйти",
                AddAccountButton = "+ ДОБАВИТЬ УЧЕТНУЮ ЗАПИСЬ",
                TeamAccountsFormat = "★ Учетных записей в команде: {0} ★",
                TeamTitle = "КОМАНДА ({0}/8)",
                SelectAll = "ВЫБРАТЬ ВСЕ",
                DeselectAll = "СНЯТЬ ВЫБОР",
                LaunchSelected = "ЗАПУСТИТЬ ВЫБРАННЫЕ ({0})",
                RemoveSelected = "Убрать выбранные",
                MaxAccountsError = "В команде уже 8 учетных записей, это максимум.",
                SelectAccountError = "Выберите хотя бы одну учетную запись.",
                BackToTeam = "← НАЗАД К КОМАНДЕ",
                TeamSummaryFormat = "Выбрано: {0} · в игре: {1}",
                InGame = "В ИГРЕ",
                StatusChecking = "ПРОВЕРКА СОСТОЯНИЯ...",
                StatusOnline = "ИГРОВОЙ СЕРВЕР: В СЕТИ",
                StatusOffline = "ИГРОВОЙ СЕРВЕР: НЕ В СЕТИ",
                AccountCreatedMessage = "Учетная запись создана! Теперь вы можете войти.",
                DialogAccept = "ОК",
                ClientStartedMessage = "Клиент игры запущен!",
                ClearButton = "ОЧИСТИТЬ",
                MusicOn = "МУЗЫКА: ВКЛ.",
                MusicOff = "МУЗЫКА: ВЫКЛ.",
                UsernamePlaceholder = "логин",
                NewUsernamePlaceholder = "от 3 до 32 символов",
                NicknamePlaceholder = "Ник",
                AutoScroll = "Автопрокрутка",
                GenericError = "Ошибка.",
                SessionExpiredError = "Сеанс этой учетной записи истек. Войдите в нее заново, прежде чем играть.",
                ClientStartFailed = "Не удалось запустить клиент Dofus.",
                AccountAlreadyRunning = "Для этой учетной записи клиент уже открыт.",
                MaxClientsError = "Уже открыто 8 клиентов, это максимум.",
                ClientNotFound = "Исполняемый файл клиента Dofus не найден. Укажите его кнопкой пути к клиенту.",
                AccountCreated = "Учетная запись создана.",
                ServidorSinResponder = "Сервер не отвечает. Дождитесь окончания запуска или откройте его заново.",
                PermissionDenied = "У этой учетной записи нет прав на это действие.",
                StatPlayers = "Игроки",
                StatClients = "Клиенты",
                StatFights = "Бои",
                StatMaps = "Карты",
                StatMemory = "Память",
                StatUptime = "Время работы",
                StopServer = "ОСТАНОВИТЬ СЕРВЕР",
                ServerSettingsButton = "НАСТРОЙКИ",
                StopServerConfirm = "Остановить сервер?",
                StopServerWithPlayers = "Игроков в сети: {0}. Их соединение будет разорвано.\n\nОстановить сервер?",
                GroupWorld = "МИР",
                GroupNetwork = "СЕТЬ",
                GroupMachine = "КОМПЬЮТЕР",
                GroupLoaded = "ЗАГРУЖЕНО",
                StatInWorld = "На карте",
                StatSent = "Отправлено",
                StatReceived = "Получено",
                StatRate = "Сейчас",
                StatCpu = "Процессор",
                StatThreads = "Потоки",
                StatWorldMaps = "Карты",
                StatWorldGroups = "Группы",
                StatWorldNpcs = "NPC"
            }
        };

        public static LauncherTexts Get(Language language) => Catalog[language];


        /// <summary>Two-letter language code, used to draw the flag.</summary>
        public static string Code(Language language) => language switch
        {
            Language.En => "en",
            Language.Fr => "fr",
            Language.Pt => "pt",
            Language.Ru => "ru",
            _ => "es"
        };

        /// <summary>The language of a code, with or without its region («pt», «pt-BR»); Spanish for one it does not know.</summary>
        public static Language Parse(string? code) => code?.Trim().ToLowerInvariant().Split('-', '_')[0] switch
        {
            "en" => Language.En,
            "fr" => Language.Fr,
            "pt" => Language.Pt,
            "ru" => Language.Ru,
            _ => Language.Es
        };

        // The preferences are kept by LauncherPreferences. This stays as a shortcut because it is
        // called from several places, but the file is handled by that class: writing here with WriteAllText,
        // as was done before, erased in passing the client path the other option stores.

    }
}
