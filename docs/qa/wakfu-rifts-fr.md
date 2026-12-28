# Brèches, groupes et tours des invocations

## Contrôles sur le serveur local

- Le scénario réseau Starting_a_rift_from_its_activator_uses_the_real_roster utilise la carte et la borne déclarées par le client 1.94.3. Il vérifie une brèche classique et une ultime, le refus sans clé, la consommation d'une seule clé et la réactivation pendant le combat.
- RiftBalanceTests contrôle les bonus de groupe et les paliers, la composition des vagues avec les monstres du client et les récompenses. GaugeFlowTests suit les vagues et la fin au quarantième tour.
- GobgobTests contrôle le tour d'une invocation dirigée. Le bot vérifie maintenant le même propriétaire de tour que le serveur. Une créature autonome garde son propre tour.
- Le client graphique muet sur bureau privé confirme seulement la connexion et la liste des mondes. Ces vérifications du combat utilisent des clients de test sur la boucle locale.

## Sources et hypothèses

[MethodWakfu, brèches](https://methodwakfu.com/pvm/les-breches-dimensionnelles/) décrit les effectifs fixes, le bonus démoniaque, le placement, le gain rétroactif et les statistiques des vagues classiques. Le [wiki des brèches ultimes](https://wakfu.wiki.gg/wiki/Shustuft_Crust_Ultimate_Dimensional_Rift) et les actions des bornes du client complètent le contrôle.

- Les paliers classiques restent à la dernière valeur publiée entre deux mesures. La première vague vaut 100 %. Pour la suite, les valeurs classiques suivent le tableau publié. La formule ultime extrapole le taux de 18 % selon la même convention. Les anciens coefficients de PV et de dégâts de Jondo restent des approximations. Les artefacts sont détaillés ci-dessous.
- Le nombre d'adversaires suit celui des joueurs : un de plus qu'eux en brèche classique, un pour deux en ultime. L'effectif fixe des guides n'est pas repris, faute de preuve dans le client. Le bonus démoniaque des petits groupes correspond à l'état 6808 du client (quatre niveaux).
- [MethodWakfu, expérience](https://methodwakfu.com/bien-debuter/avant-propos-comment-xp/) et le [wiki XP](https://wakfu.wiki.gg/wiki/XP) documentent la taille du groupe. Les héros comptent, les invocations ne comptent pas. Chaque monstre compte entièrement, même en surnombre. Le calcul des brèches reste séparé.
- Le serveur utilise les identifiants des actions et le coût donnés par la table locale des objets interactifs. Il n'y a pas de prix code en dur.

## Artefacts

Les [règles de MethodWakfu](https://methodwakfu.com/pvm/les-breches-dimensionnelles/) et les [notes 1.73 archivées](https://wakfu.wiki.gg/wiki/Update_1.73) indiquent les choix par paire et les légendaires. Le client fournit les zones, les états et les effets. Un premier choix arrive après la première vague battue, puis un choix légendaire après chaque cinquième vague battue. Le tirage des emplacements libres et les probabilités des variantes sont des approximations. La sélection est uniforme parmi les zones retenues et ne propose pas deux fois le même état en même temps.

La validation couvre les 33 variantes standards et 25 zones légendaires retenues, leur attribution, les trois variantes de l'amulette, les deux choix en ultime, la distribution automatique et la transmission aux vagues suivantes. Elle ne prouve pas tous les déclenchements conditionnels de chaque légendaire. Le test de 40 tours vérifie la continuité du combat. La présence visuelle des marqueurs dans le client graphique reste à contrôler.

Un personnage autonome peut viser une case sans coût pour son équipe quand aucun humain ne participe à ses côtés. La recherche d'un détour écarte les trajets passant par une autre zone et ceux qui réduisent ses PA.
