> Copie du suivi local `TestRepo-3.8.2.5`. Les preuves historiques non versionnées restent des références textuelles ; le [rapport La Source](docs/la-source-3.8.2.5.md) décrit les contrôles techniques et les parcours natifs encore ouverts.

> Nettoyage du 20 décembre : la Release était `6b30f3d5` au moment de ce nettoyage. L’installation actuelle est indiquée ci-dessous. Les builds, bases de test et sources dupliquées ont été retirés. Les observations en jeu ci-dessous restent datées de leur campagne ; ce nettoyage ne valide aucun nouveau parcours. Les documents utiles sont conservés dans `Documentation`, `Rapports` et `../Archives-nettoyage-20261220`.

# JondoEmu 3.8.2.5 — ce qu’il reste à compléter et à valider

**Installation suivie au 20 décembre :** serveur Release **`37c48401`** (correctif XP de lignée Heroes, basé sur `1caa6d7a`), publié dans `Serveur` et démarré en **3.8.2.5**. JondoFix v3 reste celui publié au commit `1caa6d7a`. Les validations natives précédentes sont conservées sur leur périmètre et leur ancien build ; la publication du correctif n’ajoute pas de validation en jeu. Les mentions `a474fe47` et les comptages du 19 décembre ci-dessous restent des références historiques. Les nouvelles validations sont limitées aux sous-cas explicitement décrits. Les données de La Source ont été rafraîchies le 20 décembre ; SOURCE-DATA/TECH distinguent cette intégration de son parcours natif encore à jouer.

**État vérifié de la nouvelle Release du 19 décembre 2026 :** branche `3.8-experimental`, commit **`a474fe47`**, intégrant main `20c6ab43` et upstream `64c9c1ec`. Installation : `TestRepo-3.8.2.5/Serveur`. Client : `D:\Dragonlord\Jeux\dofus-Client-3.8.2.5`.

**Campagne native du 20 décembre : BELLA-JEU-01A est validé par le joueur et corroboré par les logs ; le contrôle natif de DIAG-01 est observé.** JEU-01 à JEU-06 et les autres parcours Bellaphone restent ouverts. Les points 1 et 2 sont partiellement validés. Les succès en jeu des anciennes Releases sont conservés comme références historiques ; ils ne sont pas reportés comme validations du nouveau moteur.

**Ajustement local du 20 décembre :** le launcher est adapté au profil portable de cette installation et les anciens scripts de lancement sont supprimés. Les contrôles propres au launcher sont consignés dans le rapport Launcher-Autonome (preuve locale : `Rapports/Launcher-Autonome/LIRE-MOI.md`). Ils ne ferment pas les parcours JEU/BELLA ; ces observations précèdent la publication du serveur 6b30f3d5.

Une case vide signifie « reste à faire ou à vérifier », pas systématiquement « fonctionnalité cassée ». Compiler, tester automatiquement un handler et réussir un parcours dans le client sont des preuves différentes. Le protocole manuel à exécuter maintenant est détaillé en **section 5**.

## 1. Ce qui est vraiment établi

### Release actuelle : publication et contrôles techniques

- [x] Build et publication locale Release : serveur, launcher, Studio, JondoFix, JondoModLoader, Heroes et OpenWorld. Le client reste sur D: ; OpenWorld reste désactivé.
- [x] **684 tests .NET ciblés 3.8 réussis**, puis **13 tests complémentaires de démarrage/maisons/téléportations**. La série intermédiaire de 12 est comprise dans ces 13 : ne pas les additionner de nouveau.
- [x] Tests Python expérimentaux : suite d’import de 23 tests, dont un ignoré faute d’export Remap ; 14 tests d’assets réussis. L’import Remap externe n’est donc pas entièrement validé.
- [x] Catalogue installé : six lignées et quinze halos. Migration de l’ancien stockage des lignées couverte par trois tests automatisés ; apparences et diagnostics également couverts par des tests ciblés.
- [x] Gardes de démarrage réussis avec une copie des données réelles ; démarrage du serveur installé à **10:35:49 le 19 décembre**, fenêtre normale et API locale disponibles. Les **14 personnages** sont présents.
- [x] Bases/configuration contrôlées inchangées pendant la publication ; empreintes des fichiers installés identiques au staging final. Cela ne valide pas encore les nouvelles transactions du joueur après redémarrage.

Preuves : rapport de publication actuel (preuve locale : `../Archives-nettoyage-20261220/Releases/2026-12-18-actualisation/LIRE-MOI.md`), résultats et empreintes (preuve locale : `../Archives-nettoyage-20261220/Releases/2026-12-18-actualisation/resultat-publication.json`), bilan des tests conservé (preuve locale : `../Archives-nettoyage-20261220/validation-resume.json`).

Les **10 900 cas .NET stables validés sur main** concernent séparément le profil stable. Un test de nettoyage SQLite a échoué en parallèle puis réussi isolément ; les deux résultats sont conservés dans le rapport. Ces cas ne constituent pas une campagne native 3.8.

Le moteur upstream `Lineages` / `SpellHalos` / `FightHalos` remplace l’ancien moteur local ; ils ne tournent pas en parallèle. Les tests de migration prouvent son comportement sur les fixtures testées, pas encore la conservation visible de toutes les lignées du joueur dans le client après migration réelle.

### Campagne native du 20 décembre — état actuel

- [x] **BELLA-JEU-01A — six lignées hors combat, cartes, équipement et reconnexion.** Le joueur confirme dragon/couleurs, lignée, sorts/barre et sélection sauvegardée. Les réponses `LineageSelectResponse` et `CharacterLineagesEvent` corroborent les six choix entre 10:03 et 10:14 ; la stabilité de l’affichage vient du retour joueur. Ne ferme pas les variantes monture/familier et les essais de sélection en combat.
- [x] **DIAG-01 — contrôle natif des rejets structurés.** Sur ce serveur, les rejets réels comportent profil, alias, UID, session et contexte disponible, corrélés aux logs : notamment `InventorySourceSelectionRequest` / `iwm` à 10:10:33. Les handlers manquants restent à traiter séparément.
- [x] **BELLA-EXT-01A — effets sur les cibles éloignées, essai joueur.** Le joueur confirme que les cibles hors de l’ancienne zone reçoivent bien les effets d’Extension ; les logs montrent les lancers rang 2, le compteur et la forme maximale `C63`. Validation limitée aux situations jouées, pas à tous les bonus des six lignées.
- [x] **BELLA-EXT-01 — rafraîchissement immédiat du rendu, périmètre rejoué.** Après relance avec JondoFix v3, le joueur confirme le bon fonctionnement. Le log client du 20 décembre montre 4/4 hooks à 16:22, puis des redraws avec formes forcées 0, 1, 2 et 3. V3 lit la liste courante `wip`, sans sortie de structure native par référence ; la v2 retirée utilisait un wrapper incompatible et avait précédé le crash de 16:13:52. Build Release, 16 scénarios de régression et trois contrôles des vraies assemblies réussis. Cette validation porte sur le rafraîchissement dans les situations jouées ; les sous-cas de durée et de reconnexion sont consignés séparément ci-dessous. Mort avec deux sources, chevauchement et autres rangs restent ouverts dans BELLA-01/BELLA-02 et B-01 à B-06. Analyse et correctif (preuve locale : `Correctifs/Bellaura/LIRE-MOI.md`).
- [x] **B-02A — durée d’Extension et retour normal, variations Expiration/Inspiration.** Le joueur confirme les durées et le retour visuel. Dans la session du 20 décembre, Extension rang 2 pose à 17:54:22 un état expirant au tour suivant de ValidationBella ; à 17:56:37, cet état et la grande forme sont retirés, puis la forme normale `C2` est envoyée et redessinée côté client à 17:56:38. Dans le nouvel essai, Expiration à 18:10:57 puis Inspiration à 18:11:01 donnent `C2 → C3 → C2`, avec redraws client correspondants. Ces deux changements manuels ne sont pas assimilés à une expiration naturelle. Les bornes 1/4, tous les rangs/lignées, relances et deux sources restent à vérifier ; B-02/BELLA-02 restent partiels. Preuves et limites (preuve locale : `Rapports/Bellaura-Durees-20261220/LIRE-MOI.md`).
- [x] **B-05A — changements de taille attribués à la bonne source, deux Bellaphones de lignées différentes.** Combat PvM 1020 du 20 décembre : ValidationBella (Ignemikhal, halo 14) et Brogorsa-noldan (Aerafal, halo 13), dans le même camp. À 18:23:43 puis 18:23:51, la forme forcée de ValidationBella passe à `C3` puis `C2`, sans changement de celle de Brogorsa-noldan. À 18:24:26, Brogorsa-noldan passe à `C3` tandis que ValidationBella reste à `C2`. Les trois redraws client conservent les bons acteur/halo/source. Le joueur confirme le fonctionnement. Validation limitée à ces changements observés : pas de lancer d’Extension ni de mort des sources dans ce combat. Preuves (preuve locale : `Rapports/Bellaura-Deux-Sources-20261220/LIRE-MOI.md`).
- [x] **B-05B — coexistence Ignemikhal/Aerafal et bonus Pourpre sur l’autre Bellaphone.** Dans le même combat, les deux halos sont créés séparément avec leurs compteurs de taille. Le bonus 33272 de ValidationBella donne à Brogorsa-noldan une Puissance 80 à 18:22:40, retirée à 18:22:46 (0), puis réappliquée à 18:22:48 (80). Le moteur émet également un effet de bouclier 33275 propre à Brogorsa-noldan, avec statistique 96 à 200 à 18:23:22. Cela valide ces effets observés avec deux lignées coexistantes, sans prouver le cumul de deux auras identiques, ni les deux bonus simultanés sur un troisième allié. Périmètre et limites (preuve locale : `Rapports/Bellaura-Deux-Sources-20261220/LIRE-MOI.md`).
- [x] **B-05C — même lignée Pourpre, absence de bonus croisé entre les deux Bellaphones.** PvM 1021, ValidationBella et Brogorsa-noldan toutes deux en Ignemikhal : à 18:31:30, chacune reçoit une seule application de son propre bonus 33272, valeur 80. Aucune application 33272 de l’une sur l’autre dans la fenêtre contrôlée, y compris pendant Extension de Brogorsa-noldan. Cohérent avec l’exclusion de l’état 7285 dans le masque allié. Les autres hausses de Puissance viennent de sorts distincts ; elles ne prouvent pas un cumul de Bellaura. Aucun troisième allié dans ce combat : le cumul sur une cible ordinaire dans deux auras identiques reste ouvert. Preuves (preuve locale : `Rapports/Bellaura-Meme-Lignee-20261220/LIRE-MOI.md`).
- [x] **B-05D — Extension et échéance avec deux sources Pourpre coexistantes.** Brogorsa-noldan lance 33237 rang 2 à 18:33:19 pour 3 PA ; seule sa forme forcée passe à `C63`. À son tour suivant, 18:35:13, l’état d’Extension et la grande forme sont retirés, puis sa forme `C2` est envoyée et redessinée. Aucun changement de forme transmis à ValidationBella à ces deux moments. Le lancer applique aussi une relance commune 2 à ValidationBella ; les données installées prévoient une attente initiale 1 et une relance individuelle 5 au rang 2. Validation limitée à ce lancer et à cette échéance, pas à tous les refus/relances/rangs. Analyse (preuve locale : `Rapports/Bellaura-Meme-Lignee-20261220/LIRE-MOI.md`).
- [x] **B-05E — cumul Pourpre de deux sources sur Karar et retrait séparé des bonus.** PvM 1022, ValidationBella et Brogorsa-noldan en Ignemikhal, Karar comme troisième allié : à 18:40:31.227, deux buffs 33272 de sources distinctes donnent une Puissance totale **160 = 80 + 80**. À 18:40:56.445–.446, retrait du buff de Brogorsa-noldan, maintien de celui de ValidationBella : **80**. À 18:40:59.477–.479, retrait du dernier : **0**. Le moteur installé plafonne les applications équivalentes par lanceur ; `MaxStack=1` ne signifie donc pas un plafond commun aux deux sources. Validation du cumul observé et des retraits dans ce parcours, pas des morts successives, des autres bonus/lignées ou de tous les rangs. Preuves (preuve locale : `Rapports/Bellaura-Karar-Cumul-XP-Heroes-20261220/LIRE-MOI.md`).
- [x] **BELLA-AURA-ALLIE-01 — bonus allié de Bellaura Pourpre, périmètre joué.** ValidationBella applique à Karar le bonus du sort 33272 : le 20 décembre à 17:05:57, buff 138 et Puissance totale 80 ; à la sortie vers 17:06:05, Puissance totale 0, puis réapplication à une nouvelle entrée. Le joueur confirme les effets visibles. Sous-cas allié de B-01 validé pour cet effet ; autres lignées, ennemis, durées et chevauchements restent ouverts. Preuves et limites (preuve locale : `Rapports/Bellaura-Allie-20261220/LIRE-MOI.md`).
- [x] **BELLA-COMPTEUR-ALLIE-01 — variations serveur alliés/total.** Dans le même essai, les compteurs 33277 et 33284 suivent 1 → 2 à l’entrée de Karar, puis 2 → 1 à sa sortie. Cela corrobore ces variations dans les messages ; BELLA-02/B-03 restent partiels pour les ennemis, morts, resets, conditions ICH/HCH, affichage et isolation à deux sources.
- [x] **B-06A — mort de la source unique, Bellaura Pourpre sur Karar.** Le joueur a effectué le test. À 17:34:56.382, ValidationBella meurt ; à .386, le buff 47 de Karar est retiré ; à .388, sa Puissance de contexte passe de 80 à 0 ; à .390, sa sortie du halo 14 est journalisée. Retrait du bonus de cette source validé dans ce cas. Le maintien/retrait avec deux sources, les autres lignées et la reconnexion en combat restent à tester. Preuves (preuve locale : `Rapports/Bellaura-Allie-20261220/LIRE-MOI.md`).
- [x] **B-06B — reconnexion en combat, parcours ValidationBella/Karar.** Le joueur confirme une reprise fonctionnelle. À 17:52:59, renvoi du combat commencé, des deux contextes, des effets et du tour ; reprise des tours/actions à 17:53, puis bonus de Karar à 80 après Extension à 17:54:22, sans doublement de ce bonus. Validation limitée à ce parcours ; autres lignées, sources multiples et totalité des compteurs restent ouvertes. Une ZaapError à 17:55:39 reste à suivre séparément. Preuves et limites (preuve locale : `Rapports/Bellaura-Reconnexion-Poing-20261220/LIRE-MOI.md`).
- [x] **B-06C — fin de combat → nouveau combat, quatre PvM enchaînés.** Le joueur confirme l’absence de bonus restant. Les combats 1015 à 1018 se terminent respectivement à 17:56:51, 18:04:42, 18:05:14 et 18:05:39. Les débuts renvoient une liste d’effets vide, puis recréent le halo 14 et les compteurs ; taille initiale 2 et bases de présence remises à zéro avant recalcul. Le renvoi de 1015 à la reconnexion ne compte pas comme un nouveau combat. Validation limitée à cet enchaînement ; autres lignées et sources multiples restent ouvertes. Preuves (preuve locale : `Rapports/Bellaura-Enchainement-20261220/LIRE-MOI.md`).
- [x] **B-06D — mort successive de deux sources Pourpre, maintien puis retrait sur Karar.** PvM 1004 sur `37c48401` : deux bonus 33272 de 80 donnent 160 sur Karar. À 20:48:47.710, Brogorsa-noldan meurt ; son buff 31 est retiré à .716 et Karar passe à 80 à .717, avec le buff 60 de ValidationBella maintenu. À 20:49:35.438, ValidationBella meurt ; buff 60 retiré à .443, Puissance de Karar à 0 à .444. Sous-cas à deux sources validé pour cet effet ; autres lignées et reconnexion en combat à deux sources restent ouvertes. Preuves (preuve locale : `Rapports/Bellaura-Mort-Deux-Sources-20261220/LIRE-MOI.md`).

Rapport, extraits de logs et limites (preuve locale : `Rapports/Bellaphone-20261220/LIRE-MOI.md`). Les autres rejets observés concernent validation de jeton, préférences de contact et sélection de source d’inventaire ; ils ne sont pas assimilés à un échec d’Extension.

### Observations en jeu : historiques, à rejouer sur a474fe47

Campagne précédente : Jeu-Release-20261218 (preuve locale : `Rapports/Jeu-Release-20261218/LIRE-MOI.md`). Elle distingue clics natifs, requêtes de production pilotées par le harnais et préparations contrôlées. Ancienne base : `5f1f1378` avec corrections locales, avant remplacement des moteurs. Autres références : campagne du 16 (preuve locale : `Rapports/Validation-P0-Bellaphone-20261216/`) et reprise du 18 (preuve locale : `Rapports/Reprise-P0-20261218/LIRE-MOI.md`).

| Cas | Preuve historique du 18 décembre | Limite sur la nouvelle Release |
|---|---|---|
| DIAG-01 | Rejet réel de `TokenValidationRequest` journalisé avec contexte ; tests des diagnostics structurés. | Corrélation d’un incident natif avec les journaux du nouveau binaire à refaire. |
| JEU-01 | Deux vrais comptes connectés, refus du mauvais mot de passe et des commandes admin d’un joueur ordinaire, reconnexion après redémarrage. | Fermeture complète des processus non conclue ; tous les sous-cas sont à rejouer. |
| JEU-02 | Création native de Validation-Azur, tutoriel et victoire ; apparence, niveau, kamas, butin et XP conservés. | Équipement/raccourcis et suppression d’un personnage temporaire restaient à tester. |
| JEU-03 | Passage au niveau 200 exécuté et visible. | Ouverture physique F10 non conclue par l’injection de touches ; soins/objets et reconnexion à reprendre. |
| JEU-04 | 20 transitions normales, taverne/banque, décors et dragon cohérents ; voyage zaap avec débit réel. | Ancien binaire : case rouverte, notamment pour les portes de maisons corrigées dans la nouvelle Release. |
| JEU-05 | Deux clients sur des cartes différentes et en combats séparés, sans contamination observée. | Même carte, maisons/havres-sacs, service simultané et reconnexion isolée restaient ouverts. |
| JEU-06 | Copies des trois bases réouvertes et intègres ; achat/vente PNJ et UID, XP/équipement conservés après redémarrage. | Case rouverte : nouvelles transactions et leur persistance à vérifier sur a474fe47. |
| BELLA | Six sélections de lignée, dragon, quelques sorts et gains d’XP observés ; seuil Aerafal niveau 2 préparé puis franchi. | Tous les mécanismes remplacés sont à rejouer ; les anciens montants/effets ne constituent pas la spécification actuelle. |

Le bug d’équipement qui déconnectait la Bellaphone a été corrigé puis contrôlé nativement le 18 ; conserver ce test de régression. Les anciennes victoires contre Kardorim, la récolte de frêne, le bulletin de guilde et les essais Heroes attestent seulement ces parcours sur leurs anciennes versions.

Les tours d’une heure exigent désormais l’option distincte `JONDO_TEST_LONG_TURNS=1`. Le dernier démarrage a été effectué avec les tours longs désactivés ; le diagnostic seul ne doit pas les activer. Leur durée effective dans les combats de la nouvelle campagne reste à noter.

## 2. Travaux techniques identifiés

### P0 — rendre les problèmes de protocole observables

- [x] **DIAG-01 — instrumentation des requêtes rejetées.** `RequestDiagnostics` conserve profil, alias, UID, requête, cause et contexte de session/personnage/carte/action. Tests automatisés des rejets, de la non-divulgation du contenu et de l’isolation des erreurs de journalisation réussis. Le rejet natif de `TokenValidationRequest` est une preuve historique du 18, pas du nouveau binaire.
- [x] **DIAG-01 / contrôle natif sur la Release actuelle.** Rejets réels du 20 décembre corrélés entre `Serveur/logs/activity.jsonl` et les logs serveur, avec identité et contexte disponibles ; preuves dans le rapport du 20 (preuve locale : `Rapports/Bellaphone-20261220/LIRE-MOI.md`). Les demandes sans handler restent ouvertes dans PROTO-01. Un refus métier normal ne produit pas nécessairement un rejet protocole.
- [ ] **PROTO-01 — pour chaque action qui ne répond pas, déterminer le maillon manquant.** Distinguer : schéma brut, mapping sémantique, décodage, dispatch, logique serveur, réponse et réception par l’interface. Ajouter le test au bon niveau. Ne pas router un alias 3.8 vers un ancien handler sur la seule ressemblance de son nom ou de ses champs.
- [ ] **PROTO-02 — revoir les sorties encore produites au format historique.** Le code conserve des producteurs bruts dans plusieurs services. Rejouer leurs actions sous 3.8 et migrer les messages nécessaires vers le codec du destinataire, avec les bons champs et UID. L’existence d’un mapping ne prouve pas que le producteur l’utilise.

### P1 — terminer les mécaniques Bellaphone

- [ ] **BELLA-01 — valider Bellaura dans le client sur le moteur upstream.** `SpellHalos` / `FightHalos` gèrent les zones et leurs effets. Vérifier initialisation, rendu, entrée/sortie, durée, mort de la source, chevauchement, fin de combat et reprise. Les effets 432/433 d’aperçu ne suffisent pas à prouver l’application réelle des bonus.
- [ ] **BELLA-02 — valider les compteurs et conditions `ICH` / `HCH`.** Contrôler ouverture/ajout/retrait/reset (4070–4073), bornes, déclencheurs, appartenance dedans/dehors et propriétaire avec deux Bellaphones. Les tests moteur ne ferment pas leurs combinaisons natives.
- [ ] **BELLA-03 — valider migration et progression des six lignées.** Le stockage courant est `CharacterLineages(CharacterId, LineageId, Experience, Followed)` ; migration transactionnelle de l’ancien stockage, tables historiques conservées. En victoire, `FightHandler` transmet l’XP gagnée à `LineageHandler.EarnAsync` pour la seule lignée suivie, avec plafond natif. Vérifier XP avant/après, déblocages/rangs, livre/barre et persistance après reconnexion/redémarrage. L’ancien gain local de 19 XP n’est pas un montant fixe à attendre sur cette Release.
- [x] **BELLA-XP-HEROES-01 — gain de lignée Heroes sous les deux meneurs et conservation au retour.** Sur la Release `37c48401`, les PvM 1001/1002 valident ValidationBella meneur et Brogorsa-noldan héros ; le PvM 1003 valide les rôles inversés. Brogorsa-noldan gagne 782 770 XP sur sa lignée 7 (1 698 675 → 2 481 445), et ValidationBella héros gagne 500 103 sur sa lignée 9 (1 085 262 → 1 585 365). La reconnexion déclarée par le joueur est corroborée par la sélection et les valeurs renvoyées au retour, puis par la base. Aucun double gain observé sur ce parcours. Validation limitée à ces personnages/lignées et à cette reprise ; redémarrage serveur après gain, migration réelle et tous les seuils restent dans BELLA-03. [Preuves](docs/3.8.2.5-heroes-lineage-xp.md).
- [x] **BELLA-XP-HEROES-01A — correction et régressions automatisées.** Les cinq nouveaux cas couvrent meneur Bellaphone ou autre classe, déconnexion du meneur, défaite et gain nul ; contrôles du gain propre au héros, de la seule lignée suivie, du franchissement du niveau 2, du résultat et de la relecture SQLite, puis de l’absence de second paiement. Avec les trois contrôles existants de règlement unique : **8/8 réussis**. Avant correction, les trois cas de victoire avec XP reproduisaient la lignée inchangée. Cette preuve technique ne valide pas encore le parcours natif ni tout BELLA-03. [Rapport](docs/3.8.2.5-heroes-lineage-xp.md).
- [x] **BELLA-XP-HEROES-01B — gain natif de lignée du héros, ValidationBella meneur.** Sur la Release `37c48401`, les PvM 1001 et 1002 se terminent à 20:40:17 et 20:42:30. ValidationBella gagne 470 724 puis 614 538 XP sur sa lignée 9 ; Brogorsa-noldan, héros, gagne 736 788 puis 961 887 XP sur sa lignée 7. Les résultats contiennent les deux blocs de lignée, avec gains égaux aux parts d’XP personnage respectives. Franchissement du niveau 2 au premier combat ; totaux persistés en base : 1 085 262 et 1 698 675. Les anciennes lignées Pourpre restent inchangées. Les deux combats de ce sous-cas ont le meneur 13 ; l’inversion et le retour sont désormais corroborés séparément par le PvM 1003 et les sélections suivantes (cas BELLA-XP-HEROES-01). Le redémarrage serveur après gain reste à vérifier dans BELLA-03. [Preuves natives](docs/3.8.2.5-heroes-lineage-xp.md).
- [ ] **BELLA-04 — terminer la matrice des sorts et dépendances.** [91 sorts / 217 rangs catalogués](docs/bellaphone-matrix-3.8.2.5.md), passifs et sorts enfants compris. Rejouer les sorts de base, variantes, six sorts de lignée, invocations et effets conditionnels avec attentes chiffrées. Les observations du 18 restent historiques ; un lancement ne valide pas les branches secondaires.

### P1 — compléter les fonctions natives et les routes encore partielles

- [ ] **CLIENT-01 — valider la boutique native locale et le portail BaK.** La nouvelle intégration de `main` inclut ces hooks dans le build 3.8 via `JondoFix/Clients/3.8.2.5.cs` ; leur compilation passe. Rejouer affichage, confirmation, solde, refus et annulation dans le client avant de fermer cette ligne.
- [ ] **CLIENT-02 — valider le retour natif après remodelage.** Le hook est désormais compilé via les alias versionnés. Vérifier changement de classe/sexe/apparence, retour à la sélection, reconnexion et conservation du personnage. Compilation et mapping ne valent pas validation de ce parcours.
- [ ] **APPARENCE-01 — terminer les opérations de l’éditeur cosmétique.** L’aperçu et l’équipement d’une tenue ont des routes typées. Vérifier/raccorder le reste : création, brouillon, sauvegarde, duplication, renommage, suppression, couleurs, visage, corps, titre, ornement, aura, animation, invisibilité et collection cosmétique. Des routes typées sont présentes ; établir les manques par les parcours natifs et les traces actuelles.
- [ ] **GUILDE-01 — vérifier/raccorder activités, configuration, historique et contributions.** Le bulletin et les onglets généraux ne valident pas tout le module. Les anciens journaux indiquent des demandes d’activité non traitées ; plusieurs types de configuration restent sans liaison cible identique. Relever les demandes actuelles avant d’en déduire le travail exact.
- [ ] **HDV-01 — confirmer le changement de prix d’une annonce.** `ExchangeObjectModifyPricedRequest` possède un handler, mais l’audit du 15 décembre le classait `reviewed_type_only` : l’identité candidate est connue, les champs cibles ne sont pas suffisamment établis. Confirmer le message réellement émis par l’action 3.8, compléter le contrat nécessaire et tester le règlement. Lister un objet et modifier son prix sont deux parcours distincts.
- [ ] **PROTO-03 — revoir les champs/énumérations encore bruts qui affectent une interface.** Notamment le résultat d’une contribution de guilde, le second avis du bulletin, les configurations de guilde et les catégories de sous-entités. Préserver les données brutes et obtenir une preuve des valeurs ; ne pas fabriquer leur sens à partir d’un ordinal.

### La Source — données intégrées le 20 décembre, parcours natif à jouer

- [x] **SOURCE-DATA-01 — catalogues, PNJ, interactifs et passages intégrés.** Import complet depuis le client 3.8.2.5 sur D:, fusion de références sans remplacement de la base des joueurs. Secteur Source : 271 cartes / 22 sous-zones, 272 interactifs, 84 placements pour 46 modèles PNJ présents ; 112 routes du graphe, 25 passages rédigés et deux éléments à choix, catégories se recouvrant. Joris ajouté devant le portail en [-2,-2], case 287 inférée et marchable. 134 tables hors catalogue vérifiées inchangées lors de la fusion ; serveur Release `37c48401` redémarré, protocole 3.8.2.5. [Rapport et sauvegarde](docs/la-source-3.8.2.5.md).
- [x] **SOURCE-TECH-01 — contrôles sur données 3.8 réelles.** 59 tests Source, 8 régressions Heroes et 3 tests de préservation/annulation réussis. L’accès Joris → Open Source → portail → Lac/zaap est exercé avec le codec 3.8, sans valider une zone absente par retour anticipé. Ces tests ne constituent pas une observation du rendu natif. [Preuves](docs/la-source-3.8.2.5.md).
- [ ] **SOURCE-JEU-01 — entrée et prologue dans le client.** Depuis [-2,-2], voir Joris et son dialogue, commencer Open Source, traverser le portail, découvrir le zaap [20,67] puis suivre les fresques/objets/statues jusqu’au temple. Vérifier affichage, clics, entrées/sorties, sauvegarde et absence de double récompense ; noter les blocages par heure/carte/action. Position exacte de Joris à vérifier visuellement.
- [ ] **SOURCE-JEU-02 — progression et passages de toute la zone.** Rejouer les neuf quêtes, ouverture graduelle des sept secteurs, PNJ conditionnels, passages à choix et allers-retours ; vérifier les modes aventure/normal et les sorties de donjon. Les critères restent actifs : aucun accès libre ou achèvement de quête n’est accordé par l’import. Contrôler particulièrement les arrivées approximatives du graphe, les positions inférées et les cinématiques.

### P2 — fonctionnalités optionnelles

- [ ] **OPENWORLD-01 — corriger puis tester le rendu OpenWorld 3.8.** Bandes entre les cartes et invalidations de textures ont été observées. Vérifier le cycle de vie des ressources, les acteurs voisins et les transitions répétées. **Laisser `OpenWorld=false` tant que ces essais ne passent pas.** Le déplacement normal entre cartes reste le parcours de référence.
- [ ] **MODS-01 — qualifier les modules optionnels dans le client réel.** Seul `heroes` est activé dans la configuration actuelle. Les tests serveur Headhunters/Playerbots ne valident pas leurs interfaces natives. Headhunters client et NpcPortraits ne font pas partie des quatre mods reconstruits pour cette publication 3.8. Vérifier leur portage avant activation. Qualifier aussi DynamicEconomy si ce module fait partie du serveur souhaité.

## 3. Mappings : audit historique, à actualiser

L’audit du **15 décembre**, sur les fichiers du commit `f4703eb7`, donnait les chiffres suivants. Ils n’ont pas été recalculés après l’intégration des 152 commits upstream et ne décrivent pas nécessairement les profils de a474fe47 :

| Profil cible | Liaisons de messages | Énumérations |
|---|---:|---:|
| Game 3.8.2.5 | 1 057, plus 4 rôles d’enveloppe | 117 |
| Connection 3.8.2.5 | 37 | 8 |

Le nombre de liaisons ne mesure pas le pourcentage du jeu fonctionnel. Certains types ne sont jamais utilisés par un parcours donné ; d’autres sont liés mais leur action n’est pas encore routée.

### Reprendre la liste historique des candidats

La revue du 11 décembre conservait **91 paires non confirmées**. Le croisement réalisé le 15 décembre avec les profils de cette date donnait :

- **14 paires** avaient le même nom sémantique lié des deux côtés ;
- **2 paires** touchent un alias lié d’un seul côté à cette date ; leurs anciens ancrages doivent être réexaminés ;
- **75 paires** n’avaient aucun de leurs deux alias lié dans ces profils.

Ce comptage décrit les anciens candidats, pas 75 fonctionnalités manquantes ni une nouvelle validation native de chaque paire. Parmi les 14 figurent des échanges de havre-sac, l’immobilier, l’élevage et des erreurs de tenue/preset. Pour une paire historique devenue obsolète, `jik → hhe`, le bulletin a depuis une correspondance confirmée **`jik → jjc`** : il ne faut pas réactiver l’ancienne hypothèse.

- [ ] **MAP-01 — mettre à jour la revue des candidats à partir des profils actuels.** Retirer de la file de recherche ce qui est déjà maintenu, corriger les ancrages obsolètes et prioriser les messages réellement rencontrés en jeu.
- [ ] **MAP-02 — obtenir l’export Remap correspondant et reproduire le retarget complet.** Le test externe de reconstruction est encore ignoré faute d’export disponible. Vérifier manifeste/empreintes et maintien des ajouts locaux : six correspondances initiales, bulletin, lignées et politiques de présence.
- [ ] **MAP-03 — ajouter des captures indépendantes pour les nouveaux contrats.** Requête réelle, réponse attendue, UID, champs optionnels, listes, branches de `oneof`, erreurs et refus. Un aller-retour encodeur/décodeur seul ne prouve pas le contrat natif.

### Différences à qualifier, sans les confondre avec des fonctions absentes

La comparaison du 15 décembre contenait 15 noms de messages historiques sans liaison identique, 1 type partiellement identifié et 7 noms propres au profil cible. Certaines différences sont déjà expliquées :

| Différence | Interprétation et vérification restante |
|---|---|
| `ZaapPriceRequest` / `ZaapPriceEvent` | Prix calculé côté client moderne ; vérifier le tarif débité par le serveur, sans recréer ces messages par défaut. |
| `ChoiceSelectedRequest` | Le profil moderne utilise `ChoiceSelectedByIdRequest` ; vérifier les choix et leurs identifiants. |
| `PaddockSelectedEvent` | Remplacé par `PaddockSelectedResponse`, corrélé à l’UID de sélection ; une route moderne existe déjà. |
| Tags d’inventaire et `ConfigurationEvent` | Champs/types non liés : établir le comportement du client et le besoin réel du parcours. |
| `SurrenderVoteWaiting` | Revoir la séquence moderne de vote d’abandon ; d’autres messages de vote sont déjà liés. |
| Catégorie de sous-entité et `CharacterBreed` de Connection | Projection brute/entière conservée selon le contrat ; vérifier apparences et sélection, puis compléter les tables seulement avec preuve. |

## 4. Campagne de validation dans le client réel

Les parcours natifs ci-dessous concernent la Release a474fe47. Les sous-cas BELLA-JEU-01A et BELLA-EXT-01A sont fermés sur le périmètre joué ; les autres restent ouverts. Une case se ferme seulement après exécution du scénario complet et conservation de sa preuve ; les observations historiques figurent en section 1.

### P0 — connexion, données, administration et déplacements

- [ ] **JEU-01 — démarrage et connexion.** Ouvrir `Serveur/Jondo Emulator Launcher.exe` et se connecter avec le launcher, vérifier la fenêtre normale du serveur, ses journaux, le client sur D:, puis connecter deux comptes distincts. Tester mauvais mot de passe, compte sans droits admin, déconnexion/reconnexion et fermeture propre.
- [ ] **JEU-02 — personnages et sauvegardes.** Créer un personnage, choisir classe/sexe/visage/couleurs/lignée si applicable, entrer, quitter et redémarrer client/serveur. Vérifier niveau, kamas, inventaire, équipement, quêtes, raccourcis et apparence. Tester suppression sans modifier les personnages conservés.
- [ ] **JEU-03 — F10 et administration.** Ouvrir visuellement le panneau, passer un personnage de test niveau 200, vérifier XP, capital et sorts. Tester téléportation, soins, objets et reconnexion. Vérifier qu’un compte ordinaire est refusé. L’ancien essai HTTP réussi ne validait pas à lui seul l’ouverture F10.
- [ ] **JEU-04 — affichage et changements de carte.** Enchaîner au moins 20 transitions normales, intérieurs/extérieurs, aller-retour, zaap et téléportation. Contrôler caméra, textures, coordonnées/minicarte, HUD, PNJ, monstres, personnages et dragon, sans acteur fantôme ni carte précédente superposée.
- [ ] **JEU-05 — deux clients et isolation.** Même carte, cartes différentes, intérieur de maison/havre-sac, combat séparé : chacun reçoit les bons acteurs, chats, inventaires et résultats. Tester l’accès simultané à un objet/service et la reconnexion d’un seul compte.
- [ ] **JEU-06 — conservation des données.** Comparer les quantités/kamas/XP avant et après transactions et redémarrage. Vérifier la réouverture d’une sauvegarde sur une copie isolée pour les essais de migration/restauration.

### P1 — combats, Bellaphone, Heroes et donjons

- [ ] **COMBAT-01 — cycle complet.** Placement, prêt, initiative, tours, PA/PM, portée/ligne de vue, résistances, critiques, soins, poison, désenvoûtement, mort, victoire, défaite, abandon et récompenses. Refaire avec deux vrais clients.
- [ ] **COMBAT-02 — mécanique par classe disponible dans ce client.** Vérifier sorts/variantes et effets complexes pertinents : invocations/contrôle, pièges, glyphes, invisibilité, poussée/attirance, portage/lancer, portails, téléportations et états. Constituer un tableau sort/rang/conditions/résultat ; la réussite d’un combat ne valide pas toute une classe.
- [ ] **COMBAT-03 — interruption et reprise.** Reconnexion en combat, entrée d’un spectateur, mort d’un invocateur/monstre à pièges, changement de tour et fin de combat. Vérifier PA/PM restants, marques, timeline et absence de blocage visuel.
- [ ] **BELLA-JEU-01 — six lignées et apparence.** Changer les six lignées hors combat, redémarrer, équiper familier/monture et changer de carte. Vérifier sélection autorisée au placement et refus après début du combat, dragon, couleurs, sorts disponibles et absence de mélange entre personnages.
- [x] **BELLA-JEU-01A — sous-cas hors combat.** Six sélections, dragon/couleurs, cartes, retrait/remise d’équipement et reconnexion confirmés par le joueur le 20 décembre, corroborés par les logs. Les autres sous-cas de BELLA-JEU-01 restent ouverts.
- [ ] **BELLA-JEU-02 — matrice complète des auras et sorts.** Exécuter les cas de BELLA-01 à BELLA-04, en particulier Expiration, avec valeurs attendues de zone, compteurs, dommages/soins et effets secondaires. Distinguer animation affichée et mécanique réellement appliquée.
- [ ] **HEROES-01 — création, groupe et inventaire.** Créer un héros depuis le formulaire du mod, y compris une Bellaphone, et vérifier apparence/lignée. Connecter plusieurs héros, changer de meneur, ouvrir leurs fiches/inventaires, les déplacer et voyager. Reconnecter le compte ; vérifier groupe, positions, apparences, équipement et absence de duplication.
- [ ] **HEROES-02 — combat multihéros.** Contrôle manuel et IA activée/désactivée, passage automatique, invocations, mort d’un héros ou du meneur, déconnexion et récompenses/partage de quêtes. Les tests serveur Heroes ne valident pas tous les boutons du mod client.
- [ ] **DONJON-01 — Kardorim par le parcours normal.** Entrée avec clé puis trousseau, salles successives, boss dans sa tombe `152834048`, victoire et sortie `152835072`. Vérifier l’absence du boss en salle 4 `152833024`. Refaire avec un groupe et des héros ; ne pas utiliser `.relative` pour valider l’accès et la progression.
- [ ] **DONJON-02 — autres topologies.** Au moins un donjon linéaire, un avec embranchements/hub et un avec salle après le boss. Contrôler portes, progression de groupe, mort/retour, accès sans clé refusé et récompenses. Les deux victoires sur Kardorim ne couvrent pas les autres donjons.

### P1 — objets, économie, métiers et élevage

- [ ] **OBJET-01 — inventaire et équipement.** Déplacer, scinder/regrouper, équiper un objet d’une pile, remplacer un consommable, déséquiper, détruire/utiliser plusieurs unités, nourrir un familier et modifier un objet. Vérifier UID, quantité, effets, poids, stats et persistance.
- [ ] **OBJET-02 — barres et presets.** Raccourcis objets/sorts/arme, variantes, tenues liées et presets ; appliquer avec équipement manquant, refaire après reconnexion et avec changement de personnage Heroes.
- [ ] **ECONOMIE-01 — échange et stockages.** Deux comptes : échange objets/kamas, modification d’offre, double confirmation, annulation et déconnexion. Puis banque, coffre, coffre de guilde et transferts en masse. Quantités et soldes doivent rester cohérents après redémarrage.
- [ ] **ECONOMIE-02 — PNJ et hôtel de vente.** Achat/vente, lots, frais, annonces, achat par un autre compte, retrait, changement de prix et historique. Vérifier refus sans kamas, inventaire plein, offre périmée et versement au vendeur hors ligne. HDV-01 reste une investigation technique précise.
- [ ] **METIER-01 — récolte.** Plusieurs métiers et ressources, quantité de quête, montée de niveau, pods, concurrence sur une ressource, réapparition et protecteur. Le frêne observé ne couvre pas toutes les récoltes.
- [ ] **METIER-02 — fabrication et forgemagie.** Atelier, ingrédients, recettes simples/multiples, erreur de recette, quantité insuffisante, brisage/runes, résultat de FM et commande à deux joueurs. Contrôler consommations, effets, XP et fenêtres.
- [ ] **ELEVAGE-01 — enclos et montures.** Sélection, transfert, déplacement, retour, extraction, renommage, jauges, simulation, accouplement et résultat ; tester propriété/droits refusés. Vérifier les réponses corrélées de sélection dans le client 3.8.

### P1 — quêtes, monde et récompenses

- [ ] **QUETE-01 — tutoriel et suivi.** Création neuve, dialogue, acceptation, déplacement, combat/récolte/objet demandé, validation, récompense et suite ; vérifier journal, suivi d’objectifs et reprise après déconnexion.
- [ ] **QUETE-02 — nouveaux contenus de `main`.** Rejouer en 3.8 les sorties de donjons du Maître des clés, la remise du Dofus Argenté par Rathrosk, la suite 2039 et ses accompagnements/récoltes, ainsi que les critères et dialogues concernés. Les validations natives de contenu upstream ne prouvent pas leur parcours dans ce client précis.
- [ ] **QUETE-03 — récompenses et conditions.** Refus sans prérequis, objets consommés, XP/kamas/objets donnés une seule fois, succès/réclamation et partage Heroes. Redémarrer à une étape intermédiaire pour vérifier la sauvegarde.
- [ ] **MONDE-01 — déplacements et interactions.** Zaaps avec tarif débité, portails, portes/escaliers, transports, intérieurs, passages conditionnels, livres et éléments de quête. Vérifier destinations, dialogues et conditions d’accès.
- [ ] **AME-01 — capture et arène.** Bon/mauvais type de pierre, puissance, échec, boss/archimonstre, partage de capture, composition libérée en arène et consommation unique de la pierre.
- [ ] **RARE-01 — monstres rares et recherche.** Conditions/chance d’apparition, fée chercheuse, boussole et interruption par marche/combat/changement de carte. Vérifier le rendu et le nettoyage des indications, en plus des règles backend.

### P1/P2 — social, apparences, services avancés et outils

- [ ] **SOCIAL-01 — chat et contacts.** Général, groupe, guilde, alliance, privé et canaux publics ; blocage, ignorance, ajout/retrait, présence, liens d’objet et reconnexion. Le retrait d’un contact a un mapping, mais son parcours complet reste à confirmer.
- [ ] **SOCIAL-02 — guilde complète.** Invitation, acceptation/refus, rangs et droits, exclusion/départ, bulletin, activités/journal, contributions et limites, maisons et coffre. Tester un dirigeant, un membre et un non-membre. Le bulletin a été observé ; le reste reste à qualifier précisément.
- [ ] **APPARENCE-JEU-01 — éditeur complet.** Dérouler APPARENCE-01, distinguer brouillon/annulation/sauvegarde, vérifier la vue des autres joueurs, puis reconnecter et entrer en combat.
- [ ] **HABITAT-01 — maison et havre-sac.** Immobilier, achat/vente, code/permissions, invitations, expulsion, coffre, pièces, thèmes et mobilier. Tester deux propriétaires distincts pour vérifier l’isolation.
- [ ] **JCE-JCJ-01 — activités avancées selon le périmètre souhaité.** Défis, agressions, Kolizéum, spectateurs, vote d’abandon, alliances/percepteurs/prismes, raids, anomalies, chasses au trésor et Songes. Il existe du code et des contrôles partiels ; aucun parcours 3.8 exhaustif n’est établi ici.
- [ ] **OUTILS-01 — launcher et Studio.** Garder le client 3.8 sur D:, vérifier lancement/arrêt, profil de protocole, décodeur de paquets, éditions de contenu et rechargement. Les actions de réparation/téléchargement et services natifs doivent être qualifiées avant d’être utilisées pour cette installation.
- [ ] **OPTION-01 — interfaces des mods optionnels.** Après leur portage/qualification, tester Headhunters, NpcPortraits, Playerbots et DynamicEconomy séparément puis ensemble, si ces options font partie du serveur retenu.
- [ ] **ENDURANCE-01 — session prolongée.** Enchaîner déplacements, combats, échanges, héros et reconnexions ; surveiller mémoire, textures, sockets, timers, verrous SQLite et reprise après arrêt propre. Tester également une installation de test neuve et une copie de la base existante.

## 5. Ordre conseillé pour avancer

1. Refaire JEU-01 à JEU-06 sur la Release actuelle et améliorer DIAG-01.
2. Terminer Bellaura/compteurs/progression des lignées, puis la matrice Bellaphone.
3. Vérifier les transactions à deux comptes, le HDV et la persistance avant d’élargir les activités.
4. Rejouer Kardorim normalement, les combats Heroes, les métiers et les nouvelles quêtes.
5. Compléter les routes de guilde et d’apparence rencontrées dans ces essais ; reprendre la revue des mappings actuels.
6. Porter boutique/BaK/remodelage et qualifier les autres services retenus.
7. Traiter les options de rendu, dont OpenWorld, puis les essais d’endurance et d’installation.

### Préparer ta session manuelle

Ouvrir directement **`Serveur/Jondo Emulator Launcher.exe`** dans `TestRepo-3.8.2.5`. Le fichier `Serveur/.jondo-profile` désigne `../Profil` : préférences et comptes sont locaux à cette installation, sans script de démarrage. La version choisie est **3.8.2.5** et le client configuré est `D:\Dragonlord\Jeux\dofus-Client-3.8.2.5\Dofus.exe`. Le launcher démarre le serveur de `Serveur` si nécessaire et prépare le lancement du jeu avec ses mods locaux.

Les deux comptes mémorisés pour cette campagne sont **`jondoplay`** (admin, personnage ValidationBella) et **`jondoplay01`** (joueur, personnages Validation-Azur/ValidationIop). La restauration native de leur session est à confirmer à l’ouverture ; une session expirée demande une reconnexion normale. Le niveau et les personnages existants sont conservés.

Garder la fenêtre serveur visible, le client sur D: et **OpenWorld désactivé** pendant cette campagne. Prévoir un second vrai compte ordinaire et une Bellaphone de test ; les héros du même compte ne remplacent pas deux vrais clients pour JEU-05. N’utiliser que des personnages temporaires pour les suppressions et changements de niveau.

Avant les essais de sauvegarde/suppression, fermer les clients puis arrêter proprement le serveur depuis sa fenêtre, conserver une copie datée des trois bases et de la configuration du runtime, puis rouvrir le launcher. Faire les comparaisons de restauration sur une copie isolée, pas en remplaçant les données de ta session.

À chaque essai, noter **ID, heure, personnage, carte, lignée/rang, état avant et résultat après**. Cliquer sur **Fin de tour** dès l’action observée : aucun de ces essais ne nécessite des tours d’une heure. Si un combat normal affiche 3600 secondes, relever l’heure et le mode de combat ; garder ce défaut ouvert. Le tutoriel a un timer particulier et ne mesure pas à lui seul les tours du PvM normal.

### Point 1 — parcours à rejouer dans cet ordre

Les six scénarios JEU ci-dessous restent **à faire intégralement sur a474fe47**. Le sous-cas Bellaphone hors combat et les diagnostics natifs observés sont consignés en section 1.

| ID | Ce que tu fais dans le jeu | Ce qu’il faut constater pour valider |
|---|---|---|
| JEU-01 | Ouvrir le serveur/launcher, connecter un admin puis un autre compte ordinaire ; essayer un mauvais mot de passe, déconnecter/reconnecter, quitter les clients. | Mauvais mot de passe refusé ; compte ordinaire sans commandes admin ; comptes indépendants ; fermeture des sessions et des processus clients, puis relance possible. Fenêtre serveur et journaux accessibles. |
| JEU-02 | Créer une Bellaphone temporaire, choisir sexe/visage/couleurs/lignée ; modifier équipement et raccourcis, avancer une quête ; capturer l’état puis quitter/reconnecter. Après le redémarrage de JEU-06, revoir les mêmes champs puis supprimer seulement ce personnage temporaire. | Apparence/dragon, niveau, kamas, objets, équipement, quêtes, raccourcis et sélection de lignée conservés. Suppression effective sans toucher aux personnages gardés. Si une étape de quête attend le tutoriel, la noter explicitement. |
| JEU-03 | Appuyer toi-même sur **F10** avec le compte admin ; passer une Bellaphone de test niveau 200, soigner, donner un objet et téléporter via les fonctions proposées ; reconnecter. Refaire la tentative admin avec le compte ordinaire. | Panneau visible et actions réellement appliquées ; niveau, capital et sorts cohérents après reconnexion ; accès ordinaire refusé. Le niveau 200 du personnage ne met pas ses six lignées au niveau 6. |
| JEU-04 | Faire **20 changements de carte normaux**, allers-retours extérieurs/taverne/banque et **entrée/sortie de maison autorisée**, puis tester séparément zaap et téléportation admin. | Aucun morceau de carte précédente, acteur fantôme, texture absente ni déconnexion ; coordonnées/minicarte, PNJ, HUD et dragon cohérents. Noter le tarif du zaap avant/après. Ne pas remplacer les 20 passages par `.relative`. |
| JEU-05 | Deux clients de comptes distincts : même carte, cartes différentes, intérieurs propres aux comptes ; solliciter simultanément une banque/PNJ/ressource, faire des combats séparés, reconnecter un seul compte pendant que l’autre joue. | Chaque client voit les bons acteurs et données ; aucune confusion d’inventaire, récompenses ou droits de maison/havre-sac. Le second reste utilisable pendant la reconnexion du premier. Si aucun intérieur possédé n’est disponible, sous-cas non testé. |
| JEU-06 | Relever kamas, quantités, équipement et XP ; acheter puis revendre une partie d’un lot chez un PNJ, gagner un combat PvM avec butin/XP ; noter les nouveaux totaux. Quitter, arrêter proprement le serveur, relancer et comparer. | Débits/crédits et quantités exacts, aucune récompense doublée/perdue, état identique après reprise. Une vérification technique des UID/intégrité et de réouverture des bases sur copie isolée complète la preuve visuelle ; si elle n’est pas faite, laisser ce sous-cas ouvert. |

**DIAG-01 pendant ces essais :** à la première action bloquée, noter l’ID du test, l’heure précise et le personnage/carte, puis conserver capture et extrait des logs. Rechercher un `packet.rejected` correspondant dans `Serveur/logs/activity.jsonl` ; relever profil, alias, UID, requête et cause s’il existe. L’étiquette du scénario n’est pas ajoutée automatiquement parce que tu notes son ID : l’heure permet de faire la corrélation. Une action peut aussi échouer dans la logique métier sans rejet protocole ; relever alors l’erreur serveur/client et garder l’investigation ouverte.

**Pour terminer le point 1 :** les six lignes doivent être entièrement rejouées sur ce binaire, avec résultats et preuves. L’instrumentation DIAG-01 est validée automatiquement ; sa corrélation native a été observée le 20 décembre, avec des demandes sans handler qui restent à traiter. Toute panne rencontrée doit être reproduite, corrigée puis rejouée avant de fermer le cas concerné.

### Point 2 — campagne Bellaphone, du plus simple au plus exigeant

#### A. Sélection, apparence et sauvegarde des six lignées

**BELLA-JEU-01A validé le 20 décembre :** le joueur a terminé les six choix hors combat, cartes, équipement et reconnexion, avec rendu cohérent. Poursuivre les sous-cas placement/combat, monture/familier et progression ; ne pas refaire les six choix seuls pour fermer une autre mécanique.

1. Sur une Bellaphone déjà existante, **avant tout changement**, capturer la lignée suivie et l’XP/niveau affichés pour chacune des six lignées. Comparer à une preuve d’avant migration si disponible. En l’absence de preuve avant migration, on peut valider l’état actuel et sa persistance, mais pas affirmer qu’aucune ancienne XP n’a été perdue.
2. Choisir les six lignées une par une hors combat : vérifier nom/couleurs du dragon, panneau, passif et sort de lignée au niveau requis. Après chaque choix, changer de carte. Refaire avec équipement, familier et monture disponibles, puis reconnecter. Un objet indisponible reste un sous-cas non testé.
3. Entrer en combat, changer de lignée **pendant le placement** puis lancer le combat : vérifier la bonne aura dès le départ. Une fois le combat commencé, la modification doit être refusée sans changer les sorts, le dragon ni les bonus. Contrôler la sélection conservée après fin de combat et redémarrage.

Repères du catalogue installé, à confronter à l’interface française :

| Lignée (ID) | Sort actif déverrouillé au niveau 2 | ID du sort |
|---|---|---:|
| Aerafal (4) | Pic des Tempêtes | 33202 |
| Ignemikhal (5) | Creuset Écarlate | 33220 |
| Aguabrial (6) | Cité Engloutie | 33214 |
| Terrakurial (7, libellé du catalogue) | Piliers de la Terre | 33208 |
| Dardondakal (8) | Tour d’Ivoire | 33227 |
| Grugalorasalar (9, libellé du catalogue) | Royaume des Ombres | 33233 |

#### B. Bellaura, compteurs et nettoyage

**BELLA-EXT-01 et B-02A : rafraîchissement v3, durée d’Extension et retour normal validés sur le périmètre joué.** Les logs distinguent la fin naturelle d’Extension des retours manuels par Inspiration. Poursuivre les bornes, autres rangs/lignées et interactions à deux sources. Les sous-cas mort/reconnexion déjà joués sont détaillés sous B-06 ; ils ne ferment pas leurs variantes à deux sources.

**Avancée B-01/B-03 du 20 décembre :** le bonus allié de Bellaura Pourpre a été observé sur Karar (Puissance 80 dans la zone, 0 dehors, réapplication à la rentrée), ainsi que les variations serveur alliés/total 1 → 2 → 1. Poursuivre les autres lignées et les sous-cas ennemis, mort, durée et propriétaires. Rapport du deuxième personnage (preuve locale : `Rapports/Bellaura-Allie-20261220/LIRE-MOI.md`).

Faire d’abord une lignée, puis répéter les effets propres aux cinq autres. Prévoir un allié et un ennemi pouvant se déplacer pour tester les frontières ; deux Bellaphones sont nécessaires aux cas de propriétaire et de chevauchement. Un combat PvM ordinaire sert ensuite à confirmer les mécanismes hors défi.

| Essai | Manipulation | Vérification attendue |
|---|---|---|
| B-01 — aura initiale et mobilité | Au début, relever zone, buffs et caractéristiques ; déplacer la source puis un allié et un ennemi dedans/dehors, une case à la fois à la frontière. | Zone attachée à la bonne source ; application/retrait des effets conforme au descriptif, sans retard d’un tour ni effet fantôme. Une animation seule ne valide pas le bonus. |
| B-02 — Expiration / Inspiration | Noter le rang, les PA et le compteur de rayon ; lancer Expiration puis Inspiration dès que les contraintes du sort le permettent ; tester les bornes, la durée et le retour à l’état prévu. | Progression de base **2→3→2** lorsque les conditions correspondantes sont réunies ; coût PA et relance du rang exact. Compteur borné de 1 à 4 ; le palier 4 renvoie à la grande zone native `C63`, pas simplement à un cercle de rayon 4. Comparer rendu et cibles réellement affectées. |
| B-03 — compteurs de présence | Relever les compteurs alliés/ennemis/total à l’état initial, puis faire entrer/sortir une seule cible de chaque camp ; tester aussi une mort dans la zone. | Variation de +1/−1 au bon moment ; cohérence alliés + ennemis = total et prise en compte du lanceur selon le compteur/descriptif. Noter la base plutôt que supposer un total identique dans tous les combats. |
| B-04 — conditions dedans/dehors | Avec même équipement, cible et résistances, lancer le même sort au même rang sur une cible juste dedans puis juste dehors ; consigner critique éventuel et chaque ligne de dommages/soins. | Branche secondaire activée seulement dans la bonne condition ; PA, déplacement, soins/dommages et états conformes au descriptif. Les anciens nombres de dégâts du 18 ne sont pas des valeurs fixes à reproduire. |
| B-05 — propriétaire / chevauchement | Deux Bellaphones : agrandir l’aura de la première, contrôler celle de l’autre ; chevaucher deux auras identiques, puis deux différentes. | Modifier la bonne source uniquement ; absence de cumul indu pour un même bonus déclaré non cumulable. Des auras différentes peuvent apporter des effets différents : contrôler les règles de chaque effet. |
| B-06 — disparition / reprise | Tuer une source puis la dernière source de bonus ; déconnecter/reconnecter un client en combat ; finir le combat et en lancer un autre. | Retrait des effets de la source morte, conservation éventuelle par l’autre source valide, nettoyage après la dernière ; buffs/compteurs cohérents à la reconnexion, aucun doublon ni tour bloqué ; nouveau combat propre. |

**B-06 : sous-cas A à D validés sur leurs périmètres respectifs.** Mort d’une source unique (A), reconnexion ValidationBella/Karar à une source (B), quatre PvM enchaînés (C), puis mort successive de deux sources Pourpre sur la Release `37c48401` (D) : Karar conserve 80 après la première mort, puis revient à 0 après la dernière. Restent notamment la reconnexion en combat à deux sources et les variantes des autres lignées. Enchaînement (preuve locale : `Rapports/Bellaura-Enchainement-20261220/LIRE-MOI.md`) ; deux morts (preuve locale : `Rapports/Bellaura-Mort-Deux-Sources-20261220/LIRE-MOI.md`).

**B-02A validé sur le périmètre joué.** Expiration/Inspiration donnent plusieurs retours `C3 → C2` ; la fin naturelle d’Extension est également tracée dans la session à 17:56:37, à distinguer de ces changements manuels. Les limites de cette validation figurent dans le rapport des durées (preuve locale : `Rapports/Bellaura-Durees-20261220/LIRE-MOI.md`).

**B-05 : sous-cas A à E validés sur leurs périmètres respectifs.** Le PvM 1020 réunit **ValidationBella / Ignemikhal** et **Brogorsa-noldan / Aerafal** : changements de taille séparés, coexistence des halos et bonus Pourpre sur Brogorsa-noldan. Le PvM 1021 est joué avec les deux mêmes personnages en **Ignemikhal** : une seule application propre de Pourpre à chacun, sans application croisée, et Extension avec retour normal sur sa seule source. Le PvM 1022 ajoute **Karar**, qui reçoit bien **80 + 80 = 160**, puis revient à **80** et **0** lors du retrait des buffs des sources respectives. Les morts successives sont désormais corroborées séparément dans B-06D (PvM 1004). Restent notamment la reconnexion à deux sources et les bonus de deux lignées différentes sur un tiers. Deux lignées (preuve locale : `Rapports/Bellaura-Deux-Sources-20261220/LIRE-MOI.md`) ; même lignée et Extension (preuve locale : `Rapports/Bellaura-Meme-Lignee-20261220/LIRE-MOI.md`) ; Karar et cumul (preuve locale : `Rapports/Bellaura-Karar-Cumul-XP-Heroes-20261220/LIRE-MOI.md`).

##### Deux Bellaphones — protocole et résultats partiels (B-05 et complément B-06)

Utiliser **A = ValidationBella** sur `jondoplay`, **B = Validation-Azur** sur `jondoplay01`, et **Karar comme troisième allié témoin** via Heroes. Si un autre personnage est utilisé, noter son nom. Mettre les deux comptes dans le même groupe et le même camp d’un PvM facile ; passer les tours dès les observations faites. Une Bellaphone seule face à une autre en défi ne teste pas le chevauchement des bonus alliés.

1. **Même lignée :** choisir Ignemikhal sur A et B avant le combat. Garder l’équipement de Karar fixe. Relever sa Puissance hors des deux auras, dans A seule, dans B seule, puis dans les deux. Comparer les variations à sa valeur hors zone, pas forcément à zéro. **Sous-cas joué au PvM 1022 :** deux bonus de 80 se cumulent à 160 sur Karar, puis retrait séparé à 80 et 0. Le `MaxStack=1` de 33272 est appliqué par lanceur dans le moteur installé, pas comme plafond unique entre sources. Pour d’autres rangs/bonus, relever les valeurs propres à chaque source. Le masque allié exclut l’état Pourpre 7285 : les deux Bellaphones de cette lignée ne sont donc pas de bons témoins pour mesurer le bonus reçu par un allié ordinaire.
2. **Propriétaires distincts :** séparer suffisamment A et B, agrandir seulement A par Expiration puis Extension si disponible. Vérifier que la taille de B ne change pas. Attendre la fin d’Extension sans autre changement de taille : seule A doit retrouver sa taille prévue. Déplacer ensuite B et vérifier que chaque halo suit sa propre source.
3. **Retrait d’une source :** remettre Karar dans le chevauchement, puis faire mourir A en laissant B vivante et Karar dans sa zone. Karar doit conserver le bonus légitime de B. Faire mourir B ensuite : retour à la Puissance de référence hors aura. Noter séparément les valeurs et l’heure de chaque mort ; un effet encore appliqué par B n’est pas un résidu de A.
4. **Lignées différentes :** recommencer un combat avec A en Ignemikhal et B dans une autre lignée. Comparer hors zone/A seule/B seule/chevauchement, avec les effets décrits dans leurs passifs. Sortir d’une seule zone puis tuer une source : seuls ses effets doivent disparaître, ceux de l’autre source encore valide doivent rester. Ne pas utiliser la seule Puissance pour mesurer un bonus d’une autre nature.

Pour chaque étape, relever heure, lignées/rangs, positions, bonus avant/après et personnage déplacé ou mort. Une capture des effets de Karar aide à corréler les deux sources. **État après les PvM 1020 à 1022 :** changements de taille séparés, coexistence de deux lignées, absence de bonus croisé entre deux Pourpre, Extension et son échéance, puis cumul sur Karar et retrait séparé couverts sur le périmètre B-05A à E. L’étape 3 est désormais validée pour les deux sources Pourpre par B-06D au PvM 1004. Restent les mesures sur un troisième allié avec deux lignées différentes, les retraits sélectifs de l’étape 4 et la reconnexion en combat à deux sources.

**Extension indisponible sur l’autre Bellaphone :** dans les données installées, 33237 a une relance initiale de **1 tour**, une relance commune de **2 tours**, et une relance individuelle de **5 tours au rang 2** (7 au rang 1), pour 3 PA, portée 0 sur soi. Dans le PvM 1021, Brogorsa-noldan le lance réellement à **18:33:19** ; le serveur envoie alors à ValidationBella un cooldown de **2**, puis **1** en fin de son tour à 18:34:53. On ne peut donc pas enchaîner immédiatement Extension avec les deux Bellaphones. Ce mécanisme explique l’indisponibilité attendue au début ou pendant la relance commune ; aucun rejet supplémentaire précis n’est établi pour la tentative évoquée par le joueur. Ne pas supprimer la relance commune comme s’il s’agissait d’un défaut de mapping.

Les compteurs internes ne sont pas nécessairement tous lisibles dans l’interface. Capturer alors effets, caractéristiques et heure ; la lecture des traces complète le contrôle. Sans preuve du compteur lui-même, consigner « effet observé, compteur à confirmer », pas une validation complète de BELLA-02.

#### C. XP, migration réelle et seuils

**BELLA-XP-HEROES-01 validé sur le périmètre joué :** les deux meneurs ont été testés sur la Release `37c48401`. Après les PvM 1001/1002 avec ValidationBella meneur, le PvM 1003 de 20:46:04 confirme Brogorsa-noldan meneur et le gain de lignée de ValidationBella héros. Les sélections de retour et la lecture SQLite corroborent les valeurs conservées ; les autres lignées restent inchangées hors de leurs propres combats. La correction dispose aussi de 8 tests ciblés et de 413 tests de publication réussis. **BELLA-03 reste ouvert** pour le redémarrage serveur après gain, la migration réelle, les six lignées et tous les seuils/rangs. Aucun rattrapage rétroactif des combats antérieurs au correctif. [Rapport](docs/3.8.2.5-heroes-lineage-xp.md).

1. Noter l’XP des six lignées. Choisir une lignée, gagner un **PvM donnant réellement de l’XP**, puis comparer : gain sur la seule lignée suivie, cohérent avec l’XP de victoire transmise par le serveur et son plafond ; aucune deuxième attribution en rouvrant le résultat ou en reconnectant. Un défi/PvP à zéro XP ne permet pas de prouver un gain de lignée.
2. Changer de lignée, refaire le contrôle et vérifier que l’XP précédente reste intacte. Tester défaite et résultat à zéro XP : pas de gain de victoire indu. Reconnecter puis arrêter/redémarrer proprement et contrôler sélection, XP, niveaux, livre et barre de sorts.
3. Pour chaque seuil, contrôler l’XP juste avant/après, le niveau affiché, le sort débloqué/son rang, le passif conservé, les coûts PA/relances et la persistance. Le catalogue donne les **seuils d’XP totale** ci-dessous, identiques pour les six lignées :

| Niveau de lignée | XP totale requise | Attendu dans le livre |
|---|---:|---|
| 1 | 0 | Passif/aura de la lignée |
| 2 | 253 073 | Sort actif de lignée rang 1 |
| 3 | 4 049 173 | Sort actif rang 2 |
| 4 | 20 498 937 | Sort actif rang 3 |
| 5 | 64 786 764 | Sort actif rang 4 |
| 6 | 158 170 810 | Sort actif rang 5 et plafond de progression |

Ces chiffres sont les seuils totaux du fichier `Serveur/datos/breed_lineages.json`, pas l’XP à gagner entre deux niveaux. Le niveau 200 du personnage ne remplace pas ces seuils. **Ne pas passer des heures à farmer pour ce contrôle :** les passages 2 à 6 demandent un personnage temporaire préparé près des seuils, dans une copie de test. Leur préparation et leur vérification technique restent à faire ; ne pas modifier la base utilisée par un serveur en marche. Les tests automatisés actuels ne ferment pas leur validation native.

#### D. Terminer la matrice des sorts

**Poing du Dragon sous Extension : comportement confirmé et expliqué par les données installées.** À 17:54:35, 4 PA et téléportation sont appliqués sans dégâts. Les trois branches de dommages de 33219 exigent un compteur de taille 33276 égal à 1, 2 ou 3 ; Extension l’envoie à 4. Cette absence de dégâts suit donc les conditions importées, y compris en critique ; aucune branche taille 4 ne doit être ajoutée sans preuve différente du jeu officiel. Ce constat ne ferme pas tous les rangs/effets de la matrice. Analyse (preuve locale : `Rapports/Bellaura-Reconnexion-Poing-20261220/LIRE-MOI.md`).

Repartir de la [matrice Bellaphone](docs/bellaphone-matrix-3.8.2.5.md), dont les preuves du 18 sont historiques. Commencer par Réminiscence, Zéphyr, Sirocco, Djebel, Feu Sacré et Lance Azur, puis Expiration/Inspiration et les six sorts actifs de lignée. Ensuite traiter les variantes, invocations et interactions complexes restantes.

Pour **chaque sort/rang accessible**, consigner coût PA/relance, portée/ligne de vue, cible autorisée et refusée, dedans/dehors aura, effet principal et secondaire, durée, mort/fin de combat. Comparer les dommages/soins à la fiche du rang et aux stats/résistances ; ne pas utiliser une ancienne valeur isolée comme référence universelle. Si un effet dépend d’un compteur ou d’un autre sort, provoquer explicitement sa condition et relever le résultat.

Les **217 rangs incluent des passifs et sorts enfants non lançables directement** : les déclencher par leur parent ou la situation prévue, puis noter quelle ligne est couverte. Ne pas cocher toute une famille après un seul lancer. Un rang inaccessible faute de préparation reste « à préparer », une branche non déclenchée reste « non testée ».

**Pour terminer le point 2 :** six lignées et apparences, B-01 à B-06, migration/progression/persistance et seuils contrôlés, puis couverture explicite des lignes utiles de la matrice, avec correction et rejeu des défauts trouvés. Une sélection de sorts réussie permet seulement de déclarer ce périmètre jouable ; elle ne ferme pas la matrice entière.

Une version jouable peut être validée sur un périmètre explicite avec les options non qualifiées désactivées. Pour annoncer toutes les fonctions Jondo compatibles, il faudra fermer aussi les autres lignes retenues.

## 6. Comment fermer une ligne de cette liste

Pour chaque cas, consigner : **ID, date, commit/build, classe/lignée, carte/activité, étapes, résultat attendu, résultat obtenu et preuve**. Ajouter un cas de refus et un contrôle après reconnexion/redémarrage lorsqu’il y a une sauvegarde ou une transaction.

Journaux utiles :

- `Serveur/logs/activity.jsonl` : événements structurés, notamment `packet.rejected` et, lorsqu’il est renseigné, le scénario ;
- `Serveur/logs/emulator_console.log` et `Serveur/logs/emulator_debug.log` ;
- `Serveur/logs/gameserver_traffic.log` lorsque la trace trafic est active ;
- `D:/Dragonlord/Jeux/dofus-Client-3.8.2.5/MelonLoader/Latest.log` ;
- `Rapports/client-unity.log` ;
- traces réseau et requêtes/réponses décodées avec le bon profil dans Studio.

Rechercher notamment `packet.rejected`, `Unhandled typed request`, `Typed request decode unavailable` et les effets annoncés comme non appliqués. Pour une action sans réponse, noter heure, personnage, carte et scénario, puis l’alias réel s’il apparaît dans les traces ; le silence du journal n’est pas une preuve de réussite.

| ID | Date / build | Scénario | Attendu | Obtenu | Preuve | Statut |
|---|---|---|---|---|---|---|
| Exemple : DONJON-01 | À remplir | Clé → salles → boss → sortie | Accès, progression et récompenses corrects | À remplir | Journal/capture/test | À valider |

Pour me transmettre un résultat : `ID | heure | personnage/lignée/rang | carte | avant → action → après | OK / KO / non testé | capture ou extrait pertinent`. Pour un KO, préciser si l’action est reproductible et si la reconnexion change le résultat. Des extraits ciblés suffisent : inutile d’envoyer les bases ou fichiers de session.

Une correction de protocole doit ensuite avoir un test de décodage/encodage indépendant et un test de dispatch ; une mécanique doit vérifier ses effets réels ; une transaction doit vérifier les données persistées. Rejouer le parcours natif pour la validation finale de l’interface.

## 7. Sources locales de cet état des lieux

- Publication actuelle du 19 décembre, résultats et limites (preuve locale : `../Archives-nettoyage-20261220/Releases/2026-12-18-actualisation/LIRE-MOI.md`) et empreintes/résultats (preuve locale : `../Archives-nettoyage-20261220/Releases/2026-12-18-actualisation/resultat-publication.json`).
- Campagne native historique du 18 décembre (preuve locale : `Rapports/Jeu-Release-20261218/LIRE-MOI.md`).
- Publication historique du 15 décembre (preuve locale : `Rapports/Refresh-main-20261215/LIRE-MOI.txt`) et ses résultats (preuve locale : `Rapports/Refresh-main-20261215/resultat-publication.json`).
- Observations en jeu du 12 décembre (preuve locale : `Rapports/Tests-Jeu-20261212/LIRE-MOI.txt`).
- Reprise des bases, admin et premier correctif Bellaphone (preuve locale : `Rapports/Bellaphone-20261212/LIRE-MOI.txt`). Les mentions anciennes « changement de lignée à porter » sont dépassées par le rapport suivant.
- [Combats Bellaphone, lignées et limites restantes](docs/3.8.2.5-playtest.md).
- [Profils et règles de portage](docs/protocol-targets.md). Certains chiffres historiques de ce document précèdent les intégrations récentes ; les comptages de la section 3 restent ceux du 15 décembre et doivent être actualisés.
- Revue historique des candidats (preuve locale : `Rapports/Revue-97-candidats/LIRE-MOI.txt`) et `Source/Jondo.Unity.Protocol.Game.Wire/Import/reviewed-candidate-bindings.json`.
- Routage : `Source/Jondo.Unity.Server/Network/GameNodeProxy.cs` ; progression : `Source/Jondo.Unity.Server/Managers/Lineages.cs` et `Source/Jondo.Unity.Server/Handlers/LineageHandler.cs` ; halos : `Source/Jondo.Unity.Server/Managers/SpellHalos.cs` et `Source/Jondo.Unity.Server/Handlers/FightHalos.cs` ; exclusions des hooks natifs : `Source/JondoFix/JondoFix.csproj`.

Les chiffres de mappings de la section 3 proviennent de l’audit du 15 décembre. Depuis, les campagnes et intégrations ont modifié le code, importé les données Bellaphone et publié un nouveau moteur. Seules les preuves rattachées explicitement à la Release actuelle ferment ses validations ; les sauvegardes et limites historiques restent dans les rapports datés.
