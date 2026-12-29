# Domaine Sauvage, des galeries de Bonta au camp de Sufokia

Le 29 décembre 2026, Alizane, Belliane et Liorane ont joué ensemble dans le client 1.94.3 sur un bureau non interactif, son désactivé. Les personnages disposent d’équipement de test. Leur niveau, ajusté précédemment à 49, est passé de 54 à 55 pendant cette série. Les numéros QA renvoient aux captures locales. Les reprises et les héros supplémentaires ne comptent jamais deux fois.

Nous avons comparé les étapes 5 à 15 du [guide MethodWakfu](https://methodwakfu.com/quetes/domaine-sauvage/) aux objectifs, cartes, conditions, dialogues, tables de butin et scripts du client. La recherche sur Wakfuli n’a pas donné de guide détaillé de ce passage. Les emplacements des ressources et des groupes sont déduits des cartes et du parcours. Ils restent à comparer case par case au serveur officiel.

## Galeries de Bonta

- 1631. QA205 et QA206, vues 4 à 15. Un Bouftou Squelette, une première pioche en (11, 3), trois squelettes et une seconde pioche en (18, 7). Les deux passages sont distincts. Refaire le premier ne suffit pas. Gain de quête de 92 304 XP par personnage.
- 1632. QA206, vues 17 à 32. Lecture de la lettre, bombe et victoire contre six squelettes. La sortie restait invisible après destruction de la roche. QA207, vues 4 à 6, reprise juste avant la roche. La sortie apparaît et ramène le groupe au Domaine Sauvage. Gain de 230 760 XP par personnage. Le combat dépend encore du déplacement près du corps après la lecture. Les ressources peuvent réapparaître sur la carte partagée.

## Camp de Brâkmar

QA208 et QA209, vues 4 à 11. Les quatre quêtes suivantes rapportent chacune 115 380 XP à chaque personnage. Les quêtes suivantes ne démarrent plus toutes ensemble en approchant du camp.

| Quête | Action vérifiée |
| --- | --- |
| 1620 · Vers un nouveau camp | Rejoindre le site au nord. |
| 1621 · Le Camp brâkmarien | Observer les fissures 20379 et entrer dans les galeries. |
| 1622 · Un explorateur pas très doué | Lire le journal 20427 et entrer dans le souvenir en sépia. |
| 1623 · 70 % de l’archaologie se fait en bibliothèque | Examiner la stèle 20521. Le parchemin 312 apparaît avant la recherche du bourdon. |

## Élémentaire mon cher Lebbocq (1677)

QA209, vues 9 à 23. Le bâton provient du tirage 2355 lors des fouilles à droite. Les autres objets n’avancent pas l’objectif. Vues 24 à 48, deux combats contre trois puis quatre Bouftous Squelettes à gauche. Fusion manuelle de trois fragments dans l’inventaire. Vue 51, atelier et obtention du bourdon. Le bâton et le médaillon sont encore dans l’inventaire de quête à ce stade.

QA210, vues 4 à 7. Après reconnexion, insertion dans la maquette, passage des portes et lecture de la note dans la salle vide. Les trois personnages gagnent chacun 184 608 XP. QA211, vue 4, reprise de la note pour vérifier la bulle du client qui oriente vers Sufokia. Vues 8 à 10, retour par le journal et la sortie des galeries.

## Réserve de Sufokia

- 1678 · Il y a des jours comme ça… QA211, vues 11 à 13. Le passage devant la réserve ne valide rien. Ouvrir la porte mène sur la carte 715, termine la quête et lance la suivante pour les trois personnages.
- 1679 · Aider son prochain. Vues 14 à 25. Réponses 5639 et 5640, puis victoire en deux tours contre deux Excarnés en colère (2798). La victoire valide 3115. Il faut reparler au mineur et choisir 5645 pour terminer 3116. Les trois personnages commencent Bwork n°5. Le mineur répète encore son introduction au retour du combat.

Chacune de ces deux quêtes rapporte 92 304 XP par personnage. Les tests ciblés avec les données du client passent sur les deux branches (311 sur la contribution et 296 sur le PTS).


## Bwork n°5 (1646)

QA211, vues 27 à 30, puis QA212, vues 4 à 18. Les dix laines usagées viennent des tas au sol. Nous avons utilisé la réapparition du même tas au sud du camp. Le compteur 3055 avance chez les trois personnages. Retour dans la réserve, réponse 5634 du mineur, retrait des dix laines et réception d’une essence (17828) dans l’inventaire du meneur uniquement. Les trois personnages terminent 1646 et reçoivent Audience de Bwork. La première tentative en groupe a révélé le problème ci-dessous.

## Audience de Bwork (1637)

QA213 a buté sur la falaise. Pour tester la porte, nous avons repositionné le meneur sur une copie de la sauvegarde, au Drago puis à proximité du camp. Le trajet complet reste à vérifier. QA214 vues 10 et 15, porte bloquée avec les héros et accessible en solo. Le client exige une essence par personnage. La correction attribue les essences manquantes à la remise des laines et rattrape les personnages déjà récompensés au passage de l’objectif 3057.

QA215 vues 1 à 11. Reprise avant 3057, une essence chacun après le rattrapage, porte 20440 franchie en groupe. Le chef propose les réponses 5616, 5621 puis 5622. Seule la dernière termine 3058. Trois notifications de fin, trois licences individuelles (17877) et démarrage de 1638. Le match de Bworkballe reste à tester. QA216, vues 6 à 9. Reprise avant la remise des dix laines après correction. Trois notifications de fin de Bwork n°5 et exactement une essence par personnage dès la réponse du mineur. Cette reprise ne change pas le compteur.
