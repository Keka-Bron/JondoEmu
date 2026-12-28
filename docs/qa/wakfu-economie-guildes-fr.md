# Wakfu 1.94.3 • Économie, guildes, compagnons et ateliers

Ce lot modifie des systèmes existants de Jondo. Les 25 entrées décrivent les changements vérifiables. Les règles de reprise après incident relèvent du serveur. Elles ne constituent pas une observation du serveur officiel.

## Marché et échanges

1. **Mise en vente.** Enregistrer ensemble le lot, les frais et le retrait des objets. Une pile modifiée entre lecture et validation annule la mise en vente.
2. **Achat partiel.** Débiter la bourse, livrer les objets, réduire le stock et inscrire la vente à récupérer dans la même transaction.
3. **Retraits et expirations.** Vérifier que le lot existe encore avant restitution. Conserver les objets si la restitution échoue.
4. **Encaissement.** Deux demandes concurrentes ne peuvent pas encaisser la même vente. Une bourse pleine conserve la créance.
5. **Commandes d’achat.** Réserver les fonds à la création et rembourser le solde de la quantité non servie lors du retrait.
6. **Exécution des commandes.** Vérifier les piles livrées et la quantité restante avant de payer le vendeur et de réserver les objets à l’acheteur.
7. **Livraison différée.** Rattacher la récupération des achats à leur propriétaire et empêcher le rejeu d’une ancienne demande.
8. **Recherche d’équipement.** Distinguer sublimations ordinaires et spéciales lors de la recherche et de la livraison d’une commande.
9. **Cotation et historique.** Pondérer les prix par volume, écarter les annonces expirées du calcul de secours et sélectionner les 1 000 ventes les plus récentes sur la période demandée.
10. **Échanges directs.** Recontrôler verrouillage, métadonnées des piles et capacité des bourses des deux joueurs au moment de conclure.

Tests principaux dans `MarketSettlementTests` et `MarketTests`. Le versement fiscal au trésor intervient après la transaction du marché. Les commandes déjà présentes dans Jondo sont conservées. Les guides divergent sur leur disponibilité en jeu. Voir [MethodWakfu](https://methodwakfu.com/bien-debuter/systeme-economique/), [le wiki du marché](https://wakfu.wiki.gg/wiki/Marketplace) et [Manie II sur Wakfuli](https://wakfuli.com/encyclopedia/items/28815).

## Guildes

11. **Victoires en groupe.** Compter deux points par membre éligible à partir de deux membres distincts présents, en excluant les joueurs simulés.
12. **Boss.** Appliquer 16 points à la place des deux points ordinaires si l’écart de niveau est au plus de 50. Au-delà, conserver le gain ordinaire.
13. **Semaine de guilde.** Réinitialiser le lundi à Paris, gérer le bonus de 10 % et le plafond de 7 500 ou 9 000. Dépenser des points ne libère aucune place dans le quota.
14. **Contributions individuelles.** Répartir le reliquat du plafond entre participants et conserver les contributions déjà acquises. Départager par identifiant pour obtenir une attribution reproductible.
15. **Contrats quotidiens.** Lier la quête à la guilde d’acceptation. Contrôler dix monstres ou dix fabrications dans un écart de 35 niveaux, ou un boss dans un écart de 50. Les gains sont de 15, 15 et 20 points respectivement. Vérifier le niveau avant le gain d’expérience du métier.
16. **Coffre.** Vérifier les droits et enregistrer ensemble la bourse personnelle, les kamas du coffre et le journal des mouvements.

Tests dans `GuildEconomyTests` et `GuildTests`. [MethodWakfu](https://methodwakfu.com/bien-debuter/les-guildes/) décrit les gains et plafonds. [Le wiki](https://wakfu.wiki.gg/wiki/Guild) documente les écarts des quêtes. L’application du seuil de 50 au bonus de victoire du point 12 reste une hypothèse. Le partage du reliquat est un choix de Jondo dans ce lot.

## Familiers et montures

17. **Repas.** Changer de journée à minuit à Paris, y compris en heure d’été. Actualiser la faim et le réveil avant les soins ou la monte.
18. **Soins.** Préserver la date du repas lors d’un soin. Annuler le changement du compagnon si la nourriture n’est plus disponible à la validation.
19. **Apparence.** Enregistrer la consommation de teinture et la couleur ensemble, permettre le retour à la couleur initiale et initialiser les anciens compagnons sans état sauvegardé.

`PetCareTests` couvre les changements de date et les paquets de nourriture et de teinture. Voir [les familiers](https://methodwakfu.com/bien-debuter/les-familiers/), [les montures](https://methodwakfu.com/bien-debuter/les-montures/) et [les soins](https://wakfu.wiki.gg/wiki/Pet).

## Ateliers et inventaire

20. **Fabrication.** Regrouper les besoins par ingrédient, vérifier toutes les piles avant prélèvement, objets verrouillés compris (le client l’annonce), et distinguer un jet raté d’une transaction invalide.
21. **Recettes de quête.** Traiter ingrédients et résultats personnels, partagés et ordinaires ensemble. Réutiliser la place libérée ou mettre le surplus en attente.
22. **Croupiers.** Vérifier machine, personnage, quantités, jetons et kamas avant de créditer le produit. Le produit reçu ne peut pas financer son propre achat.
23. **Recyclage.** Contrôler le lot avant destruction, protéger les objets exclus et réserver les 20 % d’éclats supplémentaires aux équipements à châsses non révélées.
24. **Objets en attente.** Sauvegarder les récompenses hors du sac ordinaire et les retrouver après une reconnexion. La fermeture explicite par `WaitingCloseRequest` abandonne le reliquat.
25. **Récupération partielle.** Mettre à jour ensemble la pile restante et le sac. Refuser les anciennes demandes et les demandes d’un autre personnage.

Tests dans `WorkshopTests`, `MachineTests` et `WaitingItemsTests`. Les effets sur l’expérience et les quêtes sont distincts de la transaction d’inventaire. La persistance des objets après une coupure est un choix de reprise. Voir [les métiers](https://methodwakfu.com/artisanat/les-metiers/), [les professions](https://wakfu.wiki.gg/wiki/Professions), [la Farine Grossière](https://wakfuli.com/encyclopedia/items/2279), [les jetons](https://methodwakfu.com/divers/les-jetons/) et [le recyclage](https://methodwakfu.com/optimisation/enchantement/).

## Niveau de preuve

Les tests de protocole passent par une instance locale. Pour la recette 2050, vérifier le retrait de cinq unités de chaque ingrédient 4278 et 1889 et la création du produit 2279, avec et sans place disponible. Le contrôle complémentaire de 5 481 recettes impose un résultat réussi et relit le stockage. Il ne valide ni les prérequis, ni les taux de réussite, ni le rendu du client. Le client Java silencieux a atteint la liste des mondes. La validation visuelle en jeu reste à faire.
