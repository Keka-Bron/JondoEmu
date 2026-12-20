# Vulkania quest validation

## Native runs on 20 December 2026

The starting register contained 29 of the 60 quests in category 29. Six new entries bring it to 35/60. The World Quests category stays at 145/145.

A separate, muted launcher and game client used a private local server, test character and database. QA travel moved the character between maps. Dialogue choices, combat spell casts and reward claims went through the client. The test tools assisted with positioning, turns and combat stats. No quest completion, reward or kill count was assigned by a test command. The runs measure objective credit and payouts. They do not measure encounter difficulty.

| Quest | What the client did | Level at hand-in | XP gained | Kamas gained | Items received |
| --- | --- | ---: | ---: | ---: | --- |
| 927 · Kilukru pour amateur | At level 92, defeated 15 Krokilles crues novices (3165) and reported to Elmouth Arde. | 92 | 272,697 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 929 · Kilukru pour expert | Defeated 15 Krokilles crues vénérables (3167) in the crater, then reported to Elmouth Arde. | 185 | 1,501,843 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 933 · Gare aux krokilles vénérables | Collected five of each blood sample (13309–13313) in combat and handed all 25 to Elmouth Arde. | 185 | 1,501,843 | 0 | 1 Kolanton (13218), 1 Lantamaï scarf (13219) |
| 738 · Le Safari des âmes hygdales | Delivered souls 3183 and 3187, then 3184–3186. The first hand-in paid nothing and kept 739 unavailable. | 183 | 5,323,499 | 47,920 | — |
| 739 · Le Safari des âmes andalires | Left the conversation after 738, returned, accepted the next hunt and delivered souls 3188–3192. | 184 | 9,667,007 | 101,920 | — |
| 740 · Le Safari des âmes nésiques | Delivered souls 3193–3197 using the reply without shards. All five stones left the inventory. | 184 | 11,002,011 | 175,920 | — |

The table shows character XP, currency and inventory changes across each turn-in. Fight loot and achievement claims are excluded. The quest XP uses the level at hand-in, the catalogue step ratios and the server's 5% character bonus. The amount displayed by a level 200 guide can differ.

### Clan tasks

The test character obtained the passport (724) and joined Lantamaï (935). The flag interaction used the server's normal element handler through the test harness. Elmouth Arde offered both expert hunts from the task list on map 76286989. A lost fight did not credit the objective. Before reporting, the client had both turn-ins available, 15 kills, five of each sample and no Kolantons. The first reply left the second task active. The second consumed the samples and brought the balance to two Kolantons. The first runs at level 183 paid 1,460,428 XP apiece and exposed the missing scarf. The character was then set to level 92 to play 927 in the novice crater. The reply granted the Lantamaï scarf and no Kohrog scarf.

The table reports the corrected expert hand-ins. The private server loaded the updated dialogues. Its running binary predated the repeatability change, so the QA character forgot just 929 and 933 before accepting both again at level 185. For the replay the harness prepared monster groups in the crater and forest. The client fought all 15 raw Krokilles and collected all 25 samples again. Each hand-in increased both the Kolanton count (3 → 4 → 5) and the Lantamaï scarf count (1 → 2 → 3). The Kohrog scarf count stayed at zero. The rebuilt server's integration tests check immediate reacceptance without a reset. The server-wide competition and changing clans were outside this run.

[Independent check of kills and scarf](https://guidedofus.com/v2/kilukru-pour-touristeamateurspecialisteexpert) · [Crater hunt guide](https://www.dofuspourlesnoobs.com/kilukru-pour-touristeamateurspeacutecialisteexpert.html) · [Blood sample guide](https://www.dofuspourlesnoobs.com/gare-aux-krokilles-juveacutenilesnovicesmaturesveacuteneacuterables.html) · [Vulkania activities](https://www.dofuspourlesnoobs.com/vulkania.html)

### Nevark and the Dokille

The character completed prerequisites 742 and 746 with 30 prepared tongues, then replayed 737 for 1,059,581 XP and 13,920 kamas. These previously recorded quests add no coverage. The [Safari guide](https://www.dofuspourlesnoobs.com/le-safari-des-acircmes.html) allows acquiring filled stones through trade. QA supplied one filled stone per required monster. The client accepted and delivered each tier to Nevark on map 76288008. Wild archmonster spawning, capture and marketplace transactions were outside this run.

Quest 740 unlocked achievement 980, Trophée de chasse. Claiming it in the rewards window granted one Dokille (10907), 4,231,542 XP and 43,980 kamas. The Dokille count changed from zero to one. The bonus for turning in twenty shards was tested separately in the dialogue handler.

## Server checks outside the played count

- Both clan leaders accept expert tasks. Level boundaries 50/51, 100/101 and 150/151 select the matching crater tier. Fourteen kills or four samples of one type leave the reward unpaid.
- Nevark accepts partial deliveries. The last tier supports saves with five previously delivered souls. With all twenty shards the bonus is five giant stones (9690), one Ga Pa rune (1557) and one Ga Pme rune (1558).
- Cortek's two hero quests (731 and 924) each accept either of the two corresponding complete boss pairs in a single victory. Mixed pairs, losses and separate kills give no credit. The tests verify learned emotes and persisted completion. [Hero guide](https://www.dofuspourlesnoobs.com/ecirctre-un-heacuteros--question-dattitude.html) · [Second hero guide](https://www.dofuspourlesnoobs.com/devenir-un-heacuteros--question-dhabitude.html)
- Malikila's four choices (921, 922, 732 and 923) lead to boss rooms, with a different token payout for each exit. Tests inject fight results, verify the exit association and check the shared 07:00 reset. The direct links to boss rooms are a partial implementation. The cooperative puzzle, preceding rooms and a native boss playthrough remain outstanding. [Grozilla and Grasmera guide](https://www.dofuspourlesnoobs.com/grozilla-et-grasmera.html)
- For [Prise de sang](https://www.dofuspourlesnoobs.com/prise-de-sang.html) (1566), the monster catalogue already defines 25% serum rolls and one guaranteed blood sample per eligible boss. Removing duplicate quest rolls preserves the level, quantity and arena restrictions in those rows. This quest still needs a native playthrough.

## Remaining coverage

The 25 unplayed quests are grouped below by the next dependency to verify. Only a completed client run moves an entry into the played register.

| Quest IDs | Count | Next check |
| --- | ---: | --- |
| 726–730 | 5 | Restore the [shell collection](https://www.dofuspourlesnoobs.com/cueillette-de-coquillages-pour-touristeamateurspeacutecialisteexpert.html) for the four level brackets. The activity lasts 15 minutes. A score of 40 passes the bracket quest, while [80 earns the passport stamp](https://www.dofuspourlesnoobs.com/cueillette-estivale.html). |
| 747–758, 936 | 13 | With the stamp from 726 and the other passport tasks complete, [start the investigation](https://www.dofuspourlesnoobs.com/une-enquecircte-alambiqueacutee---investigation.html) with Régisse. Check all five sample quests (751–755) before the analysis and subsequent story branches. |
| 731, 732, 921–924, 1566 | 7 | Verify the full lair route, each difficulty, emote rewards, daily lock and blood collection on eligible monsters. |
