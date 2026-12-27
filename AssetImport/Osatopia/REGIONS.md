# Temporis VII and VIII: 3.6 extensions

## Dungeon keeper waves

Both editions use the same three-wave table and leave the classic server's catalogue alone. On the first launch of a seasonal profile, the server writes its UTC opening time to `bases/temporis-opening.utc`. Keep that date with the save. The later waves open after seven and fourteen full days. Counting elapsed time is Jondo's reading of the week the client names.

A victory earns at most one stage per keeper. A player who starts in the third week still has to win three times. A victory in the first week never counts for the second. Blops and Jellies add up by colour. For Hanshi and Shihan, or the four Tynrils, the whole group has to be beaten in the same fight. The minimum levels come from the 3.6 catalogue.

The 348 achievements cover 366 fight objectives. The short labels 7949 and 8420 name Kardorim while the title and the description mean Dantinea. The server follows the description. The third Crocabulia achievement and the Guerre one ask for the first achievement twice in the raw data. The second check now looks at the second victory.

The classic Unity client hides the chest when only Temporis achievements are left. For these 348 ids the server calls the normal reward hand-over itself. The other rewards are claimed as usual. Older profiles need the record of the Tempoton, item 20763, in the database and in the catalogue. The generator uses the supplied archives, including effect 981 and icon 148014.

See [Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html), [Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-arbre-de-progression-et-tempotons-de-temporis-8) and the [Ankama FAQ](https://support.ankama.com/hc/fr/articles/18047800581009--DOFUS-Temporis-VIII-Osatopia-2).

To migrate a profile already in use, close its server and keep a full backup. Regenerate both catalogues and the icons with the current scripts. For each season run `python -B add_tempoton.py OLD_DATABASE NEW_CATALOGUE NEW_DATABASE`. The script writes to a new file, refuses to touch a database that already has the item and checks the season. Deploy the validated copy and its catalogue together. Keep the SQLite journals of the original database with it.

The automated tests walk the 348 achievements and their payments. In game, a character with six Modsters fought the Royal Gobball in its room, with sped-up access, test characteristics and shifted opening dates on separate copies. The balances were 3, 5 and then 6 Tempotons. A second victory in the first week and a fourth after the three waves gave nothing. The first payment was manual, before the chest was fixed. The other two checked the automatic hand-over. The other 115 series were not replayed one by one in game.

### Regional encounters of season VIII

The archive supplied for 2.69.3.9 ties 104 extra groups to 191 historical subareas. With Incarnam, these groups allow 112 species to be captured in their normal or Kroma version. The other 38 species of the [150 bestiary](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html) stay outside the capture scope. The [zone and evolution guide](https://www.millenium.org/guide/407271.html) also tells the two routes apart. No zone was made up for group 7652, which has no habitat in the archive. Whether a group is really there depends on the ordinary maps and populations of the 3.6 world.

The archived weights are drawn in proportion to their sum, which can be below 100. The presence rate Jondo uses is still an estimate. Kroma kibble uses the target's group. Regenerate the catalogue, the VIII world tables and the icons together with the scripts above. Keep backups of existing characters. Joelle's barter table is still limited to the Incarnam species.

Checked in game on an isolated copy with boosted characteristics and test moves: capture of a Kroma Minicorne and of a Grapince in the Astrub fields, added to the team of six from the bag, both summoned and controlled at the Gobball corner, and capture of a Tarentruc. The other combinations have not all been played one by one.

### Optional VIII Bestiologist catalogue

Use `--bestiology` with `osatopia_deck.py` when creating a **new isolated VIII profile**. Keep the matching client and server catalogue together. The original importer remains available for reproducing the regional capture tests. Check a local archive and an unmodified 3.6 world without writing to that database with `python verify_bestiology.py ARCHIVE WORLD_DB`.

The archive stores 29 recipes on skill 402 and 66 certificates on skill 403. The latter are 33 evolutions in two variants. Each certificate maps by its exact French name to an inventory form, including the Kroma suffix. There are four alternative evolutions of Évoki, so the input form alone cannot identify the output. Double-click a certificate in the bag to redeem it, then use the resulting form to add it to the team. The shop and workshop should never give a direct summon in place of a certificate.

The full catalogue includes 300 form records and 2,301 spell levels. The five track rewards are Éclaboule (40), Momarto (190), Parazig (610), Javache (1,170) and Élémort (1,850). These are Tempoton thresholds, not prices. A character can earn each Kroma by reaching its threshold and holding the proof of victory against its named opponent, in either order. The server checks on map entry and after an achievement claim. The 3.6 client has no historical progress window. Counter kind `Ot` records each archived achievement ID alongside the reward, atomically. The opponents use the areas and guaranteed proof drops from the supplied data. Giving one additional ticket for a lone ordinary monster slot is a local estimate. See [the progression guide](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html) and [the reward track](https://www.gamosaurus.com/jeux/dofus/dofus-arbre-de-progression-et-tempotons-de-temporis-8).

 A template for a discontinued ingredient does not restore its harvest or drop. On map 218104834 the left workshop opens 29 material recipes and the large drum opens 66 adoption recipes before level filtering. With the optional catalogue regenerate the VIII icon pack using osatopia_icons.py. Its checked index includes 282 monster, 51 item and 749 spell icons. Earlier regional packs belong to their original catalogue.

The isolated test used prepared Batravage certificates, verified stacking, Kroma, duplicate species rejection and a controlled summon in battle. A second test opened both workshops directly in the client. A level 141 Bestiologist combined a prepared Crapoisseux, two Mutagènes and one Hormone Piouïque and redeemed the resulting Batravage certificate. The supply chain for discontinued ingredients and the other recipes still require in-game validation.

References include [Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/temporis-osatopia2.html), [Millenium](https://www.millenium.org/guide/392235.html) and [Gamosaurus](https://www.gamosaurus.com/jeux/dofus/dofus-temporis-8-comment-faire-evoluer-ses-alteres). The recipe quantities and control levels come from the supplied 2.69.3.9 data.
