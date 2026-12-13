# Almanax — preuves natives du snapshot

Snapshot du **2026-12-13T16:16:21.817120+01:00** (heure de Paris).

**274 / 390 quêtes validées** dans l’union des preuves contrôlées et des 4 validations héritées, soit **+270** pour ce lot.

Le journal contient 270 événements de fin et 270 ID de quête distincts. 270 ID passent le contrôle des gains et du journal. Les répétitions ne font jamais augmenter le compteur de quêtes distinctes.

Les validations héritées sont 956, 957, 958 et 959 ([commit de référence](https://github.com/MaelHan/JondoEmu/commit/1e91f085ce6e91a161bf1500e04e5f9f15ede661)). Elles sont conservées même si elles ne sont pas encore rejouées dans ce snapshot. Il reste 116 quêtes sans validation dans cette union.

Ce snapshot ne prétend pas valider les 390 quêtes. Les tests C#, les plans de parcours et les quêtes seulement restaurées dans le code ne créent aucune validation native. Le delta global du README doit être ajouté à son état courant, en traitant séparément toute réconciliation préalable des totaux.

## Ce que couvre le parcours

Les actions de quête passent par les dialogues, l’autel, les interactions et l’inventaire du client natif isolé. Le journal terminé et les variations d’XP, de kamas et d’inventaire sont ensuite lus. Les identifiants de PNJ, les réponses et les passages conservés dans le manifeste permettent de retrouver les étapes enregistrées.

Les quantités de ressources ordinaires nécessaires aux offrandes sont préparées avant le snapshot de récompense (272 événements de préparation, dont 271 ajustements d’inventaire). Le calendrier de test est isolé et avancé à la date de chaque quête. Ces fixtures évitent d’attendre les dates réelles ou de récolter les ressources ; elles ne valident pas d’objectif.

Autres préparations déclarées présentes : 0 lot(s) de cylindres servant d’entrée à l’échange 1066, 0 préparation(s) de caractéristiques par le chat administrateur natif sans modifier la sagesse, 0 sélection(s) d’alignement pour les conditions de Bonta/Brâkmar. Ces événements restent séparés des récompenses.

Les premières portes des salles sont jouées dans le client (46 passages enregistrés). Les trajets ultérieurs peuvent employer un déplacement QA déclaré (512 trajets), avec assertion que les objectifs restent inchangés. Le snapshot contient 0 trajet dont l’arrivée native préalable n’a pas été retrouvée dans le journal exporté.

Le conducteur n’injecte ni tick de quête, ni victoire de combat, ni gain de quête. Pour les chasses, la preuve doit montrer la victoire naturelle, le coffre attribué, puis son ouverture dans l’inventaire ; les gains du combat sont séparés du snapshot d’ouverture. Les chances des objets supplémentaires des coffres restent une reconstruction explicite, distincte des quantités garanties documentées.

Bryss, s’il apparaît dans les lignes ci-dessous, est joué avec une substitution privée explicite et réversible. Sa date de scénario n’est pas présentée comme une date officielle récurrente. Le calendrier du dépôt n’est pas modifié.

## Contrôle des récompenses

Profil de calcul : niveau 200, bonus de personnage 5 %, bonus serveur 0 %, limite individuelle 100 %. Les calculs respectent les troncatures du moteur et le bonus Almanax du jour.

Les offrandes sont recalculées indépendamment depuis le catalogue : retrait exact de l’offrande, Almatons 13330, page 13345 lorsque 954 est active, XP et kamas. Les autres quêtes comparent réellement les gains à l’objet `expected` enregistré ; leur XP et leurs kamas sont en plus recalculés depuis leur étape de catalogue. Les échanges 953/954/1066 et les contenus garantis des quatre coffres ont également une règle d’inventaire indépendante. Un booléen `exactRewardAudit` seul ne suffit pas.

L’année du dragon 954 consomme 365 pages. Le Dolmanax appartient à la récompense du succès 568 et doit être observé dans un événement distinct ; il n’est pas ajouté artificiellement aux gains de la quête.

## Quêtes terminées enregistrées

Les quantités d’objets sont des deltas d’inventaire : un signe négatif signifie une consommation. Une ligne par exécution conservée ; le compteur utilise l’union des ID.

| Quête | Date du scénario | XP | Kamas | Objets (ID : delta) | Actions / trajets | Contrôle |
|---|---|---:|---:|---|---|---|
| 965 | 2026-09-26 | 2624999 | 10995 | 11110 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 966 | 2026-09-22 | 2624999 | 3980 | 13330 : +17; 13345 : +1; 18366 : -2 | 10 actions, 4 trajets | OK |
| 968 | 2026-09-18 | 2624999 | 989 | 310 : -9; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 969 | 2026-09-20 | 2624999 | 21594 | 13330 : +17; 13345 : +1; 17197 : -4 | 10 actions, 2 trajets | OK |
| 970 | 2026-09-21 | 2624999 | 769 | 62 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 971 | 2026-09-23 | 2624999 | 5981 | 8753 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 998 | 2026-12-13 | 2624999 | 8993 | 7033 : -30; 13330 : +17; 13345 : +1 | 6 actions, 4 trajets | OK |
| 1007 | 2026-09-19 | 2624999 | 4551 | 2620 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1011 | 2026-09-24 | 2624999 | 1495 | 13330 : +17; 13345 : +1; 14635 : -3 | 10 actions, 2 trajets | OK |
| 1012 | 2026-09-25 | 2624999 | 945 | 13330 : +17; 13345 : +1; 29378 : -3 | 10 actions, 2 trajets | OK |
| 1072 | 2026-01-01 | 2624999 | 8400 | 13330 : +17; 13345 : +1; 29379 : -1 | 2 actions, 2 trajets | OK |
| 1073 | 2026-01-02 | 2624999 | 395 | 521 : -4; 13330 : +17; 13345 : +1 | 2 actions, 0 trajets | OK |
| 1074 | 2026-01-03 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 22217 : -1 | 10 actions, 4 trajets | OK |
| 1075 | 2026-01-04 | 2624999 | 13721 | 11327 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1076 | 2026-01-05 | 2624999 | 10995 | 11109 : -10; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1077 | 2026-01-06 | 2624999 | 2111 | 418 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1078 | 2026-01-07 | 2624999 | 615 | 417 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1079 | 2026-01-08 | 2624999 | 395 | 13330 : +17; 13345 : +1; 13487 : -6 | 10 actions, 2 trajets | OK |
| 1080 | 2026-01-09 | 2624999 | 769 | 821 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1081 | 2026-01-10 | 2624999 | 1253 | 1700 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1082 | 2026-01-11 | 2624999 | 1231 | 13330 : +17; 13345 : +1; 13489 : -6 | 10 actions, 2 trajets | OK |
| 1083 | 2026-01-12 | 2624999 | 4200 | 350 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1084 | 2026-01-13 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13937 : -2 | 10 actions, 2 trajets | OK |
| 1085 | 2026-01-14 | 2624999 | 10995 | 11107 : -10; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1086 | 2026-01-15 | 2624999 | 4551 | 3002 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1087 | 2026-01-16 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 13491 : -6 | 10 actions, 2 trajets | OK |
| 1088 | 2026-01-17 | 2624999 | 4551 | 13330 : +17; 13345 : +1; 16215 : -2 | 10 actions, 2 trajets | OK |
| 1089 | 2026-01-18 | 2624999 | 593 | 603 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1090 | 2026-01-19 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 21211 : -2 | 0 actions, 0 trajets; reprise après overlay | OK |
| 1091 | 2026-01-20 | 2624999 | 6662 | 8571 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1092 | 2026-01-21 | 2624999 | 11984 | 9968 : -1; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1093 | 2026-01-22 | 2624999 | 197 | 421 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1094 | 2026-01-23 | 2624999 | 769 | 7434 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1095 | 2026-01-24 | 2624999 | 9741 | 13330 : +17; 13345 : +1; 13528 : -2 | 10 actions, 2 trajets | OK |
| 1096 | 2026-01-25 | 2624999 | 6662 | 8057 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1097 | 2026-01-26 | 2624999 | 1187 | 460 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1098 | 2026-01-27 | 2624999 | 395 | 528 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1099 | 2026-01-28 | 2624999 | 11654 | 13330 : +17; 13345 : +1; 13493 : -2 | 10 actions, 2 trajets | OK |
| 1100 | 2026-01-29 | 2624999 | 593 | 384 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1101 | 2026-01-30 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 13505 : -6 | 10 actions, 2 trajets | OK |
| 1102 | 2026-01-31 | 2624999 | 1187 | 380 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1103 | 2026-02-01 | 2624999 | 769 | 1493 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1104 | 2026-02-02 | 2624999 | 4771 | 10663 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1105 | 2026-02-03 | 2624999 | 4551 | 1614 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1106 | 2026-02-04 | 2624999 | 19153 | 11927 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1107 | 2026-02-05 | 2624999 | 4551 | 13330 : +17; 13345 : +1; 16219 : -6 | 10 actions, 2 trajets | OK |
| 1108 | 2026-02-06 | 2624999 | 769 | 147 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1109 | 2026-02-07 | 2624999 | 1143 | 13330 : +17; 13345 : +1; 16168 : -6 | 10 actions, 2 trajets | OK |
| 1110 | 2026-02-08 | 2624999 | 197 | 303 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1111 | 2026-02-09 | 2624999 | 13721 | 13330 : +17; 13345 : +1; 15041 : -2 | 10 actions, 2 trajets | OK |
| 1112 | 2026-02-10 | 2624999 | 3628 | 13330 : +17; 13345 : +1; 14280 : -6 | 10 actions, 2 trajets | OK |
| 1113 | 2026-02-11 | 2624999 | 7190 | 1779 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1114 | 2026-02-12 | 2624999 | 5563 | 291 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1115 | 2026-02-13 | 2624999 | 197 | 441 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1116 | 2026-02-14 | 2624999 | 593 | 9472 : -9; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1117 | 2026-02-15 | 2624999 | 11984 | 13330 : +17; 13345 : +1; 17060 : -1 | 10 actions, 2 trajets | OK |
| 1118 | 2026-02-16 | 2624999 | 593 | 13330 : +17; 13345 : +1; 17169 : -6 | 10 actions, 2 trajets | OK |
| 1120 | 2026-02-18 | 2624999 | 4551 | 13330 : +17; 13345 : +1; 16154 : -6 | 10 actions, 2 trajets | OK |
| 1121 | 2026-02-19 | 2624999 | 1187 | 1794 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1122 | 2026-02-20 | 2624999 | 13062 | 8788 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1123 | 2026-02-21 | 2624999 | 1737 | 8145 : -9; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1124 | 2026-02-22 | 2624999 | 7872 | 8356 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1125 | 2026-02-23 | 2624999 | 12116 | 13330 : +17; 13345 : +1; 26321 : -2 | 10 actions, 2 trajets | OK |
| 1126 | 2026-02-24 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 14860 : -2 | 10 actions, 2 trajets | OK |
| 1127 | 2026-02-25 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 19074 : -1 | 10 actions, 2 trajets | OK |
| 1128 | 2026-02-26 | 2624999 | 19153 | 13330 : +17; 13345 : +1; 27434 : -2 | 10 actions, 2 trajets | OK |
| 1129 | 2026-02-27 | 2624999 | 14601 | 13330 : +17; 13345 : +1; 17191 : -4 | 10 actions, 2 trajets | OK |
| 1130 | 2026-02-28 | 2624999 | 5563 | 2602 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1132 | 2026-02-17 | 2624999 | 769 | 13330 : +17; 13345 : +1; 15100 : -1 | 10 actions, 2 trajets | OK |
| 1133 | 2026-03-01 | 2624999 | 769 | 1490 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1134 | 2026-03-02 | 2624999 | 7630 | 13330 : +17; 13345 : +1; 13495 : -5 | 10 actions, 2 trajets | OK |
| 1135 | 2026-03-03 | 2624999 | 7190 | 472 : -20; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1136 | 2026-03-04 | 2624999 | 17240 | 11888 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1137 | 2026-03-05 | 2624999 | 12116 | 1894 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1138 | 2026-03-06 | 2624999 | 769 | 165 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1139 | 2026-03-07 | 2624999 | 10599 | 7300 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1140 | 2026-03-08 | 2624999 | 1627 | 2288 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1141 | 2026-03-09 | 2624999 | 1187 | 401 : -50; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1142 | 2026-03-10 | 2624999 | 505 | 13330 : +17; 13345 : +1; 33318 : -5 | 10 actions, 2 trajets | OK |
| 1143 | 2026-03-11 | 2624999 | 1517 | 1664 : -8; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1144 | 2026-03-12 | 2624999 | 1737 | 1752 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1145 | 2026-03-13 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13913 : -2 | 10 actions, 2 trajets | OK |
| 1146 | 2026-03-14 | 2624999 | 593 | 395 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1147 | 2026-03-15 | 2624999 | 7872 | 13330 : +17; 13345 : +1; 18209 : -5 | 10 actions, 2 trajets | OK |
| 1148 | 2026-03-16 | 2624999 | 8774 | 13330 : +17; 13345 : +1; 13499 : -4 | 10 actions, 2 trajets | OK |
| 1149 | 2026-03-17 | 2624999 | 769 | 8236 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1150 | 2026-03-18 | 2624999 | 769 | 11637 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1151 | 2026-03-19 | 2624999 | 2001 | 445 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1152 | 2026-03-20 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 17973 : -2 | 10 actions, 4 trajets | OK |
| 1153 | 2026-03-21 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 19231 : -2 | 10 actions, 2 trajets | OK |
| 1154 | 2026-03-22 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13931 : -2 | 10 actions, 2 trajets | OK |
| 1155 | 2026-03-23 | 2624999 | 3276 | 13330 : +17; 13345 : +1; 26355 : -1 | 10 actions, 2 trajets | OK |
| 1156 | 2026-03-24 | 2624999 | 1099 | 1456 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1157 | 2026-03-25 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 15686 : -2 | 10 actions, 2 trajets | OK |
| 1158 | 2026-03-26 | 2624999 | 19153 | 11939 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1159 | 2026-03-27 | 2624999 | 1781 | 13330 : +17; 13345 : +1; 17173 : -4 | 10 actions, 2 trajets | OK |
| 1160 | 2026-03-28 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13949 : -2 | 10 actions, 2 trajets | OK |
| 1161 | 2026-03-29 | 2624999 | 17240 | 13330 : +17; 13345 : +1; 13746 : -2 | 10 actions, 2 trajets | OK |
| 1162 | 2026-03-30 | 2624999 | 3980 | 13330 : +17; 13345 : +1; 18370 : -6 | 10 actions, 2 trajets | OK |
| 1163 | 2026-03-31 | 2624999 | 1561 | 13330 : +17; 13345 : +1; 13500 : -6 | 10 actions, 2 trajets | OK |
| 1164 | 2026-04-05 | 2624999 | 2836 | 847 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1165 | 2026-04-01 | 2624999 | 395 | 13330 : +17; 13345 : +1; 13502 : -3 | 10 actions, 2 trajets | OK |
| 1166 | 2026-04-02 | 2624999 | 505 | 13330 : +17; 13345 : +1; 33319 : -5 | 10 actions, 2 trajets | OK |
| 1167 | 2026-04-03 | 2624999 | 15436 | 7410 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1168 | 2026-04-04 | 2624999 | 769 | 734 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1170 | 2026-04-06 | 2624999 | 5563 | 439 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1171 | 2026-04-07 | 2624999 | 197 | 400 : -50; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1172 | 2026-04-08 | 2624999 | 1517 | 2609 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1173 | 2026-04-09 | 2624999 | 5343 | 13330 : +17; 13345 : +1; 14512 : -5 | 10 actions, 2 trajets | OK |
| 1174 | 2026-04-10 | 2624999 | 769 | 785 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1175 | 2026-04-11 | 2624999 | 593 | 1770 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1176 | 2026-04-12 | 2624999 | 13721 | 7404 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1177 | 2026-04-13 | 2624999 | 6377 | 7925 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1178 | 2026-04-14 | 2624999 | 1407 | 416 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1179 | 2026-04-15 | 2624999 | 769 | 8437 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1180 | 2026-04-16 | 2624999 | 197 | 598 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1181 | 2026-04-17 | 2624999 | 4507 | 996 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1182 | 2026-04-18 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13921 : -2 | 10 actions, 2 trajets | OK |
| 1183 | 2026-04-19 | 2624999 | 7190 | 313 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1184 | 2026-04-20 | 2624999 | 6662 | 7291 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1185 | 2026-04-21 | 2624999 | 5871 | 8737 : -1; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1186 | 2026-04-22 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 17990 : -2 | 10 actions, 2 trajets | OK |
| 1187 | 2026-04-23 | 2624999 | 5761 | 13330 : +17; 13345 : +1; 13490 : -5 | 10 actions, 2 trajets | OK |
| 1188 | 2026-04-24 | 2624999 | 3474 | 12017 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1189 | 2026-04-25 | 2624999 | 4947 | 13330 : +17; 13345 : +1; 17138 : -6 | 10 actions, 2 trajets | OK |
| 1190 | 2026-04-26 | 2624999 | 11962 | 13330 : +17; 13345 : +1; 15182 : -1 | 10 actions, 2 trajets | OK |
| 1191 | 2026-04-27 | 2624999 | 2990 | 2551 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1192 | 2026-04-28 | 2624999 | 2374 | 465 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1193 | 2026-04-29 | 2624999 | 989 | 301 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1194 | 2026-04-30 | 2624999 | 4200 | 7059 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1203 | 2026-05-01 | 2624999 | 1517 | 2330 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1204 | 2026-05-02 | 2624999 | 17240 | 9269 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1205 | 2026-05-03 | 2624999 | 8510 | 13330 : +17; 13345 : +1; 15069 : -4 | 10 actions, 2 trajets | OK |
| 1206 | 2026-05-04 | 2624999 | 989 | 382 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1207 | 2026-05-05 | 2624999 | 2748 | 2305 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1208 | 2026-05-06 | 2624999 | 2001 | 471 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1209 | 2026-05-07 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 19399 : -1 | 10 actions, 2 trajets | OK |
| 1210 | 2026-05-08 | 2624999 | 197 | 537 : -20; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1211 | 2026-05-09 | 2624999 | 3474 | 13330 : +17; 13345 : +1; 13731 : -6 | 10 actions, 2 trajets | OK |
| 1212 | 2026-05-10 | 2624999 | 505 | 13330 : +17; 13345 : +1; 33315 : -5 | 10 actions, 2 trajets | OK |
| 1213 | 2026-05-11 | 2624999 | 5981 | 1463 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1214 | 2026-05-12 | 2624999 | 4200 | 405 : -50; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1215 | 2026-05-13 | 2624999 | 8400 | 13330 : +17; 13345 : +1; 13702 : -1 | 10 actions, 2 trajets | OK |
| 1217 | 2026-05-15 | 2624999 | 769 | 13330 : +17; 13345 : +1; 17487 : -2 | 10 actions, 2 trajets | OK |
| 1218 | 2026-05-16 | 2624999 | 7190 | 13330 : +17; 13345 : +1; 16387 : -40 | 10 actions, 2 trajets | OK |
| 1219 | 2026-05-17 | 2624999 | 21154 | 8808 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1220 | 2026-05-18 | 2624999 | 6662 | 7269 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1221 | 2026-05-19 | 2624999 | 2990 | 444 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1222 | 2026-05-20 | 2624999 | 769 | 13330 : +17; 13345 : +1; 29463 : -1 | 10 actions, 2 trajets | OK |
| 1223 | 2026-05-21 | 2624999 | 769 | 6795 : -1; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1224 | 2026-05-22 | 5249998 | 2352 | 1699 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1225 | 2026-05-23 | 2624999 | 2001 | 1847 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1226 | 2026-05-24 | 2624999 | 2990 | 532 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1228 | 2026-05-26 | 2624999 | 8927 | 13330 : +17; 13345 : +1; 13504 : -4 | 10 actions, 2 trajets | OK |
| 1229 | 2026-05-27 | 2624999 | 17987 | 13330 : +17; 13345 : +1; 16483 : -2 | 10 actions, 2 trajets | OK |
| 1230 | 2026-05-28 | 2624999 | 3980 | 13330 : +17; 13345 : +1; 17136 : -6 | 10 actions, 2 trajets | OK |
| 1231 | 2026-05-29 | 2624999 | 1517 | 429 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1232 | 2026-05-30 | 2624999 | 769 | 7436 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1233 | 2026-05-31 | 2624999 | 17240 | 11885 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1234 | 2026-05-14 | 2624999 | 2001 | 1698 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1235 | 2026-05-25 | 2624999 | 1407 | 361 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1236 | 2026-06-01 | 2624999 | 1517 | 379 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1237 | 2026-06-02 | 2624999 | 3980 | 522 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1238 | 2026-06-03 | 2624999 | 1231 | 13330 : +17; 13345 : +1; 13730 : -6 | 10 actions, 2 trajets | OK |
| 1239 | 2026-06-04 | 2624999 | 1165 | 13330 : +17; 13345 : +1; 18666 : -1 | 10 actions, 2 trajets | OK |
| 1240 | 2026-06-05 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 15687 : -2 | 10 actions, 2 trajets | OK |
| 1241 | 2026-06-06 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13988 : -2 | 10 actions, 2 trajets | OK |
| 1242 | 2026-06-07 | 2624999 | 19153 | 11923 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1243 | 2026-06-08 | 2624999 | 4551 | 1610 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1244 | 2026-06-09 | 2624999 | 2001 | 593 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1245 | 2026-06-10 | 2624999 | 395 | 13330 : +17; 13345 : +1; 30825 : -1 | 10 actions, 2 trajets | OK |
| 1246 | 2026-06-11 | 2624999 | 19153 | 13330 : +17; 13345 : +1; 18735 : -1 | 10 actions, 2 trajets | OK |
| 1247 | 2026-06-12 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 14859 : -1 | 10 actions, 2 trajets | OK |
| 1248 | 2026-06-13 | 2624999 | 3562 | 7013 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1249 | 2026-06-14 | 2624999 | 769 | 8143 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1250 | 2026-06-15 | 2624999 | 1407 | 8730 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1251 | 2026-06-16 | 2624999 | 2836 | 1129 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1252 | 2026-06-17 | 2624999 | 1407 | 435 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1253 | 2026-06-18 | 2624999 | 8993 | 13330 : +17; 13345 : +1; 27621 : -30 | 10 actions, 2 trajets | OK |
| 1254 | 2026-06-19 | 2624999 | 10599 | 7299 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1255 | 2026-06-20 | 2624999 | 197 | 289 : -50; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1256 | 2026-06-21 | 2624999 | 395 | 302 : -6; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1257 | 2026-06-22 | 2624999 | 1297 | 8744 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1258 | 2026-06-23 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 25182 : -1 | 10 actions, 2 trajets | OK |
| 1259 | 2026-06-24 | 2624999 | 2396 | 2507 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1260 | 2026-06-25 | 2624999 | 395 | 13330 : +17; 13345 : +1; 27413 : -1 | 10 actions, 2 trajets | OK |
| 1261 | 2026-06-26 | 2624999 | 769 | 13330 : +17; 13345 : +1; 18668 : -1 | 10 actions, 2 trajets | OK |
| 1262 | 2026-06-27 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 17983 : -2 | 10 actions, 2 trajets | OK |
| 1263 | 2026-06-28 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 18539 : -2 | 10 actions, 2 trajets | OK |
| 1264 | 2026-06-29 | 2624999 | 19944 | 13330 : +17; 13345 : +1; 17158 : -2 | 10 actions, 2 trajets | OK |
| 1265 | 2026-06-30 | 2624999 | 989 | 2674 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1340 | 2026-09-01 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 27399 : -2 | 10 actions, 2 trajets | OK |
| 1341 | 2026-09-02 | 2624999 | 395 | 1183 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1342 | 2026-09-05 | 2624999 | 8927 | 8309 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1343 | 2026-09-06 | 2624999 | 6662 | 8250 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1344 | 2026-09-08 | 2624999 | 10995 | 13330 : +17; 13345 : +1; 17995 : -10 | 10 actions, 2 trajets | OK |
| 1345 | 2026-09-10 | 2624999 | 505 | 13330 : +17; 13345 : +1; 33316 : -5 | 10 actions, 2 trajets | OK |
| 1346 | 2026-09-11 | 2624999 | 2836 | 10970 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1347 | 2026-09-09 | 2624999 | 1517 | 2484 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1348 | 2026-09-13 | 2624999 | 2001 | 423 : -50; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1349 | 2026-09-12 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 14284 : -6 | 10 actions, 2 trajets | OK |
| 1350 | 2026-09-15 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 13945 : -2 | 10 actions, 2 trajets | OK |
| 1351 | 2026-09-16 | 2624999 | 15436 | 13330 : +17; 13345 : +1; 18567 : -1 | 10 actions, 2 trajets | OK |
| 1352 | 2026-09-17 | 2624999 | 1165 | 2539 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1353 | 2026-09-03 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 23965 : -1 | 10 actions, 2 trajets | OK |
| 1354 | 2026-09-07 | 2624999 | 10027 | 8780 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1355 | 2026-09-04 | 2624999 | 395 | 13330 : +17; 13345 : +1; 16490 : -1 | 10 actions, 2 trajets | OK |
| 1356 | 2026-09-14 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 14944 : -6 | 10 actions, 2 trajets | OK |
| 1357 | 2026-07-04 | 2624999 | 3584 | 13330 : +17; 13345 : +1; 17177 : -4 | 10 actions, 2 trajets | OK |
| 1358 | 2026-07-01 | 2624999 | 5563 | 8352 : -5; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1359 | 2026-07-02 | 2624999 | 7762 | 13330 : +17; 13345 : +1; 13723 : -1 | 10 actions, 2 trajets | OK |
| 1360 | 2026-07-03 | 2624999 | 747 | 13330 : +17; 13345 : +1; 16404 : -3 | 10 actions, 2 trajets | OK |
| 1361 | 2026-07-05 | 2624999 | 9191 | 7305 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1362 | 2026-07-06 | 2624999 | 197 | 1844 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1363 | 2026-07-07 | 2624999 | 7190 | 13330 : +17; 13345 : +1; 16454 : -50 | 10 actions, 2 trajets | OK |
| 1364 | 2026-07-08 | 2624999 | 4551 | 13330 : +17; 13343 : -2; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1365 | 2026-07-09 | 2624999 | 769 | 7443 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1366 | 2026-07-10 | 2624999 | 769 | 828 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1367 | 2026-07-11 | 2624999 | 5585 | 446 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1368 | 2026-07-12 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 19972 : -2 | 10 actions, 2 trajets | OK |
| 1369 | 2026-07-13 | 2624999 | 9191 | 2654 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1370 | 2026-07-14 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 14278 : -6 | 10 actions, 2 trajets | OK |
| 1371 | 2026-07-15 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 17160 : -2 | 10 actions, 2 trajets | OK |
| 1372 | 2026-07-16 | 2624999 | 16866 | 12431 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1373 | 2026-07-17 | 2624999 | 395 | 364 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1374 | 2026-07-18 | 2624999 | 395 | 1439 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1375 | 2026-07-19 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 17981 : -1 | 10 actions, 2 trajets | OK |
| 1376 | 2026-07-20 | 2624999 | 769 | 389 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1377 | 2026-07-21 | 2624999 | 19153 | 11522 : -1; 13330 : +17; 13345 : +1 | 10 actions, 4 trajets | OK |
| 1378 | 2026-07-22 | 2624999 | 3144 | 1825 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1379 | 2026-07-23 | 2624999 | 747 | 1728 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1380 | 2026-07-24 | 2624999 | 8993 | 470 : -10; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1381 | 2026-07-25 | 2624999 | 17240 | 13330 : +17; 13345 : +1; 13736 : -3 | 10 actions, 2 trajets | OK |
| 1382 | 2026-07-26 | 2624999 | 12116 | 13330 : +17; 13345 : +1; 26319 : -3 | 10 actions, 2 trajets | OK |
| 1383 | 2026-07-27 | 2624999 | 593 | 13330 : +17; 13345 : +1; 17168 : -6 | 10 actions, 2 trajets | OK |
| 1384 | 2026-07-28 | 2624999 | 10599 | 8347 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1385 | 2026-07-29 | 2624999 | 9191 | 13330 : +17; 13345 : +1; 18357 : -2 | 10 actions, 2 trajets | OK |
| 1386 | 2026-07-30 | 2624999 | 989 | 883 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1387 | 2026-07-31 | 2624999 | 19153 | 13330 : +17; 13345 : +1; 18733 : -2 | 10 actions, 2 trajets | OK |
| 1388 | 2026-08-01 | 2624999 | 197 | 428 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1389 | 2026-08-02 | 2624999 | 8400 | 13330 : +17; 13345 : +1; 15071 : -4 | 10 actions, 2 trajets | OK |
| 1390 | 2026-08-03 | 2624999 | 5981 | 6965 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1391 | 2026-08-04 | 2624999 | 8400 | 12438 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1392 | 2026-08-05 | 2624999 | 10995 | 11106 : -10; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1393 | 2026-08-06 | 2624999 | 329 | 13330 : +17; 13345 : +1; 13727 : -6 | 10 actions, 2 trajets | OK |
| 1394 | 2026-08-07 | 2624999 | 2111 | 9383 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1395 | 2026-08-08 | 2624999 | 395 | 747 : -1; 13330 : +17; 13345 : +1 | 8 actions, 2 trajets | OK |
| 1396 | 2026-08-09 | 2624999 | 395 | 2659 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1397 | 2026-08-10 | 2624999 | 505 | 13330 : +17; 13345 : +1; 33320 : -5 | 10 actions, 2 trajets | OK |
| 1398 | 2026-08-11 | 2624999 | 15436 | 7408 : -3; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1399 | 2026-08-12 | 2624999 | 12732 | 13330 : +17; 13345 : +1; 17150 : -4 | 10 actions, 2 trajets | OK |
| 1400 | 2026-08-13 | 2624999 | 16866 | 12443 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1401 | 2026-08-14 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 21206 : -1 | 10 actions, 2 trajets | OK |
| 1402 | 2026-08-15 | 2624999 | 1517 | 13330 : +17; 13345 : +1; 13728 : -6 | 10 actions, 2 trajets | OK |
| 1403 | 2026-08-16 | 2624999 | 5585 | 13330 : +17; 13345 : +1; 16385 : -40 | 10 actions, 2 trajets | OK |
| 1404 | 2026-08-17 | 2624999 | 593 | 442 : -30; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1405 | 2026-08-18 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 26033 : -2 | 10 actions, 2 trajets | OK |
| 1406 | 2026-08-19 | 2624999 | 769 | 3207 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1407 | 2026-08-20 | 2624999 | 3144 | 13330 : +17; 13345 : +1; 17134 : -6 | 10 actions, 2 trajets | OK |
| 1408 | 2026-08-21 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 22052 : -1 | 10 actions, 4 trajets | OK |
| 1409 | 2026-08-22 | 2624999 | 8070 | 13330 : +17; 13345 : +1; 16467 : -40 | 10 actions, 2 trajets | OK |
| 1410 | 2026-08-23 | 2624999 | 19153 | 11936 : -2; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1411 | 2026-08-24 | 2624999 | 6662 | 13330 : +17; 13340 : -3; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1412 | 2026-08-25 | 2624999 | 8993 | 13330 : +17; 13345 : +1; 16456 : -50 | 10 actions, 2 trajets | OK |
| 1413 | 2026-08-26 | 2624999 | 21990 | 13330 : +17; 13345 : +1; 22222 : -1 | 10 actions, 2 trajets | OK |
| 1414 | 2026-08-27 | 2624999 | 6377 | 602 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1415 | 2026-08-28 | 2624999 | 593 | 476 : -40; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1416 | 2026-08-29 | 2624999 | 2111 | 9382 : -6; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1417 | 2026-08-30 | 2624999 | 5981 | 8391 : -1; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |
| 1418 | 2026-08-31 | 2624999 | 769 | 7454 : -4; 13330 : +17; 13345 : +1 | 10 actions, 2 trajets | OK |

## Limites du snapshot

Empreinte SHA-256 du préfixe complet lu : `5b98875da0f9a0129ff4cae388da160b8c4644e062d23de7a11985df29e90f20`. 0 octets de fin incomplets ont été différés, et 0 doublons stricts de journal ont été ignorés.

1 événement(s) ont été repris après une interruption d’overlay. Le manifeste conserve les actions disponibles et indique ces reprises ; il ne reconstitue pas de clic absent du journal.

Aucune divergence de gain ni journal incomplet dans les événements de fin contrôlés.

Les comptes, noms de personnages, identités de processus, clés et chemins locaux sont absents des fichiers publiables.
