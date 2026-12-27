# Temporis VII & VIII — extensions 3.6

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

The full catalogue includes 300 form records and 2,301 spell levels. The five track rewards are Éclaboule (40), Momarto (190), Parazig (610), Javache (1,170) and Élémort (1,850). These are Tempoton thresholds, not prices. A character can earn each Kroma by reaching its threshold and holding the proof of victory against its named opponent, in either order. The server checks on map entry and after an achievement claim. The 3.6 client has no historical progress window. Counter kind `Ot` records each archived achievement ID alongside the reward, atomically. The opponents use the areas and guaranteed proof drops from the supplied data. Giving one additional ticket for a lone ordinary monster slot is a local estimate. See [the progression guide](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html) and [the reward track](https://www.gamosaurus.com/jeux/dofus/dofus-arbre-de-progression-et-tempotons-de-temporis-8).

 A template for a discontinued ingredient does not restore its harvest or drop. On map 218104834 the left workshop opens 29 material recipes and the large drum opens 66 adoption recipes before level filtering. With the optional catalogue regenerate the VIII icon pack using osatopia_icons.py. Its checked index includes 282 monster, 51 item and 749 spell icons. Earlier regional packs belong to their original catalogue.

The isolated test used prepared Batravage certificates, verified stacking, Kroma, duplicate species rejection and a controlled summon in battle. A second test opened both workshops directly in the client. A level 141 Bestiologist combined a prepared Crapoisseux, two Mutagènes and one Hormone Piouïque and redeemed the resulting Batravage certificate. The supply chain for discontinued ingredients and the other recipes still require in-game validation.

References include [Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html), [Millenium](https://www.millenium.org/guide/392235.html) and [Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-comment-faire-evoluer-ses-alteres). The recipe quantities and control levels come from the supplied 2.69.3.9 data.
