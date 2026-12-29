# Domaine Sauvage — Bworkball

## Digne d’un Bwork (1638)

Les trois panneaux du terrain 719 lançaient des combats classiques dans les gradins. Ils ouvrent désormais trois matchs successifs sur la pelouse. Le capitaine reçoit les huit sorts du client via l’état 2338. Pour gagner, son équipe doit avoir la balle et marquer dans la zone adverse. Les héros du groupe suivent la quête sans remplacer les joueurs recrutés. Les matchs ne distribuent pas de butin de monstre.

## Vérification en jeu du 29 décembre 2026

Client isolé et muet, Alizane, Belliane et Liorane, niveau 55. La campagne utilise un niveau ajusté et une sauvegarde dans le camp. Les reprises ont été faites depuis des points enregistrés avant les panneaux, sans valider les objectifs par commande.

| Panneau | Objectif | Observation |
| --- | --- | --- |
| 20383 | 3079 | QA220, captures 4 à 12. Alizane prend la balle, utilise les bottes, récupère la balle au troisième tour et marque. Après fermeture du résultat, le personnage revient devant le panneau en (-11, 6, -6). |
| 20407 | 3080 | QA221, captures 5 à 27. Recrutement et contrôle du Receveur, du Bloqueur et du Passeur. Après une reprise de balle, deux passes aboutissent au touchdown du Receveur. |
| 20406 | 3081 | QA221, captures 29 à 48. Le Passeur reprend la balle, avance et sert le Receveur. Celui-ci marque au troisième tour. Les trois notifications de fin apparaissent ensemble et le journal propose la quête 1665. |

La première version du retour laissait le personnage sur la pelouse. La correction conserve le point de départ. Après chaque victoire, les journaux du serveur local confirment l’objectif pour chacun des trois personnages. Les captures restent sur le poste QA.

## Digne d’un Bwork II (1665)

QA221, captures 49 à 64. Sortie par la grille, traversée du camp et retour auprès du Chef Bwork dans ses quartiers. À l’ouverture du dialogue, le serveur valide l’objectif 3082 et la quête 1665 pour les trois personnages, puis lance la quête 1639. La réponse sur la victoire au Bworkball est proposée et a été sélectionnée. L’objectif demande de parler au chef et se valide avant le choix de la réponse.

## Références et limites

Les panneaux, états, sorts, types de joueurs et zones proviennent des données du client. Le [guide MethodWakfu du Domaine Sauvage](https://methodwakfu.com/quetes/principales/domaine-sauvage/) décrit les trois matchs, les rôles et la condition de victoire à l’étape 16. Les recherches sur Wakfuli n’ont pas fourni de deuxième description détaillée. Les compositions, le placement de départ et les décisions de l’équipe adverse sont des reconstitutions. Les passes ont été vérifiées côté joueur. Les adversaires ne coordonnent pas encore de passes. La défaite et la déconnexion en cours de match restent à vérifier en jeu.

Les tests ciblés incluant les scénarios, les combats et les quêtes passent sur les deux branches locales (330 pour la PR et 305 pour le PTS).
