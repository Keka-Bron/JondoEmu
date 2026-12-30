# Domaine Sauvage · Fouilles Bwork et entrée du temple

Le 30 décembre 2026, Alizane, Belliane et Liorane (niveau 56) ont terminé Déblayage (1666) deux fois sur le client local 1.94.3. Le compteur retient une seule quête. Le second parcours sert à contrôler le début de la quête 1684.

## Reproduction

1. Reprendre la sauvegarde de test avant le Cuistot Bwork. Conclure le dialogue 5739 → 2365 → 5737. Chaque personnage reçoit sa propre clé 17864 et sa bière 17830. Rejoindre les fouilles sur la carte 711. Le client vérifie les clés à la porte 20569. Le téléporteur 1298 les conserve.
2. Entrer dans les Fouilles Bwork (717). Avant le correctif, la première salle était vide. Le serveur lit désormais le plan de la carte pour cette aventure hors classement. Vaincre successivement quatre, cinq puis six Bworks Fous (2802, niveau 70, 600 PV). Les portes 20563, 20566 et 20567 s’ouvrent après les combats correspondants.
3. Marcher sur le passage 20568 vers le Grand Hall (718). Vérifier que les trois personnages terminent 3089 et démarrent 1684. Survoler le suivi de la nouvelle quête. Ses trois objectifs doivent encore être en attente.

## Captures locales et observations

| Session | Captures | Résultat |
| --- | --- | --- |
| QA237 | 4–6, 43–44 | Dialogue puis accès en trio. Première salle vide. |
| QA238 | 7–22, 26–38, 43–63 | Victoires en 3, 2 et 5 tours. Chaque personnage reçoit 28 575, 50 602 puis 76 798 XP de combat. |
| QA238 | 67–68 | Trois fins de quête à 01 h 12. Le journal affiche 149 994 XP et 1 000 kamas. La sortie du temple est déjà cochée à l’entrée. |
| QA239 | 4–18, 20–31, 36–58 | Reprise de la sauvegarde devant les fouilles. Victoires en 3, 3 et 4 tours. Les placements peuvent inclure les marches de la salle précédente. |
| QA239 | 61 | À 01 h 26, les trois notifications de fin et les trois objectifs en attente sont visibles ensemble. Les traces confirment les trois démarrages de 1684. |

Le contrôle générique de sortie se déclenchait pendant le changement de carte. L’objectif 3166 exige désormais le passage 20685 du couloir de la Mort (37, 59, −36) et la prise de l’artefact (3165). Le don de l’artefact exige à son tour l’ouverture du passage (3164). Le test vérifie les prérequis, les coordonnées du client et l’exclusion du retour par 20686. Le parcours du temple après le Grand Hall reste à jouer. Une ancienne coche enregistrée avant correction peut subsister.

## Recoupement

[MethodWakfu, étapes 22 et 23](https://methodwakfu.com/quetes/principales/domaine-sauvage/) indique les trois effectifs et 99 996 XP de quête. Le client QA affiche 1,5 fois cette valeur. La cause du multiplicateur reste à confirmer. [WakfuLabs](https://wakfulabs.com/quests/domaine-sauvage/) situe le mécanisme avant l’artefact et la fuite à l’est. La [description vidéo du pas du Bwork](https://www.youtube.com/watch?v=mjGJ98oTNuY) concerne la suite. La recherche Wakfuli n’a pas fourni de guide précis pour ces salles.
