# Main et publications du 21 décembre au soir

Le moteur **a7f9e66a** fusionne `upstream/main` **d62a623e** dans main. Joris et les correctifs 3.8 locaux sont conservés avec les ajouts upstream, dont les alignements Bonta/Brâkmar et le frontend 2.07.

Serveur, launcher, Studio et modules installés sont reconstruits en Release : protocole stable 3.6.10.10 (client 3.6.10.11), et protocole 3.8.2.5. Les contrôles sont exécutés en Release avant publication ; la cible serveur n’est pas relancée ensuite en Debug, conformément à la procédure CI qui publie après ses tests.

La suite générale stable exécute 9 603 cas. Une ancienne assertion plaçait le combat de Qu’Tan sur l’autel : les objectifs client 10839/10849 désignent la troisième salle 182455296 pour le combat, et 10840/10850 désignent le PNJ 3225 sur l’autel 182456320. L’assertion est corrigée et la pièce post-combat vérifiée ; les contrôles Kardorim et autres boss restent présents. Les 20 tests d’ordre des salles passent. [Guide de la quête](https://www.dofuspourlesnoobs.com/l-ascension-de-qu-tan.html).

En 3.8, un des 236 cas généraux (sélection d’un archimonstre) échoue avec l’état laissé par la campagne, puis ses trois variantes passent isolément sans changement de code. Les preuves conservent cet échec initial et le rejeu, suivant la règle CI de répétition isolée. Les 25 contrôles de connexion, 48 de jeu, 159 serveur, 65 Source/profil et 8 Heroes réussissent également.

Les catalogues complets 3.8 sont conservés. Seules les six suppressions upstream de placements PNJ dérivés sont appliquées à son fichier existant, en préservant les entrées propres au client. Les modifications de contenu rédigé sont installées ; les bases de joueurs et profils ne sont pas remplacés.

Les builds, caches, captures, exports, symboles et copies de travail sont retirés après publication. Le dépôt Git et le travail local sont conservés ; l’installation de test garde Serveur, Profil, ses instructions et [a_valider.md](../a_valider.md). Les preuves et sauvegardes utiles sont archivées hors des dossiers serveur. Aucun nouveau parcours natif n’est déclaré validé par ces contrôles techniques.
