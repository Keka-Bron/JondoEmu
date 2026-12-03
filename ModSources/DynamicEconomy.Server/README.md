# DynamicEconomy

Activez **Économie dynamique** dans l’onglet Mods du serveur. L’identifiant du mod dans les réglages serveur est `dynamic-economy`.

## Prix de référence

La synchronisation des prix est activée par défaut. DynamicEconomy récupère les prix de référence via l’API publique de MizanBot sur `https://hdv.mizanbot.net`. Le serveur conserve les relevés sous `mods/data/dynamic-economy/prices/`.

Au démarrage, le mod lance un premier relevé quand il ne dispose ni d’une référence enregistrée ni d’un export local. Pour désactiver les relevés automatiques, fournissez un export local via `priceExports` avant de désactiver `priceSync.enabled` dans les réglages.
