namespace Jondo.Unity.Launcher.UI
{
    /// <summary>
    /// The labels the new interface brought, in the launcher's languages.
    /// </summary>
    /// <remarks>
    /// They go apart from <see cref="LauncherTexts"/> on purpose: that catalogue is shared by the
    /// launcher and the server, and putting texts in it that only one launcher screen uses would
    /// fatten it for nobody. The day one of them is needed in both places, it moves.
    ///
    /// No dictionaries nor files: each label has a <c>switch</c> that keeps its translations together.
    /// </remarks>
    internal static class Textos
    {
        public static string Jugar(Language i) => i switch
        {
            Language.En => "PLAY",
            Language.Fr => "JOUER",
            Language.Pt => "JOGAR",
            Language.Ru => "ИГРАТЬ",
            _ => "JUGAR",
        };

        public static string Cuentas(Language i) => i switch
        {
            Language.En => "ACCOUNTS",
            Language.Fr => "COMPTES",
            Language.Pt => "CONTAS",
            Language.Ru => "АККАУНТЫ",
            _ => "CUENTAS",
        };

        public static string Ajustes(Language i) => i switch
        {
            Language.En => "SETTINGS",
            Language.Fr => "OPTIONS",
            Language.Pt => "CONFIGURAÇÕES",
            Language.Ru => "НАСТРОЙКИ",
            _ => "AJUSTES",
        };

        public static string Idioma(Language i) => i switch
        {
            Language.En => "Language",
            Language.Fr => "Langue",
            Language.Pt => "Idioma",
            Language.Ru => "Язык",
            _ => "Idioma",
        };

        public static string Musica(Language i) => i switch
        {
            Language.En => "Music",
            Language.Fr => "Musique",
            Language.Pt => "Música",
            Language.Ru => "Музыка",
            _ => "Música",
        };

        public static string Cliente(Language i) => i switch
        {
            Language.En => "Dofus client",
            Language.Fr => "Client Dofus",
            Language.Pt => "Cliente do Dofus",
            Language.Ru => "Клиент Dofus",
            _ => "Cliente de Dofus",
        };

        public static string ConfigurarCliente(Language i) => i switch
        {
            Language.En => "Configure client for Jondo",
            Language.Fr => "Configurer le client pour Jondo",
            Language.Pt => "Configurar o cliente para o Jondo",
            Language.Ru => "Настроить клиент для Jondo",
            _ => "Configurar cliente para Jondo",
        };

        public static string ModsClienteNativo(Language i) => i switch
        {
            Language.En => "Use MelonLoader with the native Linux client",
            Language.Fr => "Utiliser MelonLoader avec le client Linux natif",
            Language.Pt => "Usar MelonLoader com o cliente Linux nativo",
            Language.Ru => "Использовать MelonLoader с родным клиентом для Linux",
            _ => "Usar MelonLoader con el cliente nativo de Linux",
        };

        public static string DirectorioPreferenciasCliente(Language i) => i switch
        {
            Language.En => "Client preferences directory (XDG_CONFIG_HOME)",
            Language.Fr => "Dossier des préférences du client (XDG_CONFIG_HOME)",
            Language.Pt => "Pasta de preferências do cliente (XDG_CONFIG_HOME)",
            Language.Ru => "Папка настроек клиента (XDG_CONFIG_HOME)",
            _ => "Directorio de preferencias del cliente (XDG_CONFIG_HOME)",
        };

        public static string CuentasGuardadas(Language i) => i switch
        {
            Language.En => "Saved accounts",
            Language.Fr => "Comptes enregistrés",
            Language.Pt => "Contas salvas",
            Language.Ru => "Сохраненные учетные записи",
            _ => "Cuentas guardadas",
        };

        public static string IdiomaDelJuego(Language i) => i switch
        {
            Language.En => "Game language",
            Language.Fr => "Langue du jeu",
            Language.Pt => "Idioma do jogo",
            Language.Ru => "Язык игры",
            _ => "Idioma del juego",
        };

        public static string PieIdiomaDelJuego(Language i) => i switch
        {
            Language.En => "Every language the client brings. The game starts in it.",
            Language.Fr => "Toutes les langues du client. Le jeu démarre dans celle-ci.",
            Language.Pt => "Todos os idiomas que o cliente traz. O jogo abre nele.",
            Language.Ru => "Все языки, которые есть в клиенте. Игра запустится на выбранном.",
            _ => "Todos los idiomas que trae el cliente. El juego arranca en él.",
        };

        /// <summary>The first option of the dropdown, with the launcher's language named after it.</summary>
        public static string ComoElLanzador(Language i, string nombre) => i switch
        {
            Language.En => $"Same as the launcher · {nombre}",
            Language.Fr => $"Comme le lanceur · {nombre}",
            Language.Pt => $"Igual ao launcher · {nombre}",
            Language.Ru => $"Как в лаунчере · {nombre}",
            _ => $"Igual que el lanzador · {nombre}",
        };

        public static string PieCliente(Language i) => i switch
        {
            Language.En => "Only needed if the game is not next to the launcher.",
            Language.Fr => "Utile seulement si le jeu n'est pas à côté du lanceur.",
            Language.Pt => "Só é necessário se o jogo não estiver junto do launcher.",
            Language.Ru => "Нужно, только если игра не лежит рядом с лаунчером.",
            _ => "Sólo hace falta si el juego no está junto al lanzador.",
        };

        public static string PieCuentasGuardadas(Language i) => i switch
        {
            Language.En => "Removes the accounts ticked on the Play screen. Accounts already in game are kept.",
            Language.Fr => "Retire les comptes cochés dans l'écran Jouer. Ceux déjà en jeu sont conservés.",
            Language.Pt => "Remove as contas marcadas na tela Jogar. As que já estão no jogo ficam.",
            Language.Ru => "Убирает учетные записи, отмеченные на экране «Играть». Те, что уже в игре, останутся.",
            _ => "Quita las cuentas marcadas en la pantalla de jugar. Las que ya están en el juego se quedan.",
        };

        /// <summary>What is shown when there is no stored account yet, under the heading that says so.</summary>
        public static string EquipoVacio(Language i) => i switch
        {
            Language.En => "Add one and it will stay here for next time.",
            Language.Fr => "Ajoutes-en un et il restera ici pour la prochaine fois.",
            Language.Pt => "Adicione uma e ela ficará aqui para a próxima vez.",
            Language.Ru => "Добавьте первую, и она останется здесь до следующего раза.",
            _ => "Añade una y se quedará aquí para la próxima vez.",
        };

        /// <summary>How many of the marked ones are already playing, said in a way that is understood.</summary>
        public static string Resumen(Language i, int marcadas, int enJuego) => i switch
        {
            Language.En => $"{marcadas} ticked · {enJuego} already in game",
            Language.Fr => $"{marcadas} cochés · {enJuego} déjà en jeu",
            Language.Pt => $"{marcadas} marcada(s) · {enJuego} já no jogo",
            Language.Ru => $"Отмечено: {marcadas} · уже в игре: {enJuego}",
            _ => $"{marcadas} marcada(s) · {enJuego} ya en el juego",
        };

        public static string Nivel(Language i) => i switch
        {
            Language.En => "Level",
            Language.Fr => "Niveau",
            Language.Pt => "Nível",
            Language.Ru => "Уровень",
            _ => "Nivel",
        };

        /// <summary>The music button says what it DOES, not how it is.</summary>
        public static string ApagarMusica(Language i) => i switch
        {
            Language.En => "Turn music off",
            Language.Fr => "Couper la musique",
            Language.Pt => "Desligar a música",
            Language.Ru => "Выключить музыку",
            _ => "Apagar la música",
        };

        public static string EncenderMusica(Language i) => i switch
        {
            Language.En => "Turn music on",
            Language.Fr => "Activer la musique",
            Language.Pt => "Ligar a música",
            Language.Ru => "Включить музыку",
            _ => "Encender la música",
        };

        // ─── Graphics: the HD and 4K scenery packs ─────────────────────────────

        public static string Graficos(Language i) => i switch
        {
            Language.En => "Graphics",
            Language.Fr => "Graphismes",
            Language.Pt => "Gráficos",
            Language.Ru => "Графика",
            _ => "Gráficos",
        };

        /// <summary>Where the pack is chosen, which is the part nobody guesses.</summary>
        public static string PieGraficos(Language i) => i switch
        {
            Language.En => "Downloaded from Ankama's servers for your client's version. Choose the pack in the game's " +
                           "options, under “(Experimental) Texture packs for scenery”; it applies on the next map change.",
            Language.Fr => "Téléchargés depuis les serveurs d'Ankama pour la version de ton client. Choisis le pack dans " +
                           "les options du jeu, « (Expérimental) Packs de textures pour les décors » ; il s'applique " +
                           "au prochain changement de carte.",
            Language.Pt => "Baixados dos servidores da Ankama para a versão do seu cliente. O pacote é escolhido nas opções do jogo, " +
                           "em “(Experimental) Pacotes de texturas para os cenários”; vale a partir da próxima troca de mapa.",
            Language.Ru => "Скачиваются с серверов Ankama для версии вашего клиента. Пакет выбирается в настройках игры, в разделе «(Экспериментально) Пакеты текстур для окружения», и применяется при следующей смене карты.",
            _ => "Se descargan de los servidores de Ankama para la versión de tu cliente. El pack se elige en las " +
                 "opciones del juego, en «(Experimental) Packs de texturas para los entornos», y se aplica en el " +
                 "próximo cambio de mapa.",
        };

        public static string NombreDePack(Language i, Packs.TexturePack pack) => pack == Packs.TexturePack.Hd
            ? i switch
            {
                Language.En => "HD pack",
                Language.Pt => "Pacote HD",
                Language.Ru => "Пакет HD",
                _ => "Pack HD",
            }
            : i switch
            {
                Language.En => "4K pack",
                Language.Pt => "Pacote 4K",
                Language.Ru => "Пакет 4K",
                _ => "Pack 4K",
            };

        /// <summary>What the client itself says about each pack, shortened.</summary>
        public static string DescripcionDePack(Language i, Packs.TexturePack pack) => pack == Packs.TexturePack.Hd
            ? i switch
            {
                Language.En => "For mid-range configurations and resolutions up to 1920 × 1080.",
                Language.Fr => "Pour les configurations milieu de gamme et les résolutions jusqu'à 1920 × 1080.",
                Language.Pt => "Para configurações intermediárias e resoluções de até 1920 × 1080.",
                Language.Ru => "Для компьютеров среднего уровня и разрешений до 1920 × 1080.",
                _ => "Para configuraciones de gama media y resoluciones de hasta 1920 × 1080.",
            }
            : i switch
            {
                Language.En => "Only for recent configurations above 1920 × 1080. Not recommended for multi-accounting.",
                Language.Fr => "Uniquement pour les configurations récentes au-delà de 1920 × 1080. Vivement déconseillé en multi-compte.",
                Language.Pt => "Só para configurações recentes acima de 1920 × 1080. Nada recomendado para multiconta.",
                Language.Ru => "Только для современных компьютеров и разрешений выше 1920 × 1080. Не рекомендуется, если вы играете несколькими учетными записями.",
                _ => "Solo para configuraciones recientes por encima de 1920 × 1080. Nada recomendado en multicuenta.",
            };

        public static string EstadoDePack(Language i, Packs.PackStatus s) => s.State switch
        {
            Packs.PackState.NoClient => i switch
            {
                Language.En => "Dofus client not found",
                Language.Fr => "Client Dofus introuvable",
                Language.Pt => "Cliente do Dofus não encontrado",
                Language.Ru => "Клиент Dofus не найден",
                _ => "No se encuentra el cliente de Dofus",
            },
            Packs.PackState.NoVersion => i switch
            {
                Language.En => "The client's version file cannot be read",
                Language.Fr => "Le fichier de version du client est illisible",
                Language.Pt => "Não é possível ler o arquivo de versão do cliente",
                Language.Ru => "Не удается прочитать файл версии клиента",
                _ => "No se puede leer el fichero de versión del cliente",
            },
            Packs.PackState.Missing => i switch
            {
                Language.En => "Not installed",
                Language.Fr => "Non installé",
                Language.Pt => "Não instalado",
                Language.Ru => "Не установлен",
                _ => "Sin instalar",
            },
            Packs.PackState.Partial => i switch
            {
                Language.En => "Incomplete: resume to finish it",
                Language.Fr => "Incomplet : reprends pour le terminer",
                Language.Pt => "Incompleto: retome para terminar",
                Language.Ru => "Скачан не полностью: возобновите загрузку",
                _ => "A medias: reanuda para terminarlo",
            },
            Packs.PackState.Unverified when s.VerifiedVersion.Length > 0 => i switch
            {
                Language.En => $"Verified for {s.VerifiedVersion}; the client is now {s.ClientVersion}. Verify it again",
                Language.Fr => $"Vérifié pour {s.VerifiedVersion} ; le client est maintenant en {s.ClientVersion}. Vérifie-le à nouveau",
                Language.Pt => $"Verificado para a {s.VerifiedVersion}; o cliente agora é a {s.ClientVersion}. Verifique de novo",
                Language.Ru => $"Проверен для {s.VerifiedVersion}, а версия клиента теперь {s.ClientVersion}. Проверьте еще раз",
                _ => $"Verificado para la {s.VerifiedVersion}; el cliente ya es la {s.ClientVersion}. Vuelve a verificarlo",
            },
            Packs.PackState.Unverified => i switch
            {
                Language.En => $"On disk, not verified for {s.ClientVersion}",
                Language.Fr => $"Sur le disque, non vérifié pour {s.ClientVersion}",
                Language.Pt => $"No disco, sem verificar para a {s.ClientVersion}",
                Language.Ru => $"На диске, не проверен для {s.ClientVersion}",
                _ => $"En el disco, sin verificar para la {s.ClientVersion}",
            },
            _ => i switch
            {
                Language.En => $"Installed and verified for {s.ClientVersion}",
                Language.Fr => $"Installé et vérifié pour {s.ClientVersion}",
                Language.Pt => $"Instalado e verificado para a {s.ClientVersion}",
                Language.Ru => $"Установлен и проверен для {s.ClientVersion}",
                _ => $"Instalado y verificado para la {s.ClientVersion}",
            },
        };

        public static string ProgresoDePack(Language i, Packs.PackProgress p)
        {
            string percent = (p.Fraction * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + " %";
            return p.Phase switch
            {
                Packs.PackPhase.Manifest => i switch
                {
                    Language.En => "Reading Ankama's index… " + percent,
                    Language.Fr => "Lecture de l'index d'Ankama… " + percent,
                    Language.Pt => "Lendo o índice da Ankama… " + percent,
                    Language.Ru => "Чтение индекса Ankama… " + percent,
                    _ => "Leyendo el índice de Ankama… " + percent,
                },
                Packs.PackPhase.Checking => i switch
                {
                    Language.En => "Checking the files on disk… " + percent,
                    Language.Fr => "Vérification des fichiers présents… " + percent,
                    Language.Pt => "Verificando os arquivos do disco… " + percent,
                    Language.Ru => "Проверка файлов на диске… " + percent,
                    _ => "Comprobando los ficheros del disco… " + percent,
                },
                Packs.PackPhase.Downloading => i switch
                {
                    Language.En => $"Downloading… {percent} · {Tamano(p.Done)} of {Tamano(p.Total)} · {Tamano((long)p.BytesPerSecond)}/s",
                    Language.Fr => $"Téléchargement… {percent} · {Tamano(p.Done)} sur {Tamano(p.Total)} · {Tamano((long)p.BytesPerSecond)}/s",
                    Language.Pt => $"Baixando… {percent} · {Tamano(p.Done)} de {Tamano(p.Total)} · {Tamano((long)p.BytesPerSecond)}/s",
                    Language.Ru => $"Загрузка… {percent} · {Tamano(p.Done)} из {Tamano(p.Total)} · {Tamano((long)p.BytesPerSecond)}/с",
                    _ => $"Descargando… {percent} · {Tamano(p.Done)} de {Tamano(p.Total)} · {Tamano((long)p.BytesPerSecond)}/s",
                },
                _ => i switch
                {
                    Language.En => "Verifying… " + percent,
                    Language.Fr => "Vérification… " + percent,
                    Language.Pt => "Verificando… " + percent,
                    Language.Ru => "Проверка… " + percent,
                    _ => "Verificando… " + percent,
                },
            };
        }

        /// <summary>The main button of a pack says what it will do in the state it is in.</summary>
        public static string AccionDePack(Language i, Packs.PackState state) => state switch
        {
            Packs.PackState.Partial => i switch
            {
                Language.En => "Resume",
                Language.Fr => "Reprendre",
                Language.Pt => "Retomar",
                Language.Ru => "Возобновить",
                _ => "Reanudar",
            },
            Packs.PackState.Unverified or Packs.PackState.Installed => i switch
            {
                Language.En => "Verify",
                Language.Fr => "Vérifier",
                Language.Pt => "Verificar",
                Language.Ru => "Проверить",
                _ => "Verificar",
            },
            _ => i switch
            {
                Language.En => "Download",
                Language.Fr => "Télécharger",
                Language.Pt => "Baixar",
                Language.Ru => "Скачать",
                _ => "Descargar",
            },
        };

        public static string Cancelar(Language i) => i switch
        {
            Language.En => "Cancel",
            Language.Fr => "Annuler",
            Language.Pt => "Cancelar",
            Language.Ru => "Отмена",
            _ => "Cancelar",
        };

        public static string QuitarPack(Language i) => i switch
        {
            Language.En => "Remove",
            Language.Fr => "Supprimer",
            Language.Pt => "Remover",
            Language.Ru => "Удалить",
            _ => "Quitar",
        };

        public static string UsarPack(Language i) => i switch
        {
            Language.En => "Offer it to the game",
            Language.Fr => "Le proposer au jeu",
            Language.Pt => "Oferecer ao jogo",
            Language.Ru => "Предложить игре",
            _ => "Ofrecérselo al juego",
        };

        public static string PackEnPausa(Language i) => i switch
        {
            Language.En => "Paused. Resume continues where it stopped.",
            Language.Fr => "En pause. Reprendre continue là où il s'est arrêté.",
            Language.Pt => "Em pausa. Retomar continua de onde parou.",
            Language.Ru => "Пауза. Кнопка «Возобновить» продолжит с того же места.",
            _ => "En pausa. Reanudar sigue donde se quedó.",
        };

        public static string ConfirmarQuitarPack(Language i, Packs.TexturePack pack, long? size)
        {
            string name = NombreDePack(i, pack);
            string frees = size is long bytes ? " (" + Tamano(bytes) + ")" : "";
            return i switch
            {
                Language.En => $"Remove the {name}{frees}? You can download it again later.",
                Language.Fr => $"Supprimer le {name}{frees} ? Tu pourras le télécharger à nouveau plus tard.",
                Language.Pt => $"Remover o {name}{frees}? Você pode baixá-lo de novo depois.",
                Language.Ru => $"Удалить {name}{frees}? Позже его можно скачать снова.",
                _ => $"¿Quitar el {name}{frees}? Se puede volver a descargar más adelante.",
            };
        }

        /// <summary>Why a pack operation stopped, in words the player can act on.</summary>
        public static string ErrorDePack(Language i, Packs.PackException e) => e.Error switch
        {
            Packs.PackError.NoClient => i switch
            {
                Language.En => $"{ClientInstallation.ExecutableName} was not found. Choose where the client is first.",
                Language.Fr => $"{ClientInstallation.ExecutableName} est introuvable. Indique d'abord où est le client.",
                Language.Pt => $"{ClientInstallation.ExecutableName} não foi encontrado. Escolha primeiro onde está o cliente.",
                Language.Ru => $"Файл {ClientInstallation.ExecutableName} не найден. Сначала укажите, где находится клиент.",
                _ => $"No se encuentra {ClientInstallation.ExecutableName}. Elige primero dónde está el cliente.",
            },
            Packs.PackError.NoVersion => i switch
            {
                Language.En => $"The client's version cannot be read ({e.Detail}), so the pack cannot be matched to it. Nothing was downloaded.",
                Language.Fr => $"Impossible de lire la version du client ({e.Detail}) : le pack ne peut pas lui être associé. Rien n'a été téléchargé.",
                Language.Pt => $"Não é possível ler a versão do cliente ({e.Detail}), então não há com o que associar o pacote. Nada foi baixado.",
                Language.Ru => $"Не удается прочитать версию клиента ({e.Detail}), поэтому подобрать пакет нельзя. Ничего не скачано.",
                _ => $"No se puede leer la versión del cliente ({e.Detail}), así que no hay con qué casar el pack. No se ha descargado nada.",
            },
            Packs.PackError.ManifestUnavailable => i switch
            {
                Language.En => $"Ankama's servers did not give the index for this client version ({e.Detail}). Nothing was downloaded.",
                Language.Fr => $"Les serveurs d'Ankama n'ont pas fourni l'index de cette version du client ({e.Detail}). Rien n'a été téléchargé.",
                Language.Pt => $"Os servidores da Ankama não forneceram o índice desta versão do cliente ({e.Detail}). Nada foi baixado.",
                Language.Ru => $"Серверы Ankama не выдали индекс для этой версии клиента ({e.Detail}). Ничего не скачано.",
                _ => $"Los servidores de Ankama no han dado el índice de esta versión del cliente ({e.Detail}). No se ha descargado nada.",
            },
            Packs.PackError.ManifestCorrupt or Packs.PackError.FragmentMissing or Packs.PackError.BadManifest => i switch
            {
                Language.En => $"Ankama's index for this client version cannot be used ({e.Detail}).",
                Language.Fr => $"L'index d'Ankama pour cette version du client est inutilisable ({e.Detail}).",
                Language.Pt => $"O índice da Ankama para esta versão do cliente não pode ser usado ({e.Detail}).",
                Language.Ru => $"Индекс Ankama для этой версии клиента непригоден ({e.Detail}).",
                _ => $"El índice de Ankama para esta versión del cliente no sirve ({e.Detail}).",
            },
            Packs.PackError.ClientRunning => i switch
            {
                Language.En => "Close Dofus first: the game keeps the texture files open.",
                Language.Fr => "Ferme d'abord Dofus : le jeu garde les fichiers de textures ouverts.",
                Language.Pt => "Feche o Dofus antes: o jogo mantém os arquivos de textura abertos.",
                Language.Ru => "Сначала закройте Dofus: игра держит файлы текстур открытыми.",
                _ => "Cierra antes Dofus: el juego tiene abiertos los ficheros de texturas.",
            },
            Packs.PackError.NotEnoughSpace => i switch
            {
                Language.En => $"Not enough disk space: {Tamano(e.Needed)} needed, {Tamano(e.Free)} free.",
                Language.Fr => $"Pas assez d'espace disque : {Tamano(e.Needed)} nécessaires, {Tamano(e.Free)} libres.",
                Language.Pt => $"Não há espaço no disco: são necessários {Tamano(e.Needed)} e há {Tamano(e.Free)} livres.",
                Language.Ru => $"Не хватает места на диске: нужно {Tamano(e.Needed)}, свободно {Tamano(e.Free)}.",
                _ => $"No hay sitio en el disco: hacen falta {Tamano(e.Needed)} y hay {Tamano(e.Free)} libres.",
            },
            Packs.PackError.VerifyFailed => i switch
            {
                Language.En => $"{e.Detail} did not match Ankama's hash and will be downloaded again. Press Resume.",
                Language.Fr => $"{e.Detail} ne correspond pas à l'empreinte d'Ankama et sera retéléchargé. Appuie sur Reprendre.",
                Language.Pt => $"{e.Detail} não confere com o hash da Ankama e será baixado de novo. Clique em Retomar.",
                Language.Ru => $"{e.Detail} не совпадает с хешем Ankama и будет скачан заново. Нажмите «Возобновить».",
                _ => $"{e.Detail} no cuadra con la huella de Ankama y se volverá a descargar. Pulsa Reanudar.",
            },
            Packs.PackError.DiskError => i switch
            {
                Language.En => $"Could not write to the disk: {e.Detail}",
                Language.Fr => $"Impossible d'écrire sur le disque : {e.Detail}",
                Language.Pt => $"Não foi possível gravar no disco: {e.Detail}",
                Language.Ru => $"Не удалось записать на диск: {e.Detail}",
                _ => $"No se ha podido escribir en el disco: {e.Detail}",
            },
            _ => i switch
            {
                Language.En => $"The download stopped after several attempts ({e.Detail}). Resume continues where it stopped.",
                Language.Fr => $"Le téléchargement s'est arrêté après plusieurs essais ({e.Detail}). Reprendre continue là où il s'est arrêté.",
                Language.Pt => $"O download parou depois de várias tentativas ({e.Detail}). Retomar continua de onde parou.",
                Language.Ru => $"Загрузка остановилась после нескольких попыток ({e.Detail}). Кнопка «Возобновить» продолжит с того же места.",
                _ => $"La descarga se ha parado tras varios intentos ({e.Detail}). Reanudar sigue donde se quedó.",
            },
        };

        // ─── The client's path ──────────────────────────────────────────────────

        public static string ClientMoved(Language i) => i switch
        {
            Language.En => $"{ClientInstallation.ExecutableName} is no longer where it was left — choose where it is",
            Language.Fr => $"{ClientInstallation.ExecutableName} n'est plus là où il était — indique où il est",
            Language.Pt => $"{ClientInstallation.ExecutableName} não está mais onde estava — escolha onde ele está",
            Language.Ru => $"Файла {ClientInstallation.ExecutableName} больше нет на прежнем месте — укажите, где он",
            _ => $"{ClientInstallation.ExecutableName} ya no está donde se dejó — elige dónde está",
        };

        public static string ClientNotFound(Language i) => i switch
        {
            Language.En => $"{ClientInstallation.ExecutableName} cannot be found — choose where it is",
            Language.Fr => $"{ClientInstallation.ExecutableName} est introuvable — indique où il est",
            Language.Pt => $"{ClientInstallation.ExecutableName} não foi encontrado — escolha onde ele está",
            Language.Ru => $"Файл {ClientInstallation.ExecutableName} не найден — укажите, где он",
            _ => $"No se encuentra {ClientInstallation.ExecutableName} — elige dónde está",
        };

        public static string WhereIsTheClient(Language i) => i switch
        {
            Language.En => "Where is the Dofus client?",
            Language.Fr => "Où est le client Dofus ?",
            Language.Pt => "Onde está o cliente do Dofus?",
            Language.Ru => "Где находится клиент Dofus?",
            _ => "¿Dónde está el cliente de Dofus?",
        };

        // ─── Signing in through the website ─────────────────────────────────────
        //
        // Both what the launcher says when the sign-in fails and the page the browser is left on
        // afterwards: that page is the launcher talking too, so it speaks the launcher's language.

        public static string NoRefreshToken(Language i) => i switch
        {
            Language.En => "There is no refresh token to use.",
            Language.Fr => "Il n'y a aucun jeton de renouvellement à utiliser.",
            Language.Pt => "Não há token de renovação para usar.",
            Language.Ru => "Нет токена обновления, который можно использовать.",
            _ => "No hay vale de renovación que usar.",
        };

        public static string WebTimedOut(Language i) => i switch
        {
            Language.En => "Timed out waiting for the website.",
            Language.Fr => "Le délai d'attente du site web est dépassé.",
            Language.Pt => "O tempo de espera pelo site se esgotou.",
            Language.Ru => "Сайт не ответил вовремя.",
            _ => "Se ha agotado el tiempo esperando a la web.",
        };

        public static string WebRefused(Language i, string error) => i switch
        {
            Language.En => $"The website refused the sign-in: {error}",
            Language.Fr => $"Le site web a refusé la connexion : {error}",
            Language.Pt => $"O site recusou a entrada: {error}",
            Language.Ru => $"Сайт отказал во входе: {error}",
            _ => $"La web ha rechazado la entrada: {error}",
        };

        public static string WebAnswerNotOurs(Language i) => i switch
        {
            Language.En => "The answer does not belong to this request.",
            Language.Fr => "La réponse ne correspond pas à cette demande.",
            Language.Pt => "A resposta não corresponde a este pedido.",
            Language.Ru => "Ответ не относится к этому запросу.",
            _ => "La respuesta no corresponde a esta petición.",
        };

        public static string WebStatus(Language i, int status) => i switch
        {
            Language.En => $"The website answered {status} when asked for the tokens.",
            Language.Fr => $"Le site web a répondu {status} à la demande des jetons.",
            Language.Pt => $"O site respondeu {status} ao pedir os tokens.",
            Language.Ru => $"На запрос токенов сайт ответил {status}.",
            _ => $"La web ha contestado {status} al pedir los vales.",
        };

        public static string WebNoAccessToken(Language i) => i switch
        {
            Language.En => "The website returned no access token.",
            Language.Fr => "Le site web n'a renvoyé aucun jeton d'accès.",
            Language.Pt => "O site não devolveu nenhum token de acesso.",
            Language.Ru => "Сайт не вернул токен доступа.",
            _ => "La web no ha devuelto ningún vale de acceso.",
        };

        public static string WebUnreadable(Language i) => i switch
        {
            Language.En => "The website answered something that cannot be understood.",
            Language.Fr => "Le site web a répondu quelque chose d'incompréhensible.",
            Language.Pt => "O site respondeu algo que não dá para entender.",
            Language.Ru => "Ответ сайта не удалось разобрать.",
            _ => "La web ha contestado algo que no se entiende.",
        };

        public static string BrowserFailed(Language i, string error) => i switch
        {
            Language.En => $"Could not open the browser: {error}",
            Language.Fr => $"Impossible d'ouvrir le navigateur : {error}",
            Language.Pt => $"Não foi possível abrir o navegador: {error}",
            Language.Ru => $"Не удалось открыть браузер: {error}",
            _ => $"No se ha podido abrir el navegador: {error}",
        };

        public static string PageFailedTitle(Language i) => i switch
        {
            Language.En => "Could not sign in",
            Language.Fr => "Connexion impossible",
            Language.Pt => "Não foi possível entrar",
            Language.Ru => "Не удалось войти",
            _ => "No se ha podido entrar",
        };

        public static string PageUnexpectedTitle(Language i) => i switch
        {
            Language.En => "Unexpected answer",
            Language.Fr => "Réponse inattendue",
            Language.Pt => "Resposta inesperada",
            Language.Ru => "Неожиданный ответ",
            _ => "Respuesta inesperada",
        };

        public static string PageUnexpectedDetail(Language i) => i switch
        {
            Language.En => "The request identifier does not match.",
            Language.Fr => "L'identifiant de la demande ne correspond pas.",
            Language.Pt => "O identificador do pedido não coincide.",
            Language.Ru => "Идентификатор запроса не совпадает.",
            _ => "El identificador de la petición no coincide.",
        };

        public static string PageDoneTitle(Language i) => i switch
        {
            Language.En => "Done",
            Language.Fr => "C'est fait",
            Language.Pt => "Pronto",
            Language.Ru => "Готово",
            _ => "Ya está",
        };

        public static string PageDoneDetail(Language i) => i switch
        {
            Language.En => "You can close this tab and go back to the launcher.",
            Language.Fr => "Tu peux fermer cet onglet et revenir au lanceur.",
            Language.Pt => "Você pode fechar esta aba e voltar ao launcher.",
            Language.Ru => "Можете закрыть эту вкладку и вернуться в лаунчер.",
            _ => "Puedes cerrar esta pestaña y volver al lanzador.",
        };

        // ─── The 2026 interface: headings and the lines under them ─────────────

        private static string T(Language i, string es, string en, string fr, string pt, string ru) => i switch
        {
            Language.En => en,
            Language.Fr => fr,
            Language.Pt => pt,
            Language.Ru => ru,
            _ => es,
        };

        /// <summary>An all-capitals label of the shared catalogue, as a heading is written: "INICIAR SESIÓN" is "Iniciar sesión".</summary>
        public static string Frase(string texto)
        {
            string t = (texto ?? "").Trim();
            if (t.Length == 0) return t;
            var c = System.Globalization.CultureInfo.CurrentCulture;
            string lower = t.ToLower(c);
            int first = 0;
            while (first < lower.Length && !char.IsLetter(lower[first])) first++;
            if (first >= lower.Length) return lower;
            return lower.Substring(0, first) + char.ToUpper(lower[first], c) + lower.Substring(first + 1);
        }

        public static string TuEquipo(Language i) => T(i, "Tu equipo", "Your team", "Ton équipe", "Sua equipe", "Ваша команда");
        public static string SinCuentas(Language i) => T(i, "Aún no hay cuentas", "No accounts yet", "Aucun compte pour l'instant", "Ainda não há contas", "Учетных записей пока нет");
        public static string AnadirCuenta(Language i) => T(i, "Añadir otra cuenta", "Add another account", "Ajouter un autre compte", "Adicionar outra conta", "Добавить учетную запись");
        public static string PrimeraCuenta(Language i) => T(i, "AÑADIR UNA CUENTA", "ADD AN ACCOUNT", "AJOUTER UN COMPTE", "ADICIONAR UMA CONTA", "ДОБАВИТЬ УЧЕТНУЮ ЗАПИСЬ");

        public static string TituloCuentas(Language i) => T(i, "Añade una cuenta", "Add an account", "Ajoute un compte", "Adicione uma conta", "Добавьте учетную запись");
        public static string IntroCuentas(Language i)
            => T(i, "Entra con una cuenta de este servidor o crea una nueva. El equipo admite hasta 8.",
                    "Log in with an account on this server or create a new one. The team holds up to 8.",
                    "Connecte-toi avec un compte de ce serveur ou crées-en un. L'équipe en accepte jusqu'à 8.",
                    "Entre com uma conta deste servidor ou crie uma nova. A equipe aceita até 8.",
                    "Войдите с учетной записью этого сервера или создайте новую. В команде помещается до 8.");
        public static string PieCuentas(Language i)
            => T(i, "La sesión de cada cuenta se guarda cifrada en este equipo. La contraseña no se guarda.",
                    "Each account's session is stored encrypted on this computer. The password is not stored.",
                    "La session de chaque compte est enregistrée chiffrée sur cet ordinateur. Le mot de passe ne l'est pas.",
                    "A sessão de cada conta fica salva criptografada neste computador. A senha não é salva.",
                    "Сеанс каждой учетной записи хранится на этом компьютере в зашифрованном виде. Пароль не хранится.");

        public static string General(Language i) => T(i, "General", "General", "Général", "Geral", "Общие");
        public static string DescGeneral(Language i)
            => T(i, "El idioma del launcher y el del juego.", "The launcher's language and the game's.", "La langue du lanceur et celle du jeu.",
                    "O idioma do launcher e o do jogo.",
                    "Язык лаунчера и язык игры.");
        public static string DescCliente(Language i)
            => T(i, "El Dofus 3.6 que se abre al jugar.", "The Dofus 3.6 that opens when you play.", "Le Dofus 3.6 qui s'ouvre quand tu joues.",
                    "O Dofus 3.6 que abre ao jogar.",
                    "Dofus 3.6, который открывается для игры.");
        public static string DescServidor(Language i)
            => T(i, "Dónde está el servidor al que se conecta el juego.", "Where the server the game connects to is.", "Où se trouve le serveur auquel le jeu se connecte.",
                    "Onde está o servidor ao qual o jogo se conecta.",
                    "Где находится сервер, к которому подключается игра.");

        public static string Caducada(Language i) => T(i, "SESIÓN CADUCADA", "SESSION EXPIRED", "SESSION EXPIRÉE", "SESSÃO EXPIRADA", "СЕАНС ИСТЕК");

        public static string Estado(Language i, bool enLinea)
            => enLinea ? T(i, "Servidor en línea", "Server online", "Serveur en ligne", "Servidor online", "Сервер в сети")
                       : T(i, "Servidor sin conexión", "Server offline", "Serveur hors ligne", "Servidor offline", "Сервер не в сети");

        /// <summary>The launcher's language as a dropdown line: its own name, whatever the launcher is in.</summary>
        public static string NombreDelIdioma(Language i) => i switch
        {
            Language.En => "English",
            Language.Fr => "Français",
            Language.Pt => "Português (Brasil)",
            Language.Ru => "Русский",
            _ => "Español",
        };

        /// <summary>A size the way a player reads it.</summary>
        public static string Tamano(long bytes)
        {
            var c = System.Globalization.CultureInfo.InvariantCulture;
            return bytes switch
            {
                >= 1L << 30 => (bytes / (double)(1L << 30)).ToString("0.0", c) + " GB",
                >= 1L << 20 => (bytes / (double)(1L << 20)).ToString("0.0", c) + " MB",
                >= 1L << 10 => (bytes / (double)(1L << 10)).ToString("0", c) + " KB",
                _ => bytes + " B",
            };
        }

        // ─── News ───────────────────────────────────────────────────────────────

        public static string Noticias(Language i) => i switch
        {
            Language.En => "NEWS",
            Language.Fr => "ACTUALITÉS",
            Language.Pt => "NOVIDADES",
            Language.Ru => "НОВОСТИ",
            _ => "NOTICIAS",
        };

        public static string UltimaVersion(Language i) => i switch
        {
            Language.En => "LATEST RELEASE",
            Language.Fr => "DERNIÈRE VERSION",
            Language.Pt => "ÚLTIMA VERSÃO",
            Language.Ru => "ПОСЛЕДНЯЯ ВЕРСИЯ",
            _ => "ÚLTIMA VERSIÓN",
        };

        public static string HojaDeRuta(Language i) => i switch
        {
            Language.En => "ROADMAP",
            Language.Fr => "FEUILLE DE ROUTE",
            Language.Pt => "ROTEIRO",
            Language.Ru => "ПЛАН РАБОТ",
            _ => "HOJA DE RUTA",
        };

        public static string DescHojaDeRuta(Language i) => i switch
        {
            Language.En => "What has just landed, what is being done and what comes next.",
            Language.Fr => "Ce qui vient d'arriver, ce qui est en cours et ce qui suit.",
            Language.Pt => "O que acabou de chegar, o que está em andamento e o que vem a seguir.",
            Language.Ru => "Что уже готово, что делается сейчас и что будет дальше.",
            _ => "Lo que acaba de llegar, lo que está en marcha y lo que viene.",
        };

        public static string VerVersion(Language i) => i switch
        {
            Language.En => "View release",
            Language.Fr => "Voir la version",
            Language.Pt => "Ver versão",
            Language.Ru => "Открыть версию",
            _ => "Ver versión",
        };

        public static string PidiendoNotas(Language i) => i switch
        {
            Language.En => "Checking for the latest release…",
            Language.Fr => "Recherche de la dernière version…",
            Language.Pt => "Buscando a última versão…",
            Language.Ru => "Поиск последней версии…",
            _ => "Buscando la última versión…",
        };

        public static string NotasGuardadas(Language i) => i switch
        {
            Language.En => "The update repository could not be reached: this is the copy saved last time.",
            Language.Fr => "Le dépôt de mises à jour est injoignable : voici la copie gardée la dernière fois.",
            Language.Pt => "Não foi possível acessar o repositório de atualizações: esta é a cópia guardada da última vez.",
            Language.Ru => "Репозиторий обновлений недоступен: это копия, сохраненная в прошлый раз.",
            _ => "No se pudo acceder al repositorio de actualizaciones: es la copia guardada la última vez.",
        };

        public static string SinNotas(Language i) => i switch
        {
            Language.En => "The update repository could not be reached and there is no saved copy yet. Try again in a while.",
            Language.Fr => "Le dépôt de mises à jour est injoignable et aucune copie n'est encore gardée. Réessayez plus tard.",
            Language.Pt => "Não foi possível acessar o repositório de atualizações e ainda não há cópia guardada. Tente de novo mais tarde.",
            Language.Ru => "Репозиторий обновлений недоступен, а сохраненной копии еще нет. Попробуйте позже.",
            _ => "No se pudo acceder al repositorio de actualizaciones y aún no hay copia guardada. Prueba dentro de un rato.",
        };

        public static string NotasVacias(Language i) => i switch
        {
            Language.En => "This release has no notes.",
            Language.Fr => "Cette version n'a pas de notes.",
            Language.Pt => "Esta versão não tem notas.",
            Language.Ru => "У этой версии нет описания.",
            _ => "Esta versión no trae notas.",
        };

        public static string Publicada(Language i, DateTime cuando)
        {
            var cultura = System.Globalization.CultureInfo.GetCultureInfo(i switch
            {
                Language.En => "en-GB",
                Language.Fr => "fr-FR",
                Language.Pt => "pt-BR",
                Language.Ru => "ru-RU",
                _ => "es-ES",
            });
            string formato = i is Language.Es or Language.Pt ? "d 'de' MMMM 'de' yyyy" : i == Language.Ru ? "d MMMM yyyy 'г.'" : "d MMMM yyyy";
            string fecha = cuando.ToLocalTime().ToString(formato, cultura);
            return i switch
            {
                Language.En => "Published " + fecha,
                Language.Fr => "Publiée le " + fecha,
                Language.Pt => "Publicada em " + fecha,
                Language.Ru => "Опубликовано " + fecha,
                _ => "Publicada el " + fecha,
            };
        }

        public static string VersionInstalada(Language i, string version) => i switch
        {
            Language.En => "You have " + version,
            Language.Fr => "Vous avez la " + version,
            Language.Pt => "Você tem a " + version,
            Language.Ru => "У вас " + version,
            _ => "Tienes la " + version,
        };

        public static string EstadoHojaDeRuta(Language i, News.RoadmapState estado) => (estado, i) switch
        {
            (News.RoadmapState.Done, Language.En) => "DONE",
            (News.RoadmapState.Done, Language.Fr) => "FAIT",
            (News.RoadmapState.Done, Language.Pt) => "FEITO",
            (News.RoadmapState.Done, Language.Ru) => "ГОТОВО",
            (News.RoadmapState.Done, _) => "HECHO",
            (News.RoadmapState.Now, Language.En) => "IN PROGRESS",
            (News.RoadmapState.Now, Language.Fr) => "EN COURS",
            (News.RoadmapState.Now, Language.Pt) => "EM ANDAMENTO",
            (News.RoadmapState.Now, Language.Ru) => "В РАБОТЕ",
            (News.RoadmapState.Now, _) => "EN CURSO",
            (_, Language.En) => "NEXT",
            (_, Language.Fr) => "À VENIR",
            (_, Language.Pt) => "PRÓXIMO",
            (_, Language.Ru) => "ДАЛЕЕ",
            _ => "PRÓXIMO",
        };
    }
}
