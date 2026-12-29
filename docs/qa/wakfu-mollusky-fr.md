# Du Kralaboss aux galeries de Bonta

Le 29 décembre, Alizane, Belliane et Liorane ont terminé cinq quêtes distinctes dans le client 1.94.3 muet sur un bureau non interactif. Elles ont joué avec de l’équipement de test et un niveau précédemment ajusté à 49. Elles ont atteint le niveau 54 en jouant. Les numéros QA renvoient aux captures locales. Les reprises de sauvegarde et les héros supplémentaires ne comptent pas dans le total.

## Coqueline et le Kralaboss (3220)

QA198, vues 12 à 21. Le dialogue de Coqueline lance la quête. Le Yokai Capturé couvre parfois Coqueline. Il faut alors la sélectionner dans la liste des cibles. Ce chevauchement reste à corriger.

QA199, vues 3 à 79. En stasis 2, entrer chez les Mollusky ne donne aucun œuf. La première salle valide 6730, la suivante 6729. Le Kaskargo apparaît dans la deuxième salle de cet essai à trois, ce qui diffère de la composition attendue d’après [MethodWakfu](https://methodwakfu.com/quetes/principales/zinit-premiere-partie/). Voir aussi la [fiche du donjon sur Wakfuli](https://wakfuli.com/encyclopedia/dungeons/34).

Au septième tour, les personnages tuent le Kralaboss en dernier. Chacun reçoit 635 779 XP et un œuf 21600. L’objectif 6731 est désormais lié à la mort du boss 4240. Les exploits 3287 et 3289 sont exclus du compteur de quêtes.

Vues 89 à 98. La réponse 9648 mène au dialogue 3806. La réponse 9649 remet un œuf par personnage. Les trois œufs disparaissent des inventaires et chaque personnage reçoit 833 639 XP. Le rappel 9672 ne valide plus la remise. La quête 3223 reste ouverte sans le Sceptre Excarné.

## Domaine Sauvage

L’ordre et les indices suivent le [guide de MethodWakfu](https://methodwakfu.com/quetes/domaine-sauvage/). Le descriptif de [Deserted Camps](https://www.youtube.com/watch?v=Ww3Ipyn8ims) confirme l’ordre des quêtes des galeries. Je n’ai pas trouvé de guide équivalent sur Wakfuli. Les identifiants des indices et les textes proviennent des éléments de carte et des scripts du client. L’XP observée correspond à 1,5 fois les valeurs du guide.

| Quête | Contrôle en jeu | XP par personnage |
| --- | --- | ---: |
| Chasse aux reliques (1686) | QA199, vues 99 à 119. Retour à Astrub, bateau via Sufokia, arrivée au Domaine Sauvage. | 57 690 |
| Un camp déserté (1616) | QA200 à 202. Marcher près des objets, examiner le marteau et inspecter la table ne suffisent plus. Les trois vrais indices affichent les bulles du client. La piste commence au dernier clic. | 93 363 |
| Où est Charlie ? (1617) | QA202, vues 14 à 23. Empreintes de Bwork, d’humanoïde et de Bouftou, puis drapeau de Bonta. | 92 304 |
| Un camp déserté (encore) (1618) | QA203, vues 5 à 8. Reprise avant la trappe. La marche seule ne valide plus rien. Examiner le squelette en (8, −4) ouvre le journal 303 en français. Les trois fins s’affichent ensemble. | 92 304 |

QA203, vues 9 à 15. Le personnage principal possède le matériel 17797. Le combat suivant oppose encore deux Bouftous sauvages au groupe au lieu du Bouftou Squelette attendu. Les éboulis et les quêtes 1631 et 1632 restent à vérifier et sont exclus du bilan.

Les suites ciblées avec les données du client passent sur les deux branches de travail (310 tests sur la branche de contribution et 295 sur la branche PTS).
