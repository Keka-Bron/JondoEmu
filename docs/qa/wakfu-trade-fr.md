# Échange direct entre deux personnages

Le [guide économie de MethodWakfu](https://methodwakfu.com/bien-debuter/systeme-economique/) présente les offres d'objets et de kamas, les modifications et la validation. Le [wiki des objets](https://wakfu.wiki.gg/wiki/Item) et les propriétés du client 1.94.3 servent au contrôle des objets liés. La durée précise du délai de validation n'est pas établie. La temporisation reste celle du client.

## Comportement vérifié

- Une modification effective de l'offre révoque la validation et en informe les deux clients. Une demande de modification ou de validation associée à un autre numéro d'échange n'affecte pas le troc.
- À la double validation, les personnages doivent encore être proches et hors combat. Les deux inventaires sont simulés en retirant d'abord les offres sortantes. Les piles compatibles, les cases libérées et les sacs spécialisés suivent les mêmes règles que dans l'inventaire ordinaire.
- Les deux soldes, les retraits et les ajouts sont enregistrés dans une seule transaction SQLite avant l'annonce du succès. Le refus faute de place ou de kamas ne modifie aucun solde ni inventaire. Le contrôle de citoyenneté reste réservé aux échanges non vides et terminés.

## Vérification reproductible

Exécuter ExchangeTests et SocialTests avec les données du client. Les cas couvrent le transfert partiel, le dernier emplacement libéré par un troc, la fusion avec une pile, le manque de place, une quantité modifiée en base, le second payeur à court de kamas et la relecture des inventaires. What_two_agree_on_changes_hands vérifie le protocole de deux connexions locales. Les contrôles serveur ne certifient pas le rendu du client graphique.
