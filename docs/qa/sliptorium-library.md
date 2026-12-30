# Sliptorium and the Rikiki Wand

On 30 December 2026 the isolated, muted 1.94.3 client showed all three completion banners for quest 3277. The tracker counts it once. The Schnek Cave (3093) started on all three journals and remains in progress.

## Reproduction and checks

* Alizane, Belliane and Liorane defeated the Nun at Stasis 2 in QA323 and QA325. The piano led to the library. On the second run the boss footprint and health bar appeared but its sprite was missing. This rendering issue remains open.
* In QA326 the client sent action 1 to borrow and 2 to read. In QA327 Alizane spent 150 powder on three stacks, placed one on a wrong tile, recovered it and completed the puzzle. In the QA328 replay, frames 2–5 show the purchase, A/E/N tiles, lever from M, revealed chest and account item 21598. The test suite also checks players from other copies and repeated cells. Four independent connections have not been tested together.
* The previous dialogue ended the quest on 9683 before the final choice and left the next quest tied to an unrelated exit reply. The installed dialogue 3825 requires the wand and a running quest for 9684. In QA328 frames 9–15 the party accepted the trip, finished 3277 and received 3093. At the holes (1118, 9, -160), frames 26–27 show the action and entry into world 1119. All three journals recorded 6919.

## Assistance and evidence

The QA clone used adjusted levels (81 and 180), supplied powder, staff travel between distant locations and saved checkpoints. After the server rebuild the harness restored the already defeated boss flag for the library checkpoint. The game prevents regrouping inside the dungeon, so Alizane solved the book variant alone and regrouped outside for the hand-in. No quest completion or wand was injected. Frames and database snapshots stay local.

The [MethodWakfu walkthrough](https://methodwakfu.com/quetes/principales/zinit-premiere-partie/) describes the book and player variants. The installed client supplied the cells, actions and dialogue conditions. Targeted searches of Wakfuli, the forum and YouTube did not independently verify every interaction.
