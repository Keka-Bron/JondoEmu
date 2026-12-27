# Quêtes environnementales

## Déclenchement

Les 96 définitions de hordes du client 1.94.3 sont soumises au contrôle de satisfaction du maître de clan. Les souhaits de faune et de flore sont évalués ensemble, bornes incluses. La composition place le dominant en tête et l'exclut du tirage des suivants. Le nombre de groupes vient de la définition de chaque quête, notamment six pour les Chafers.

Les [quêtes environnementales](https://methodwakfu.com/quetes/repetables/quetes-environnementales/) et les [troupeaux](https://methodwakfu.com/pvm/troupeaux-et-dominants/) de MethodWakfu décrivent ces conditions. Les [stèles communautaires](https://methodwakfu.com/pvm/les-steles-de-challenges/) restent distinctes. Les conditions de stèle non gérées ne sont pas interprétées comme des apparitions naturelles.

## Participation et classement

Une victoire d'équipe est traitée avant la clôture du défi. Elle augmente le score collectif une seule fois et le score personnel de chaque participant éligible. Le seuil individuel est lu dans les données du client. Deux scores ex æquo obtiennent le même rang. Le classement en cours est numéroté à partir de un et celui des récompenses à partir de zéro, comme dans les messages existants. Voir le [wiki des quêtes environnementales](https://wakfu.wiki.gg/wiki/Environmental_Quests).

## Archimonstres

Le [guide des archimonstres](https://methodwakfu.com/pvm/les-archimonstres/) distingue le temps écoulé depuis l'apparition de celui écoulé depuis la défaite. Le cycle naturel est séparé du défi suivant. L'intervalle usuel est d'une minute, avec une minute supplémentaire en cas d'apparition. La limite de quatre individus se vérifie dans le territoire, y compris les groupes engagés en combat. Le déclencheur naturel vérifie le numéro de l'espèce. Il écarte les conditions désactivées.

Le tableau de MethodWakfu a été recoupé avec les identifiants des 60 espèces à apparition naturelle du client 1.94.3. Huit espèces ont un délai de 1 h, 32 de 2 h 30 et 20 de 4 h. Le délai interne de 20 minutes ne sert que si une version future introduit une espèce inconnue. Les stèles et les donjons suivent leurs propres règles.

Le serveur conserve la prochaine échéance UTC dans WakfuRareTimers pour chaque couple territoire et espèce. Le délai commence à la création effective du groupe. Seule cette échéance persiste, les groupes encore vivants ne sont pas sauvegardés. Le premier contrôle reste à trente secondes dans une zone active. La persistance et ce premier délai sont des choix du PTS. Un personnage hors de la tranche de niveau reçoit le temps restant avant le prochain contrôle si aucune quête ne lui convient.

## Tests

ChallengeTests utilise les listes installées et vérifie les seuils, le partage du score, les ex æquo et l'identité des archimonstres. TerritoryTests vérifie notamment l'arrivée d'une quête achetée par le protocole local. MonsterTests vérifie les familles et le terrain. Le scénario de Minibuliette connecte un personnage de niveau 205 dans le territoire 316, redémarre le serveur local et avance son horloge. Après une heure la quête ordinaire reprend et après cinq heures une nouvelle apparition est possible. Le cas de niveau 1 vérifie le compteur sans quête éligible. Un changement de personnage après le relevé des scores ne transfère pas la place du personnage précédent. Ces tests ne simulent pas la totalité des 96 combats de troupeaux.
