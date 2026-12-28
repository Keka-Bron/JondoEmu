# Wakfu 1.94.3 · 25 chantiers de jeu sur Jondo

Branche locale `feat/wakfu-gameplay-25` issue de `b08c3eb0`. La comparaison porte sur les règles du serveur, les données du client installé et les guides cités. Les 25 chantiers sont regroupés par domaine. Plusieurs complètent des fonctions déjà présentes. Cette liste ne constitue pas un audit exhaustif du serveur officiel.

## Donjons et classement

Le classement mensuel, le niveau maximal et la stabilité de l’équipe suivent le [guide du ladder de MethodWakfu](https://methodwakfu.com/pvm/features-de-donjons/ladder-de-donjons/). Les seuils de difficulté proviennent des règles du [Stasis](https://methodwakfu.com/pvm/features-de-donjons/gameplay-stasis/). La vérification des familles de butin croise les tables Dungeon, Monster, Item, LootList et les noms français, dont les [Pâturages des Bouftous](https://wakfuli.com/encyclopedia/dungeons/90) et la [Coiffe du Bouftou](https://wakfuli.com/encyclopedia/items/2026).

| N° | Chantier | Comportement obtenu |
|---|---|---|
| 01 | Modulation en compétition | Le niveau effectif du build est contrôlé à l’entrée puis au classement. |
| 02 | Composition du groupe | Le serveur mémorise les participants. Un changement de membre, de héros ou de compagnon invalide le classement en cours. |
| 03 | Stasis collectif | Le chef règle la difficulté pour sa copie. Un combat en cours ou une hausse après la première victoire bloque le changement pour tous. |
| 04 | Validation du résultat | Le combat de boss doit présenter une difficulté, une équipe et un nombre de tours cohérents. Les équipes avec joueur simulé sont exclues par décision locale pour préserver le classement des joueurs. |
| 05 | Coffres de saison | Le meilleur résultat mensuel de chaque personnage détermine le nombre de coffres, avec une correspondance pour 123 donjons. |
| 06 | Podium et distribution | Les trois premières équipes reçoivent des éclats d’après la valeur de recyclage du palier. Le registre de paiement et le prix sont écrits ensemble. Une reconnexion rattrape les saisons manquées sans recréer un prix réclamé. |

Les mois sont calculés en UTC. Les 200 premières équipes ayant au moins un nouveau record personnel sont retenues, avec un rang commun aux coéquipiers. Le choix de compter les équipes et l’arrondi des éclats sont à confirmer. Les coffres sont déduits des familles, des tranches de [jetons](https://methodwakfu.com/divers/les-jetons/) et des tables de butin. Les identifiants 135 et 207 à 225 restent sans correspondance. Les résultats restent enregistrés. Les règles propres aux variantes Néo ne sont pas extrapolées.

## Stèles et butin

Le chef et le mode compétitif sont décrits par [MethodWakfu](https://methodwakfu.com/pvm/les-steles-de-donjons/). Le [wiki des stèles](https://wakfu.wiki.gg/wiki/Stele) détaille les lignes de choix. [WakfuLabs](https://wakfulabs.com/dungeons/donjon-vandalienes/) décrit le coût en masque et en poudre. La [prospection et la sagesse](https://methodwakfu.com/bien-debuter/informations-generales/) dépendent du niveau effectif.

| N° | Chantier | Comportement obtenu |
|---|---|---|
| 07 | Activation des stèles | Un membre active la stèle près de la pierre, selon le critère de sa propre ligne dans les données du client (le mode compétitif pour 34 des 40). Les demandes concurrentes sont sérialisées par instance et les membres reçoivent la fiche actualisée. |
| 08 | Rotation mensuelle | Pour les 38 stèles marquées `randomizedRewards` par le client, les options sont réparties par palier, de manière reproductible dans les instances du même mois. Le serveur distingue les bonus fixes des options. |
| 09 | Coût et choix | Le serveur vérifie les épreuves, les doublons, les places disponibles et les coûts cumulés avant de débiter les composants. |
| 10 | Tables de butin des boss | Le moteur applique les quantités et les conditions des lignes de butin : donjon, hors donjon, hors brèche, Stasis minimal, score minimal, stèle et mode compétitif. Une sélection ne déclenche plus de deuxième tirage forfaitaire. |
| 11 | Prospection et sagesse | Le niveau effectif donne 10, 20 ou 30 points. Les bonus de stèle s’appliquent au boss, avec plafonnement à 200 points pour le calcul des gains. |

La rotation utilise un tirage local. La répartition officielle de chaque mois reste inconnue. Le wiki décrit un choix offert par ligne débloquée, tandis que WakfuLabs indique un choix offert par stèle. Le serveur applique la règle du wiki. Les stèles d’intervention et les variantes spéciales demandent encore une vérification en jeu. Les conditions de butin viennent de l’énumération du client (0 donjon, 1 hors donjon, 2 hors brèche, 3 Stasis minimal, 4 score minimal, 5 stèle, 6 objet inconnu, 7 compétitif, 8 Néo). Les codes 6 et 8 ne figurent sur aucune ligne. Jondo n’a pas de combat à score : les 268 lignes concernées ne tombent pas.

## Pactes démoniaques

Les bonus, la durée de signature et les capacités suivent [MethodWakfu](https://methodwakfu.com/pvp/pactes-demoniaques/). Les délais de canalisation et les phases de l’autel sont décrits par le [wiki des pactes](https://wakfu.wiki.gg/wiki/Pact).

| N° | Chantier | Comportement obtenu |
|---|---|---|
| 12 | Signature et résiliation | Activation en 10 secondes, comme le compte à rebours du client, et désactivation immédiate. Se déplacer n’annule rien : le client attend la réponse avant d’autoriser un autre choix. |
| 13 | Répartition des gains | Prudence conserve le gain de base et risque le supplément. Opportunisme risque la totalité. Les prises de trappeur suivent aussi la répartition. |
| 14 | Pillage et capacité | Les gains courants occupent 50 piles au maximum. Un gain sans place dans l’inventaire de pacte va dans les sacs, sans bonus. Le pillage peut atteindre 200 piles. Les restes sont répartis entre comptes gagnants dans un ordre aléatoire. |
| 15 | Convocation et extraction | Chaque action demande 20 secondes, affichées par la barre du client (message 12699), et s’interrompt au mouvement, au combat ou au départ. Une seule extraction par compte et par activation est autorisée. |
| 16 | Butin sécurisé | Les objets extraits sont séparés du butin encore exposé, y compris pour un même objet. Le transfert automatique existant reste actif. Les reliquats sont persistés et récupérables par quantité hors de l’autel. |

La séparation est côté serveur. Les piles de même type restent agrégées dans la fiche du client. La protection des gains après extraction ne garantit pas une transaction unique entre deux bases d’inventaire en cas d’arrêt brutal.

## Métiers et écologie

Les durées, la protection des plants et les taux de rareté sont décrits par [MethodWakfu](https://methodwakfu.com/artisanat/les-metiers/). Les taux liés à l’humidité et les effets des volontés sont recoupés avec les fiches [Ressources](https://wakfu.wiki.gg/wiki/Resource) et [Écosystème](https://wakfu.wiki.gg/wiki/Ecosystem).

| N° | Chantier | Comportement obtenu |
|---|---|---|
| 17 | Plantation et climat | La probabilité est celle que le client affiche près du curseur : la part du sol dans sa table, multipliée par 0,8 sous une pluie inadaptée. Elle atteint 100 % dans le meilleur sol. Une case invalide ou occupée est contrôlée avant la consommation. |
| 18 | Progression des métiers | Plantation et récolte non destructive de graines ou boutures accélèrent de 50 ms par niveau excédentaire, de 3 à 1,5 seconde. |
| 19 | Protection de la récolte | Ce qu’un joueur a planté est réservé à son compte pendant 300 secondes. Ce qui pousse seul reste à tous. |
| 20 | Ressources rares | Un seul tirage a lieu par cycle de croissance. Le taux passe de 1 à 2 % si la volonté correspondante est satisfaite. Minerais et poissons restent à 1 %. |
| 21 | Rendement et expérience | Le surplus favorise la coupe et la pénurie favorise les graines. La satisfaction ajuste l’expérience de récolte et de plantation en territoire gouverné. |
| 22 | Artisanat et trappeur | Les actions sont interrompues au départ. Les tables, les ingrédients cumulés et les conditions sont revérifiés. Deux trappeurs ne peuvent obtenir la même prise. |

La durée de protection vient du paramètre `ecosystem.resources.protection.seconds` du client. Sa limitation aux plants des joueurs est un choix local. Elle ne survit pas à un redémarrage. Le bonus de rendement vise les tirages directs de 1 à 3. La pluie forte et l’orage partagent le même palier. Le comportement des havres-sacs et les modificateurs d’équipement ne sont pas intégralement reproduits.

## Citoyenneté

Les [lois de nation](https://wakfu.wiki.gg/wiki/Law) ont été rapprochées des tables NationLaw et des libellés français 97 et 98 du client. Les valeurs sont lues dans les données du jeu et appliquées uniquement si la loi est active.

| N° | Chantier | Comportement obtenu |
|---|---|---|
| 23 | Dévotion et désobéissance | Une plantation ou une destruction qui rapproche ou éloigne la population de la plage souhaitée déclenche la loi correspondante. |
| 24 | Troc et import-export | Un échange accepté et non vide fait vérifier la loi applicable à chacun des deux citoyens selon leurs nations. |
| 25 | Élections | Les candidatures et votes acceptés tiennent compte du gouverneur sortant et des lois Parti unique, Opposition et Militantisme. |

## Validation et limites

Le 27 décembre 2026 à 18 h 15, la dernière exécution Release a validé 1 058 tests sur 1 058, avec quatre threads xUnit. Deux scénarios de combat avaient dépassé le délai lors du premier passage. Ils ont réussi séparément puis dans les suites complètes. Le test des 5 000 bots valide la gestion des sessions simulées, sans mesurer la charge d'un VPS public. Le client graphique est resté sur le choix du serveur. Aucun parcours de jeu graphique n'est revendiqué.

Les tests de régression utilisent le client installé 1.94.3 comme source de données. Les tests réseau pilotent Jondo par des clients de test. Le client graphique est lancé à part sur un bureau privé avec un lanceur local sans sortie sonore, les neuf mixages à zéro et les deux options sonores désactivées. Son authentification et la liste des serveurs sont contrôlées séparément des scénarios réseau.

Les recherches sur le forum officiel n’ont pas fourni de page exploitable pour confirmer ces détails. Les métadonnées vidéo n’ont pas servi de preuve des règles. Les valeurs non établies sont signalées ci-dessus. Aucun changement de cette branche n’a été déployé sur le PTS public.
