using System.Collections.Generic;

namespace JondoFix
{
    /// <summary>
    /// The kama exchange's own panels (<see cref="NativeBakPortal"/>) in the five languages of the client, by their French text.
    /// Its words where it has them: «Collect» is its text 1092500, the exchange its 1094635, the bank its 1093272.
    /// </summary>
    internal static class NativeBakTexts
    {
        private static readonly string[] Languages = { "en", "es", "pt", "de" };

        internal static string For(string language, string french, params object[] values)
        {
            string text = french;
            if (language != "fr" && Rows.TryGetValue(french, out var row))
            {
                int at = System.Array.IndexOf(Languages, language);
                text = row[at < 0 ? 0 : at];
            }
            return values.Length == 0 ? text : string.Format(text, values);
        }

        internal static readonly Dictionary<string, string[]> Rows = new Dictionary<string, string[]>
        {
            ["RÉCUPÉRER"] = new[]
            {
                "COLLECT",
                "RECUPERAR",
                "RECUPERAR",
                "ABHOLEN",
            },
            ["COURS DE L'OGRINE"] = new[]
            {
                "OGRINE RATES",
                "COTIZACIÓN DE LA OGRINA",
                "COTAÇÃO DA OGRINA",
                "OGRINENKURS",
            },
            ["MA BANQUE KAMAS / OGRINES"] = new[]
            {
                "MY KAMAS / OGRINES BANK",
                "MI BANCO DE KAMAS / OGRINAS",
                "MEU BANCO DE KAMAS / OGRINAS",
                "MEINE KAMA- / OGRINENBANK",
            },
            ["ACTUALISER"] = new[]
            {
                "REFRESH",
                "ACTUALIZAR",
                "ATUALIZAR",
                "AKTUALISIEREN",
            },
            ["RETOUR À LA BOURSE"] = new[]
            {
                "BACK TO THE EXCHANGE",
                "VOLVER A LA BOLSA",
                "VOLTAR À BOLSA",
                "ZURÜCK ZUR BÖRSE",
            },
            ["Lecture du marché de notre serveur…"] = new[]
            {
                "Reading our server's market…",
                "Leyendo el mercado de nuestro servidor…",
                "Lendo o mercado do nosso servidor…",
                "Der Markt unseres Servers wird gelesen …",
            },
            ["CONFIRMER L'OPÉRATION"] = new[]
            {
                "CONFIRM THE OPERATION",
                "CONFIRMAR LA OPERACIÓN",
                "CONFIRMAR A OPERAÇÃO",
                "VORGANG BESTÄTIGEN",
            },
            ["CONFIRMER"] = new[]
            {
                "CONFIRM",
                "CONFIRMAR",
                "CONFIRMAR",
                "BESTÄTIGEN",
            },
            ["ANNULER"] = new[]
            {
                "CANCEL",
                "CANCELAR",
                "CANCELAR",
                "ABBRECHEN",
            },
            ["Votre session a expiré. Reconnectez-vous au serveur privé."] = new[]
            {
                "Your session has expired. Log back in to the private server.",
                "Tu sesión ha caducado. Vuelve a conectarte al servidor privado.",
                "Sua sessão expirou. Conecte-se de novo ao servidor privado.",
                "Eure Sitzung ist abgelaufen. Meldet euch wieder am privaten Server an.",
            },
            ["Actualisation des données de notre serveur…"] = new[]
            {
                "Refreshing our server's data…",
                "Actualizando los datos de nuestro servidor…",
                "Atualizando os dados do nosso servidor…",
                "Die Daten unseres Servers werden aktualisiert …",
            },
            ["Transférer {0} kamas de la réserve dans votre banque ?"] = new[]
            {
                "Transfer {0} kamas from the reserve to your bank?",
                "¿Transferir {0} kamas de la reserva a tu banco?",
                "Transferir {0} kamas da reserva para o seu banco?",
                "{0} Kamas aus der Reserve in eure Bank übertragen?",
            },
            ["Session boutique expirée. Reconnectez-vous."] = new[]
            {
                "Shop session expired. Log back in.",
                "La sesión de la tienda ha caducado. Vuelve a conectarte.",
                "A sessão da loja expirou. Conecte-se de novo.",
                "Die Shop-Sitzung ist abgelaufen. Meldet euch wieder an.",
            },
            ["Connectez-vous avec un personnage actif sur votre serveur privé pour utiliser la Bourse."] = new[]
            {
                "Log in with a character on your private server to use the Exchange.",
                "Conéctate con un personaje en tu servidor privado para usar la bolsa.",
                "Conecte-se com um personagem no seu servidor privado para usar a Bolsa.",
                "Meldet euch mit einem Charakter auf eurem privaten Server an, um die Börse zu nutzen.",
            },
            ["Impossible de charger les données du serveur privé ({0})."] = new[]
            {
                "The private server's data could not be loaded ({0}).",
                "No se han podido cargar los datos del servidor privado ({0}).",
                "Não foi possível carregar os dados do servidor privado ({0}).",
                "Die Daten des privaten Servers konnten nicht geladen werden ({0}).",
            },
            ["Données de la Bourse indisponibles ({0})."] = new[]
            {
                "Exchange data unavailable ({0}).",
                "Datos de la bolsa no disponibles ({0}).",
                "Dados da Bolsa indisponíveis ({0}).",
                "Börsendaten nicht verfügbar ({0}).",
            },
            ["Le cours dépend des offres déposées par les joueurs du serveur."] = new[]
            {
                "The rate depends on the offers made by the server's players.",
                "La cotización depende de las ofertas de los jugadores del servidor.",
                "A cotação depende das ofertas feitas pelos jogadores do servidor.",
                "Der Kurs hängt von den Angeboten der Spieler des Servers ab.",
            },
            ["Les montants ci-dessous proviennent exclusivement du marché local."] = new[]
            {
                "The amounts below come from the local market only.",
                "Los importes de abajo proceden solo del mercado local.",
                "Os valores abaixo vêm somente do mercado local.",
                "Die Beträge unten stammen ausschließlich vom lokalen Markt.",
            },
            ["ACHETER DES OGRINES"] = new[]
            {
                "BUY OGRINES",
                "COMPRAR OGRINAS",
                "COMPRAR OGRINAS",
                "OGRINEN KAUFEN",
            },
            ["VENDRE DES OGRINES"] = new[]
            {
                "SELL OGRINES",
                "VENDER OGRINAS",
                "VENDER OGRINAS",
                "OGRINEN VERKAUFEN",
            },
            ["COURS MOYEN"] = new[]
            {
                "AVERAGE RATE",
                "COTIZACIÓN MEDIA",
                "COTAÇÃO MÉDIA",
                "DURCHSCHNITTSKURS",
            },
            ["COURS DE L'OGRINE • 30 DERNIERS JOURS"] = new[]
            {
                "OGRINE RATES • LAST 30 DAYS",
                "COTIZACIÓN DE LA OGRINA • ÚLTIMOS 30 DÍAS",
                "COTAÇÃO DA OGRINA • ÚLTIMOS 30 DIAS",
                "OGRINENKURS • LETZTE 30 TAGE",
            },
            ["{0} • {1} échange(s) • {2} OG"] = new[]
            {
                "{0} • {1} trade(s) • {2} OG",
                "{0} • {1} intercambio(s) • {2} OG",
                "{0} • {1} troca(s) • {2} OG",
                "{0} • {1} Handel • {2} OG",
            },
            ["Aucun échange sur cette période. Il n'existe pas encore de cours historique."] = new[]
            {
                "No trade in this period. There is no past rate yet.",
                "Ningún intercambio en este periodo. Todavía no hay cotización histórica.",
                "Nenhuma troca neste período. Ainda não há cotação histórica.",
                "Kein Handel in diesem Zeitraum. Es gibt noch keinen Kursverlauf.",
            },
            ["Les taux varient selon les offres disponibles. Aucun cours fictif n'est injecté."] = new[]
            {
                "Rates change with the offers available. No made-up rate is added.",
                "La cotización varía según las ofertas disponibles. No se añade ninguna inventada.",
                "As cotações variam conforme as ofertas disponíveis. Nenhuma é inventada.",
                "Die Kurse ändern sich mit den verfügbaren Angeboten. Es wird kein erfundener Kurs hinzugefügt.",
            },
            ["OFFRE N°{0} • VENTE DE KAMAS"] = new[]
            {
                "OFFER NO. {0} • SELLING KAMAS",
                "OFERTA N.º {0} • VENTA DE KAMAS",
                "OFERTA N.º {0} • VENDA DE KAMAS",
                "ANGEBOT NR. {0} • VERKAUF VON KAMAS",
            },
            ["OFFRE N°{0} • VENTE D'OGRINES"] = new[]
            {
                "OFFER NO. {0} • SELLING OGRINES",
                "OFERTA N.º {0} • VENTA DE OGRINAS",
                "OFERTA N.º {0} • VENDA DE OGRINAS",
                "ANGEBOT NR. {0} • VERKAUF VON OGRINEN",
            },
            ["{0} kamas restants • {1}"] = new[]
            {
                "{0} kamas left • {1}",
                "Quedan {0} kamas • {1}",
                "{0} kamas restantes • {1}",
                "Noch {0} Kamas • {1}",
            },
            ["{0} ogrines restantes • {1}"] = new[]
            {
                "{0} ogrines left • {1}",
                "Quedan {0} ogrinas • {1}",
                "{0} ogrinas restantes • {1}",
                "Noch {0} Ogrinen • {1}",
            },
            ["EN COURS"] = new[]
            {
                "ACTIVE",
                "EN CURSO",
                "EM ANDAMENTO",
                "LAUFEND",
            },
            ["TERMINÉE"] = new[]
            {
                "SOLD",
                "TERMINADA",
                "CONCLUÍDA",
                "ABGESCHLOSSEN",
            },
            ["ANNULÉE"] = new[]
            {
                "CANCELLED",
                "CANCELADA",
                "CANCELADA",
                "ABGEBROCHEN",
            },
            ["ANNULER L'OFFRE"] = new[]
            {
                "CANCEL THE OFFER",
                "CANCELAR LA OFERTA",
                "CANCELAR A OFERTA",
                "ANGEBOT ABBRECHEN",
            },
            ["MA BANQUE DOFUS"] = new[]
            {
                "MY DOFUS BANK",
                "MI BANCO DOFUS",
                "MEU BANCO DOFUS",
                "MEINE DOFUS-BANK",
            },
            ["Soldes et offres de votre compte sur le serveur connecté uniquement."] = new[]
            {
                "Your account's balances and offers on this server only.",
                "Saldos y ofertas de tu cuenta solo en este servidor.",
                "Saldos e ofertas da sua conta somente neste servidor.",
                "Guthaben und Angebote eures Accounts, nur auf diesem Server.",
            },
            ["Les Kamas obtenus à la Bourse sont à récupérer avant de pouvoir les jouer."] = new[]
            {
                "Kamas won in the Exchange have to be collected into your bank before you can use them.",
                "Los kamas obtenidos en la bolsa hay que recuperarlos en el banco antes de poder usarlos.",
                "Os kamas obtidos na Bolsa precisam ser recuperados no banco antes de poder usá-los.",
                "An der Börse erworbene Kamas müssen erst in eure Bank abgeholt werden, bevor ihr sie nutzen könnt.",
            },
            ["KAMAS À ENVOYER EN JEU"] = new[]
            {
                "KAMAS TO COLLECT",
                "KAMAS POR RECUPERAR",
                "KAMAS A RECUPERAR",
                "KAMAS ZUM ABHOLEN",
            },
            ["KAMAS SUR LE PERSONNAGE"] = new[]
            {
                "KAMAS ON THE CHARACTER",
                "KAMAS DEL PERSONAJE",
                "KAMAS DO PERSONAGEM",
                "KAMAS DES CHARAKTERS",
            },
            ["GÉRER MES KAMAS"] = new[]
            {
                "MANAGE MY KAMAS",
                "GESTIONAR MIS KAMAS",
                "GERENCIAR MEUS KAMAS",
                "MEINE KAMAS VERWALTEN",
            },
            ["Transférez les kamas de la réserve dans votre banque, ou ajoutez des fonds à votre réserve de Bourse."] = new[]
            {
                "Transfer the reserve's kamas to your bank, or add funds to your Exchange reserve.",
                "Transfiere los kamas de la reserva a tu banco o añade fondos a tu reserva de la bolsa.",
                "Transfira os kamas da reserva para o seu banco ou adicione fundos à sua reserva da Bolsa.",
                "Übertragt die Kamas der Reserve in eure Bank oder zahlt in eure Börsenreserve ein.",
            },
            ["MONTANT EN KAMAS"] = new[]
            {
                "AMOUNT IN KAMAS",
                "CANTIDAD EN KAMAS",
                "VALOR EM KAMAS",
                "BETRAG IN KAMAS",
            },
            ["VERS LA BANQUE"] = new[]
            {
                "TO THE BANK",
                "AL BANCO",
                "PARA O BANCO",
                "IN DIE BANK",
            },
            ["DÉPOSER À LA BOURSE"] = new[]
            {
                "DEPOSIT IN THE EXCHANGE",
                "DEPOSITAR EN LA BOLSA",
                "DEPOSITAR NA BOLSA",
                "IN DIE BÖRSE EINZAHLEN",
            },
            ["Chaque mouvement nécessite une confirmation distincte. Si la réponse est interrompue, actualisez les soldes avant de recommencer."] = new[]
            {
                "Every movement asks for its own confirmation. If the answer is cut short, refresh the balances before trying again.",
                "Cada movimiento pide su propia confirmación. Si la respuesta se corta, actualiza los saldos antes de repetirlo.",
                "Cada movimento pede a sua própria confirmação. Se a resposta for interrompida, atualize os saldos antes de repetir.",
                "Jede Bewegung muss einzeln bestätigt werden. Bricht die Antwort ab, aktualisiert die Guthaben, bevor ihr es erneut versucht.",
            },
            ["MES OFFRES EN COURS"] = new[]
            {
                "MY ACTIVE OFFERS",
                "MIS OFERTAS EN CURSO",
                "MINHAS OFERTAS EM ANDAMENTO",
                "MEINE LAUFENDEN ANGEBOTE",
            },
            ["HISTORIQUE DE MES OFFRES"] = new[]
            {
                "HISTORY OF MY OFFERS",
                "HISTORIAL DE MIS OFERTAS",
                "HISTÓRICO DAS MINHAS OFERTAS",
                "VERLAUF MEINER ANGEBOTE",
            },
            ["Vous n'avez aucune offre en cours. Créez-en une dans l'onglet Bourse."] = new[]
            {
                "You have no active offer. Make one in the Exchange tab.",
                "No tienes ninguna oferta en curso. Crea una en la pestaña Bolsa.",
                "Você não tem nenhuma oferta em andamento. Crie uma na aba Bolsa.",
                "Ihr habt kein laufendes Angebot. Erstellt eines im Reiter Börse.",
            },
            ["Aucun échange ou annulation enregistré pour ce compte."] = new[]
            {
                "No trade or cancellation recorded for this account.",
                "Ningún intercambio ni cancelación registrados en esta cuenta.",
                "Nenhuma troca ou cancelamento registrado nesta conta.",
                "Für diesen Account ist kein Handel und kein Abbruch verzeichnet.",
            },
            ["Une offre annulée restitue les fonds qui n'ont pas été échangés."] = new[]
            {
                "A cancelled offer gives back the funds that were not traded.",
                "Una oferta cancelada devuelve los fondos que no se han intercambiado.",
                "Uma oferta cancelada devolve os fundos que não foram trocados.",
                "Ein abgebrochenes Angebot gibt die nicht gehandelten Mittel zurück.",
            },
            ["MONTANT INCORRECT"] = new[]
            {
                "WRONG AMOUNT",
                "CANTIDAD INCORRECTA",
                "VALOR INCORRETO",
                "FALSCHER BETRAG",
            },
            ["Saisissez un montant valide et positif, en Kamas."] = new[]
            {
                "Enter a valid amount above zero, in kamas.",
                "Escribe una cantidad válida y positiva, en kamas.",
                "Digite um valor válido e positivo, em kamas.",
                "Gebt einen gültigen Betrag über null in Kamas ein.",
            },
            ["SOLDE INSUFFISANT"] = new[]
            {
                "NOT ENOUGH KAMAS",
                "SALDO INSUFICIENTE",
                "SALDO INSUFICIENTE",
                "NICHT GENUG KAMAS",
            },
            ["Vous n'avez pas autant de Kamas sur votre personnage."] = new[]
            {
                "Your character does not have that many kamas.",
                "Tu personaje no tiene tantos kamas.",
                "Seu personagem não tem tantos kamas.",
                "Euer Charakter hat nicht so viele Kamas.",
            },
            ["RÉSERVE INSUFFISANTE"] = new[]
            {
                "NOT ENOUGH IN THE RESERVE",
                "RESERVA INSUFICIENTE",
                "RESERVA INSUFICIENTE",
                "RESERVE REICHT NICHT",
            },
            ["La réserve contient moins que ce que vous demandez."] = new[]
            {
                "The reserve holds less than you ask for.",
                "La reserva tiene menos de lo que pides.",
                "A reserva tem menos do que você pede.",
                "Die Reserve enthält weniger, als ihr verlangt.",
            },
            ["Déposer {0} kamas ? Le montant sera retiré du personnage et ajouté à la réserve de Bourse."] = new[]
            {
                "Deposit {0} kamas? They will leave the character and be added to the Exchange reserve.",
                "¿Depositar {0} kamas? Saldrán del personaje y se añadirán a la reserva de la bolsa.",
                "Depositar {0} kamas? Eles sairão do personagem e serão adicionados à reserva da Bolsa.",
                "{0} Kamas einzahlen? Sie werden dem Charakter abgezogen und der Börsenreserve gutgeschrieben.",
            },
            ["Transférer {0} kamas ? Le montant sera retiré de la réserve de Bourse et ajouté à votre banque."] = new[]
            {
                "Transfer {0} kamas? They will leave the Exchange reserve and be added to your bank.",
                "¿Transferir {0} kamas? Saldrán de la reserva de la bolsa y se añadirán a tu banco.",
                "Transferir {0} kamas? Eles sairão da reserva da Bolsa e serão adicionados ao seu banco.",
                "{0} Kamas übertragen? Sie werden der Börsenreserve abgezogen und eurer Bank gutgeschrieben.",
            },
            ["Votre session a expiré. Reconnectez-vous."] = new[]
            {
                "Your session has expired. Log back in.",
                "Tu sesión ha caducado. Vuelve a conectarte.",
                "Sua sessão expirou. Conecte-se de novo.",
                "Eure Sitzung ist abgelaufen. Meldet euch wieder an.",
            },
            ["Transfert en cours, vérification du reçu…"] = new[]
            {
                "Transfer under way, checking the receipt…",
                "Transferencia en curso, comprobando el recibo…",
                "Transferência em andamento, verificando o recibo…",
                "Übertragung läuft, der Beleg wird geprüft …",
            },
            ["Session expirée : reconnectez-vous."] = new[]
            {
                "Session expired: log back in.",
                "Sesión caducada: vuelve a conectarte.",
                "Sessão expirada: conecte-se de novo.",
                "Sitzung abgelaufen: Meldet euch wieder an.",
            },
            ["Solde insuffisant pour le transfert. Actualisez la banque."] = new[]
            {
                "Not enough kamas for the transfer. Refresh the bank.",
                "Saldo insuficiente para la transferencia. Actualiza el banco.",
                "Saldo insuficiente para a transferência. Atualize o banco.",
                "Nicht genug Kamas für die Übertragung. Aktualisiert die Bank.",
            },
            ["Transfert non confirmé ({0}). Actualisez le solde avant toute nouvelle tentative."] = new[]
            {
                "Transfer not confirmed ({0}). Refresh the balance before trying again.",
                "Transferencia sin confirmar ({0}). Actualiza el saldo antes de volver a intentarlo.",
                "Transferência não confirmada ({0}). Atualize o saldo antes de tentar de novo.",
                "Übertragung nicht bestätigt ({0}). Aktualisiert das Guthaben, bevor ihr es erneut versucht.",
            },
            ["Annuler l'offre n°{0} ? La partie non échangée sera restituée à votre réserve."] = new[]
            {
                "Cancel offer no. {0}? What was not traded goes back to your reserve.",
                "¿Cancelar la oferta n.º {0}? Lo que no se haya intercambiado vuelve a tu reserva.",
                "Cancelar a oferta n.º {0}? O que não foi trocado volta para a sua reserva.",
                "Angebot Nr. {0} abbrechen? Der nicht gehandelte Teil geht zurück in eure Reserve.",
            },
            ["Annulation de l'offre en cours…"] = new[]
            {
                "Cancelling the offer…",
                "Cancelando la oferta…",
                "Cancelando a oferta…",
                "Das Angebot wird abgebrochen …",
            },
            ["Annulation non confirmée ({0}). Actualisez pour vérifier l'état de votre offre."] = new[]
            {
                "Cancellation not confirmed ({0}). Refresh to see how your offer stands.",
                "Cancelación sin confirmar ({0}). Actualiza para ver cómo está tu oferta.",
                "Cancelamento não confirmado ({0}). Atualize para ver como está a sua oferta.",
                "Abbruch nicht bestätigt ({0}). Aktualisiert, um den Stand eures Angebots zu sehen.",
            },
        };
    }
}
