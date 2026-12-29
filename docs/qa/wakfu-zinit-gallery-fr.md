# Nations I – Galerie du culte et retour à Astrub

Contrôle du 29 décembre 2026 avec le client 1.94.3 en français, sur un serveur local isolé. Les références v indiquent les captures conservées dans les sessions QA locales. Alizane était la seule à avoir la quête active. Belliane et Liorane ont participé aux combats. Les reprises utilisent des sauvegardes locales.

## Reproduction et contrôle

- QA111, v31 à v36. La galerie 987 était vide. La sortie renvoyait à l'entrée de la plage sans permettre de rejoindre Ullu.
- QA112, v24 et v44. Les trois Iops remportent les deux combats de gardes en cinq tours chacun. La foreuse 25374 s'active ensuite. Premier essai avec un état de foreuse copié sur les héros sans la quête. La correction des critères individuels est dans la PR #442.
- QA113, v4 à v6 et v68. Nouvelle activation, état enregistré uniquement pour Alizane. Victoire au douzième tour contre Baxtock Sterman et six gardes. Belliane est KO. Alizane et Liorane gagnent chacune 21 697 XP. La sortie 25430 est ouverte. Premier essai de la scène sur la plage avec deux Ullu visibles.
- QA114, v4 à v10. Reprise devant la sortie après le combat. La scène 2029 joue désormais dans la carte 989 avec un seul Ullu. Au retour sur la plage 986, seul l'objectif 5308 est validé. Parler à Ullu termine 2689 et lance 2690. Gain de 25 384 XP, 500 kamas et une Ceinture du Héros débutant.
- QA114, v11 à v22. Retour au camp, passage aux récifs, puis retour au port d'Astrub par la réponse 7973 de Matou Meuplet.

- QA115, v6 à v10. Pépé Pâle ne valide plus 2690 au premier contact. Le choix 7993 ouvre la suite. Seule la réponse 7994 termine la quête (+2 308 XP) et lance 2691.
- QA116, v4. Arrivée à pied au Bibliotemple, à deux cases de Jenry. La quête 2691 reste en cours.
- QA117, v3 à v13. Après reprise, les trois personnages sont regroupés. L'objectif 5311 reste ouvert jusqu'à la réponse 6753. Le parchemin apparaît à l'écran avec le dessin du dragon. Le journal serveur enregistre 2691 puis 5492 (bilan du chapitre, objectif 11376) et lance 2692 pour Alizane seule. Gain de 2 966 XP et du Vieux parchemin des archives. Ne pas compter le bilan du chapitre comme une aventure indépendante.

## Sources et limites

Cartes, textes, dialogues et scripts 2019, 2029 et 2031 du client. Vérification du déroulement général avec [MethodWakfu](https://methodwakfu.com/quetes/principales/plage-zinit/) et [WakfuLabs](https://wakfulabs.com/quests/nations-chapitre-1/). Aucun résultat précis trouvé sur Wakfuli.

La position et la composition des patrouilles ainsi que les renforts du boss sont reconstitués. La progression de la foreuse repose sur une variable de quête. Le test ne démontre ni l'identité des combats avec le serveur officiel ni la progression simultanée de trois personnages éligibles.
