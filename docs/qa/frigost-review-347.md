# Frigost review 347

[Review and source links](https://github.com/Keka-Bron/JondoEmu/pull/347#issuecomment-7742823547) for the changes relative to main at c6e95196. The README tracks 228/228 quests in scope. Client verification remains outstanding for the routes below.

## Changes to replay

- 2011 and 2013. Follow the end of 2012 through Dourak, Volkaragnar, the dragon, both library books, the buyer, the Sram fight, the note and Brikke's forge. Check both pours, the retry path, item 19939 and Dazak's replies. Start 2013 at objective 14288 on that same character. The earlier library and forge checks used prepared characters.
- 1324, 1910, 2015 and 1322. The fight rows now follow the enemy cards and counts cited in the review. The three 1910 victory checks use the corresponding species. Quest 1320 also uses the photographed groups, including the second Mecanofoux in the final fight.
- 2019. Clicking element 516412 consumes the metal and triggers the ambush after 14299. The enemy roster includes two 5327 and one 5331. Ally 5352 appears in the [guide](https://www.dofuspourlesnoobs.com/les-ennemis-de-mes-ennemis-sont-mes-ennemis.html). The hammer ally 5351 is inferred from spells 10341 and 10342. The axe ally uses 10343 through 10345. Client templates give 9300 HP, which differs from the older picture.
- 592. The [ambush picture](https://www.dofuspourlesnoobs.com/uploads/1/3/0/1/13010384/3025070_orig.png) and [named portraits](https://www.dofuspourlesnoobs.com/epave-du-grolandais-violent.html) identify Harpirate, Fantomalamere, Vigie pirate and Fantimonier. The win mark prevents another ambush.
- 616. The [third trip](https://www.dofuspourlesnoobs.com/faire-le-tas-de-pin.html) gives an example. The [picture](https://www.dofuspourlesnoobs.com/uploads/1/3/0/1/13010384/107997_orig.png) shows one Kaniglou and two Sanglaciers. Both 592 and 616 reproduce the pictured group. Official selection rules and grades remain unknown.
- 656. Check all six bet choices with sufficient and insufficient funds. Verify a single double payout on a win and the loss of the wager on defeat. All six opponents are available. The draw weights and grade selection remain inferred.
- 598. Check that either result ends Maya's quest and only a win grants scarf 12077. For 678 test 14601 on objective 4186. For 1333 test the entrance dial after a previous crossing and on a first visit. Its exact placement and the test for an earlier crossing remain inferred.
- 1318. Judas Sticau's message 14703 supports returning item 14028 on reply 17214 after objective 7269. The claw is needed for 1327.
- 679. Client step 1268 gives objectives 4258 through 4261 with items 11304, 11305, 11901 and 11902, followed by Lesson on 4262. The review confirms the four client drops. No separate guide was used.

## Open mechanics

- [583](https://www.dofuspourlesnoobs.com/lombre-et-la-glace.html). Five NPCs offer six upgrades including both grease exchanges at Al Shab. Client item pairs are 13951/13952, 13953/13954, 13955/13956, 13957/13958, 13959/13960 and 13963/13964. The client defines six suits, 13965 through 13970. The quality thresholds and their effect on the next fight need evidence. The current hand-in still requires basic materials and produces 13966. Mel now accepts all six suit templates on 16527 and leaves the suit available for 1286. Client SpellLevels has six grades of Craquelure (3449), 20556 and 20623 through 20627. This establishes the spell variants but does not identify which ingredient combinations earn each suit. The exchanges and the quality calculation still need to ship together to avoid stranding upgraded materials.
### Convoy delivery (632)

[Albert Lioz](https://www.dofuspourlesnoobs.com/convoi-humanitaire.html) checks the absence of the [cave bounty](https://www.dofuspourlesnoobs.com/on-recherche-fuji-givrefoux.html) and of the four village Givrefoux before reply 8246. The roaming group's defeat suspends replacement of those groups. The [3.1 update](https://www.dofuspourlesnoobs.com/mise-a-jour-301.html) describes the one-hour despawn. The server applies it on a village map load or a presence check, leaving active fights alone. The wanted poster's return restores one group per cleared map. This state lasts for the running world, like the existing bounty timers. A server restart starts a new invasion cycle. A full client replay with other connected players is outstanding.

## Verification boundary

The server tests exercise individual transitions from prepared quest states. Replay 2011 then 2013 without restored steps. The [15 earlier revalidation cases](../frigost-targeted-revalidation.json) also need full client runs for 597, 598, 634, 648, 678, 697, 698, 1322, 1323, 1324, 1325, 1326, 1327, 1333 and 1592.
