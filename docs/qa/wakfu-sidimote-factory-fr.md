# Nations IV — accès à Sidimotes & Co

Le 29 décembre, Alizane, Belliane et Liorane (niveau 41, équipement de test) ont joué sur le client local 1.94.3 muet et isolé. Le suivi porte sur les objectifs de 2771. Les captures restent dans les sessions QA.

| Captures | Vérification |
|---|---|
| QA154 v9–26 | Après Jenry, victoire en deux tours à Tainéla. 5580 validé pour les trois personnages. |
| QA154 v27–47 | Zaap de Brâkmar puis dragodinde vers les Landes. La réponse 8936 à Renémille valide 5581. L’utilisation de la porte 26832 valide 6035 et mène aux Bas-fonds. |
| QA154 v48–74 | Près de l’usine, réponses 8935 et 9116. Puis Savhanna, Raklur, Vilelangue et retour à Renémille. Les trois personnages obtiennent 6186, 6036, 6038 à 6041 puis 6037. |
| QA154 v75–86 | Les trois sas valident 6043–6045 puis 6042. La scène 17893 se joue à l’entrée. Les sas étaient déserts. Le défi des gardes et les services payants restent à vérifier. |
| QA154 v87–93 et QA155 v1–6 | La grille 27090 ferme la seule case du couloir (−30, −4). Les clics derrière la grille ne produisent aucune demande de déplacement. |
| QA156 v1–6 | Même sauvegarde en (−30, −2). Après 6042, le clic traverse la grille jusqu’en (−30, −7). Le groupe rejoint le bureau et la scène 17852 se lance. |
| QA156 v8–12 | Entrée dans le bureau, 6046 puis fin de 2771 sur les trois journaux. La quête 2927 ne démarre pas. La réponse 8843 mène au renvoi par les gardes. |
| QA157 v4–7 | Après reprise devant la porte, 2771 se termine et 2927 démarre trois fois. Le choix 8842 ramène au dialogue d’accueil sans négociation. |
| QA158 v4–13 | Reprise après l’entrée au bureau, niveau 42. Réponse 8877, renvoi sans crédit. |
| QA158 v14–23 | Nouvelle tentative avec 8842, 8850, 8855, 8857, 8870, 8873, 8875, 8878, 8880, 8882, 8893, 8896, 8899, 8902, 8905, 8908 et 8909. Seul le dernier choix valide 6048 pour le groupe. |
| QA158 v24–26 | Avant la correction des remises, seule Alizane a les 100 seaux. Quantité de 200 à 100 et crédit 6063 pour elle seule. |
| QA159 v4–7 | Matériaux préparés sur une copie de la sauvegarde locale après négociation. La caisse disparaît des trois sacs, mais le jeu ouvre une rumeur du gouverneur. |
| QA160 v4–10 | Le retour à la liste propose encore la caisse déjà remise. Un second clic ne débite rien. |
| QA161 v4–10 | Reprise avant les remises. Chaque choix disparaît après la transaction. Vérification des trois inventaires après chaque clic, chacun fournit 1 caisse, 1 manche, 1 fil, 10 poudres et 100 seaux. |
| QA161 v11–18 | La réponse 9094 valide 6049. Une seconde conversation valide 6197 pour les trois. L’ancienne réponse est encore affichée à la réouverture. Entrée par le rideau. |
| QA161 v19–85 | Alizane seule utilise Poussage et gagne les trois combats de caisses en un tour chacun. Les objectifs 6065, 6066 et 6067 sont crédités à chaque personnage. |
| QA161 v86–92 | Le levier près de C valide 6064. Fin de 2927 et lancement de 2928 pour les trois. Bourse de 20 000 à 23 000 kamas. La porte 26840 donne accès au tunnel. |

Le [guide de Brâkmar](https://methodwakfu.com/quetes/principales/brakmar/) confirme le passage des sas puis la traversée de l’usine. Le choix de retirer la barrière après l’entrée repose sur la carte et les essais locaux. Le moment exact de son ouverture sur le serveur officiel reste à confirmer.

Le client donne les textes et les conditions des choix. La succession des dialogues est déduite des répliques et du guide, qui signale des variations selon les classes et métiers. Le parcours testé concerne trois Iops. Les variantes, dont le paiement en kamas, ne sont pas validées. Aucun détail exploitable trouvé sur Wakfuli pour ces choix.

## Suite au palais

QA161 v95–99, Renémille valide 6068 pour les trois journaux devant la porte. La scène d’entrée se joue en v104–108. Les deux premières salles traversées en v110–113 sont vides, puis des momies apparaissent en v114. Le client contient la carte 1084 et ses portes mais la lecture de Dungeon.All ne donne pas de fiche avec ce monde ou le monstre 4054. La composition des salles reste à établir. La quête 2928 n’est pas comptée à cette étape.

QA162 v4–10, reprise après le levier et retour au bureau. La réponse 9096 affiche le dialogue 3605 à propos de Kroutânkharton sans valider le combat. Le dernier choix ferme le dialogue.
