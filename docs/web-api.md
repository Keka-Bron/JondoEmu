# Website API

What a website needs from the server: signing in with a game account, the rankings, the character sheets and,
for administrators, what the server's window does. The routes are under `/api/web/`, on the HAAPI port (8888).

The site's **backend** calls them, not the visitor's browser: no CORS header is sent. Keep the token on the
backend, or in an `HttpOnly`, `Secure`, `SameSite` cookie, and serve the site over HTTPS.

Requests and answers are JSON. Every route but `login` wants the session:

```http
Authorization: Bearer web_…
```

An error answers `{ "error": "<code>", "field": "<field at fault, if any>" }`.

| Status | Codes |
|---|---|
| 400 | `json`, `invalid`, `password-length` (3 to 32 characters), `unknown` (a field that cannot be changed), `refused` (by the mod; `message` says why) |
| 401 | `credentials` (login), `session` (none, ended or closed) |
| 403 | `role` (not an administrator), `default-password` (see [Administration](#administration)), `password` (the current one is wrong), `private` (the character hides its sheet), `inactive` and `banned` (login, once the password is right) |
| 404 | `route`, `account`, `ladder`, `character`, `player`, `game`, `mod`, `action`, `events-in-settings` |
| 405 | `method` |
| 409 | `restarting`, `own-account`, `protected-account` (an administrator's), `not-installed`, `not-running`, `unreadable-file` |
| 429 | `too-many-attempts`: five failures in a minute for an address or an account |

## Sessions

A site session is its own: signing in changes neither the launcher's token nor the game's, and a site token cannot
start a client. It ends after 24 hours without use, after seven days, or when it is closed. An account keeps its 20
newest. They are in the `WebSessions` table of `auth.db`, which holds only a hash of each token, and survive a restart.

| Route | Body | Answer |
|---|---|---|
| `POST login` | `{ login, password }` | `{ token, expiresAt, account: { id, nickname, role, admin } }` |
| `POST logout` | | Closes this session |
| `POST logout-all` | | Closes every site session of the account: `{ closed }` |
| `GET me` | | `{ account, characters: [{ id, name, breed, sex, level, serverId, look, online }] }` |

### The account

| Route | Body | Answer |
|---|---|---|
| `GET account` | | `{ login, nickname, tag, ogrines, subscriptionEnd, characters, characterLimit, nicknameAvailableAt, nicknamePrice, sessions }` |
| `POST account/password` | `{ current, password }` | `{ ok, closed }`. Ends the account's other site sessions and the launcher's; a wrong `current` answers 403 `password` and counts as a failed sign-in |
| `POST account/nickname` | `{ nickname }` | `{ quote, nickname, tag, amount, expiresAt }`: a price to confirm, in ogrines |
| `POST account/nickname/confirm` | `{ quote, amount }` | Pays and applies it: `{ nickname, tag }` |

The nickname is the launcher's [account service](account-services.md), with its rules and its error codes
(`nickname_taken`, `nickname_cooldown`…). `nicknamePrice` is absent when the shop does not sell it for ogrines.

To create an account, use `POST /api/crear-cuenta` with `{ usuario, clave, apodo }`; it answers `{ bien, motivo, activo }`.
`activo` is false when the account is created inactive.

### Inactive and banned accounts

With `"NewAccountsActive": false` in `config/server_settings.json` (true by default, applied at the next start), an account
somebody signs up for is inactive until an administrator activates it. It signs in neither on the site, nor in the
launcher, nor in the games. The accounts that already exist, the test account and the simulated players are not concerned.

A banned account, from here or with the game's `.ban`, signs in neither on the site nor in the games. Its open site
sessions answer 401 `session`.

### The visitor's address

The limit on failed sign-ins counts by address. Behind a site or a reverse proxy every visitor would have the same
one, so name those that may speak for others, by address or CIDR range:

```sh
JONDO_TRUSTED_PROXIES=172.20.0.0/16,127.0.0.1
```

The site's backend then sends the visitor's address in `X-Forwarded-For`. The header is read from the right: the first
address that is not a trusted proxy is the visitor's. Nobody is trusted by default, and only list hosts you run:
whoever is trusted can choose the address its attempts count against. This holds for every HTTP route of the server.
In Docker, publishing a port can make outside callers appear with the network's gateway address; list the site
container's own address rather than the whole range when port 8888 is published.

## Rankings

`GET ladders/{experience|achievements|koliseo|dreams}` answers
`{ total, lines: [{ rank, score, character }], mine: [...] }`: the first hundred, and apart the caller's own characters.

The characters of administrators' accounts (role 5) are left out, of `total`, `search` and `mine` too, and the others are
ranked without them. The game's own ranking window still shows them.

| Query | For | |
|---|---|---|
| `search` | all | Up to a hundred lines whose name holds this text, with their true rank |
| `hideBots` | all | 1 leaves out the characters named `Jondobot-…`, and ranks the others without them |
| `server` | experience, achievements, dreams | A server's id; every server when left out |
| `mode` | koliseo | 0 = 1v1 (default), 1 = 2v2, 2 = 3v3 |
| `breed`, `level` | koliseo | One class; one band of levels (20 for 20–29 … 200) |

`score` is `{ experience }`, `{ points }`, `{ winRate, league, rating }` or `{ dreamer, intensity, waves, turn, doneAt }`.
The experience ranking is also the one by level: `character.level` comes with each line.

## Character sheet

`GET characters/{id}` answers `{ character, titleId, ornamentId, general, equipment, ranking, statistics }`:

- `general`: `achievementPoints`, `alignment`, `guild` (with its level and emblem), `alliance`, `spouse`, `jobs: [{ id, level }]`.
- `equipment`: `items: [{ position, uid, item, effects }]`, `cosmetics` and `characteristics`. `item` is
  `{ id, name, nameId, iconId, typeId, level }`; `name` is in the language of the server's data (Spanish), and `nameId` finds
  it in the client's other languages. The server has no icons: the site must bring its own, by `iconId`.
- `ranking`: the character's place in each ranking, by the same count; an administrator's character has none.
- `statistics`: what [`.statistics`](character-statistics.md) shows. `createdAt`, `secondsPlayed`, `secondsInFight`,
  `longestFight`, `fights: [{ kind, won, lost, abandoned }]` (`Monsters`, `Players`, `Koliseo`, `Duel`, `Dream`), `streak`,
  `bestStreak`, `knockOuts`, `nemesis` and `prey` (`{ id, name, count }`), `monsters`, `damageDealt`, `damageTaken`,
  `healingDone`, the ten best `spellHits: [{ id, name, damage }]` and `weaponHits: [{ item, damage }]` (item 0 is bare hands),
  `harvested`, `crafted`, `maps`, `zaaps`. `economy` (`fightKamas`, `sales`, `salesKamas`, `purchases`, `purchasesKamas`)
  is only there for the owner's account and administrators.

The choice made in the game is kept: a tab its owner hides is left out, and a hidden sheet answers 403. The owner's
account and administrators see everything.

## Administration

Every route asks for role 5, read from the database each time. Changes are written to the activity journal.

| Route | What it does |
|---|---|
| `GET admin/metrics` | The counters of the Console page |
| `GET admin/logs?from=<lastId>` | The log lines after that one |
| `GET admin/players` | `{ players: [{ session, name, level, mapId, fighting, simulated }] }` |
| `GET admin/accounts?search=` | `{ total, accounts: [{ id, login, nickname, role, active, banned, characters, online }] }`: a hundred at most, by login, nickname or character name, without the simulated players |
| `GET admin/accounts/{id}` | `{ id, role, active, ban, account, characters }`, with `account` as in `GET account`. `ban` is absent when there is none, and `{ until }` otherwise, without `until` when it is for good |
| `POST admin/accounts/{id}/password` `{ password }` | Gives a new password and ends the sessions; not one's own (`own-account`) |
| `POST admin/accounts/{id}/nickname` `{ nickname }` | Free and without delay, with the same names refused |
| `POST admin/accounts/{id}/gift?game=wakfu` `{ item, quantity? }` | Leaves an item in the account's Gift Items window, now or for when it connects. `item` is its number or its name in any language; 409 `several-items` with `items: [{ id, name }]` when the name is of several |
| `POST admin/accounts/{id}/logout-all` | Closes the account's site sessions |
| `POST admin/accounts/{id}/activate`, `deactivate` | Lets the account sign in, or not. Deactivating ends its sessions and disconnects it from the games; not an administrator's (`protected-account`) |
| `POST admin/accounts/{id}/ban`, `unban` | Bans for good, or lifts any ban. Banning puts the account out in the same way; not an administrator's |
| `POST admin/kick` `{ session }` | Disconnects a player; the character is saved |
| `POST admin/announce` `{ text }` | A line in every player's chat (200 characters) |
| `GET admin/challenges?language=` | Wakfu: `{ territories: [{ id, name, world, challenges: [{ id, name, minLevel, maxLevel, running }] }] }`, the environmental quests that each territory can have |
| `POST admin/challenges` `{ territory, challenge }` | Begins one of them there now; the one there was ends |
| `GET`, `PATCH admin/events` | The yearly events, Osavora and the event monsters; at once |
| `GET`, `PATCH admin/settings` | The Settings page: `{ values, limits, restartNeeded }` |
| `GET`, `PATCH admin/mods` | `serverMods` and `clientMods`: the active ones, in load order; each says its `games`, with the keys of `admin/games` |
| `GET`, `PATCH admin/mods/{id}/settings` | A package's fields, values and status (`?language=`) |
| `POST admin/mods/{id}/actions/{key}` | A button of its settings |
| `GET admin/games` | The games this installation has |
| `POST admin/restart` `{ seconds? }` | Tells the players and restarts: 60 seconds with players, 3 without, or 3 to 600 |
| `POST admin/shutdown` | Stops the server |

`PATCH` names only what changes, for example `{ "ExperienceBonusPercent": 100 }` or `{ "kwismas": "On" }` (`Auto`, `On`,
`Off`). A value out of its limits is refused and nothing is saved. Settings count from the next start; `restartNeeded`
says whether some are waiting.

The three routes of `mods` take `?game=` too, and then show the mods of that game with its settings: `GET admin/mods?game=wakfu`. A list changed so
leaves the mods of the other games as they were. Those of `flash`, `wakfu` and this server's own version are in this server; for the other Unity
version they are its server's, read the next time it starts. Without `?game=`, all that this server has.

`events` and `settings` take `?game=` with a key of `admin/games`. For `flash` and `wakfu`, the settings count at once,
hold their events too, and values out of limits are brought within them.

The routes of [the F10 window](live-character-admin.md) (`/api/personaje`, `/api/rol`, `/api/carcel`…) also take an
administrator's site token, in the `token` field of their body as before.

> The test account `keka` / `test` is an administrator with a public password. Until it is changed these routes answer it
> only from the server's own machine; from anywhere else, 403 `default-password`. Change it, or lower its role, before the
> site can be reached from outside.
