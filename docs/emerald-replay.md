# Replaying Aerafal's six auspices

The Emerald season ran once in early 2026. A world with the default settings stays closed. To run a replay, add `AerafalUntil` to that world's existing `config/events.json`, with a future ISO 8601 timestamp including its UTC offset. Preserve the other fields. For example, on a fresh test world the file could contain the following.

```json
{
  "AerafalUntil": "2027-03-02T09:00:00Z"
}
```

Restart the server after editing the file. The replay starts immediately. At the closing instant the seasonal interactions stop and the Vert Émeraude bonus expires. A missing, null or past date keeps the replay closed. Use a fresh character to repeat the run. Marks and achievements persist across restarts.

### What the operator supplies

The original puzzles led to redeemable codes outside the game. Use Jondo's local account gifts for one copy of each corresponding scroll (33553–33558) per participant, in order. The server checks the item in the character's inventory when Hubert asks to see it. There is no connection to the publisher's accounts, forum, lottery or prizes. Historical links inside the original books may no longer work.

### Route

The [Dofus pour les noobs walkthrough](https://www.dofuspourlesnoobs.com/saison-emeraude-les-auspices-d-aerafal.html), [Dofus pour les Pros](https://www.dofuspourlespros.com/saison-emeraude-les-auspices-d-aerafal.html) and [Formiga](https://formiga.website/dofusguia/blog/auspicios-aerafal-dofus-guia-paso-a-paso) describe the locations, objects and rewards. The NPC positions, dialogue links, arrival cells and triggers are reconstructed from those accounts and the native client data. The notebook (33640) shows each character's own current page. Like the original external solution, a player who already has the scroll can present it without reading every intermediate hint.

| Part | Find Hubert | Optional notebook trail | Turn-in |
| --- | --- | --- | --- |
| I | [0,-7] | Bonta roof with a Crowneille feather and all equipment removed, then Allister's throne with a Royal Tofu feather | 33553 |
| II | [-34,44], via Pu Shan | Crate at [8,-5], Moon cannon with a crab claw, boots at [30,5] | 33554 and Canondorf's cannonball |
| III | Cave at [21,-33], after quest 2149 | Upper floor of the Feudala gift workshop, then four paper birds in sequence | 33555 |
| IV | Hidden passage in the upper left at [22,-81] | Guild temple with a guildalogem, with a different clue according to class | 33556 |
| V | Cemetery at [-18,-59] | Statue at the back of Xelor's temple | 33557 |
| VI | Dark Dimension at [3,4] | [6,6] followed by [6,17] | 33558, then speak with Aerafal, the Oracle and Aerafal again |

The rewards match the [first](https://dofusdb.com/succes/premier-auspice-d-aerafal), [second and third](https://dofusdb.com/succes/deuxieme-et-troisieme-auspices-d-aerafal), [fourth and fifth](https://dofusdb.com/en/achievements/fourth-and-fifth-auspices-of-aerafal) and [sixth auspices](https://dofusdb.com/succes/sixieme-auspice-d-aerafal) in the client. The first three claims total 43 draconic coins and ten transformations. The final audience grants Vert Émeraude (+200 vitality until the configured end) and the last achievement unlocks title 520.

### Spending draconic coins

The [season guide](https://www.dofuspourlesnoobs.com/saison-ocre.html) places the Champion of the Dragons at the Amakna village Zaap [-2,0] and allows coins to carry over. The existing NPC (7913) accepts item 32501. Four entries have confirmed prices of 30 coins each, [Drak](https://nokazu.com/encyclopedie/dofus2/apparats_de_montiliers), [Ticuyer](https://nokazu.com/encyclopedie/dofus2/apparats_de_familier) and [the two Champion emote scrolls](https://nokazu.com/encyclopedie/dofus2/attitudes). Other cosmetic items and transformations have been left out until their prices are documented.

### Client verification

The test used an isolated 3.6.10.11 server and the actual Unity client on an inactive desktop. The level 200 test character began with quest 2149 completed. The six scrolls were placed in the local test account's gift queue and collected individually through the in-game gifts tab. Travel between sites and some map transitions used test controls. The feathers, crab claw, cannonball, hat and guildalogem were supplied as test inventory. The item-use requests went through the normal server handlers. The client opened the introductory parchment, the six scrolls and all twenty notebook variants.

- The first dialogue could be declined and repeated. The rooftop clue failed without the feather, failed with the feather and a worn hat, and succeeded after removing the hat and coming back. The throne and cannon each required the correct item.
- Pu Shan opened the labyrinth after the first achievement. Clicking the crate and the boots worked. Hubert refused the second scroll without the cannonball. The hand-in left the cannonball in the bag.
- The waterfall, inner steps, cave exit and hidden entrance in Ephedrya all worked through client clicks. The upper floor at Feudala advanced the notebook. The second bird was absent on an early visit. The four birds each recorded one page when clicked in order. The southern edge in Ephedrya returned the character to the entrance before and after the fourth hand-in, including a separate login without the event. The guild clue for a Cra appeared with the guildalogem. The temple statue and both final map clues updated the notebook in order.
- Closing the sixth conversation after presenting the scroll offered a return to the audience. The Oracle alone could not grant the achievement. Leaving before the conversation finished awarded nothing. Both branches of the dragon dialogue (with and without achievement 1705) were tested on separate copies. After speaking to the Oracle, the dragon also resumed the interrupted conversation. Each copy earned the title once. The on-screen life changed from 1,150 to 1,350. A short replay deadline brought life back to 1,150 without a fight or a reconnect, preserving the title and the notebook.
- One copy bought the Aura scroll from its 43 coins and learned emote 341. At 13 coins the client disabled further purchases. The second copy received 47 extra test coins and bought both appearances and the second scroll at 30 each. The balance went from 90 to zero and the character learned emote 342. Neither copy spent kamas. These tests cover the purchases, not applying the two skins to a pet or mount.

### Dragon transformation potions

The [item description](https://dafous.app/objet/32515) and the six descriptions in 3.6 specify a temporary appearance lost on entry into combat. The [Emerald](https://www.dofuspourlesnoobs.com/saison-emeraude-les-auspices-d-aerafal.html), [Turquoise](https://www.dofuspourlesnoobs.com/saison-turquoise-l-horloge-du-chaos.html), [Crimson](https://www.dofuspourlesnoobs.com/saison-pourpre.html), [Ochre](https://www.dofuspourlesnoobs.com/saison-ocre.html), [Ivory](https://www.dofuspourlesnoobs.com/saison-ivoire.html) and [Ebony](https://www.dofuspourlesnoobs.com/saison-ebene.html) guides identify the rewards. The client names appearance IDs 3036–3041 but does not supply their looks. When there is no measured look, the server uses the matching pet from its existing cosmetics catalogue. The exact historical scale is unknown.

Before the change, the item-use handler rejected 32515 and all ten potions remained. Afterward, one potion turned the character into Rafal. A repeated use was refused and changing maps kept the appearance. Entering a fight in Incarnam restored the Cra before the first turn and left Vert Émeraude in place. The other five potions were supplied on the test world and used one after the other. Each replaced its predecessor. Salar persisted on reconnect and came off at placement. The character won both fights. Finally the player equipped a Kramkram and double-clicked another Rafal potion in the inventory. This cost one potion and returned the mount to the bag.
