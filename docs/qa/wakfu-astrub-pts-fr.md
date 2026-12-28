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

La durée exacte des exercices et des trappes ainsi que la composition de certaines embuscades restent à comparer au serveur officiel. Il reste à rejouer la récompense Arcade en équipe. Les essais ne couvrent pas tous les contrats de tous les grades.

## Dojo de Rii en groupe de trois — 28 décembre

Le groupe comprend un meneur et deux héros. Les deux reprises utilisent des copies locales distinctes pour vérifier le début et la fin des leçons.

- Après le dialogue 13258, le meneur combat seul. Les zones de placement sont visibles. La victoire valide l’objectif 10574 dans les trois journaux.
- Pour la dernière leçon, les deux héros reprennent le même état initial que le meneur après les six premières leçons. Le combat reste individuel. Trois notifications apparaissent à la victoire. Les trois journaux enregistrent les objectifs 10611 et 10616, la fin de la quête 5143 et 1 154 XP par personnage.
- Le test automatisé vérifie aussi qu’une défaite ne valide aucun objectif de placement. Les six victoires suivantes y sont simulées par les actions de fin de combat.

Le PTS a reçu le correctif à 11 h 43. Le contrôle suivant a confirmé la disponibilité du service et les empreintes du serveur et des PNJ. Les essais visuels ont eu lieu sur la version locale destinée au PTS.

## Tofulailler en groupe de trois — 28 décembre

Le serveur de test précédent permettait de rejoindre le Tofu Royal sans battre les deux premiers groupes. La branche de préparation du PTS reprend désormais la gestion des salles de la branche principale. Le test `Tofuhouse_opens_each_gate_in_order_and_only_the_boss_releases_the_exit` vérifie les grilles 26874 et 26875 puis le téléporteur 26872 dans une même instance.

- Au niveau 21, les trois personnages ont passé deux salles puis perdu contre le boss. Aucun crédit de victoire à ce stade.
- Sur une copie locale équipée et portée au niveau 40, sans modifier les quêtes, le même trajet direct s’arrête à la première grille. Les deux salles ont été gagnées successivement.
- La victoire en cinq tours contre le Tofu Royal donne 29 002 XP à chacun. Chaque journal valide l’objectif 6187 et le contrat 2138 via 4230. Aucun des trois n’a reçu la plume 12827. La remise 6188 reste à tester. Exploits puis retour aux Champs d’Astrub par la sortie.
- La serrure reste dessinée après la première victoire. Deux demandes de resynchronisation consécutives ont précédé un tour sans commandes utilisables. Le combat a repris à l’expiration du tour.

Références pour le parcours et les monstres du [Tofulailler sur MethodWakfu](https://methodwakfu.com/pvm/le-tofulailler/) et de la [fiche du donjon sur Wakfuli](https://wakfuli.com/encyclopedia/dungeons/27).

## Pâturages des Bouftous — 28 décembre

Le panneau d’entrée indique les niveaux 12 à 20, trois salles et la difficulté normale en stasis 2. Le groupe de la session précédente a emprunté les téléporteurs 26845 et 26850 après deux victoires en un tour. Le Bouftou Royal a été vaincu en cinq tours. La sortie 26844 a ramené le groupe à Tainéla.

Chaque personnage a reçu 24 435 XP au dernier combat et validé 6189. Les trois n’ont obtenu aucune Laine Royale. L’objectif 6190 de remise de la laine reste distinct de la victoire. Aucune demande de resynchronisation du combat n’a été observée dans ces trois salles.

Repères sur [MethodWakfu](https://methodwakfu.com/pvm/paturages-des-bouftous/), [Wakfuli](https://wakfuli.com/encyclopedia/dungeons/90) et la [fiche de la Laine Royale](https://db.methodwakfu.com/items/9256).

## Croupier d’Astrub et héros

En groupe de trois, ouvrir le croupier en (0, 27) et sélectionner successivement les trois onglets. Avec chaque personnage, acheter une Plume de Tofu Royal, une Laine Royale et une Patte de Shin Larve. Vérifier après chaque achat que seuls les jetons du personnage choisi sont débités et que la ressource arrive dans son sac.

Sur le client isolé, les deux héros ne recevaient initialement rien. Après correction, le premier achat a fait passer le solde du premier héros de 96 à 66, sans toucher aux autres soldes. Après les neuf achats, les soldes sont passés de 96 / 96 / 130 à 6 / 6 / 40. Chacun possède une unité de chaque ressource.

## Tofulailler, portes et ordre des tours

Rejouer les trois salles en groupe sur une copie de la sauvegarde précédant l'entrée. Le trio de test niveau 40 est équipé pour accélérer ce contrôle. Il ne sert pas à mesurer la difficulté au niveau recommandé.

- Vérifier que les barreaux ferment le passage avant le combat et que la partie centrale de la grille disparaît après la victoire. Franchir les deux passages à pied, sans se reconnecter.
- Éliminer plusieurs ennemis dans un même tour, puis lancer un sort avec le héros suivant. Contrôler que le client ne demande pas de récupération du combat.
- Sur ce parcours, les trois victoires ont pris deux, un puis quatre tours. Aucune requête de récupération. Chaque personnage a validé l'objectif 6187 de la quête 1695 à la mort du Tofu Royal.

## Larventura et première liste du Disciple d’Otomaï

Depuis la cité, descendre au quai et traverser les égouts jusqu’à l’entrée de Larventura (-49, 16). Choisir le mode normal. Sur la copie de niveau 40, les quatre salles ont pris deux, un, un et six tours. Le groupe a franchi le pont après la deuxième victoire. Sur la Shin Larve, les sorts de zone ont touché le boss. Certains clics directs sur son modèle n’ont pas envoyé de demande de sort. Ce parcours ne valide pas toutes les cases de ciblage.

Les trois personnages ont obtenu l’objectif 3201 et les exploits Larventura I et III. Seule Alizane avait les contrats 4142 et 3766 sur cette sauvegarde. Avec les achats du croupier et les butins, le groupe disposait de deux, deux et une pattes. Quand les poches étaient pleines, le client a refusé la récupération. Après utilisation d’une décoration, le bouton « Tout récupérer » a bien transféré le dernier objet.

Auprès du Disciple, donner la laine puis la plume puis la patte. Chaque réponse déjà traitée disparaît. Chaque personnage a remis exactement une unité de chaque ressource et les trois notifications de fin de la quête 1695 ont été affichées. Alizane, seule titulaire de « Tour d’Astrub » sur cette copie, a reçu l’objectif 11517. Une nouvelle conversation a lancé « Une vie de chasseur II » pour le trio.

## Piou Lahoupe et Une vie de chasseur II

Le client 1.94.3 annonce trois salles, comme [MethodWakfu](https://methodwakfu.com/pvm/piou-lahoupe/) et [Wakfuli](https://wakfuli.com/encyclopedia/dungeons/26). Avant correction, le trajet direct au boss était possible. Après séparation des salles, un clic sur l’épée du boss à travers la deuxième grille lançait encore le combat. Le serveur vérifie désormais la salle du groupe de monstres dans la copie du donjon au moment de l’attaque.

Sur la copie de test en difficulté normale, les trois Iops gagnent les deux premières salles en quatre puis trois tours. Entre les deux, l’attaque du Piou Royal à travers la grille est refusée. Après la deuxième victoire, la grille s’ouvre et le même bouton lance le combat. Six tours plus tard, chaque personnage reçoit 79 027 XP au bilan, valide la chasse 4144 et coche l’objectif 6191 de la quête 1708. Sortie par le téléporteur vers les montagnes d’Astrub. Aucun des trois n’a obtenu la Plume Royale au combat. Le retour des ressources reste à vérifier.

## Déplacement après abandon du butin en attente

À Piou Lahoupe, avec les sacs pleins, chaque nouvelle tentative de marche répétait la confirmation d’abandon alors que la base n’avait plus rien en attente. Sur une copie isolée de la sauvegarde, un bec a été replacé dans l’inventaire temporaire. Après correction, une seule confirmation ferme la fenêtre et deux déplacements successifs sont acceptés. Le test de débordement vérifie que seules les 100 piles visibles sont retirées avant la présentation de la 101ᵉ.

## Cimetière, crypte et Caveau Relevé

Sur le client installé en français, muet et hors du bureau interactif, Alizane, Belliane et Liorane ont échangé chacune 30 jetons contre une Plume Royale, puis vaincu les trois groupes du Caveau Relevé, dont Morfor en sept tours. L’objectif 6193 était coché sur les trois journaux. Aucune corne n’est tombée sur ce passage.

Le trajet vers le Père Lachaise déclenchait 2160 sans dialogue. Sur une copie antérieure à la quête, le passage et les deux premières réponses ont laissé les trois journaux intacts. La réponse 15262 a lancé Piste Chaotique pour les trois. La découverte de la tombe a ensuite débloqué 2161. Le dialogue 3621 du pêcheur Andy Ago remplace celui du gardien qui lui avait été attribué.

Avant correction, la crypte était vide et son entrée validait 4280. Sur la copie ayant déjà vaincu Morfor, l’entrée a laissé cet objectif en attente. Victoires en une puis deux manches, reconnexion dans la galerie, ouverture de la troisième salle, attaque du Fourbe par l’action 1387. Les plantes ont résisté et infligé des dégâts. Vaincre le Fourbe a ouvert le raccourci et validé 4280. Après la sortie, seule la dernière réponse du rapport au gardien a terminé 2161 pour les trois personnages.

Le scénario client 1724 donne les trois combats et distingue l’ancienne cinématique des égouts. Les compositions et emplacements des groupes restent une reconstitution. Les fiches client et le [guide de MethodWakfu](https://www.youtube.com/watch?v=M2xF19svNro) identifient les plantes, et [WakfuLabs](https://wakfulabs.com/quests/astrub-quetes-secondaires/) situe les objectifs. Les sauvegardes déjà créditées de 4280 conservent cet acquis.

## Donjon des Abraknes et retour à Goultard — 28 décembre

Client isolé sans son, avec Alizane, Belliane et Liorane au niveau 43. Les trois Cornes de Morfor ont été obtenues au croupier d’Astrub pour 30 jetons par personnage. Le premier essai aux Abraknes a donné l’impression qu’un Abraknyde sous Sursis ne subissait aucun dégât. À la reprise, la trace des cellules visées montre qu’un clic sur le haut du modèle peut toucher la case voisine. Viser le cercle au sol a permis de terminer les combats. Aucune modification du Sursis.

Dans le Donjon des Abraknes en stasis 2, l’équipe a franchi les deux portes puis vaincu l’Abraknelle et ses alliés en cinq tours. Le dernier Abragland restait à éliminer après la mort du boss. L’objectif 5779 s’est validé pour les trois à la victoire, avec 70 644 XP chacun. Le test AbraknydeTests charge les passifs du boss du client et vérifie, sur une frappe de base de 100 sans variation de résistance, 70 de face, 70 de côté et 130 de dos. Voir [MethodWakfu](https://methodwakfu.com/pvm/donjon-des-abraknes/) et [Wakfuli](https://wakfuli.com/encyclopedia/dungeons/125).

Après l’échange de trois Pattes d’Abraknelle, les soldes sont passés de 102 à 72 jetons chacun. Les réponses du Disciple ont successivement retiré une Plume Royale, une Corne de Morfor et une Patte par personnage. Les trois notifications de fin de la quête 1708 correspondent aux trois journaux persistés. Seule Alizane avait le Tour d’Astrub en cours et a donc reçu l’objectif 11518.

Sur le quai, Goultard présente le dialogue 7142. Avant la réponse, les objectifs 11516 à 11518 étaient validés, et le Tour était encore en cours. Après « Je repasserai vous voir. À très vite ! », l’objectif 11519 et la fin du Tour sont enregistrés pour Alizane, avec notification en jeu. Les deux héros sans cette quête ne l’ont pas terminée par procuration.

## Nid de la Larve Nourricière — 28 décembre

Quête 2162, Alizane, Belliane et Liorane sur un client de test isolé et muet. Le trio de niveau 44 a été préparé sur une copie locale pour tester le parcours, sans modifier les objectifs. Les reprises avant le boss servent à comparer les versions.

- La discussion avec Donallangelo reste proposée après le récit principal. Entrer dans les égouts ne valide plus l’entrée du Nid. La carte 728 valide 4283. Chaque victoire ouvre sa propre porte, la seconde valide 4284. Après reconnexion le suivi réduit est tronqué, mais le carnet de bord affiche les deux coches et le boss à vaincre.
- La Larve Nourricière 2819 apparaît après les deux salles. Son initiative négative bloquait le premier tour. Le serveur applique le plancher à zéro de la jauge. Les trois personnages obtiennent le jeu de sorts du client. Ramasser dans le tonneau, Attendrir, Garnir puis Enfourner sur un piège valide 4285. L’aide des sorts de cuisine disparaît après la sortie du combat.
- Le passage de sortie ramène aux égouts. La dernière réplique de Donallangelo valide 4299 et affiche une récompense pour chacun. Les trois journaux contiennent les quatre objectifs.
- Captures locales du 28 décembre, sessions 170106-46684 (v3, v10, v23), 173027-46968 (v3), 173216-32112 (v5, v23), 173902-37240 (v19, v24 à v26), 174628-41612 (v7 à v15). Le dernier essai a pris deux tours.
- [WakfuLabs](https://wakfulabs.com/quests/astrub-quetes-secondaires/) et le client confirment les étapes. Les deux portes, la sortie, l’état 3134, les tonneaux 789 et le piège 790 proviennent des données locales. La composition des deux groupes, la position des pièges et leur signalisation par la case rouge 1102 sont des choix de restitution. Les larves blanches évoquées par l’aide ne sont pas reproduites.

## Sortie du Nid depuis le même secteur

Quand le chef terminait en (-1, -3), la victoire validait 4285 sans faire apparaître la sortie 26431. Le secteur de carte ne changeait pas sur le chemin. Les combats de groupe scénarisés actualisent désormais les éléments visibles après le crédit des victoires. Reprise avec les trois personnages le 28 décembre, session 175350-23380, v16 à v19. Depuis (-1, -1), l’escalier devient bleu et mène à la carte 546 en (-14, -31) sans reconnexion.

## Contrats de la cité — 28 décembre

Le Tribut aux Mercenaires (2140) a été rejoué en changeant de meneur. Piokito, Tati Hacheum, Bologno et Ziva donnent les quatre contributions. Le client affiche la fin pour Liorane et Belliane, sans nouvelle validation pour Alizane (QA94, v62).

Le contrat 2135 se terminait aussi en battant trois Chachas dans la première salle de la mère Michou (QA94, v96). L’objectif 4228 du client et le [guide des comptoirs](https://methodwakfu.com/quetes/comptoirs/comptoirs-de-mercenaires-astrub/) indiquent la cité ou le Hameau des Pêcheurs. Le serveur lit maintenant le territoire du groupe rencontré, commun aux héros, et le confronte aux deux identifiants de worlds.lib, 66701 et 76201. Le filtre est facultatif pour les autres objectifs.

Rejeu sur la sauvegarde précédant le donjon, client muet sur bureau non interactif avec trois personnages (QA95). Trois Chachas vaincus dans la maison, compteur à zéro (v14). Sortie au hameau (v22), victoire et compteur à un (v26), conservé en ville (v44). Le test City_contract_counts couvre le cumul des deux territoires et le rejet d’un lieu inconnu ou extérieur. Le nom Chacha correspond à 2616. L’inclusion des variantes Blanc et Angora reste à confirmer et n’a pas été modifiée.

## Chachas et tombes du cimetière — suite du parcours à trois

Sur la même session QA95, un deuxième Chacha de la cité porte le compteur à 2/3 (v73), le troisième termine le contrat pour Belliane et Liorane (v81). Alizane avait déjà validé ce contrat. Les deux héroïnes peuvent alors prendre les contrats suivants au comptoir (v84–87).

Pour Apaiser les Esprits (2142), Liorane mène le groupe. Le soldat (v90), le général (v123), l’archère (v132), la lancière (v159), le gouverneur (v162) et le grand horloger (v165) valident chacun un objectif. Les trois victoires contre les corps et les âmes sont suivies du crédit de l’objectif correspondant. Les trois fenêtres de fin apparaissent ensemble et les trois journaux enregistrent les six objectifs et la fin du contrat. Le combat de la lancière dure six tours. Plusieurs clics sur la case n’ont envoyé aucune demande de sort. Le déplacement des combattants a permis de conclure, sans démontrer de défaut du calcul des dégâts.

## Rats de nuit, Rat de jour — contrat partagé

Cette fois les trois personnages ont le contrat 2141 actif. La caisse au repère du journal (107, −7) ne lance pas le combat. La petite caisse près de la brouette (QA95 v175) déclenche le combat avec Ratifus Rex et deux Ratous (v176). Après la défaite du chef et d’un Ratou (v178), aucun journal ne marque la quête terminée. Après le dernier Ratou, victoire en deux tours (v181), 2 076 XP de combat par personnage et trois fins de contrat vérifiées en base. Ce rejeu complète celui où seule Alizane avait le contrat.

## Dernier contrat de la Cité — Méli… Mais ! L’os !

QA95, v187–189. Les quatre premiers contrats sont verts au comptoir. Les trois personnages prennent le contrat 2137. Le client demande de vaincre le boss du Caveau Relevé en mode normal. Le groupe entre en Stasis 2 (v192–193). Les deux premières salles sont remportées en quatre puis deux tours (v207 et v219), sans terminer le contrat. Le groupe peut encore se déplacer après avoir abandonné le butin en attente de la deuxième salle (v221–222).

À la dernière salle, Morfor commence avec 1 306 PV, accompagné de deux Rats Squelettes et d’un Bouftou Squelette (v226–227). Alizane est à terre avant la victoire de Belliane au septième tour (v247–250). Les trois journaux enregistrent l’objectif 4229 et la fin du contrat. L’écran ne montre pas de gain d’XP de combat pour Alizane. Ce contrôle ne couvre pas les autres niveaux de Stasis.

## Melmac et le portail de l’enclos

QA96 v6–8. Le simple fait de parler à Melmac terminait Une monture ? et validait déjà l’entrée dans l’enclos. La première réponse ne satisfaisait alors plus sa condition. La correction conserve les objectifs de présentation sur la réponse 6483, et utilise l’arrivée dans le monde 879 indiqué par la sortie 1796 du portail 22995 pour l’objectif 4103.

QA97 v5–11, reprise avant la rencontre. Aucun des trois journaux ne valide la quête à l’ouverture. Montrer le permis termine 2013 pour les trois et les deux répliques suivantes restent lisibles. Après la dernière réponse, les trois journaux attendent encore l’entrée. Le franchissement du portail valide 4103 pour les trois. Un déplacement dans l’enclos lance le dressage avec Alizane seule. La variante 5594 est couverte par le contrôle de configuration uniquement.

## Dressage de la Dragodinde — 28 décembre

QA97, session locale 20261228-194624-29436. Après le premier échec (v44), le groupe se retrouve devant le portail avec l’entrée validée et la capture en attente. En rentrant à nouveau, Alizane combat seule (v47). Après Entrave et Harnachement (v58–60), la Dragodinde la repousse et s’enfuit. Alizane lance Apaisement, rejoint la cible (v66) et la capture au tour 13. L’écran de victoire v67 présente une seule combattante et les trois notifications de fin de « Hiiihaaa ! ». La sauvegarde des trois personnages confirme l’objectif 4074 et la quête 2014. De retour chez Melmac, la réponse 6492 lance « Recherches et Apprentissage » pour tous les trois (v69–75).

La condition de lancement attendait la validation de 4103 alors que le serveur traite cet objectif après les rencontres. Le monde de l'enclos et la quête active suffisent. En reprenant la sauvegarde avant le portail (QA99, 20261228-202226-44332, v2-4), le premier passage lance directement le dressage solo. Les trois personnages obtiennent 4103 sans mouvement dans l'enclos.

## La réserve de Bologno — 28 décembre

Avant correction, la prise de « Rôti de Dragodinde ? » validait déjà l’entrée au port. Un pas en (19, −32) déclenchait les rats dehors (QA97, v87). Le client indique la porte 23030 vers le monde 891, puis l’escalier 23180 vers (−11, −159) dans ce même monde. L’objectif 4079 est désormais lié à l’entrée dans le bâtiment, le combat à l’arrivée en bas de l’escalier et le retour 4140 à la réponse 6541 du chef.

QA98, session 20261228-201440-41244. Même dialogue et même pas au port sans validation ni combat (v8–11). Entrée dans la cuisine et validation de 4079 (v12), descente et placement dans la réserve (v13–14), victoire sur trois Rats de Réserve en deux tours (v21). Seuls 4079 et 4084 sont validés à la sortie (v23–24). La réponse au chef déclenche les trois notifications de fin et la remise du livre (v25–26). Les trois sauvegardes portent la fin de 2016 et l’objectif 4077 de « Recherches et Apprentissage ». Le nombre de rats est celui du scénario existant, sans confirmation indépendante de la composition officielle.

## Les manches de Piokito — 28 décembre

QA100 v9–12. La réponse 6502 lançait la quête avant l’accord du joueur et rendait la suite inaccessible. QA101 a aussi montré que les inventaires pleins des héros pouvaient renvoyer trois lots de bois au chef. La recette 3599 du client utilise cinq bois de Frêne et cinq de Noisetier par manche. La quantité fournie par Piokito est déduite des cinq fabrications et du dialogue 2711. Le choix d’un lot commun correspond à une seule remise pour le groupe, sans confirmation indépendante sur l’officiel.

QA102 (20261228-203640-20920), v4–7. Aucun bois avant la réponse 6503, puis 25 unités de chaque bois et trois journaux ouverts. Métier appris, atelier 20332 et maximum de cinq manches (v8–9). Le client refuse un inventaire plein sans débiter le bois (v10). Après utilisation d’un Étal vert, les cinq fabrications réussissent et les trois compteurs atteignent cinq (v20–24). La première remise terminait seulement la quête d’Alizane alors que ses héros obtenaient déjà le crédit du livre (v26).

QA103 (20261228-204421-4388), v2–4. Reprise avant la remise. La réponse 6504 retire une seule fois les cinq manches, puis les trois personnages terminent 2017 et obtiennent chacun 4078 via cette fin de quête. Trois notifications de fin et zéro manche restant en sauvegarde.

## Livre égaré et retour chez Jenry

Dans la session locale 20261228-204421-4388, les trois personnages acceptent la recherche de la sacoche (v10 à v13). Alizane ramasse la sacoche au sol en (-121, 64) (v24). La première remise terminait « Livre Egaré » uniquement pour elle alors que les trois obtenaient déjà le crédit du livre.

Après correction, la réponse 6534 consomme l’unique sacoche du groupe et valide l’objectif 4136. C’est la fin de la quête 2048 qui donne le crédit 4076. Reprise avant la remise dans 20261228-205907-43140 (v2 à v4). Les journaux des trois personnages confirment la fin de 2048 et 2015 et le début de 2018 « Enseignement ».

## Tati Hacheum et la confection du harnachement

Dans la session 20261228-205907-43140, « Enseignement » se termine chez Melmac (v11 à v14). En approchant de l’atelier, le groupe terminait « Tati Hacheum » sans lui parler (v15). Le client exige que la quête soit encore en cours pour présenter les réponses 6509 et 6510.

Après correction, dans 20261228-211324-34644, la quête reste active devant Tati puis se termine à la réponse 6510 pour les trois personnages (v4 à v9). Alizane récolte 28 chardons (v16 à v34) puis fabrique cinq poudres à canoon au Grand Atelier d’Herboriste (v35 à v40). La recette 2227 du client consomme au total 25 chardons et 5 humus.

L’ouverture du dialogue conserve les cinq poudres (v41). Seule la réponse 6514 les remet et valide « Confection d’un harnachement » pour les trois personnages (v42). La conversation suivante valide « Une selle et des rênes » (v43 à v45). Chaque personnage reçoit l’objet de quête 18631 et démarre « Éleveur en herbe ».

## Retour auprès de Melmac

Dans 20261228-211324-34644, la réponse 6518 valide « Éleveur en herbe » pour les trois personnages (v53 et v54). La quête 2027 donne de l’expérience. Le client attribue la dragodinde à la quête 2013, pas une deuxième fois au retour.

Limite observée en v56 et v57 : le dernier texte reste affiché sans réponse cliquable. La seule réponse du dialogue 2715, « Génial ! », exige dans les données du client que 2013 ou 5594 soit en cours. La touche Échap ferme le dialogue (v58).

## Pizz’Larves en mode difficile — commandes et arrivées

QA105, captures 258, 263 et 265. Il restait une seule commande verte. Deux larves vertes supplémentaires traversaient déjà la salle au passage aux trois commandes rouges. Le serveur réserve désormais une commande par larve de la même couleur encore sur une piste. Une larve enfournée ne réserve plus rien. Deux garnitures différentes peuvent donc encore demander deux larves de la même couleur.

QA106, client muet avec Alizane, Belliane et Liorane. Alizane seule en cuisine. Première série servie (18, 23, 28), puis remplacement après échec (59 à 76), nouvelle série (77 à 85) et défaite au tour 37 (103 et 104). Le contrat 2149 reste ouvert chez les deux héroïnes. Le seuil de 400 points avait été franchi en solo uniquement. Le rythme exact des arrivées reste une déduction des observations, sans confirmation officielle.

## Repères

- [Prologue d’Astrub](https://methodwakfu.com/quetes/principales/astrub/)
- [Chez la Mère Michou](https://methodwakfu.com/pvm/donjons/chez-la-mere-michou/)
- [Comptoirs de mercenaires](https://methodwakfu.com/quetes/comptoirs-de-mercenaires-astrub/)
- [Repères sur les quais d’Astrub](https://guidactik.com/wakfu/guide-de-progression-pour-rush-les-neo-serveurs-wakfu/)
- [Guilde des chasseurs](https://methodwakfu.com/quetes/repetables/guilde-des-chasseurs/)
- [Listes du Disciple](https://methodwakfu.com/quetes/annexes/quete-disciple-dotomai/)
- [Chapitre des Nations](https://wakfu.wiki.gg/wiki/Nations_-_Chapter_1)
