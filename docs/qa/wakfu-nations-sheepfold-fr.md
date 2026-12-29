# Nations II — À un quart de cœur

Client français 1.94.3 sur bureau non interactif, sans son. Point de reprise à la bergerie après le dialogue de Magnum. Les trois Iops ont conservé l’équipement et le niveau 40 du test de nuit. Seule Alizane pouvait valider 2708.

- QA135, vues 55 à 62. L’action sur la laine de l’entrée 25481 ouvre bien la carte 1005, mais le sous-sol est vide.
- QA136, vues 5 à 18. Le groupe peut être attaqué. La larve folle invoque un Araknoplasme parasite qui est retiré immédiatement à la mort de son hôte. Les deux espèces de larves 3813 et 3836 ont le même état 3933 dans le client, avec l’effet 170556 qui invoque 3837. La correction conserve le parasite dans les deux cas.
- QA137, vues 3 à 17. Après la mort des deux araknes et des deux larves, le dernier parasite a encore 26 PV. La quête reste ouverte. Le dernier coup déclenche la victoire au quatrième tour et valide 5343. Les trois personnages gagnent 1 186 XP de combat chacun. Alizane reçoit aussi 3 461 XP de quête et démarre « Rapport fragmentaire ». Vues 22 et 23, l’échelle 25543 ramène aux Champs qui chantent (136, 91).

[MethodWakfu, chapitre 2, partie 12](https://methodwakfu.com/quetes/principales/amakna/) indique deux araknes de 101 PV et des larves de 50 PV. Le nombre de larves et le placement initial sont estimés. Le guide affiche 1 730 XP, montant différent du gain observé sur ce personnage. Cette vérification ne couvre ni la difficulté au niveau 20, ni la mise en scène exacte du scénario 2044.

## Rapport fragmentaire

QA137, vues 24 à 37. Retour à pied chez Magnum (16, 8). Les réponses 8083 et 8084 ouvrent les dialogues 3279 et 3280. La dernière page du récit sur Bovis donne le choix 8085. Seule cette réponse valide 5344, ajoute 3 461 XP et lance 2710.

## Bovis, la laine rocheuse, première !

QA137, vue 39. La porte de l’Antre reste verrouillée avant le combat. Vues 48 à 61, les trois Iops battent deux Moogrr en trois tours. Alizane valide 5359. Vues 64 et 65, retour à pied et entrée par 25510. Le passage sur la carte 1002 valide 5345 et la quête 2710 (+3 461 XP). Cette sauvegarde avait déjà 2711 active avant la correction des prérequis. Elle ne prouve donc pas son déclenchement initial.

Vues 66 et 67, anomalie reproduite. Bovis niveau 38 apparaît dans la première salle alors que le scénario client 2045 prévoit le boss en quatrième salle, après le sauvetage de Mimi. Aucune validation de ce sauvetage ou du boss à ce stade.

## L’Antre de Bovis

Les archives du client définissent quatre salles dans le scénario 2045 et les portes de la carte 1002. Il n’y a pas de ligne pour cette carte dans la table des donjons compétitifs. La progression utilise donc les portes et les instances de groupe, sans classement ni réglage de Stasis. Le [guide de WakfuLabs](https://wakfulabs.com/dungeons/antre-de-bovis/) complète les indications de [MethodWakfu](https://methodwakfu.com/quetes/principales/amakna/). La recherche Wakfuli n’a pas donné de composition détaillée vérifiable.

- QA138, vues 4 à 7 et 42 à 47. Deux Grouillards, un Déchiqueteur du Culte et un Déchiqueteur Grouilleux remplacent Bovis à l’entrée. Victoire en six tours, puis passage impossible. L’élément interactif 25581 bloque la même case que la porte 25596.
- QA139, vues 4 à 18. Après synchronisation des deux éléments, nouvelle victoire en trois tours (+8 148 XP chacun). Alizane traverse le pont (11, −14), atteint la deuxième salle (17, −13) et n’a pas encore validé le sauvetage.

Le placement des groupes et la composition de la deuxième salle restent estimés. Les cinématiques et les piliers en combat ne sont pas reproduits.

- QA139, vues 19 à 29. Victoire en deux tours contre le Déchiqueteur, le Grouillard et l’Assassin (+2 449 XP chacun), puis passage du deuxième pont.
- Vues 30 à 44. Mimi rejoint les trois Iops contre Jemmy, Janes et Miouze. La victoire rapporte 15 228 XP de combat à chacun. À 05 h 39 min 03, le serveur enregistre 5346, termine 2711 et lance 2720 pour chacun des trois personnages. Les héros avaient déjà 2711 dans la sauvegarde. Ce résultat ne vérifie pas leur accès initial à cette quête. Le troisième pont est franchissable.
- Vues 46 à 49. Bovis niveau 38 est présent dans la dernière salle avec Mimi dans le camp allié.
- Vue 62. Belliane achève Bovis au quatrième tour. Les trois notifications de fin apparaissent ensemble. Chacun reçoit 26 390 XP de combat. Le chat affiche un gain de 500 kamas. Les trois journaux enregistrent 5358, la fin de 2720 et le démarrage de 2712. Ce test ne vérifie pas encore la remise de la laine à Magnum.
