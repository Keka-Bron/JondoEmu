# Domaine Sauvage — les quatre gemmes du temple Bwork

Le 30 décembre 2026, Alizane, Belliane et Liorane ont récupéré chacune une gemme de chaque couleur dans le monde 718. La quête 1684 reste ouverte. Le compteur de fins de quêtes reste donc inchangé.

## Parcours reproduit

Client 1.94.3 en français, trio niveau 56, serveur local, reprises de sauvegardes entre corrections. Les références QA indiquent les captures locales du rendu du jeu. Les quantités ont été contrôlées séparément dans la sauvegarde de chaque personnage.

| Épreuve | Actions et constat | Captures |
|---|---|---|
| Salles infinies | Depuis les fouilles, prendre à droite, à gauche puis au milieu. À la première visite, la salle était vide. Après correction, vaincre les deux Excarnés, parler à l’archaologue et recommencer le dialogue. Une seule gemme verte par personnage, y compris après la répétition. Sortie par 20601. | QA239 v62–71, QA240 v4–12, QA241 v4–18 |
| Pas du Bwork | Partir de (5,16), suivre les 21 pas jusqu’à (15,16), avancer jusqu’à (15,12) et parler à l’archaologue. Retour en sens inverse sans combat. Un détour volontaire en (6,17) déclenche deux adversaires. Victoire en deux tours. | QA242 v4–24 |
| Prison | Vaincre le gardien, ouvrir le coffre 20672 puis la grille 20662. Les héros conservaient leur clef. Après correction, les trois clefs sont consommées. Battre les deux autres gardes puis parler à l’archaologue. Chaque personnage reçoit la gemme jaune. Seule Alizane reçoit le sceptre anti-totem. | QA243 v6–20, QA244 v4–18 |
| Totems | Utiliser le sceptre, vaincre un gardien puis trois dans la seconde salle. Le premier essai regroupait deux ennemis à tort. Après correction, victoire en un puis deux tours. Parler à Lebbocq pour la gemme rouge. | QA245 v4–21, QA246 v4–34 |

Le déclencheur de zone 20619 du client fournit les cases dangereuses à leur altitude. Le test vérifie la route et une fausse case. La grille de prison utilise une remise individuelle pour les héros éligibles. Après le dernier dialogue, chacun possède exactement un exemplaire des objets 17857, 17858, 17859 et 17860, sans clef 17855 restante.

## Références et limites

- [MethodWakfu, étape 23](https://methodwakfu.com/quetes/principales/domaine-sauvage/) pour les mécanismes et la répartition des combats.
- [Oropo Project](https://oropoproject.wordpress.com/guide/quest-achievements/questline-wild-estate/) pour les éléments des quatre épreuves et [description du parcours vidéo](https://www.youtube.com/watch?v=mjGJ98oTNuY) pour les directions, comparées au terrain du client.
- Les associations entre les archaologues nationaux et leurs salles ainsi que les positions exactes sont déduites. Aucune confirmation indépendante de ces positions trouvée sur Wakfuli.
- Au placement dans la seconde salle des totems, un héros a commencé de l’autre côté du seuil ouvert. Le combat est resté jouable. La remise des gemmes aux statues, le gardien de l’artefact et la fuite restent à valider.
- Tests ciblés avec données client, 343 réussites sur la branche de contribution et 312 sur la variante locale du PTS. Ces résultats ne prouvent pas un déploiement.
