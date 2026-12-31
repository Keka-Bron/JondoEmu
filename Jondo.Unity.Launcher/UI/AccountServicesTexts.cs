using System;
using System.Globalization;

namespace Jondo.Unity.Launcher.UI;

internal sealed class AccountServicesTexts(Language language)
{
    internal string L(string fr, string en, string es, string pt, string ru) => language switch
    {
        Language.Fr => fr, Language.Es => es, Language.Pt => pt, Language.Ru => ru, _ => en,
    };
    internal CultureInfo Culture => CultureInfo.GetCultureInfo(language switch {
        Language.Fr => "fr-FR", Language.Es => "es-ES", Language.Pt => "pt-BR", Language.Ru => "ru-RU", _ => "en-GB"
    });
    internal string Title => L("Services du compte", "Account services", "Servicios de cuenta", "Serviços da conta", "Услуги для учетной записи");
    internal string GiftCode => L("Code cadeau", "Gift code", "Código de regalo", "Código de presente", "Подарочный код");
    internal string RedeemGift => L("UTILISER LE CODE", "REDEEM CODE", "CANJEAR CÓDIGO", "RESGATAR CÓDIGO", "АКТИВИРОВАТЬ КОД");
    internal string RedeemingGift => L("Activation du code cadeau…", "Redeeming gift code…",
        "Canjeando el código…", "Resgatando o código…", "Активация кода…");
    internal string GiftDelivered(string title, bool replayed) =>
        (replayed ? L("Code déjà activé : ", "Already redeemed: ",
            "Código ya canjeado: ", "Código já utilizado: ", "Код уже активирован: ") :
            L("Cadeau débloqué : ", "Gift unlocked: ",
                "Regalo desbloqueado: ", "Presente desbloqueado: ", "Подарок получен: "))
        + title + L(". Récupérez-le dans l'onglet Cadeaux du jeu.",
            ". Claim it from the in-game Gifts tab.",
            ". Recógelo en la pestaña Regalos del juego.",
            ". Pegue-o na aba Presentes do jogo.",
            ". Заберите его в игре на вкладке «Подарки».");
    internal string Account => L("Compte", "Account", "Cuenta", "Conta", "Учетная запись");
    internal string Service => L("Service", "Service", "Servicio", "Serviço", "Услуга");
    internal string Currency => L("Payer avec", "Pay with", "Pagar con", "Pagar com", "Способ оплаты");
    internal string Nickname => L("Nouveau pseudonyme de compte", "New account nickname", "Nuevo apodo de cuenta", "Novo apelido da conta", "Новый ник учетной записи");
    internal string Deleted => L("Personnage à restaurer", "Character to restore", "Personaje que restaurar", "Personagem para restaurar", "Персонаж для восстановления");
    internal string RestoredName => L("Nouveau nom du personnage", "New character name", "Nuevo nombre del personaje", "Novo nome do personagem", "Новое имя персонажа");
    internal string Review => L("VÉRIFIER LE PRIX", "REVIEW PRICE", "REVISAR PRECIO", "REVISAR PREÇO", "УЗНАТЬ ЦЕНУ");
    internal string Confirm => L("CONFIRMER L’ACHAT", "CONFIRM PURCHASE", "CONFIRMAR COMPRA", "CONFIRMAR COMPRA", "ПОДТВЕРДИТЬ ПОКУПКУ");
    internal string Retry => L("VÉRIFIER CET ACHAT", "CHECK THIS PURCHASE", "COMPROBAR ESTA COMPRA", "VERIFICAR ESTA COMPRA", "ПРОВЕРИТЬ ЭТУ ПОКУПКУ");
    internal string Back => L("Modifier", "Edit", "Modificar", "Editar", "Изменить");
    internal string Refresh => L("Actualiser", "Refresh", "Actualizar", "Atualizar", "Обновить");
    internal string Close => L("Fermer", "Close", "Cerrar", "Fechar", "Закрыть");
    internal string Loading => L("Chargement des services…", "Loading services…", "Cargando servicios…", "Carregando os serviços…", "Загрузка услуг…");
    internal string Applying => L("Application du service…", "Applying service…", "Aplicando servicio…", "Aplicando o serviço…", "Выполнение услуги…");
    internal string NoAccounts => L("Connectez votre compte dans le launcher pour accéder à ses services.", "Sign in to your account in the launcher to use its services.", "Inicia sesión en el launcher para usar los servicios de tu cuenta.", "Entre na sua conta pelo launcher para usar os serviços dela.", "Чтобы пользоваться услугами, войдите в учетную запись в лаунчере.");
    internal string NoDeleted => L("Aucun personnage supprimé récupérable sur ce compte.", "This account has no recoverable deleted character.", "Esta cuenta no tiene personajes eliminados recuperables.", "Esta conta não tem personagens excluídos que possam ser recuperados.", "На этой учетной записи нет удаленных персонажей, которых можно восстановить.");
    internal string TruncatedArchives => L("Les 500 suppressions les plus récentes sont affichées. Les archives plus anciennes restent conservées.", "Showing the 500 most recent deletions. Older archives are still retained.", "Se muestran las 500 eliminaciones más recientes. Los archivos anteriores se conservan.", "Mostrando as 500 exclusões mais recentes. As mais antigas continuam guardadas.", "Показаны 500 последних удалений. Более старые по-прежнему хранятся.");
    internal string NicknameHelp => L("Ce service change votre pseudonyme public de compte. Votre identifiant de connexion et les noms de vos personnages sont conservés. Un changement tous les 30 jours.", "Change your public account nickname. Your sign-in name and character names are preserved. One change every 30 days.", "Cambia el apodo público de tu cuenta. Se conservan tu identificador de acceso y los nombres de tus personajes. Un cambio cada 30 días.", "Muda o apelido público da conta. O nome de usuário e os nomes dos personagens continuam os mesmos. Uma mudança a cada 30 dias.", "Меняет публичный ник учетной записи. Логин и имена персонажей остаются прежними. Менять можно раз в 30 дней.");
    internal string RestoreHelp => L("Restauration sur le compte et le serveur d’origine, pour un personnage de niveau supérieur à 20. Seules les suppressions conservées par ce serveur sont proposées.", "Restore a character above level 20 to its original account and server. Only deletions retained by this server can be recovered.", "Restaura un personaje de nivel superior a 20 en su cuenta y servidor originales. Solo se ofrecen eliminaciones conservadas por este servidor.", "Restaura um personagem acima do nível 20 na conta e no servidor de origem. Só dá para recuperar as exclusões que este servidor guardou.", "Восстанавливает персонажа выше 20-го уровня на его учетной записи и сервере. Доступны только удаления, которые хранит этот сервер.");
    internal string RenameHelp => L("Le nom d’origine est pris : choisissez un nouveau nom sans supplément.", "The original name is taken: choose a new name at no extra charge.", "El nombre original está ocupado: elige otro sin coste adicional.", "O nome original já está em uso: escolha outro sem custo adicional.", "Прежнее имя занято: выберите новое без доплаты.");
    internal string NeedActive => L("Connectez un personnage de ce compte pour payer en Jondo Coins. Les Ogrines restent utilisables hors jeu.", "Connect one character on this account to pay with Jondo Coins. Ogrines can also be used outside the game.", "Conecta un personaje de esta cuenta para pagar con Jondo Coins. Las ogrinas también se pueden usar fuera del juego.", "Entre no jogo com um personagem desta conta para pagar com Jondo Coins. As ogrinas também podem ser usadas fora do jogo.", "Чтобы платить Jondo Coins, войдите в игру персонажем этой учетной записи. Огрины можно тратить и вне игры.");
    internal string OgrinePayer => L("Ogrines prélevées sur ce compte.", "Ogrines charged to this account.", "Ogrinas de esta cuenta.", "Ogrinas desta conta.", "Огрины этой учетной записи.");
    internal string Uncertain => L("La réponse à l’achat n’a pas été confirmée. Vérifiez cet achat avec le même bouton : il reprend le reçu existant sans second débit.", "The purchase response was not confirmed. Check this purchase with the same button: it recovers the existing receipt without a second charge.", "No se ha confirmado la respuesta de la compra. Comprueba esta compra con el mismo botón: recupera el recibo existente sin un segundo cargo.", "A resposta da compra não foi confirmada. Verifique esta compra com o mesmo botão: ele recupera o recibo existente, sem cobrar de novo.", "Ответ о покупке не подтвержден. Проверьте эту покупку той же кнопкой: она найдет уже выданный чек, второго списания не будет.");
    internal string Reconnect => L("Reconnectez-vous au jeu pour actualiser votre pseudonyme.", "Reconnect to the game to refresh your nickname.", "Vuelve a conectarte al juego para actualizar tu apodo.", "Conecte-se de novo ao jogo para atualizar o seu apelido.", "Зайдите в игру заново, чтобы ник обновился.");
    internal string Applied => L("Service appliqué.", "Service applied.", "Servicio aplicado.", "Serviço aplicado.", "Услуга выполнена.");
    internal string StateFailedAfterSuccess => L("Le service est appliqué. Actualisez pour voir les nouveaux soldes.", "The service was applied. Refresh to see updated balances.", "El servicio se ha aplicado. Actualiza para ver los nuevos saldos.", "O serviço foi aplicado. Atualize para ver os novos saldos.", "Услуга выполнена. Нажмите «Обновить», чтобы увидеть новый баланс.");
    internal string Name(string kind) => kind == "nickname"
        ? L("Changer le pseudonyme de compte", "Change account nickname", "Cambiar apodo de cuenta", "Mudar o apelido da conta", "Сменить ник учетной записи")
        : L("Restaurer un personnage", "Restore a character", "Restaurar un personaje", "Restaurar um personagem", "Восстановить персонажа");
    internal string Money(string currency, long amount) => amount.ToString("N0", Culture) + (currency == "JC" ? " JC" : " Ogrines");
    internal string Date(DateTimeOffset value) => value.ToLocalTime().ToString("g", Culture);
    internal string Balance(long jc, long ogrines) => L("Soldes : ", "Balances: ", "Saldos: ", "Saldos: ", "Баланс: ") + Money("JC", jc) + " · " + Money("OGR", ogrines);
    internal string Slots(int count, int limit) => L("Personnages : ", "Characters: ", "Personajes: ", "Personagens: ", "Персонажи: ") + count + " / " + limit;
    internal string Payer(string name) => L("Jondo Coins prélevés sur : ", "Jondo Coins charged to: ", "Jondo Coins de: ", "Jondo Coins de: ", "Jondo Coins спишутся с персонажа: ") + name;
    internal string Available(DateTimeOffset date) => L("Prochain changement possible : ", "Next nickname change: ", "Próximo cambio disponible: ", "Próxima mudança disponível: ", "Следующая смена возможна: ") + Date(date);
    internal string ValidUntil(DateTimeOffset date) => L("Prix réservé jusqu’au ", "Quote valid until ", "Precio reservado hasta ", "Preço reservado até ", "Цена действует до ") + Date(date);
    internal string Total(string currency, long amount) => L("Total : ", "Total: ", "Total: ", "Total: ", "Итого: ") + Money(currency, amount);
    internal string Error(string code) => code switch
    {
        "invalid_gift_code" => L("Entrez un code cadeau valide.", "Enter a valid gift code.",
            "Introduce un código válido.", "Digite um código válido.", "Введите действительный код."),
        "gift_code_unavailable" => L("Ce code est inconnu, expiré ou épuisé.",
            "This code is invalid, expired or fully redeemed.",
            "Este código no es válido, ha caducado o está agotado.",
            "Este código é inválido, expirou ou já se esgotou.",
            "Код неверен, истек или уже исчерпан."),
        "gift_code_storage_unavailable" or "delivery_unavailable" => L(
            "Le cadeau est temporairement indisponible. Aucun code n'a été consommé.",
            "This gift is temporarily unavailable. No code was consumed.",
            "El regalo no está disponible. No se ha consumido el código.",
            "O presente não está disponível no momento. O código não foi consumido.",
            "Подарок временно недоступен. Код не израсходован."),
        "authentication_required" => L("Reconnectez ce compte dans le launcher.", "Sign this account in again in the launcher.", "Vuelve a iniciar sesión en el launcher.", "Entre de novo nesta conta pelo launcher.", "Войдите в эту учетную запись в лаунчере заново."),
        "account_mismatch" or "server_changed" => L("La session ou le serveur a changé. Fermez puis rouvrez les services du compte.", "The account session or server changed. Close and reopen account services.", "La sesión o el servidor ha cambiado. Cierra y abre los servicios.", "A sessão ou o servidor mudou. Feche os serviços da conta e abra-os de novo.", "Сеанс или сервер изменился. Закройте и снова откройте услуги."),
        "nickname_invalid" => L("Choisissez un pseudonyme valide.", "Choose a valid nickname.", "Elige un apodo válido.", "Escolha um apelido válido.", "Выберите допустимый ник."),
        "nickname_taken" or "nickname_reserved" => L("Ce pseudonyme est déjà utilisé ou réservé.", "This nickname is already taken or reserved.", "Este apodo ya está utilizado o reservado.", "Este apelido já está em uso ou reservado.", "Этот ник уже занят или зарезервирован."),
        "nickname_unchanged" => L("Choisissez un pseudonyme différent de l’actuel.", "Choose a nickname different from your current one.", "Elige un apodo diferente del actual.", "Escolha um apelido diferente do atual.", "Выберите ник, отличный от нынешнего."),
        "nickname_cooldown" => L("Un changement de pseudonyme est possible tous les 30 jours.", "You can change your nickname once every 30 days.", "Puedes cambiar el apodo una vez cada 30 días.", "Você pode mudar o apelido uma vez a cada 30 dias.", "Ник можно менять раз в 30 дней."),
        "deleted_character_not_found" or "restoration_unavailable" => L("Ce personnage n’est plus disponible à la restauration. Actualisez la liste.", "This character is no longer available for restoration. Refresh the list.", "Este personaje ya no se puede restaurar. Actualiza la lista.", "Este personagem não está mais disponível para restauração. Atualize a lista.", "Этого персонажа больше нельзя восстановить. Обновите список."),
        "restoration_level_too_low" => L("Le personnage doit avoir été supprimé à un niveau supérieur à 20.", "The character must have been above level 20 when deleted.", "El personaje debe superar el nivel 20 al eliminarlo.", "O personagem precisava estar acima do nível 20 quando foi excluído.", "При удалении персонаж должен был быть выше 20-го уровня."),
        "character_slot_limit" => L("Aucun emplacement disponible. Ajoutez un emplacement avant de restaurer ce personnage.", "No character slot is available. Add a slot before restoring this character.", "No hay una ranura disponible. Añade una antes de restaurar el personaje.", "Não há espaço de personagem livre. Adicione um antes de restaurar este personagem.", "Нет свободного места для персонажа. Добавьте место, прежде чем восстанавливать его."),
        "restored_name_required" => RenameHelp,
        "character_name_invalid" => L("Choisissez un nom de personnage valide.", "Choose a valid character name.", "Elige un nombre de personaje válido.", "Escolha um nome de personagem válido.", "Выберите допустимое имя персонажа."),
        "character_name_taken" => L("Ce nom de personnage est déjà pris.", "This character name is already taken.", "Este nombre de personaje ya está ocupado.", "Este nome de personagem já está em uso.", "Это имя персонажа уже занято."),
        "active_character_required" => NeedActive,
        "active_character_changed" => L("Le personnage qui paie a changé. Vérifiez à nouveau le prix.", "The paying character changed. Review the price again.", "El personaje que paga ha cambiado. Revisa el precio.", "O personagem que paga mudou. Revise o preço.", "Персонаж, который платит, изменился. Проверьте цену еще раз."),
        "inventory_busy" => L("Terminez votre échange avant de confirmer cet achat.", "Finish your trade before confirming this purchase.", "Termina el intercambio antes de confirmar la compra.", "Termine a troca antes de confirmar a compra.", "Завершите обмен, прежде чем подтверждать покупку."),
        "insufficient_jondo_coins" => L("Vous n’avez pas assez de Jondo Coins sur ce personnage.", "This character does not have enough Jondo Coins.", "Este personaje no tiene suficientes Jondo Coins.", "Este personagem não tem Jondo Coins suficientes.", "У этого персонажа не хватает Jondo Coins."),
        "insufficient_ogrines" => L("Le compte n’a pas assez d’Ogrines.", "This account does not have enough Ogrines.", "Esta cuenta no tiene suficientes ogrinas.", "Esta conta não tem ogrinas suficientes.", "На учетной записи не хватает огрин."),
        "quote_expired" or "quote_not_found" or "quote_changed" or "price_changed" => L("Cette confirmation n’est plus valable. Vérifiez à nouveau le prix.", "This confirmation is no longer valid. Review the price again.", "Esta confirmación ya no es válida. Revisa el precio.", "Esta confirmação não é mais válida. Revise o preço.", "Это подтверждение больше не действует. Проверьте цену еще раз."),
        "connection_failed" or "service_temporarily_unavailable" => L("Le serveur ne répond pas pour le moment. Réessayez dans un instant.", "The server is not responding right now. Try again shortly.", "El servidor no responde en este momento. Inténtalo de nuevo.", "O servidor não está respondendo agora. Tente de novo daqui a pouco.", "Сервер сейчас не отвечает. Попробуйте чуть позже."),
        "currency_unavailable" => L("Cette devise n’est pas disponible pour ce service.", "This currency is unavailable for this service.", "Esta moneda no está disponible para este servicio.", "Esta moeda não está disponível para este serviço.", "Эта валюта недоступна для этой услуги."),
        _ => L("Ce service n’est pas disponible pour le moment. Actualisez ou reconnectez-vous.", "This service is currently unavailable. Refresh or sign in again.", "Este servicio no está disponible. Actualiza o inicia sesión de nuevo.", "Este serviço não está disponível no momento. Atualize ou entre de novo.", "Услуга сейчас недоступна. Обновите список или войдите заново."),
    };
}
