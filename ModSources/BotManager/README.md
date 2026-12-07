# BotManager v0.1.1

BotManager pilote la population autonome de JondoEmu depuis une fenêtre Unity réservée aux administrateurs. Elle indique les humains en jeu, les bots de la population autonome, leur carte, leur cellule et leur état. L’administrateur peut modifier la cible à chaud, suspendre et reprendre un bot, arrêter la population autonome et la relancer. L’arrêt global laisse les combats engagés se terminer. Les bots appelés à un poste par les commandes natives gardent leur cycle de vie propre.

## Installation de test

1. Compiler le serveur JondoEmu à partir du checkout contenant le service `IBotPopulation`.
2. Avec le SDK .NET 10 et un client Dofus préparé avec MelonLoader et ses DLL d’interop, produire le package depuis la racine du dépôt.

   ```sh
   python3 .github/scripts/pack-bot-manager.py --client /chemin/du/client --output artifacts/JondoBotManager.zip
   ```

3. Décompresser `mods/bot-manager` dans la racine de l’émulateur. Avec un lanceur distant, copier également ce dossier dans la racine de son installation Jondo pour que sa DLL client corresponde au manifeste du serveur.
4. Activer `bot-manager` dans l’onglet Mods du serveur ou l’ajouter au tableau `ServerMods`, puis redémarrer le serveur de test. Ouvrir le jeu depuis le lanceur avec un compte administrateur et appuyer sur **F9** en jeu. Si QuestHelper est configuré sur F9, rétablir son raccourci par défaut F8.

Le premier démarrage reprend le plafond natif comme cible fixe si la population native est activée, ou démarre à zéro. Les consignes suivantes sont enregistrées dans `mods/data/bot-manager/population-v1.json`. Un bot déjà en jeu peut rester suspendu sur sa carte. Si sa session se ferme, la population ne reconnecte pas ce bot tant que sa suspension est active. L’ajustement de la population s’effectue au prochain passage du moteur natif, progressivement.

Les autres mods annoncés doivent eux aussi correspondre aux DLL du lanceur pour que celui-ci transmette le jeton de session à la fenêtre. Les commandes autorisées sont inscrites dans le journal d’activité du serveur.
