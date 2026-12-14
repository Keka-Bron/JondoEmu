# Bourse aux Kamas et Ogrines — private market (2026-12-14)

The **native** Unity client uses its own Bourse aux Kamas (BaK) panel.
The earlier server returned `{}` to `/json/Dofus/v3/Bak/*` and an
empty `BakApiKeyEvent`; categories, market rates, and offers could not load.

## Implementation

- **Authenticated private HAAPI:** list market offers, current directions
  (best bid/ask), rolling 7-day volume-weighted reference, daily 30/90-day
  history, account bids, completed purchases, create/cancel, Kama escrow buffer,
  deposit/withdraw. All calls are bound to a verified launcher token. Supplying
  another account ID never authenticates as that account.
- **No invented official rates:** buy/sell directions come from funded player
  orders and daily history/average from completed sales. An empty market shows
  zero and honestly explains that there have been no transactions.
- **Native order submission:** 3.6.10.10's game-socket `lrm` request is
  handled under the authenticated player session's existing packet turn.
  Verified actions 3 (create Kama offer), 4 (create Ogrine offer) and
  6 (instant purchase of Ogrines) are supported; unverified native actions are
  ignored safely rather than guessed. Kama offers and immediate buyOG spend
  the character's own game balance atomically with the order/sale transaction;
  the new committed balance is transmitted as `KamasUpdateEvent` and stale
  sessions are closed on delivery failure. HTTP clients continue spending
  from their already funded BaK Kama buffer.
- **Escrow:** one active offer per account/world/direction. Ogrines must be
  tradeable (not linked); Kamas and Ogrines are debited exactly once when
  creating a funded offer. Matching is best-rate then time; partial fills,
  self-match prevention, and atomic cross-account delivery are enforced.
- **Refunds and linked Ogrines:** cancel refunds only unfilled escrow; retries
  never refund twice. Ogrines obtained by BaK purchases are linked to account
  and expire after 90 days; native Shop and account-service purchases consume
  the earliest-expiring linked lots first. BaK-linked lots are not resellable.
  The purchase-receipt retry window is 60 seconds; another identical intended
  purchase during that minute returns the receipt rather than charging again.
- **In-game links:** the native BaK's `Voir le cours de l'ogrine` and
  `ma banque` buttons open two styled, account-bound panels inside Dofus
  instead of opening the official dofus.com browser. They show actual private
  rates with history, buffer, personal offers, and two-step cancel confirmation.
  They do not redirect arbitrary domains, query tokens or external payments.

## Native QA evidence (all under a marked, isolated Windows desktop + SQLite)

- Native Shop now displays the 21 sections and 203-item catalog (182 active),
  with art, prices and details. A real QA character bought the **Pack Encre
  et Papier** for 999 Jondo Coins, received five gifts in the game's original
  `Achats / Codes / Cadeaux` screen and used `Tout récupérer` to deliver
  the inventory items. The same character then bought 1,000 Ogrines for
  200 Jondo Coins; all prices, orders and wallet changes were verified in
  the private SQLite ledger.
- Native BaK created an Ogrine listing of 1,000 Ogrines at 650 K/OG and
  escrowed the purchased Ogrines. The game used `lrm` action4, not an
  HTTP CreateBid POST. Capture of action3 (Kama listing) and action6
  (instant Ogrine buy) informs the native socket handler.
- Real Unity screenshots captured of the working authenticated market history
  and local bank pages, including live rate 650 K/OG and personal offer #1
  with two-step cancellation. Screenshots are QA artifacts, not proof of
  deployment to real public PTS.
- Isolated economy/Shop regression tests, transport authentication tests,
  history and game-wire schema tests passed. Build separately for the PTS
  branch; native Kama debit and direct-match rules still require their own
  fresh pass after the latest corrections.

## Final release gate (do not skip)

1. Build and run the complete authenticated PTS integration from one committed
   source while preserving all protected quest, Heroes, permissions and
   launcher files. Never copy a QA server/client DLL to the real PTS.
2. Run native in-game tests of character-funded Kamas and a two-account match,
   including receipt, partial fill, cancellation and money transfer, as
   applicable. If two accounts were not exercised, disclose the gap.
3. Build the Windows client/launcher and publish only after verifying the
   backup, data migration, HAAPI/Nginx allowlist (including `Rate/GetHistory`),
   server restart, health probe and rollback path. Do not mix the isolated
   QA HTTP instrumentation and extra client UI-debug patches into production.
4. The private-market rates are **not** official Ankama live exchange rates.
   No real-money transactions or remote Ankama wallets are integrated.

## Test command

```powershell
.\.github\scripts\Test-ShopIsolated.ps1 -QaRoot D:\DofusInfinite\Maintenance\QA\bak-native-extended-20261214 -Filter 'FullyQualifiedName~BakExchangeTests|FullyQualifiedName~BakNativePacketTests'
```
