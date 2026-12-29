# Nations V – Le sanctuaire d’Oktapodas

Sur le client 1.94.3, Alizane, Belliane et Liorane ont repris la quête 3013 avec un équipement de test, après ajustement au niveau 49 puis passage au niveau 50. Les trois personnages partagent un client muet sur un bureau non interactif. Les numéros de captures renvoient aux sessions QA locales.

## Reproduction

QA189, vues 56 à 63 puis 68 à 114. La Team Croquette valide 6400. Gankr tombe au neuvième tour après sa seconde phase. Chacun reçoit 6401, 6345 et 6344. Le client envoie 180349 puis 18034 mais conserve les bandes noires et les acteurs de la scène, sans rendre les commandes.

Le scénario 2203 du client prévoit deux sorties. Après le signal final 18034, l’événement 18029 libère la première caméra. Le couple 18035 et 18235 fait de même après l’avatar. Le serveur attend le signal de fin, sans minuterie ni validation d’objectif supplémentaire.

QA190, reprise au point de contrôle après la Team Croquette. Vues 3 à 50, victoire au onzième tour, les trois journaux progressent de nouveau.

À 18 h 22 min 48 s, le signal 18034 est suivi du signal 2. Vue 51, le tableau de victoire affiche les trois personnages. Vues 52 et 53, les commandes permettent à nouveau de marcher du point (-44, -25) à (-18, -50) et de lancer le combat contre l’avatar.

## Escalier et récompenses

QA190, vues 54 à 81. Mimi la Corrompue (4171, niveau 65, 2 844 PV) invoque trois créatures. Au sixième tour, les trois personnages valident 6346. Le signal 18035 puis le signal 2 rendent la main et le tableau de victoire s’affiche. Vues 82 à 91, les clics au-delà de la marche (-18, -60) restent sans effet. Trois éléments bloquent encore la largeur de l’escalier en y = -61.

QA191, reprise après la victoire. Seules les trois cases de l’escalier (27410 à 27412) s’ouvrent après 6346. Vue 4, le groupe franchit les marches et atteint (-18, -65). Vues 5 à 7, interaction avec le Dofus du mur (27401), lancement de la vidéo du scénario 2203. Vue 8, retour en jeu et apparition d’« Un héros tenace ».

Les trois journaux enregistrent 6347, la fin de 3013 et le début de 3014 à 18 h 35 min 53 s. Le solde passe de 39 050 à 41 300 kamas, soit trois fois 750. Le compte reçoit trois Ocarinas draconiques (20784). Une seule quête supplémentaire entre au compteur.

## Limites

L’ordre et les récompenses ont été comparés au [guide de Sufokia](https://methodwakfu.com/quetes/principales/sufokia/). Le guide indique 138 456 XP, le client définit 180 000 XP et le journal affiche 207 684 XP en jeu. Le calcul existant `Experience.FixedQuest` applique le facteur 1,1538 à la valeur du client. Ce montant correspond à 150 % de celui du guide. Le barème n’a pas été modifié. La recherche sur Wakfuli n’a pas fourni de fiche précise pour ces deux combats. La fidélité de toutes les compétences et l’étape suivante chez Ullu restent à vérifier.
