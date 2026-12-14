# Turn clock for ordinary and administrator accounts (14 December 2026)

## What was checked

Whether a character's turn length depends on the account's role. Two characters of the
same level (30) and the same base AP/MP (6/3), one on an account with the ordinary player
role and one on an administrator account, each attacked a monster group on a server not
started for the test harness. The fights ran over authenticated game sockets through the
headless client (character selection, world entry, attack, placement, turn start, turn
expiry), so the server's real fight handlers produced every frame. No rendered client
fight was recorded.

## Result

| Account role | Level | Base AP/MP | jzc f2 | Turn expired after |
| --- | ---: | --- | ---: | ---: |
| ordinary player | 30 | 6 / 3 | 400 | 40.0 s |
| administrator | 30 | 6 / 3 | 400 | 40.0 s |

- Both turns expired server-side after 40 seconds. `FightHandler.TurnDeciseconds` has no
  role-specific branch.
- Ending a turn early carried half of the time left for both roles: the jyt carried it in
  its f1 and the next jzc in its f4, on top of the same f2.

## Turn rules this server applies

- A character's turn in an ordinary fight is the official allowance (15 s, plus 1 s per AP
  and MP at fight entry, plus 1 s per 20 levels up to 10 s, plus 15 s in PvM) or 40 s,
  whichever is longer (`FightHandler.NormalPlayerTurnDeciseconds`). Level 30 with 6 AP and
  3 MP in PvM gives exactly 40 s, which matches the table above.
- Half of the unused time is carried, and a turn never goes beyond 90 s with carried time
  included (`FightProtocol.MaxTurnDeciseconds`).
- Explicit fight rules keep their own turns: 90 s in a dream, 600 s in the guided
  tutorial's Puch celestial fight. Monsters play 29 s and summons 15 s. A server started
  for the test harness gives characters one hour.

These rules are covered by `TurnTimeTests` and `TurnClockWireTests`.
