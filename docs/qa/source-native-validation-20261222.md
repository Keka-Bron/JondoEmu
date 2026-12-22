# La Source 3.8.2.5 — validation des 21 et 22 décembre 2026

Ce bilan accompagne les correctifs de fresques, scènes du temple et souvenirs de Tiama. Les observations natives concernent le personnage de test ValidationBella, sur une installation 3.8.2.5 et les publications locales `92434cce.source-visuels`, `source-scenes`, puis `source-sisters`. Les journaux détaillés, bases et profils restent locaux ; seuls les résultats et leurs limites sont versionnés.

## Correctifs et contrôles techniques

- Les six fresques utilisent les documents natifs 759–764. Les deux marqueurs restent conditionnels et non duplicables ; les quatre autres lectures conservent leurs prérequis. Le portail utilise la séquence 107 à l'acceptation et à l'arrivée.
- Les trois offrandes du temple jouent leurs séquences 305/303/301, puis ouvrent la porte avec 1. Les inspections acceptées restaurent leurs états depuis le journal, sans nouvelle consommation.
- Les cinq souvenirs déclenchent leurs scènes de carte : flammes de Guira, objets et chaînes d'Elil, cascade de Ninma, pilier d'Eresh, coussin/tiroir/escalier d'Utu. Les marques personnelles des dialogues conditionnent la disparition des PNJ. Les sorties restent liées à la progression ; une visite déjà accomplie reste accessible.
- Chez Guira, les cases de feu sont dérivées des cibles des effets natifs ; un trajet qui les traverse renvoie au départ, même si sa destination est sûre ou s'il est interrompu. La correspondance avec toutes les flammes affichées reste à rejouer dans le client.
- Dans le combat des sœurs, le seuil infini 33143 d'Utu est conservé après chaque franchissement ; `TR33143` soigne les sœurs vivantes. Utu seule lance 33142 grade 5, qui élimine Tiama. La fin attend l'acquittement de cette nouvelle séquence complète. La défaite est sans pénalité et retourne au temple ; 19661 accepte cette issue via `orDefeat`.

**Publication `source-sisters` : 536 tests distincts réussis, aucun échec ni test ignoré.** 68 ciblés/régressions (dont six nouveaux tests du combat), 236 contrôles généraux, 25 connexion, 48 protocole Game et 159 serveur. Le code publié conserve les correctifs des deux publications précédentes ; leurs campagnes recouvrantes ne s'ajoutent pas à ce total. Les contrôles obligatoires du projet ont été exécutés explicitement en Release avec les filtres 3.8 ; le publish final évite de les répéter en Debug.

## Parcours natif corroboré

| Périmètre | Résultat et preuve datée | Limites |
|---|---|---|
| Fresques et Joris | Documents 761/763/762/764 ouverts le 21 ; 19563 à 20:43:11, 19564 à 20:43:55, 19565 à 20:48:18. | Les six rendus/fermetures et le portail ne sont pas globalement qualifiés. |
| Objets et temple | Cinq objets remis ; trois offrandes consommées 1→0, 19566 à 21:15:35, passage au temple puis 19567 à 21:15:39. | Animation du dépôt signalée absente sur l'ancienne publication ; nouveau rendu à rejouer. |
| Fin d'Open Source | 2551 terminée le 21 à 21:19:10 ; 2552 commencée à 21:19:23. | Ni toutes les cinématiques ni toutes les reprises ne sont validées. |
| Chambre d'Utu | Le 22 à 19:44:35 : dernier objet 542783, texte 1784 et séquence d'escalier 101 ; 19659 acquis. Descente puis 19660 à 19:44:47. | Rendu détaillé du coussin/tiroir et reprise après complétion encore partiels. |
| Ancien combat | À 20:39, cinq ennemies tuées et victoire ; 19661/19662 avançaient. | Ce résultat a révélé le défaut du seuil d'Utu et ne qualifie pas la fin spéciale. |
| Combat corrigé | À 22:01:42 et 22:02:49, Utu survit au seuil de 1 PV et soigne les sœurs vivantes. Quatre autres morts ; fin native unique à 22:03:32, mort de Tiama par Utu, 19661 à 22:03:34. Défaite attendue, 0 XP/kama/objet de combat, retour au temple case 450 à 22:03:37. Le joueur confirme la fin visible et Utu vivante. | Maintien durable à 1 PV sous Insoignable, reprise pendant la fin, mesures d'énergie/PV et restitution visuelle complète restent ouverts. |

Avant le nouveau combat, le joueur a autorisé une remise du seul journal 2552 à 19661. Les objectifs précédents sont conservés ; 49 autres entrées de quête ont été vérifiées identiques. Cette préparation est distincte du résultat du combat et de la publication ; elle ne constitue pas un achèvement automatique.

## Fin de 2552 et récompenses

Le 22, Tiama valide 19662 à **22:08:02** ; Joris clôture 2552 à **22:08:16**, avec la réponse finale 94444 et la ligne 71493. La base conserve `Completed=1`, `StepId=0` et la date de fin. Aucun événement individuel 19663 n'est émis à cette clôture ; c'est l'achèvement de la quête qui établit le dernier objectif.

| Valeur | Avant | Après, retrouvé en base | Gain |
|---|---:|---:|---:|
| XP | 5 669 729 291 | 5 674 454 289 | **4 724 998** |
| Kamas | 1 502 202 | 1 554 978 | **52 776** |

Le journal d'étape annonce 3 149 999 XP avant le bonus serveur configuré de +50 % : `3 149 999 + floor(3 149 999 × 50 / 100) = 4 724 998`. Les paquets de gain et les valeurs persistées correspondent. La récompense 7094 ne prévoit pas d'objet. Un seul paiement 3235 et une seule clôture 2552 sont observés dans la session.

Le succès 8937 est réclamé séparément à **22:14:42** : résultat réussi, `Claimed=1`, objets **32501 ×3** et **32520 ×10** retrouvés en base, sans XP/kamas. Il ne s'agit pas d'un deuxième paiement de la quête. Sa conformité complète et la répétition de réclamation restent à qualifier.

## Reconnexion et contrôles restants

Après la fin, Joris est consulté à **22:19:38**, puis Tiama à **22:20:14**. Déconnexion à **22:20:22** ; reconnexion et arrivée au temple à **22:22:11–16**, nouveau dialogue Tiama à **22:22:19**. Quête terminée et totaux XP/kamas sont inchangés ; aucune nouvelle clôture ni nouveau paiement de quête. Le dialogue Joris après cette reconnexion est rapporté par le joueur mais pas corroboré par la fenêtre de traces : le seul échange enregistré est celui de 22:19, avant la reconnexion.

Restent notamment le contrôle après redémarrage du serveur, Joris après reconnexion, les interruptions pendant le crédit, les cinématiques vidéo et les variantes du combat. Les champs `Alive` du résultat restent incohérents pour Tiama et les sœurs mortes, malgré les événements de mort corrects. Les autres quêtes et secteurs de la Source restent ouverts dans [le suivi](../../a_valider.md). La fin de 2552 et le combat corrigé sont validés sur leurs seuls périmètres observés.
