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
