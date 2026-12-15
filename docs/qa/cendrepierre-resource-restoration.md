# Restauration des gisements de Cendrepierre de Valonia

Le catalogue natif définit la Cendrepierre comme l’objet 27621, minerai de niveau 180. L’interactif 400 porte le nom Cendrepierre ; la compétence 410 collecte cet objet avec le métier Mineur 24 et demande le niveau 180. Le type 401 correspond au Pin.

Les 20 gisements publics de la sous-zone 1027 existent déjà dans les cartes du client. Ils n’étaient déclarés ni par le catalogue de récolte capturé ni par la couche gatherables. Ce correctif ajoute leurs seuls couples carte/élément à `content/interactives/gatherables.json`, avec type 400 et compétence 410. Le 21e prop portant ces graphismes, dans la zone GM 1021, reste exclu.

La relation graphismes 7249/7250 vers Cendrepierre repose sur la concordance des placements avec les quantités natives resourcesBySubarea (20 en 1027, 1 en 1021), les deux atlas de minerai et leur animation, ainsi que les catalogues natifs d’objet, de compétence et de type. Elle ne constitue pas une capture de déclaration du serveur officiel.

| Carte | Éléments ajoutés |
|---:|---|
| 223085059 | 529453 |
| 223085064 | 529466, 529467 |
| 223085313 | 529459, 529460 |
| 223086086 | 529462 |
| 223086090 | 529471, 529472 |
| 223086337 | 529461, 529515 |
| 223087112 | 529468, 529469 |
| 223087114 | 529470 |
| 223216129 | 529456, 529457 |
| 223216131 | 529454, 529455 |
| 223216134 | 529463 |
| 223216136 | 529464, 529465 |

Les déclarations explicites ont priorité pour ces éléments sans enseigner une classification globale aux graphismes. Aucun placement, cellule, métier, niveau requis, rendement ou mécanisme de quête n’est changé.

## Vérification ciblée

Les bundles installés ont été réextraits indépendamment pour confirmer le type 400, la compétence 410 et les 21 placements. La comparaison des préimages et des candidats confirme la conservation des lignes existantes et l’ajout de vingt lignes. Aucun élément ajouté ne correspond à un passage actif connu ni à un atelier déclaré.

Un processus QA isolé a chargé les véritables DLL du runtime V11 et exécuté l’initialisation des ressources avec les données avant et après correction. Le résultat passe de 27 352 à 27 372 ressources ; les 27 352 classifications antérieures restent identiques. Le gisement GM n’apparaît pas. Quatre profils synthétiques, sans socket, ont exercé le vrai contrôle WithinReach sur les vingt éléments : niveaux 40 et 179 refusés, 180 et 200 admis. Le personnage connecté n’a pas changé de profession.

Le rechargement du dictionnaire isolé conserve les classifications sans doublon et une ancienne réservation ne peut pas libérer le nouveau propriétaire d’un gisement. L’inspection IL du runtime V11 confirme que ContentReload réinitialise Resources avant InteractiveRegistry. Aucun rechargement du service partagé n’a été exécuté par cette vérification.

Ces contrôles valident le chargement du contenu et ses conditions d’accès. Ils ne revendiquent ni récolte native de Cendrepierre, ni gain d’objet ou d’expérience métier, ni progression supplémentaire du compteur de quêtes.

## Rechargement observé

Le même runtime V11 a relu ce contenu après application des vingt gisements, pendant la transition vers la quête 2477. La requête native et son acquittement sont conservés avec les deux reçus d’application ; les objets, métiers et quêtes n’ont pas changé pendant le rechargement. Ce contrôle ne constitue pas une récolte au niveau 180.

Référence de preuve de cochargement SHA256 : d94ce9e4a1124d836b8debfec86d7231c76cc4cf71290715dbe8b4cfb7493737. Aucun compteur de quête n’est modifié par ce correctif.
