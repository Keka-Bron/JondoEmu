# Osatopia VII et VIII · code de test

Ces outils reconstruisent deux versions isolées des quêtes Temporis VII et VIII à partir de vos propres fichiers. Ce dossier ne contient pas les ZIP de données, les ressources graphiques, les bases de personnages, les exécutables ou les paramètres du lanceur de test. Utiliser une copie de travail isolée. Les deux saisons sont des configurations séparées.

## Serveurs temporaires

Dans les réglages du serveur, la rubrique Monde propose deux interrupteurs indépendants. Par défaut, les deux sont désactivés. Les mêmes valeurs se règlent dans `config/server_settings.json` du monde classique. Conserver les autres propriétés du fichier.

```json
{
  "EnableTemporisVII": false,
  "EnableTemporisVIII": false
}
```

Au prochain démarrage, chaque édition activée est lancée dans un processus sans fenêtre. Elle dispose de son propre répertoire de données, de ses comptes et de ses personnages. À la fermeture du serveur principal, les deux processus reçoivent une demande d’arrêt. Désactiver une édition conserve ses sauvegardes. Une erreur de préparation est signalée dans le journal et laisse le monde classique disponible.

| Profil du lanceur | Répertoire sous la racine Jondo | Jeu | Nœud | Chat | HAAPI | Zaap |
|---|---|---:|---:|---:|---:|---:|
| Classique | racine | 5555 | 5556 | 6337 | 8888 | 15881 |
| Temporis VII | `temporis/vii` | 6555 | 6556 | 7337 | 9888 | 16881 |
| Temporis VIII | `temporis/viii` | 7555 | 7556 | 8337 | 10888 | 17881 |

1. Côté serveur, préparer chaque répertoire comme une installation Jondo indépendante. Copier le marqueur `.jondo-root`, les dossiers `datos` et `content` d’origine et les modules utilisés. Utiliser une base de départ vierge sans comptes ni personnages personnels. Ne pas relier les bases des éditions entre elles. Le serveur classique conserve les fichiers d’origine.
2. Appliquer le contenu produit par les commandes de préparation de l’édition correspondante dans ce répertoire uniquement. Installer le catalogue sous `catalogue.json` et la base créée par `osatopia_stage.py` sous `bases/world.db`. Le marqueur de saison enregistré à la création, le catalogue et le PNJ d’accueil doivent correspondre. Pour une base d’essai antérieure, refaire l’import depuis la source vierge dans un autre dossier en gardant la sauvegarde.
3. Côté lanceur, installer le même `catalogue.json` dans le même répertoire relatif. Placer les dossiers d’icônes, de modèles Unity et d’images Flash préparés ci-dessous sous `icons`, `bones` et `frames` à côté du catalogue. Conserver les ressources localement. Le lanceur détermine l’édition par la réponse de lancement et sélectionne les fichiers locaux pour ce seul processus.
4. Redémarrer le serveur et créer un profil du lanceur par édition avec les cinq ports correspondants. En local, utiliser un profil de serveur distant avec l’adresse `127.0.0.1` et les ports du tableau. Pour un déploiement avec redirection de ports, donner au lanceur les ports publiés. Les mondes héritent du mode d’écoute réseau du serveur principal. Les modes Dofus 2 et Wakfu restent sur le serveur classique.

Les dix quêtes ne constituent pas une saison complète. La sélection des six Altérés passe par le sac et les sorts. La collection graphique historique, la totalité des espèces, les sorts de classe saisonniers et la seconde difficulté de la Ligue restent hors de cette reconstruction.

### Accès après le tutoriel

Le bouton « Quitter le tutoriel » envoie le personnage au Dofusarium. Les deux profils y reprennent le choix du premier Altéré si le personnage l’a manqué ou interrompu dans les salles précédentes. Les emplacements sont une adaptation au trajet du client Unity. Le certificat de VII et les Altérés restent liés aux mêmes objectifs dans toutes les salles. Les PNJ disparaissent du Dofusarium après le choix. Régénérer les deux profils avec les scripts de cette version pour bénéficier de cet accès.

## Contrôle reproductible

Depuis le dossier contenant ce fichier, avec Python 3.12. Remplacer les arguments en majuscules par les chemins locaux. Le premier ZIP est celui d’août 2023, le second celui de la version 2.69.3.9. Le dossier CLIENT doit contenir `Dofus_Data`. BASE_MONDE est une base de jeu Jondo sans import Osatopia.

```text
python -B test_osatopia_sizes.py -v
python -B test_osatopia_overlays.py -v
python -B verify_osatopia.py DEPOT_JONDO ZIP_9217317b ZIP_086f8d63 BASE_MONDE CLIENT
```

Le contrôle copie les données de référence du dépôt dans un répertoire temporaire, reconstruit deux catalogues et deux copies de base, contrôle les liens de sorts et compare les quatorze fichiers de contenu générés aux signatures attendues. Il ne lance pas le jeu.

Les quatorze fichiers générés pour les deux mondes doivent correspondre ensemble à une version vérifiée. Le contrôle reconnaît les données de base de Jondo et celles qui incluent les restaurations des succès, des dialogues et des salles du Skeunk. Pour cette seconde version, cinq empreintes remplacent celles de la référence initiale dans `overlays-restorations.json`. Les neuf autres restent obligatoires. Un assemblage partiel échoue. Si les données du monde classique évoluent, comparer les différences de chaque saison avec son monde de départ avant de valider une nouvelle référence.

## Contrôle des quêtes sauvegardées

Pour contrôler deux parties déjà jouées, utiliser des sauvegardes hors ligne cohérentes. Si SQLite a conservé des journaux, garder les fichiers associés à chaque base. Depuis ce répertoire, exécuter les commandes suivantes.

```text
python -B test_osatopia_saves.py
python -B verify_quest_saves.py DEPOT_JONDO BASE_MONDE_VII BASE_MONDE_VIII
```

Le contrôle ouvre les bases en lecture seule et vérifie leur édition. Il compare les listes de quêtes au catalogue 3.6 et au bilan publié. Pour VIII, un même personnage doit avoir terminé les neuf quêtes. Les doublons et les quêtes en cours ne comptent pas. La commande ne publie aucun identifiant de compte ou de personnage. Elle ne prouve ni le déroulement des combats, ni les conditions de jeu, ni les résultats des autres catégories.

## Préparation de deux copies de test

Les chemins de sortie ne doivent pas déjà exister. Renseigner pour APPARENCES le fichier `datos/breed_looks.json` de la révision indiquée.

```text
python -B osatopia_vii.py ZIP_9217317b vii.json --breed-looks APPARENCES
python -B osatopia_vii_preview.py DEPOT_PROPRE vii.json contenu-vii
python -B osatopia_stage.py BASE_MONDE vii.json monde-vii.db
python -B osatopia_deck.py ZIP_086f8d63 viii.json --breed-looks APPARENCES
python -B osatopia_content.py DEPOT_PROPRE viii.json contenu-viii
python -B osatopia_stage.py BASE_MONDE viii.json monde-viii.db
```

Générer le contenu sur les fichiers Jondo d’origine avant toute installation des fichiers JSON produits. Installer chaque arborescence dans sa propre copie de test, la base correspondante sous `bases/world.db` et le même catalogue JSON côté serveur et client via la variable de processus `JONDO_OSATOPIA_CATALOGUE`. La variante `--test-incarnam` du script de base sert uniquement aux combats de contrôle de la saison VIII.

Compiler dans le dépôt Jondo avec le SDK .NET 10. Pour le mod, définir `DOFUS_CLIENT_DIR` sur la copie du client équipée de MelonLoader. L’option `SkipModDeploy` évite de remplacer le mod d’une installation existante.

```text
dotnet build Jondo.Unity.Server -m:1
dotnet build JondoFix -m:1 -p:SkipModDeploy=true
dotnet test Jondo.Unity.Tests -m:1 -p:SkipModDeploy=true --filter "FullyQualifiedName~TemporisSevenTests"
```

Les tests d’arrivée `TemporisArrivalTests` utilisent les cinq objectifs de VIII installés ou, dans le monde classique, les mêmes conditions créées en mémoire le temps du test. L’intégration du mod, les essais du tutoriel et les combats exigent un vrai client de test. Les modèles se reconstruisent séparément. Les icônes utilisent les huit paquets décrits plus bas. Ce paquet sert à la vérification locale.

## Modèles fournis séparément

Les scripts de reconstruction lisent les six paquets fournis localement et les manifestes Windows `6.0_2.69.3.9.manifest` et `6.0_3.3.20.19.manifest`. Les fichiers d’origine ainsi que les images produites restent en dehors de ce paquet de sources. Les commandes suivantes s’exécutent dans le dossier des scripts avec Python 3.12, PowerShell, Java et JPEXS Free Flash Decompiler. Choisir un répertoire de sortie neuf. Les noms des paquets doivent rester leurs identifiants de 40 caractères.

```powershell
python -B osatopia_models.py MANIFESTES PAQUETS SORTIE
python -B prepare_clips.py SORTIE
./render_clips.ps1 SORTIE CHEMIN_FFDEC_JAR
python -B verify_models.py SORTIE
python -B check_icons.py CLIENT CATALOGUE_VII CATALOGUE_VIII controle-icones.json
```

Le contrôle des noms dans les catalogues binaires d’icônes est indicatif. Il ne valide ni le chargement ni les numéros réaffectés. Une fois la compilation terminée, définir les variables d’environnement pour le seul processus de test avant son démarrage.

- `JONDO_OSATOPIA_CATALOGUE` pointe sur le JSON de la saison concernée. Le client et le serveur doivent lire le même fichier.
- `JONDO_OSATOPIA_BONES` pointe sur le sous-dossier `3.3.20.19` de la sortie. Quatre empreintes SHA-256 sont autorisées. Les références du client sont prioritaires.
- `JONDO_OSATOPIA_FRAMES` pointe sur le sous-dossier `render` de la sortie. Le rendu a été essayé sur le client 3.6.10.11. Le chemin de rendu des images est désactivé pour la cible de compilation `JONDO_CLIENT_DECEMBER`.
- `JONDO_OSATOPIA_TRACE=1` ajoute au journal le modèle et la séquence demandée.

Le module utilise des images transparentes de 512 × 512 pixels à 25 images par seconde. Il suit les acteurs sur la carte et en combat. Le client tente d’abord de résoudre ses références manquantes et peut encore inscrire une erreur de clé avant que la séquence ne s’affiche. Les portraits et icônes de la barre ne passent pas par ce rendu. Les modifications de la carte de présentation et des cinq fiches d’adversaires servant au contrôle visuel sont exclues du correctif.

## Icônes de la version 2.69.3.9

Utiliser le répertoire du manifeste Windows `6.0_2.69.3.9.manifest` et les huit paquets fournis, conservés sous leur nom d’origine. La sortie doit être un nouveau dossier dont le parent existe. Les deux derniers arguments sont les catalogues générés à l’étape de préparation.

```text
python -B osatopia_icons.py MANIFESTES PAQUETS SORTIE_ICONES vii.json viii.json
```

Le script vérifie les blocs, les douze archives D2P et la structure des PNG. La sortie attendue comprend `controle-8.json`, les douze archives et deux dossiers d’images avec un index `icons.json` par saison. Le client vérifie l’empreinte SHA-256 de l’index, puis celle de chaque image demandée. Utiliser uniquement des fichiers de confiance.

En plus de `JONDO_OSATOPIA_CATALOGUE`, définir `JONDO_OSATOPIA_ICONS` pour le seul processus du client sur le chemin absolu de `SORTIE_ICONES/vii` ou de `SORTIE_ICONES/viii`. Utiliser le même choix de saison que sur le serveur. Relancer le client pour changer de saison. Pour contrôler le chargement, activer `JONDO_OSATOPIA_TRACE=1` et rechercher `[Osatopia] Icon load` dans le journal du client. Laisser la variable des icônes absente pour désactiver ce chargement.

La version VIII fournit 402 fichiers distincts, dont huit images d’altérations et la version VII en fournit 16. Quatre portraits, l’image d’objet 223072 et le sort Caraboom 10629 ne figurent pas dans ces archives pour VII. Le client reprend alors le symbole d’invocation du même Altéré. Il l’utilise aussi pour les objets d’Altérés de VIII qui n’ont pas d’icône dans les données. Ces substitutions locales ne changent pas les sorts, les coûts ou les images des autres personnages.

## Rencontres à Incarnam

Pour VIII, tester sur une copie de monde créée **sans** `--test-incarnam`. Ce paramètre reste réservé aux essais déterministes historiques et introduit trois groupes préparés. Le générateur des rencontres naturelles laisse les lignes de MapMobs intactes. Le catalogue et les modèles sont nécessaires pour tester le comportement en jeu.

Sous VIII uniquement, les groupes ordinaires d’Incarnam sont tirés à la création du monde et au renouvellement des groupes. Dans les sept sous-zones du monstre 7557, les emplacements des espèces ordinaires de la zone peuvent prendre ce modèle. Le serveur lit les effectifs habituels dans Subareas et garde la taille des groupes. Il rétablit localement la correspondance 20663 vers 444 pour les Champs. Une espèce de plus parmi les N espèces habituelles donne une probabilité de 1/(N+1) par emplacement. C’est une convention de Jondo. La fréquence historique n’a pas été établie. La récupération en fin de combat utilise un tirage distinct de 50 % sans bonus.

```text
dotnet test Jondo.Unity.Tests -m:1 -p:SkipModDeploy=true --filter "FullyQualifiedName~TemporisWildTests"
```

Contrôler la présence avant combat sur la Route des âmes, au Lac, en Forêt, dans les Champs et les Pâturages, au Cimetière et dans la Mine. Après une victoire, comparer l’identifiant du groupe vaincu à ceux de la carte. Le groupe remplacé peut contenir uniquement des espèces ordinaires. Pour le contrôle négatif, répéter sur le monde VII ou sans catalogue. Les adaptations locales des ports de test et le profil de jeu sont exclus du correctif.

## Croquettes et échanges dans Osatopia II

Le catalogue VIII doit être régénéré avec les sept croquettes et les icônes correspondantes. Il faut remplacer ensemble le catalogue, les icônes et les deux composants C#. Installer également le fichier de troc généré dans `npcs/barters.json` sur la copie de test. Vérifier la concordance des signatures avec `verify_osatopia.py` avant toute utilisation. Le contrôle vérifie les pourcentages de transmission des quatre bonus de dégâts élémentaires, de la fuite, du tacle et des résistances pour chaque rang jouable des deux saisons.

Depuis le dépôt Jondo, exécuter les tests ci-dessous. Relancer ensuite TemporisTreatTests dans un nouveau processus avec `JONDO_OSATOPIA_CATALOGUE` réglée sur le chemin absolu de viii.json. Ce second passage contrôle la lecture des sept croquettes à l’initialisation.

```text
dotnet test Jondo.Unity.Tests -m:1 -p:SkipModDeploy=true --filter "FullyQualifiedName~TemporisDeckTests|FullyQualifiedName~TemporisTreatTests"
```

Dans la Dimension Éphémère, [Sophrie Louth](https://www.dofuspourlesnoobs.com/l-opportunite-d-un-jour.html) demande cinq Osatons pour une altération de 24 heures. Le monde VIII lit la variable d’environnement `JONDO_OSATOPIA_CALENDAR` au format `AAAA-MM-JJ=identifiant`. Séparer les jours par des virgules. Le jour change à 7 h, heure du serveur. L’opérateur choisit les dates, car la rotation historique complète n’a pas été retrouvée. Sans entrée valide pour le jour du serveur, la remise est bloquée avant tout prélèvement.

| Identifiant | Bonus sur la fiche et au calcul du butin | Condition de l’archive 2.69 |
|---|---|---|
| 29 | +125 de prospection | Aucune |
| 30 | +150 de prospection | Hors donjon (`Mt=0`) |
| 31 | +200 de prospection | En donjon (`Mt=1`) |

[Le relevé de Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-bonus-journalier-ou-aller-aujourdhui-osatopia-2) indique une restriction hors donjon pour le bonus 29. Le nom, la description et le champ de condition de l’archive fournie n’indiquent cette restriction que pour le 30. L’implémentation suit les données du client. L’effet reste acquis pendant les changements de zone, même quand son bonus est temporairement inactif. Les autres récompenses du calendrier restent à documenter.

Le troc couvre les sept espèces d’Incarnam en version normale et Kroma. Le choix de la cellule de Joëlle est une estimation sur la carte de Sophrie.

## Vagues des gardiens de donjon

Les deux éditions utilisent la même table de trois vagues, sans modifier le catalogue du serveur classique. Au premier lancement d'un profil saisonnier, le serveur inscrit son ouverture en UTC dans `bases/temporis-opening.utc`. Conserver cette date avec la sauvegarde. Les vagues suivantes ouvrent après sept et quatorze jours révolus. Ce calcul en temps écoulé est une interprétation de la semaine indiquée dans le client.

Une victoire rapporte au maximum une étape par gardien. Un joueur qui commence à la troisième semaine doit toujours remporter trois victoires. Une victoire pendant la première semaine ne compte jamais pour la deuxième. Les Blops et Gelées se cumulent par couleur. Pour Hanshi et Shihan ou les quatre Tynrils, tout le groupe doit être battu dans le même combat. Les niveaux minimaux viennent du catalogue 3.6.

Les 348 succès correspondent à 366 objectifs de combat. Les libellés courts 7949 et 8420 citent Kardorim alors que le titre et la description désignent Dantinéa. Le serveur suit la description. Le troisième succès de Crocabulia et celui de Guerre réclament deux fois le premier succès dans les données brutes. Le second contrôle porte désormais sur la deuxième victoire.

Le client Unity classique masque le coffre quand il ne reste que des succès Temporis. Pour ces 348 identifiants, le serveur appelle directement la procédure normale de remise de récompense. Les autres récompenses restent à réclamer normalement. Les anciens profils ont besoin de la fiche du Tempoton 20763 dans la base et dans le catalogue. Le générateur utilise les archives fournies, y compris l'effet 981 et l'icône 148014.

Voir [Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html), [Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-arbre-de-progression-et-tempotons-de-temporis-8), [FAQ Ankama](https://support.ankama.com/hc/fr/articles/18047800581009--DOFUS-Temporis-VIII-Osatopia-2).

Pour migrer un profil déjà utilisé, fermer son serveur et conserver une sauvegarde complète. Régénérer les deux catalogues et les icônes avec les scripts à jour. Pour chaque saison, lancer `python -B add_tempoton.py ANCIENNE_BASE NOUVEAU_CATALOGUE NOUVELLE_BASE`. Le script écrit dans un nouveau fichier, refuse de modifier une base déjà équipée et vérifie la saison. Déployer la copie validée et son catalogue ensemble. Conserver les journaux SQLite appartenant à la base d’origine avec celle-ci.

Les tests automatiques parcourent les 348 succès et leurs paiements. En jeu, un personnage équipé de six Altérés a affronté le Bouftou Royal dans sa salle, avec accès accéléré, caractéristiques de test et dates d’ouverture décalées sur des copies distinctes. Les soldes successifs étaient de 3, 5 puis 6 Tempotons. Une seconde victoire la première semaine et une quatrième victoire après les trois vagues n’ont donné aucun Tempoton. Le premier paiement était manuel avant la correction du coffre. Les deux autres ont vérifié le versement automatique. Les 115 autres séries n’ont pas été rejouées une par une en jeu.

### Rencontres régionales de la saison VIII

L’archive fournie pour la 2.69.3.9 relie 104 groupes supplémentaires à 191 sous-zones historiques. Avec Incarnam, ces groupes permettent de capturer 112 espèces en version normale ou Kroma. Les 38 autres espèces du [bestiaire de 150](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html) restent hors du périmètre de capture. Le [guide des zones et évolutions](https://www.millenium.org/guide/407271.html) distingue aussi ces deux voies. Aucune zone n’a été inventée pour le groupe 7652, sans habitat dans l’archive. La présence effective de chaque groupe dépend des cartes et populations ordinaires du monde 3.6.

Les poids archivés sont tirés proportionnellement à leur somme, qui peut être inférieure à 100. Le taux de présence de Jondo décrit ci-dessus reste une estimation. Les croquettes Kroma utilisent le groupe de la cible. Régénérer ensemble le catalogue, les tables du monde VIII et les icônes avec les scripts ci-dessus. Conserver les sauvegardes des personnages existants. La table de troc de Joëlle reste limitée aux espèces d’Incarnam.

Contrôle en jeu sur une copie isolée avec caractéristiques renforcées et déplacements de test. Capture de Minicorne Kroma et Grapince aux Champs d’Astrub, ajout au groupe de six depuis le sac, invocation et contrôle des deux au Coin des Bouftous, capture de Tarentruc. Les autres combinaisons ne sont pas toutes jouées individuellement.

### Optional VIII Bestiologist catalogue

Use `--bestiology` with `osatopia_deck.py` when creating a **new isolated VIII profile**. Keep the matching client and server catalogue together. The original importer remains available for reproducing the regional capture tests. Check a local archive and an unmodified 3.6 world without writing to that database with `python verify_bestiology.py ARCHIVE WORLD_DB`.

The archive stores 29 recipes on skill 402 and 66 certificates on skill 403. The latter are 33 evolutions in two variants. Each certificate maps by its exact French name to an inventory form, including the Kroma suffix. There are four alternative evolutions of Évoki, so the input form alone cannot identify the output. Double-click a certificate in the bag to redeem it, then use the resulting form to add it to the team. The shop and workshop should never give a direct summon in place of a certificate.

The full catalogue includes 300 form records and 2,301 spell levels. Ten form records have neither a recipe nor a mapped wild drop in this archive. They are listed in `unplacedForms`. This does not assign them to arbitrary areas. A template for a discontinued ingredient does not restore its harvest or drop. On map 218104834 the left workshop opens 29 material recipes and the large drum opens 66 adoption recipes before level filtering. With the optional catalogue regenerate the VIII icon pack using osatopia_icons.py. Its checked index includes 277 monster, 51 item and 749 spell icons. Earlier regional packs belong to their original catalogue.

The isolated test used prepared Batravage certificates, verified stacking, Kroma, duplicate species rejection and a controlled summon in battle. A second test opened both workshops directly in the client. A level 141 Bestiologist combined a prepared Crapoisseux, two Mutagènes and one Hormone Piouïque and redeemed the resulting Batravage certificate. The supply chain for discontinued ingredients and the other recipes still require in-game validation.

References include [Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html), [Millenium](https://www.millenium.org/guide/392235.html) and [Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-comment-faire-evoluer-ses-alteres). The recipe quantities and control levels come from the supplied 2.69.3.9 data.
