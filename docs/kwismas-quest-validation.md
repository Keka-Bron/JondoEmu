# Kwismas Island quest validation

19 new completions on a separate local client, level 189, on 20 December 2026. Each section uses the live quest log and the persisted completion bit. The guide links describe the route. Objective IDs, items, native reward tables and reply IDs came from the supplied 3.6 client data.

## Test setup and limits

- I took Hector’s boat, opened 878 on arrival and spoke with Léo. The daily star advanced 5318. Quest 878 remains **OPEN** and is excluded from the count. The [specific walkthrough](https://www.dofuspourlesnoobs.com/les-eacutetoiles-de-nowel.html) and [Dofuserie](https://www.dofuserie.com/quetes/les-etoiles-de-nowel/) support automatic first arrival. The area overview also contains a contrary note. I did not test a character returning the next year.
- The isolated QA character used map travel between stops, including the tavern, dojo and laboratory. I clicked the shop and lair entrances normally. No quest completions, objective flags, quest drops or quest keys were granted by the harness. The four ordinary ingredients of recipe 12873 were supplied separately. The game clock advanced on this server only for the seven deliveries.
- All fights below used one player. The QA client used boosted combat attributes and positioning assistance, then cast spell 13115 through the client. The run verifies entry, victory, drops and quest transitions. It does not measure fight balance, recommended levels, party credit, defeat or disconnect recovery. The table records the source map, combat board, enemies and last round. Grades are inferred from the recorded level and client catalogue. A slash means the level matches several grades.
- INFERRED details are labelled in the content. They include missing dialogue edges, exact spawn cells, object associations and fight grades. A sign click directly selects the access quest. Follow-up quests use the closing reply or a return visit, so a prerequisite demanding the previous completion can pass. No packet capture from an official server was available for comparison.
- XP and kamas are the measured increases at completion, separate from combat loot. The guide amounts are comparison values. Native level scaling and integer rounding can produce different totals. The tip for quest 866 is added back below to show the gross reward. The 1,000 kamas for 868 were paid earlier. No reward constants were changed.

The player [discussion of seven daily points](https://www.reddit.com/r/Dofus/comments/1hqanh4) helped cross-check the calendar. The [toy walkthrough listing](https://www.youtube.com/watch?v=4h3uxlRkJeQ) was a search lead only. The client recipe, the guides and the successful craft are the evidence for the machine.

I re-entered all four lairs after payment. Asking Groocse about Glugubrr a second time continued the dialogue without restarting quest 849. The lair keys and the journal were still in inventory after the run. I did not verify final item cleanup on an official server.

## Quest routes

### 848 · Distribution de Marrons · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/distribution-de-marrons.html) and client step 1463.

| Objective | Action in the client | Source |
|---|---|---|
| 5316 | Collect 30 wrapped gifts and hand the chestnuts to Chef Gludotek in the workshop. The empty gift did not give another chestnut and the same-day dialogue did not offer another delivery. | [Guide](https://www.dofuspourlesnoobs.com/distribution-de-marrons.html) and client objective 5316 |

Guide reward — 1 443 750 XP. 21 990 Kamas. 3 x Kama Doré en Chocolat.

Observed at `848-remise` — 1246922 XP and 19740 kamas plus 3 gold chocolate kamas and one point.

A second same-day offer was absent. The bonus on 24 December was added after the live run and checked by automated tests on both sides of Paris midnight. The fourth delivery snapshot includes an incidental outdoor fight. The standard reward below uses the first delivery.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1001 | 66192645 | 66196480 | 843 (L174, G2), 839 (L172, G1), 906 (L178, G4) | 2 | victory |

### 875 · L'Étoile de l'Atelier · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/lrsquoeacutetoile-de-lrsquoatelier.html) and client step 1464.

| Objective | Action in the client | Source |
|---|---|---|
| 5317 | Complete seven 848 deliveries in seven QA days. Exchange exactly seven points with the chef. Léo’s objective 5318 updated on receipt. | [Guide](https://www.dofuspourlesnoobs.com/lrsquoeacutetoile-de-lrsquoatelier.html) and client objective 5317 |

Guide reward — One workshop star.

Observed at `875-prime` — 0 XP and 0 kamas plus 1 workshop star.

Seven sets of 30 were gathered. I checked the seven-point exchange and the inventory change for item 12869.

### 858 · Les boutiques de Nowel · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/les-boutiques-de-nowel.html) and client step 1479.

| Objective | Action in the client | Source |
|---|---|---|
| 5362 | Ask Nicolas for access and ask Glutrikulayr for the plan. | [Guide](https://www.dofuspourlesnoobs.com/les-boutiques-de-nowel.html) and client objective 5362 |
| 5363 | Recover the bag from the edge of the water next to the fish. Clicking the fish did not advance the quest. | [Guide](https://www.dofuspourlesnoobs.com/les-boutiques-de-nowel.html) and client objective 5363 |
| 5364 | Return the bag and receive the damaged plan. | [Guide](https://www.dofuspourlesnoobs.com/les-boutiques-de-nowel.html) and client objective 5364 |
| 5365 | Check the locked left door. Use recipe 12873 on the right machine in the rear room, then surrender both the toy and plan. Reopen the left door and enter the shop. | [Guide](https://www.dofuspourlesnoobs.com/les-boutiques-de-nowel.html) and client objective 5365 |

Guide reward — 3 412 499 XP. 43 980 kamas.

Observed at `858-fin` — 2947271 XP and 39481 kamas.

Used one each of 385, 881, 420 and 1690 in the native machine. The left door refused entry before delivery. Only the title, pattern and mount offers documented by the [island guide](https://www.dofuspourlesnoobs.com/icircle-de-nowel.html) are included. I opened all three shop windows. I did not spend the currencies or test purchases with the required achievements.

### 859 · Mais pourquoi est-il si méchant ? · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/mais-pourquoi-est-il-si-meacutechant.html) and client step 1490.

| Objective | Action in the client | Source |
|---|---|---|
| 5391 | Start at the wooden sign beside the locked cave and question Glukarn in the rear workshop. | [Guide](https://www.dofuspourlesnoobs.com/mais-pourquoi-est-il-si-meacutechant.html) and client objective 5391 |
| 5392 | Ask Glutilitayr about the lockpick. | [Guide](https://www.dofuspourlesnoobs.com/mais-pourquoi-est-il-si-meacutechant.html) and client objective 5392 |
| 5393 | Defeat Kipiks for the five native needles and return all five to Glutilitayr. | [Guide](https://www.dofuspourlesnoobs.com/mais-pourquoi-est-il-si-meacutechant.html) and client objective 5393 |

Guide reward — 65 034 XP. 1 105 Kamas.

Observed at `859-fin` — 65033 XP and 1105 kamas.

The sign started the quest while the cave door was still locked. The drops stopped at five even when several Kipiks were killed together.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1002 | 66061315 | 66198528 | 849 (L46, G3) | 1 | victory |
| 1003 | 66061315 | 66198528 | 901 (L46, G3), 849 (L50, G5), 896 (L50, G5) | 2 | victory |
| 1004 | 66061315 | 66198528 | 899 (L42, G1), 896 (L42, G1), 3117 (L50, G5), 896 (L42, G1), 849 (L48, G4) | 4 | victory |
| 1005 | 66061316 | 66198530 | 896 (L46, G3), 849 (L50, G5), 849 (L48, G4), 849 (L44, G2), 849 (L48, G4) | 3 | victory |

### 860 · Copains comme cochons · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client step 1491.

| Objective | Action in the client | Source |
|---|---|---|
| 5394 | Ask Bapapa about Zam Bono. Offer 10 then 101 kamas. Only the latter was charged. | [Guide](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client objective 5394 |
| 5395 | Enter the Amakna tavern room. | [Guide](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client objective 5395 |
| 5396 | Demand the notebook from Zam Bono. | [Guide](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client objective 5396 |
| 5397 | Defeat Gros Troud and receive the notebook. | [Guide](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client objective 5397 |
| 5398 | Give Glutilitayr the notebook. Close the conversation and reopen it to pick up the next assignment. | [Guide](https://www.dofuspourlesnoobs.com/copains-comme-cochons.html) and client objective 5398 |

Guide reward — 65 034 XP. 1 105 Kamas.

Observed at `860-fin` — 65033 XP and 1105 kamas.

I closed and reopened the final dialogue before accepting 861. The deduction of 101 kamas is inferred from the accepted offer.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1006 | 99095049 | 99098121 | 3226 (L25, G1/2/3/4/5) | 1 | victory |

### 861 · La clef de la réussite · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client step 1492.

| Objective | Action in the client | Source |
|---|---|---|
| 5399 | Ask the chef for a size 12 spanner and confirm. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5399 |
| 5400 | Tighten the machine in the front room. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5400 |
| 5401 | Tighten the left machine in the rear room last. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5401 |
| 5402 | Tighten the other rear machine first. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5402 |
| 5404 | Exchange the spanner for the lockpick with Glutilitayr. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5404 |
| 5405 | Enter the cave via the previously blocked door. | [Guide](https://www.dofuspourlesnoobs.com/la-clef-de-la-reacuteussite-nowel.html) and client objective 5405 |

Guide reward — 32 517 XP. 557 Kamas.

Observed at `861-grotte` — 32516 XP and 552 kamas.

The correct key path was played. Alternative answers, including the size 14, were not played.

### 849 · Glugubrr est un vilain grincheux · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/glugubrr-est-un-vilain-grincheux.html) and client step 1466.

| Objective | Action in the client | Source |
|---|---|---|
| 5324 | Take the daily assignment from Groocse and speak to Glugubrr inside the unlocked room. | [Guide](https://www.dofuspourlesnoobs.com/glugubrr-est-un-vilain-grincheux.html) and client objective 5324 |
| 5325 | Win the solo fight and receive the matching loot. | [Guide](https://www.dofuspourlesnoobs.com/glugubrr-est-un-vilain-grincheux.html) and client objective 5325 |
| 5326 | Return to Groocse for payment. | [Guide](https://www.dofuspourlesnoobs.com/glugubrr-est-un-vilain-grincheux.html) and client objective 5326 |

Guide reward — 27 514 XP. 552 Kamas. 3 x Kama Bronzé en Chocolat.

Observed at `849-fin` — 27513 XP and 552 kamas plus 3 bronze chocolate kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1007 | 85985792 | 85986052 | 3218 (L25, G1/2/3/4/5) | 1 | victory |

### 862 · Tous les chemins mènent au rhum · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client step 1493.

| Objective | Action in the client | Source |
|---|---|---|
| 5406 | Read the stable sign, ask Nicolas about wine and offer to help Redolphe. | [Guide](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client objective 5406 |
| 5407 | Reach an agreement with Kana in Madrestam. | [Guide](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client objective 5407 |
| 5408 | Question Marica on Moon. | [Guide](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client objective 5408 |
| 5409 | Confront Greg and win back the barrel. | [Guide](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client objective 5409 |
| 5410 | Show Marica the barrel and keep it for the delivery. | [Guide](https://www.dofuspourlesnoobs.com/tous-les-chemins-megravenent-au-rhum.html) and client objective 5410 |

Guide reward — 887 218 XP. 8 905 Kamas.

Observed at `862-fin` — 887217 XP and 8905 kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1008 | 156894210 | 156898818 | 3227 (L85, G1/2/3/4/5) | 1 | victory |

### 863 · L'empire de la jetée · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client step 1494.

| Objective | Action in the client | Source |
|---|---|---|
| 5411 | Read the note on the crate in Madrestam after Kana leaves. | [Guide](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client objective 5411 |
| 5412 | Reach the pier. | [Guide](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client objective 5412 |
| 5413 | Talk to Spik Izzy. | [Guide](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client objective 5413 |
| 5414 | Defeat Spik and collect the letter. | [Guide](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client objective 5414 |
| 5415 | Show the letter to Docker Dularj on Kwismas. | [Guide](https://www.dofuspourlesnoobs.com/lempire-de-la-jeteacutee.html) and client objective 5415 |

Guide reward — 443 609 XP. 4 452 Kamas.

Observed at `863-fin` — 443608 XP and 4452 kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1009 | 68421633 | 68555782 | 3228 (L80, G1/2/3/4/5) | 1 | victory |

### 864 · Fraîcheur de l'ivre · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/fraicirccheur-de-lrsquoivre.html) and client step 1495.

| Objective | Action in the client | Source |
|---|---|---|
| 5416 | Win three stones from Bouboules and give them to Docker. Interrupt the dialogue and reopen it to exchange the barrel and letter for the key. | [Guide](https://www.dofuspourlesnoobs.com/fraicirccheur-de-lrsquoivre.html) and client objective 5416 |
| 5417 | Enter the stable via its previously locked door. | [Guide](https://www.dofuspourlesnoobs.com/fraicirccheur-de-lrsquoivre.html) and client objective 5417 |

Guide reward — 887 218 XP. 8 905 Kamas.

Observed at `864-etable` — 887217 XP and 8905 kamas.

The return visit after handing over the stones still offered the barrel exchange.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1010 | 66060288 | 66197764 | 2622 (L110, G5), 867 (L106, G3), 845 (L108, G4), 3118 (L108, G4) | 2 | victory |
| 1011 | 66060289 | 66197766 | 867 (L110, G5), 840 (L106, G3), 867 (L102, G1), 3118 (L106, G3), 3118 (L106, G3), 3118 (L110, G5), 840 (L106, G3) | 3 | victory |

### 850 · Redolphe est un vilain grincheux · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/redolphe-est-un-vilain-grincheux.html) and client step 1467.

| Objective | Action in the client | Source |
|---|---|---|
| 5327 | Take the daily assignment from Groocse and speak to Redolphe inside the unlocked room. | [Guide](https://www.dofuspourlesnoobs.com/redolphe-est-un-vilain-grincheux.html) and client objective 5327 |
| 5328 | Win the solo fight and receive the matching loot. | [Guide](https://www.dofuspourlesnoobs.com/redolphe-est-un-vilain-grincheux.html) and client objective 5328 |
| 5329 | Return to Groocse for payment. | [Guide](https://www.dofuspourlesnoobs.com/redolphe-est-un-vilain-grincheux.html) and client objective 5329 |

Guide reward — 375 361 XP. 4 452 Kamas. 3 x Kama Argenté en Chocolat.

Observed at `850-fin` — 375361 XP and 4452 kamas plus 3 silver chocolate kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1012 | 85984770 | 85984774 | 3215 (L85, G1/2/3/4/5) | 1 | victory |

### 865 · Cafarnaüm · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client step 1496.

| Objective | Action in the client | Source |
|---|---|---|
| 5418 | Start at the attic sign. Ask Groocse where the scientist went. | [Guide](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client objective 5418 |
| 5419 | Inspect the tree at [-35,-89]. | [Guide](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client objective 5419 |
| 5420 | Inspect the fence at [-35,-90]. | [Guide](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client objective 5420 |
| 5421 | Open the blue present at [-36,-90] and obtain the journal. | [Guide](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client objective 5421 |
| 5422 | Show the journal to Groocse. | [Guide](https://www.dofuspourlesnoobs.com/cafarnauumlm.html) and client objective 5422 |

Guide reward — 1 160 380 XP. 9 052 Kamas.

Observed at `865-fin` — 1160380 XP and 9052 kamas.

### 866 · Souvenirs entomologiques · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client step 1497.

| Objective | Action in the client | Source |
|---|---|---|
| 5423 | Open page 3 from the quest inventory. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5423 |
| 5424 | Open page 6 first. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5424 |
| 5425 | Open page 15 after the second round of fights. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5425 |
| 5426 | Open page 17 last. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5426 |
| 5427 | Open page 18 second. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5427 |
| 5428 | Ask Docker about the trunk and pay the 500 kama tip. | [Guide](https://www.dofuspourlesnoobs.com/souvenirs-entomologiques.html) and client objective 5428 |

Guide reward — 2 320 761 XP. 18 105 Kamas.

Observed at `866-fin` — 2320760 XP and 18105 kamas.

The first page uses the native drop. The next four use the native 50% base rate on monster 840 below the native 27840 counter threshold. This fallback is inferred because the counter has no source in this server. I read pages 6, 18 and 3, then 15 and 17. The last two dropped on a subsequent fight. Net increase at the tip was 17,605 kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1013 | 66060290 | 66197504 | 840 (L110, G5), 851 (L110, G5) | 1 | victory |
| 1014 | 66060804 | 66197766 | 840 (L108, G4) | 1 | victory |
| 1015 | 66060803 | 66197764 | 840 (L110, G5) | 1 | victory |

### 867 · Métamorphoooose ! · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client step 1498.

| Objective | Action in the client | Source |
|---|---|---|
| 5429 | Ask Dr Erbaf about Znarfak, show the journal and request the key. | [Guide](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client objective 5429 |
| 5430 | Enter the Plasmogrine room. | [Guide](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client objective 5430 |
| 5431 | Inspect the crate to trigger the fight. | [Guide](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client objective 5431 |
| 5432 | Beat Znarfak and receive the attic key. | [Guide](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client objective 5432 |
| 5433 | Enter the attic through the Kwismas door. | [Guide](https://www.dofuspourlesnoobs.com/meacutetamorphoooose.html) and client objective 5433 |

Guide reward — 2 320 761 XP. 18 105 Kamas.

Observed at `867-grenier` — 2320760 XP and 18105 kamas.

The crate triggered the attack. I did not test the connecting coral grotto maps.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1016 | 88605704 | 88607746 | 3229 (L125, G1/2/3/4/5) | 1 | victory |

### 851 · Le Cafard Fadet est un vilain grincheux · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/le-cafard-fadet-est-un-vilain-grincheux.html) and client step 1468.

| Objective | Action in the client | Source |
|---|---|---|
| 5330 | Take the daily assignment from Groocse and speak to Cafard Fadet inside the unlocked room. | [Guide](https://www.dofuspourlesnoobs.com/le-cafard-fadet-est-un-vilain-grincheux.html) and client objective 5330 |
| 5331 | Win the solo fight and receive the matching loot. | [Guide](https://www.dofuspourlesnoobs.com/le-cafard-fadet-est-un-vilain-grincheux.html) and client objective 5331 |
| 5332 | Return to Groocse for payment. | [Guide](https://www.dofuspourlesnoobs.com/le-cafard-fadet-est-un-vilain-grincheux.html) and client objective 5332 |

Guide reward — 981 860 XP. 9 052 Kamas. 3 x Kama Argenté en Chocolat.

Observed at `851-fin` — 981860 XP and 9052 kamas plus 3 silver chocolate kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1017 | 85983746 | 85983750 | 3216 (L125, G1/2/3/4/5) | 1 | victory |

### 868 · Cognez avant d'entrer · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client step 1499.

| Objective | Action in the client | Source |
|---|---|---|
| 5434 | Read the refuge sign and question Carole. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5434 |
| 5435 | Pay Docker 1,000 kamas for the location of Adrienne. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5435 |
| 5436 | Agree to help Adrienne on Pandala. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5436 |
| 5437 | Offer to train Glupperkut at the dojo. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5437 |
| 5438 | Win the training fight. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5438 |
| 5439 | Speak to Glupperkut again. | [Guide](https://www.dofuspourlesnoobs.com/cognez-avant-dentrer.html) and client objective 5439 |

Guide reward — 2 880 148 XP. 25 480 Kamas.

Observed at `868-fin` — 2554489 XP and 25480 kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1018 | 207622146 | 209585672 | 3231 (L150, G1/2/3/4/5) | 1 | victory |

### 869 · Boisson pour un champion · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/boisson-pour-un-champion.html) and client step 1500.

| Objective | Action in the client | Source |
|---|---|---|
| 5440 | Report the training to Adrienne. | [Guide](https://www.dofuspourlesnoobs.com/boisson-pour-un-champion.html) and client objective 5440 |
| 5441 | Bring seven ice cubes obtained from Bouboules. | [Guide](https://www.dofuspourlesnoobs.com/boisson-pour-un-champion.html) and client objective 5441 |
| 5442 | Deliver three fangs obtained from Glutins malfaisants in the same hand-in. | [Guide](https://www.dofuspourlesnoobs.com/boisson-pour-un-champion.html) and client objective 5442 |

Guide reward — 2 880 148 XP. 25 480 Kamas.

Observed at `869-fin` — 2554489 XP and 25480 kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1019 | 66060288 | 66197764 | 845 (L108, G4), 2622 (L102, G1), 2622 (L108, G4), 840 (L104, G2), 867 (L110, G5), 840 (L102, G1), 851 (L102, G1) | 3 | victory |
| 1020 | 66060289 | 66197766 | 3118 (L108, G4), 867 (L106, G3) | 1 | victory |
| 1021 | 66060290 | 66197504 | 851 (L106, G3), 840 (L110, G5), 2622 (L102, G1), 3118 (L108, G4), 867 (L102, G1), 840 (L110, G5), 851 (L106, G3), 867 (L110, G5) | 4 | victory |
| 1022 | 66060291 | 66197506 | 867 (L110, G5) | 1 | victory |
| 1023 | 66060292 | 66197762 | 851 (L106, G3), 867 (L108, G4) | 1 | victory |
| 1024 | 66060293 | 66197764 | 867 (L102, G1), 2622 (L106, G3), 867 (L110, G5), 2622 (L102, G1), 867 (L108, G4), 2622 (L102, G1) | 4 | victory |
| 1025 | 66060545 | 66196480 | 839 (L176, G3), 843 (L176, G3) | 1 | victory |
| 1026 | 66060546 | 66196482 | 843 (L176, G3), 843 (L180, G5), 869 (L174, G2) | 2 | victory |
| 1027 | 66060547 | 66196738 | 843 (L174, G2), 906 (L178, G4), 906 (L178, G4) | 2 | victory |

### 870 · Eau courante · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/eau-courante.html) and client step 1501.

| Objective | Action in the client | Source |
|---|---|---|
| 5443 | Dose the marked barrels at [22,-28]. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5443 |
| 5444 | Dose the barrels at [23,-29]. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5444 |
| 5445 | Dose the barrels at [20,-29]. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5445 |
| 5446 | Dose the barrels at [18,-29]. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5446 |
| 5447 | Return the vial to Adrienne and get the key. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5447 |
| 5448 | Open the refuge door. | [Guide](https://www.dofuspourlesnoobs.com/eau-courante.html) and client objective 5448 |

Guide reward — 1 440 773 XP. 12 740 Kamas.

Observed at `870-refuge` — 1277244 XP and 12740 kamas.

### 852 · Oogie Betty est une vilaine grincheuse · PLAYED

[Dofus pour les Noobs](https://www.dofuspourlesnoobs.com/oogie-betty-est-une-vilaine-grincheuse.html) and client step 1469.

| Objective | Action in the client | Source |
|---|---|---|
| 5333 | Take the daily assignment from Groocse and speak to Oogie Betty inside the unlocked room. | [Guide](https://www.dofuspourlesnoobs.com/oogie-betty-est-une-vilaine-grincheuse.html) and client objective 5333 |
| 5334 | Win the solo fight and receive the matching loot. | [Guide](https://www.dofuspourlesnoobs.com/oogie-betty-est-une-vilaine-grincheuse.html) and client objective 5334 |
| 5335 | Return to Groocse for payment. | [Guide](https://www.dofuspourlesnoobs.com/oogie-betty-est-une-vilaine-grincheuse.html) and client objective 5335 |

Guide reward — 1 218 525 XP. 12 740 Kamas. 3 x Kama Doré en Chocolat.

Observed at `852-fin` — 1080745 XP and 12740 kamas plus 3 gold chocolate kamas.

| Fight | Map | Board | Enemies by ID, level and grade | Rounds | Result |
|---|---|---|---|---|---|
| 1028 | 85985794 | 85985798 | 3217 (L150, G1/2/3/4/5) | 1 | victory |
