# Rii et Astrub — vérification locale du parcours et déploiement sur le PTS

## Méthode

Les essais visuels utilisent le client installé sur un bureau isolé et muet, relié à un serveur local. Les clics, les dialogues et les résultats de combat sont comparés aux journaux de chaque personnage. Le serveur distant fait l’objet d’un contrôle distinct au déploiement.

Le personnage principal a progressé du niveau 1 au niveau 18. Pour tester la condition de niveau de la traversée, une copie de la sauvegarde a ensuite reçu l’expérience du niveau 21. Les journaux de quêtes de la copie sont restés intacts. Deux héros sans la fin du temple ont servi à tester les prérequis individuels. Les parties ont été reprises plusieurs fois après correction.

## Scénarios rejoués dans le client

| Étape | Action et résultat observé |
| --- | --- |
| Dojo de Rii | Lancer les exercices d’Airyna. Le Poutch d’orientation présente les zones rouge et verte. La case verte et les attaques permettent de réussir. Les exercices des éléments, de distance et de ligne de vue se jouent dans leurs arènes. |
| Arrivée à Astrub | Entrer chez Mémé Pâle, parler, sortir par la porte. La scène conduit au hameau et à Goultard. La sortie du tutoriel et le départ sans tutoriel ont été vérifiés séparément. |
| Chez la Mère Michou | Franchir la porte, combattre avec Tristepin, voir le Gélutin et battre Maine Cooyne. Nekark intervient ensuite au ponton. Le rejeu après correction des morts en combat a permis de terminer sans tour bloqué. |
| Pépé Pâle et le temple | Rejoindre le camp par les égouts, traverser le temple et vaincre le boss. La scène d’Ullu ramène ensuite le personnage à Astrub. La rencontre prématurée avec Pépé Pâle au niveau 13 ne débloque pas le bateau. |
| Contrats | Accepter au comptoir et contrôler les prérequis de grade. Vérifier le refus d’un grade prématuré, les objectifs d’interaction, l’abandon d’une embuscade, la reprise, la victoire et les récompenses individuelles. |
| Rang 2 de la cité | Au niveau 21, les contrats des rats et des tombes sont proposés après les deux contrats de rang 1. Le rang 3 est verrouillé. Les héros sans rang 1 validé ne reçoivent aucun de ces contrats. |
| Pizz’Larves | Terminer le mode normal en trois commandes. Vérifier la défaite sans crédit et une partie Arcade à 450 points. La récompense Arcade a été observée en solo. |
| Quêtes environnementales | Changer de zone, revenir et changer de meneur. La progression et le temps restant persistent. La première place en compétition a rapporté 16 878 XP et huit jetons à chaque participant du groupe. |
| Guilde des chasseurs | Les trois personnages obtiennent le même objectif quotidien et le même contrat hebdomadaire pour la tranche 6–20 dans les égouts et pour la tranche 21–35 en ville. |
| Disciple d’Otomaï | Lire les deux pages puis accepter la première liste. Les trois personnages reçoivent la quête. Seule la voyageuse ayant les prérequis obtient la visite pour le départ vers le Zinit. |
| Séparer le bon grain de l’ivraie | Ouvrir les six caisses. Trois déclenchent un combat. Le dernier combat terminé, le titulaire du contrat reçoit 8 851 XP et huit jetons en plus de l’XP de combat. |
| Maître Hiboss | Annoncer le départ, poursuivre le dialogue jusqu’aux indications sur les comptoirs et le Disciple, puis fermer avec la dernière réponse. |
| Ratifus Rex | Une fausse caisse donne un message sans valider le contrat. La caisse près de la brouette déclenche le combat contre Ratifus Rex (130 PV) et deux Ratous (38 PV chacun). L’ouverture seule ne suffit pas à valider le contrat. |
| Port | Avant les visites, le marin propose uniquement de partir du dialogue. Après les visites au niveau 21, refuser laisse la quête ouverte à Astrub. Accepter termine le départ, puis parler à bord termine la traversée. Retourner à Astrub et repartir ne redonne pas la récompense. |

## Contrôles automatisés complémentaires

Les deux branches ont passé 392 tests ciblés de progression, de combat et de groupe, puis 20 tests complémentaires du monde et des chasses. Les tests couvrent notamment les contrats de grades supérieurs, les héros absents ou de niveau insuffisant, la conservation d’une chasse déjà engagée, les remises de ressources du Disciple, les réponses répétées et les confirmations de bateau sans offre préalable. La reprise des boss du Disciple repose sur les victoires enregistrées par le serveur à partir de cette version.

## Points restant à contrôler

La durée exacte des exercices et des trappes ainsi que la composition de certaines embuscades restent à comparer au serveur officiel. Il reste à rejouer la récompense Arcade en équipe, les listes complètes du Disciple puis le dernier retour à Goultard. Les essais ne couvrent pas tous les contrats de tous les grades.

## Dojo de Rii en groupe de trois — 28 décembre

Le groupe comprend Alizane, Belliane et Liorane. Les deux reprises utilisent des copies locales distinctes pour vérifier le début et la fin des leçons.

- Après le dialogue 13258, Alizane combat seule. Les zones de placement sont visibles. La victoire valide l’objectif 10574 dans les trois journaux.
- Pour la dernière leçon, les deux héros reprennent le même état initial qu’Alizane après les six premières leçons. Le combat reste individuel. Trois notifications apparaissent à la victoire. Les trois journaux enregistrent les objectifs 10611 et 10616, la fin de la quête 5143 et 1 154 XP par personnage.
- Le test automatisé vérifie aussi qu’une défaite ne valide aucun objectif de placement. Les six victoires suivantes y sont simulées par les actions de fin de combat.

Le PTS a reçu le correctif à 11 h 43. Le contrôle suivant a confirmé la disponibilité du service et les empreintes du serveur et des PNJ. Les essais visuels ont eu lieu sur la version locale destinée au PTS.

## Tofulailler en groupe de trois — 28 décembre

Le serveur de test précédent permettait de rejoindre le Tofu Royal sans battre les deux premiers groupes. La branche de préparation du PTS reprend désormais la gestion des salles de la branche principale. Le test `Tofuhouse_opens_each_gate_in_order_and_only_the_boss_releases_the_exit` vérifie les grilles 26874 et 26875 puis le téléporteur 26872 dans une même instance.

- Au niveau 21, les trois personnages ont passé deux salles puis perdu contre le boss. Aucun crédit de victoire à ce stade.
- Sur une copie locale équipée et portée au niveau 40, sans modifier les quêtes, le même trajet direct s’arrête à la première grille. Session 20261228-123306-16864, captures 4, 19, 22, 36 et 38. Les deux salles ont été gagnées successivement.
- La victoire en cinq tours contre le Tofu Royal donne 29 002 XP à chacun. Chaque journal valide l’objectif 6187 et le contrat 2138 via 4230. Aucun des trois n’a reçu la plume 12827. La remise 6188 reste à tester. Captures 78 à 81, exploits puis retour aux Champs d’Astrub par la sortie.
- La serrure reste dessinée après la première victoire. Deux demandes de resynchronisation consécutives ont précédé un tour sans commandes utilisables. Le combat a repris à l’expiration du tour.

Références pour le parcours et les monstres du [Tofulailler sur MethodWakfu](https://methodwakfu.com/pvm/le-tofulailler/) et de la [fiche du donjon sur Wakfuli](https://wakfuli.com/encyclopedia/dungeons/27).

## Repères

- [Prologue d’Astrub](https://methodwakfu.com/quetes/principales/astrub/)
- [Chez la Mère Michou](https://methodwakfu.com/pvm/donjons/chez-la-mere-michou/)
- [Comptoirs de mercenaires](https://methodwakfu.com/quetes/comptoirs-de-mercenaires-astrub/)
- [Repères sur les quais d’Astrub](https://guidactik.com/wakfu/guide-de-progression-pour-rush-les-neo-serveurs-wakfu/)
- [Guilde des chasseurs](https://methodwakfu.com/quetes/repetables/guilde-des-chasseurs/)
- [Listes du Disciple](https://methodwakfu.com/quetes/annexes/quete-disciple-dotomai/)
- [Chapitre des Nations](https://wakfu.wiki.gg/wiki/Nations_-_Chapter_1)
