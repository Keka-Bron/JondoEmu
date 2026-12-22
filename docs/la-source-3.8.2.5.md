# La Source — activation pour le client 3.8.2.5

L’accès normal se fait auprès de Joris en **[-2,-2]** : commencer **Open Source**, puis traverser le portail vers le Lac originel et son zaap **[20,67]**. Les secteurs suivants s’ouvrent avec les quêtes. Sources : [quêtes de la Source](https://www.dofuspourlesnoobs.com/quetes-de-la-source.html), [Open Source](https://www.dofuspourlesnoobs.com/open-source.html).

## Données requises

Les cartes seules ne suffisent pas. L’import complet du client doit également fournir les modèles PNJ, textes/objectifs, objets de quête, sous-zones, donjons, interactifs et `interactive_teleports_worldgraph_client.json`. Le contenu rédigé du dépôt fournit les dialogues, placements et passages particuliers. Il manquait notamment le placement de départ de Joris 8027 sur la carte 88213273 ; il est ajouté case 287, près du portail. Cette case et l’orientation sont **inférées**, pas une mesure officielle de sa position.

Une installation auditée du secteur client 104 contient 22 sous-zones, 271 cartes, 272 interactifs et 84 placements pour 46 modèles PNJ. Les branches ambiguës du graphe pour les terrasses et la statue de classe sont prises en charge par les éléments à destinations multiples du contenu ; elles ne sont pas activées au hasard.

## Rafraîchir une installation existante

1. Produire un nouveau staging avec `AssetImport/import-beta.py --profile 3.8.2.5 --client <client> --output <staging>` ; lire aussi [l’import des assets](beta-assets.md).
2. Arrêter proprement le serveur, conserver la base existante et utiliser `AssetImport/merge_reference.py --staged <staging> --runtime <installation> --work <travail>` pour examiner le plan.
3. Après vérification du plan et de l’arrêt effectif, ajouter `--apply`. La commande sauvegarde la base et les fichiers remplacés, fusionne uniquement les catalogues nommés, vérifie les autres tables et annule en cas d’écart. Elle ne remplace pas les personnages par ceux du seed. Les cartes et salles existantes suivent une politique d’ajout seul.
4. Redémarrer et vérifier `/api/estado`, le profil 3.8.2.5 et le chargement des PNJ/passages. Le client et la configuration du launcher restent ceux de l’installation.

Le rafraîchissement des catalogues couvre aussi des références communes au client (objets, effets, monstres/sorts, etc.) dont la zone dépend. Le binaire serveur n’est pas changé par cet outil. Aucun achèvement de quête ni gain d’XP rétroactif n’est accordé.

## Vérification

Trois tests de fusion couvrent préservation, écriture inattendue d’un joueur et copie interrompue : `python -m unittest test_merge_reference` depuis le dossier `AssetImport`.

Sur une **copie isolée des données 3.8 complètes**, définir `JONDO_EMULATOR_ROOT`, puis lancer les tests `SourceActivationTests`, `SourceRoutesTests`, `SourceDungeonDoorTests` et `SourceScriptedFightsTests` avec `-p:JondoProtocolTarget=3.8.2.5`. Les 59 contrôles de cette campagne et les 8 régressions Heroes passent. Les tests de portes décodent les messages du profil actif plutôt que de supposer les alias/champs historiques.

Ces contrôles ne valident pas encore le parcours graphique complet des neuf quêtes, tous les placements/cinématiques ni les six donjons. Les critères de progression sont conservés et les cases d’arrivée issues du graphe inverse restent approximatives. Le suivi local conserve SOURCE-JEU-01/02 ouverts.

## Fresques et portail — correctif visuel du 21 décembre

Les clics sur les deux premières fresques donnaient les marqueurs 34809/34810, mais aucun document : le journal de quête pouvait avancer sans afficher l'illustration. Les six fresques d'Open Source sont désormais des lectures natives (documents 759 à 764). La lecture conserve les distributions conditionnelles et non duplicables des deux marqueurs ; les quatre suivantes créditent leur objectif comme lectures distinctes, après le dialogue requis. Les illustrations et leurs titres proviennent de DocumentsDataRoot du client 3.8.2.5 ; leur association aux fresques suit les scènes et l'ordre du [parcours Open Source](https://www.dofuspourlesnoobs.com/open-source.html), sans capture officielle indépendante des paquets.

Sur la carte 88213273, la séquence native 107 `PORTAIL_FINAL` anime le portail. Elle est déclenchée à l'acceptation de la quête et restaurée à l'entrée sur la carte lorsque la quête est active ou terminée. Les critères du passage ne sont pas supprimés. Les images des fresques utilisent le lecteur de documents, pas une animation de carte inventée.

`SourceFrescoTests` contrôle les six ouvertures/fermetures, l'absence de gain hors quête, l'unicité des marqueurs et les prérequis des quatre lectures. `SourceActivationTests` contrôle aussi l'envoi de la séquence 107 et sa restauration. Ces contrôles techniques ne ferment pas la validation graphique : rejouer les six clics, les objets à ramasser, l'entrée du temple, puis le reste de la quête dans le client réel.

## Temple et souvenirs de Tiama — scènes de carte

La session du 21 décembre progressait sans envoyer de `StagingEvent` pour ces scènes. Les séquences ci-dessous existent dans les cartes du client 3.8.2.5 ; le serveur les déclenche désormais lors de l'action acceptée et restaure leur état à l'arrivée, depuis le journal de quête. Un clic refusé ou répété ne crédite pas une inspection supplémentaire.

- Temple : chaque offrande anime son réceptacle ; la troisième ouvre la porte. Une quête déjà terminée restaure les trois dépôts et la porte sans nouvelle consommation.
- Guira : flammes actives avant sa libération, retour case 353 si le trajet traverse une case de feu, dialogue seulement à proximité ; extinction des flammes, disparition et escalier à la fin de la conversation. Les 58 cases dangereuses sont déduites des cibles des effets de la carte et la case de retour est recoupée avec le parcours illustré du guide. Leur correspondance visuelle reste à rejouer dans le client ; aucune perte de PV arbitraire n'est ajoutée.
- Elil : les cinq objets jouent leur séquence, puis les chaînes centrales se libèrent et le dialogue s'ouvre. La dernière réponse fait disparaître le souvenir et révèle l'escalier. Les personnages ayant déjà quitté ce souvenir gardent leur passage.
- Ninma : le bouton abaisse l'accoudoir et tarit la cascade. Le marqueur reste unique ; l'ouverture et le passage persistent après la première visite. La réponse dans la salle du berceau révèle l'escalier.
- Eresh : le pilier allume les flammes et révèle Utu ; la conversation fait disparaître Eresh puis révèle l'escalier.
- Utu : déplacement du coussin, ouverture du tiroir, textes natifs de la tablette et de la fresque ; l'escalier apparaît après les sept inspections distinctes. Les inspections déjà acceptées sont restaurées, sans remettre la quête à zéro.

`SourceSceneryTests` couvre ces actions, les refus, les répétitions, le trajet de Guira traversant le feu même avec une arrivée sûre ou un déplacement interrompu, et la restauration des états partiels/terminés. Cela vérifie les événements et les règles serveur ; le rendu, la synchronisation des animations et les éventuelles cinématiques vidéo restent à valider en jeu. Le combat final des sœurs et la suite de la quête ne sont pas déclarés validés par ces tests.

## Combat des sœurs — protection d'Utu et fin du souvenir

Le rejeu du 22 décembre sur `source-scenes` a permis de tuer les cinq sœurs : au premier franchissement du seuil 33143, le moteur soignait Utu via `TR33143` mais retirait son seuil. Le second coup mortel pouvait donc la tuer. Les quatre sorts de Tiama, le résultat de victoire et la progression fonctionnaient, mais ce déroulement ne respectait pas la fin du souvenir.

Le correctif `source-sisters` conserve le seuil natif infini d'Utu dans ce combat précis (carte de départ 243540992, Tiama incarnée 8428 et règle `endsWhenOnly` 8403). Le déclencheur continue de soigner les sœurs vivantes à chaque franchissement ; si Insoignable bloque le soin d'Utu, elle reste au moins à 1 PV. Les autres seuils conservent leur comportement.

Quand ses quatre sœurs sont mortes, Utu lance **33142 au grade 5** dans une séquence de sort : les données natives posent l'état 7273, la rapprochent de Tiama puis éliminent Tiama. Le résultat est une **défaite scénarisée sans pénalité** ; l'objectif 19661 accepte déjà cette issue via `orDefeat`. La destination de défaite du combat est explicitement le temple 242221316, case 450. L'acquittement attend la nouvelle séquence complète avant le résultat. Cette fin est protégée contre un second déclenchement.

`SourceSistersEndingTests` vérifie les coups mortels répétés, le soin des sœurs, la survie à 1 PV sous Insoignable, la fin native unique après la dernière autre sœur, l'attente de sa séquence complète, l'objectif crédité une seule fois et la destination de retour déclarée. La publication ne réinitialise aucune quête de joueur.

Le [rejeu natif du 22 décembre](qa/source-native-validation-20261222.md) confirme désormais deux franchissements du seuil avec Utu survivante, la fin spéciale visible, la défaite prévue de Tiama et le retour au temple. La fin de 2552, les gains sauvegardés et la reconnexion sans nouveau paiement lors du dialogue Tiama sont aussi corroborés. Le maintien sous Insoignable dans le client, le redémarrage, certaines animations et les métadonnées `Alive` restent ouverts ; ce résultat ne qualifie pas toute la zone.
