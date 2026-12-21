# Kwismas Island quest validation

The first 19 completions used a separate local client at level 189 on 20 December 2026. [Further runs](#additional-client-runs) cover more levels and include individual assignment payouts. Each section uses the live quest log and the persisted completion bit. The guide links describe the route. Objective IDs, items, native reward tables and reply IDs came from the supplied 3.6 client data.

The 79 IDs in client category 26 are now covered. Ten entries were already recorded on the base branch. The first 19 and the additional 50 bring the total to 79. This count includes the separate, mutually exclusive assignment IDs. It measures completion and payout coverage. Inferred dialogue links, seasonal timing, party behavior and reward distributions still have the limits described below.

## Test setup and limits for the first 19 completions

- I took Hector’s boat, opened 878 on arrival and spoke with Léo. The daily star advanced 5318. I left quest 878 active during the first 19 completions and finished it in the [six-star run](#stars-and-island-quests). The [specific walkthrough](https://www.dofuspourlesnoobs.com/les-eacutetoiles-de-nowel.html) and [Dofuserie](https://www.dofuserie.com/quetes/les-etoiles-de-nowel/) support automatic first arrival. The area overview also contains a contrary note. I did not test a character returning the next year.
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

## Additional client runs

This log covers 50 additional quests on 20 December 2026. A separate local client, a private server and a test character were used. A row requires both a completed quest in the saved journal and a local screenshot. Each numbered assignment is a native quest ID. The character can hold only one order at a time.

### Dungeon assignments

[Joyeux Nowel](https://www.dofuspourlesnoobs.com/joyeux-nowel.html) and [Préparatifs de Nowel](https://www.dofuspourlesnoobs.com/preacuteparatifs-de-nowel.html) use the same conversation with Félix on map 88082199. Each row starts with a new assignment or an exchange in the client. The first objective is a dungeon boss victory. Three-objective rows include a separate visit before the hand-in. The last objective is the crate delivery.

I used the local test clock between daily runs and to check the two-hour exchange, set the test level to reach each bracket and used map travel to reach the rooms. I clicked the monster groups and cast spells in the client. Combat used high attributes, assisted positioning and turn advancement. These tests cover quest credit and payouts. They do not measure difficulty or verify every dungeon room or route.

The amounts below are changes at hand-in only. They include simultaneous quest rewards such as 890. Fight loot and XP are excluded. The first delivery was an exchanged order. It and the next assignment originally selected the same boss, so exchanges now exclude the outgoing boss across both pools.

| Quest | Level at fight | Boss | Room / board | Rounds | Objectives in order | XP | Kamas | Added items (ID × quantity) |
|---|---|---|---|---|---|---|---|---|
| 495 | 47 | Bouftou Royal (147) | 121374211 / 121374216 | 2 | 3533, 3534 | 157,951 | 2,960 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 496 | 47 | Tournesol Affamé (799) | 190318592 / 190318598 | 2 | 3535, 3536 | 75,675 | 1,560 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 497 | 47 | Mob l'Éponge (928) | 193729536 / 193729543 | 2 | 3537, 3538 | 75,675 | 1,560 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 498 | 47 | Batofu (800) | 96209922 / 96211978 | 2 | 3539, 3540 | 187,920 | 4,760 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 499 | 77 | Shin Larve (457) | 96998917 / 96998927 | 2 | 3541, 3542 | 448,283 | 6,960 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 500 | 47 | Scarabosse Doré (797) | 94115840 / 94115846 | 4 | 3543, 3544 | 187,920 | 4,760 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 501 | 77 | Bworkette (792) | 104596995 / 104597001 | 2 | 3545, 3546 | 448,283 | 6,960 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 502 | 77 | Corailleur Magistral (1027) | 5242886 / 5376005 | 2 | 3547, 3548 | 448,283 | 6,960 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 503 | 77 | Craqueleur Légendaire (669) | 106960896 / 106960908 | 2 | 3549, 3550 | 541,349 | 12,560 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 504 | 105 | Meulou (232) | 155718656 / 155718662 | 2 | 3551, 3552 | 1,127,666 | 23,960 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 505 | 105 | Abraknyde Ancestral (173) | 149688320 / 149688324 | 2 | 3553, 3554 | 1,060,306 | 19,760 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 506 | 105 | Dragon Cochon (113) | 72361984 / 72361988 | 2 | 3555, 3556 | 1,127,666 | 23,960 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 507 | 105 | Koulosse (670) | 107227136 / 107220996 | 1 | 3557, 3558 | 1,127,666 | 23,960 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 508 | 77 | Gourlo le Terrible (1051) | 22284290 / 22284296 | 7 | 3559, 3560 | 541,349 | 12,560 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 509 | 135 | Blop Multicolore Royal (1188) | 166990850 / 166990856 | 2 | 3561, 3562 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 510 | 135 | Crocabulia (854) | 198972416 / 198972422 | 2 | 3563, 3564 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 511 | 135 | Tanukouï San (6218) | 208932864 / 208932870 | 9 | 3565, 3566 | 2,078,011 | 38,960 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 512 | 105 | Maître Corbac (289) | 159125512 / 159125516 | 2 | 3567, 3568 | 1,165,452 | 28,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 513 | 135 | Minotoror (121) | 34473474 / 34346248 | 2 | 3569, 3570 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 514 | 135 | Royalmouth (2854) | 55053312 / 55054342 | 2 | 3571, 3572 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 515 | 135 | Skeunk (780) | 107485184 / 107485188 | 2 | 3573, 3574 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 516 | 105 | Silf le Rasboul Majeur (1071) | 22809602 / 22810630 | 7 | 3575, 3576 | 1,165,452 | 28,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 517 | 166 | Tynril Perfide (1086) | 89392130 / 89394182 | 2 | 3577, 3578 | 3,205,182 | 44,760 | 12151 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 518 | 135 | Tofu Royal (382) | 96209926 / 96211980 | 2 | 3579, 3580 | 1,974,893 | 33,560 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 519 | 189 | Ougah (1159) | 182192129 / 182192135 | 2 | 3581, 3582 | 4,987,690 | 79,760 | 12152 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 520 | 189 | Bworker (478) | 104333827 / 104337927 | 2 | 3583, 3584 | 4,469,344 | 57,560 | 12152 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 521 | 166 | Chêne Mou (257) | 149427200 / 149427204 | 2 | 3585, 3586 | 3,205,182 | 44,760 | 12152 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 522 | 189 | Minotot (827) | 34472450 / 34346246 | 2 | 3587, 3588 | 4,469,344 | 57,560 | 12152 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 523 | 189 | Kimbo (1045) | 21497858 / 21499910 | 4 | 3589, 3590 | 4,469,344 | 57,560 | 12152 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 881 | 47 | Scarabosse Doré (797) | 94115840 / 94115846 | 3 | 5368, 5369, 5370 | 187,920 | 4,760 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 882 | 47 | Coffre des Forgerons (252) | 87296515 / 87298571 | 2 | 5371, 5372 | 187,920 | 4,760 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 883 | 77 | Mantiscore (4621) | 174330368 / 174330372 | 2 | 5373, 5374 | 573,772 | 15,960 | 12150 × 1, 12838 × 4, 13009 × 1, 27736 × 1 |
| 884 | 166 | Founoroshi (6249) | 208408576 / 208408582 | 7 | 5375, 5376 | 3,205,182 | 44,760 | 12150 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 885 | 166 | Mansot Royal (2848) | 56102912 / 56102916 | 10 | 5377, 5378 | 3,205,182 | 44,760 | 12150 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 886 | 189 | Grolloum (2942) | 57938689 / 57938435 | 9 | 5379, 5380 | 4,987,690 | 79,760 | 12150 × 1, 12840 × 4, 13009 × 1, 27736 × 1 |
| 887 | 106 | Dragon Cochon (113) | 72361984 / 72361988 | 2 | 5381, 5382, 5383 | 1,146,096 | 23,960 | 12151 × 1, 12839 × 4, 13009 × 1, 27736 × 1 |
| 888 | 187 | Chêne Mou (257) | 149427200 / 149427204 | 2 | 5384, 5385, 5386 | 4,097,348 | 44,760 | 12152 × 1, 12840 × 4, 12870 × 1, 13009 × 1, 27736 × 1 |

For 516, the first two attempts ended in defeat. The successful run used the Baguette Larvesque. The AP loss attempts triggered Rasage, the boss cast Hololole and the character used Concentration. The fight ended on round 7. See [JeuxOnline](https://dofus.jeuxonline.info/article/13865/goulet-rasboul).

### Daily quest and stars

- **890** · [Un peu de tonus](https://www.dofuspourlesnoobs.com/un-peu-de-tonus.html). Objective 5456 completed with the first hand-in (500). The daily reward included one item 13009. Further deliveries on separate test days also gave one.
- **876** · [L’Étoile des Donjons](https://www.dofuspourlesnoobs.com/lrsquoeacutetoile-des-donjons.html). Three fixed hand-ins, 881, 887 and 888, advanced objectives 5387 through 5389 one at a time. The star (12870) arrived with 888. The earlier exchanged mission 500 did not count.
- **857** · [Oranges pressées](https://www.dofuspourlesnoobs.com/oranges-presseacutees.html). The time limit expired once without a point. The client then completed 20 runs of 5451–5453 through the three checkpoints. The first successful lap at level 105 added 185,412 XP, one 12839 and one point (12879). The optional ghost routes and bonuses were not verified.
- **874** · [L’Étoile des Glutins Farceurs](https://www.dofuspourlesnoobs.com/lrsquoeacutetoile-des-glutins-farceurs.html). Reply 11805 at Glubrik consumed all 20 points for objective 5454. The character gained item 12867, no XP or kamas. Objective 5321 of 878 advanced.

### Additional combat checks

For 515, the Poupée Affamée consumed summons and recovered health. A single Iop could not sustain enough summons for the explosion. On a second attempt the test character used a temporary 3,500 push damage bonus. Intimidation caused a wall collision for 2,200 damage. The normal win, crate and reward checks ran. The bonus exists only in the private test fixture.

For 511 I displaced the Tanukis off their glyphs and checked that state 3505 cleared before dealing damage. For 514 a first push against another monster caused an immediate defeat. The repeat used an empty landing line. See the [Tanukouï San](https://dofus.jeuxonline.info/article/14901/atelier-tanukoui-san) and [Royalmouth](https://www.dofuspourlesnoobs.com/serre-du-royalmouth.html) guides.

For 884, one fire went out on round 5 and relit on round 13 in a failed run. In the successful fight I gave the test character a 12 MP maximum and used assisted positioning before walking onto the water and fire glyphs in the client. All eight fires had states 1902 and 1882 on round 5. The boss lost state 56 on round 6 and the character dealt 6,100 damage. See [Founoroshi](https://lemondedesdouze.fr/quetes/guide.php?slug=fabrique-de-foux-d-artifice).

For 885 I used Cawotte Savouweuse. After a failed attempt to keep the summon alive, I used assisted placement to leave its glyph under the boss. The Mansot swapped positions with the injured character. A heal of 3,216 triggered effect 952 on state 56, and Concentration then dealt 12,200. The interaction matches [JeuxOnline](https://dofus.jeuxonline.info/article/13451/excavation-mansot-royal) and [Lomitall’s solo run](https://www.youtube.com/watch?v=ykuwygpgBSg). For 517 the character used Concentration, Épée Divine, Ferveur and Couperet against the four Tynrils.

For 523, two attempts ended in defeat. On the winning run the character killed the three accompanying monsters, hit the Kimbo with earth, and used assisted placement on opposite cell parities. The Disciple cast 1073. Starting on glyph 1078 applied state 4273 to the boss, and the next earth hit dealt 10,000 damage on turn four. See [Canopée du Kimbo](https://www.dofuspourlesnoobs.com/canopeacutee-du-kimbo.html).

For 886, after moving away from Grolloum I saw Cycle (2403) revive monster 2932, followed by Gelée blanche (2401). Killing the revived monster next to Grolloum applied effect 952 on state 56. The next hit killed Grolloum for 15,000 on round 9. See [La Mine de Sakaï](https://dofus.jeuxonline.info/article/13897/mine-sakai).

### Stars and island quests

The follow-up runs used the same private environment and boosted combat stats. Travel between maps and access to dungeon rooms were assisted. Test materials, temporary skill levels, equipment and the local quest clock were available. NPC choices, interactive objects, fights, objective transitions and payouts ran through the game. The prison run used 39 simulated participants and one client. I did not verify synchronization between 40 independent clients.

**[879](https://www.dofuspourlesnoobs.com/bien-lubrifier-pour-mieux-tirer.html)**. I started both quests with Gas Pawd, gathered ten parts from six Glutin fights, and returned to Glutilitayr. Balt Azaw took the eight munitions collected from eight separate maps. I supplied fifty Poissons Panés as test materials, used the press in the workshop and gave him the oil. The final exchange credited 2,947,271 XP and 39,481 kamas. Items gained by ID and quantity — none.

**[880](https://www.dofuspourlesnoobs.com/go-pardi.html) and [872](https://www.dofuspourlesnoobs.com/lrsquoeacutetoile-des-was-mages.html)**. I abandoned the first two attempts and rejoined through Mel Chiow after reconnecting. On the winning attempt, with assisted positioning, Mel Chiow summoned Balt Azaw on round 4. Balt summoned Gas Pawd on round 7. Gas removed state 56 on round 9 with spell 3107. Both summons played automatically. The next hit killed G.O. Vans for 4,500. Both quests were still active after victory. Speaking with Mel Chiow awarded the star and finished both quests. The final exchange credited 2,947,271 XP and 39,481 kamas. Items gained by ID and quantity — 12865 × 1.

**[878](https://www.dofuspourlesnoobs.com/les-eacutetoiles-de-nowel.html)**. The character accumulated all six stars across the workshop, Grincheux, dungeon orders, Glutin race, Was Mages and Sapik routes. I used a key at Hector's entrance, moved to the final room, killed Sapik, and claimed the last star at the exit. Léo removed one of each item 12865 to 12870 and handed over the caged Hurledent. The final exchange credited 5,894,543 XP and 78,962 kamas. Items gained by ID and quantity — 12971 × 1.

**[2052](https://www.dofuspourlesnoobs.com/groocse-se-fait-sonner-les-cloches.html)**. I retrieved the letter in the first room of Papa Nowel’s dungeon, took the key from the cart, unlocked the house and collected the upstairs bottle. I set the test character’s Handyman job to level 10 and supplied the raw materials and cord. I crafted item 20436 at the workbench, closed the interface, lit it in the cemetery, and handed in 20437 and 11310. I delivered the amulet and followed the six alternating conversations. The final exchange credited 4,322,983 XP and 56,056 kamas. Items gained by ID and quantity — 12839 × 5, 27735 × 2.

**[2053](https://www.dofuspourlesnoobs.com/mon-beau-sapik.html)**. I paid Gomor 1,000 kamas and supplied the five sets of fireworks as test materials. Zézette took the wood and fireworks. The decoration crate remained in the bag after the lower table and the stack of boxes. Clicking the box on the side table consumed it. Groocse then offered the meal quest. The final exchange credited 2,161,491 XP and 25,480 kamas. Items gained by ID and quantity — 12839 × 5, 27735 × 5.

**[2054](https://www.dofuspourlesnoobs.com/petit-repas-de-nowel.html)**. A seasonal mount replaced the Crapeur in the first ambush. I reset the unfinished quest on the test character before its payout, excluded quest groups from seasonal replacements and restarted through Groocse. Five different trees yielded five leaves. I won both fights with the expected groups (2869, 2865, 2866 and 2867, 2868). Groocse took the five ingredient stacks supplied as test materials. The fifth storage location consumed all five leaves. The final exchange credited 2,161,491 XP and 25,480 kamas. Items gained by ID and quantity — 12840 × 5, 27736 × 5.

**[2055](https://www.dofuspourlesnoobs.com/groocse-vous-souhaite-un-joyeux-nowel.html)**. I invited the two workshop NPCs before Gas Pawd, spoke with Groocse and Larmey, and went through the same door to the decorated house. I won the fight against the chief and four troublemakers solo. Each of the nine guests consumed one gift. Chef Gludotek was the last guest and handed over the collective present. I then gave it to Groocse. The final exchange credited 2,161,491 XP and 25,480 kamas. Items gained by ID and quantity — 20699 × 1, 27736 × 1.

**[712](https://www.dofuspourlesnoobs.com/esprit-de-nowel.html)**. I used one game client plus 39 synthetic server sessions on the other plates. With no hat on cell 277 the gate stayed closed. Equipping the hat alongside the cape and stepping off and back opened it. The test account already knew emote 56 through its administrator role and carried a Joli cadeau de Nowel. Entering the inner room started the quest. Clicking the frozen present awarded the candy, key, superb present and a second chocolate package. Clicking again and re-entering gave no additional reward. The random pool is limited to the two examples documented by DPLN. The private test fixture is excluded from the patch. The final exchange credited 906,852 XP and 0 kamas. Items gained by ID and quantity — 12152 × 1, 12205 × 1, 12817 × 1, 27736 × 1.
