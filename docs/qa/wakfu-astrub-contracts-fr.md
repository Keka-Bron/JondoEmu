# Astrub • Contrats de rang 3

Contrôles du 28 décembre 2026 avec le client 1.94.3, sur des sauvegardes locales de test. Chaque comptoir demande ses deux contrats de rang 1 et ses deux contrats de rang 2. Pour reproduire le test automatisé, définir `JONDO_WAKFU_CLIENT` sur le dossier du jeu puis lancer `dotnet test Jondo.Wakfu.Tests --filter FullyQualifiedName~Astrub_dungeon_contracts`. Le test retire successivement chacun des quatre contrats en laissant les deux autres comptoirs terminés.

| Comptoir | Contrat / objectif | Donjon | Observation en jeu |
| --- | --- | --- | --- |
| Cité | 2137 / 4229 | Caveau Relevé (89) | Les deux premières salles laissent le contrat ouvert. Après Morfor, les trois journaux enregistrent la fin du contrat, y compris celui du personnage KO. |
| Plaines | 2138 / 4230 | Tofulailler (27) | L’objectif reste ouvert jusqu’au Tofu Royal. Les trois personnages le valident après la victoire. |
| Égouts | 2139 / 4231 | Larventura (65) | Au niveau 21, seule Alizane a terminé les quatre contrats précédents. Elle seule reçoit la quête. Les deux premières victoires ne valident pas la Shin Larve. |

Le parcours manuel utilise un groupe de trois Iops. Les combats ont eu lieu sur la version locale incluant les travaux de #416. Les tests de prérequis tournent aussi sur la branche principale. Les captures restent locales (QA95, vues 187 à 250, QA69, vue 78, QA107, vues 13 à 74).

Références complémentaires • [Comptoirs d’Astrub](https://wakfulabs.com/quests/comptoir-astrub/) et [Larventura](https://wakfuli.com/encyclopedia/dungeons/65).
