# Mont Zinit — le passage des récifs rocheux

Quête 2687, client 1.94.3. Ce contrôle porte sur le passage vers les récifs éthérés. Le contrôle inclut l’arrivée sur la plage.

Les données du client placent les tas 25421 à 25423 sur les cases des portails 25403 à 25405 du monde 980. [MethodWakfu](https://methodwakfu.com/quetes/principales/plage-zinit/) décrit la disparition des déchets après le combat du monde normal. [WakfuLabs](https://wakfulabs.com/quests/nations-chapitre-1/) situe ce passage dans le premier chapitre. La position et la composition exacte du groupe restent à confirmer. Le scénario utilise trois monstres de la famille 780 du client.

## Parcours en jeu

- QA109, vues 18 à 22. Après le retour des récifs éthérés, les déchets et le portail en (-15, -45) étaient superposés. Aucun groupe ne permettait de dégager le passage.
- QA110, vues 1, 7 et 25 à 27. Avant la victoire, seuls les déchets sont visibles. Après cinq tours, le portail apparaît et permet le passage. Le contrôle des sauvegardes a révélé que les héros sans la quête recevaient eux aussi le marqueur de victoire.
- QA111, vues 16 à 19. Même départ après correction, trois Iops de niveau 21. Victoire en trois tours, 1 144 XP chacun. Seule Alizane avait la quête active et a reçu le marqueur. Belliane et Liorane ont conservé leur progression. Alizane a utilisé le portail et rejoint les récifs éthérés en (109, -46).

Le test serveur vérifie aussi le cas où un héros accompagnateur est éligible. QA111, vues 20 et 21. Le portail en (123, -75) conduit à la plage (monde 986). Le journal valide 5306, termine 2687 et ouvre 2688. Le combat éthéré manque encore sur ce parcours.
