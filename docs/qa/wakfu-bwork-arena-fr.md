# Domaine Sauvage • Bwork Fou Zéro IV

## Parcours vérifié le 30 décembre 2026

Alizane, Belliane et Liorane, niveau 56, ont repris le parcours sur le client 1.94.3 isolé et muet, à partir de sauvegardes locales. Une seule nouvelle quête entre au compteur, **1641**. Les trois personnages ont reçu la suite, Déblayage (1666), qui reste en cours.

| Session et captures locales | Observation |
| --- | --- |
| QA230–231, v4 à v6 | La porte 20449 envoie l’index 1 pour cette étape. L’index 0 de la sortie 20660 permet de sortir sans perdre la bière ni valider le combat. |
| QA232, v4 à v8 | Les six tonneaux apparaissaient, mais ne pouvaient pas subir les dégâts attendus. La correction cible les zones destructibles 630 du combat. |
| QA233, v4 à v10 et v21 à v27 | Épée céleste brise les tonneaux en (2, −31), (1, −31) puis (1, −33). Les deux premiers niveaux de l’état 2365 apparaissent aux tours 1 et 2. Le troisième déclenche la victoire au tour 4. L’écran de résultat indique 7 143 XP de combat par personnage. Le journal serveur confirme l’objectif 3087, la fin de 1641 et le démarrage de 1666 pour les trois. |
| QA233, v28 à v36 puis QA234, v4 à v6 | Le simple fait de parler au Cuistot validait 3169 sans donner la clef. La réponse 5739 ouvre maintenant le dialogue 2365. Accepter via 5737 donne la clef et valide 3169. |
| QA234, v48 à v53 puis QA236, v4 à v6 | Après le trajet à pied et la validation de 3088 pour les trois, la porte exigeait trois clefs. Trois exemplaires de 17864 dans le sac du meneur ne déverrouillent pas la porte (QA236, v52 et v53). |
| QA237, v4 à v6 | Les deux objets sont marqués comme objets de quête par le client. Après la réponse finale, chaque personnage possède une clef 17864 et une bière 17830. La PR utilise le partage des objets de quête intégré en amont. Le serveur de test local reprend ce partage pour la remise des clefs. |

## Contrôles et limites

Le client définit le sort 4014, la zone 630, l’état 2365 et l’effet 107114. [MethodWakfu, étapes 21 et 22](https://methodwakfu.com/quetes/domaine-sauvage/) décrit l’invulnérabilité, la proximité du tonneau et la limite d’une prise par tour. [WakfuLabs](https://wakfulabs.com/quests/domaine-sauvage/) complète le trajet vers le temple. Les recherches sur Wakfuli et YouTube n’ont pas permis de confirmer indépendamment le placement exact. Les six positions ont été choisies sur les cases praticables et la portée suit le carré de 3 × 3. La défaite, l’épuisement des tonneaux et la fin de Déblayage restent à vérifier en jeu.

Les suites ciblées avec les données du client passent sur les deux arbres de travail, 339 tests côté PR après intégration des changements amont et 308 côté PTS. Le test du combat couvre l’invulnérabilité, la distance, la limite par tour et les trois niveaux.
