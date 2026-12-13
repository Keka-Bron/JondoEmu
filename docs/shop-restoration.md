# Native shop restoration

This feature restores the shop inside the existing DOFUS Unity client. It adds a
server-owned catalogue, the native Shopi API adapter, a local purchase confirmation,
an account ogrine wallet and durable deliveries. The shop does not open a real-money
checkout.

## Prices and catalogue provenance

The catalogue in `content/shop/catalogue.json` was reviewed against the public
[official DOFUS shop](https://store.ankama.com/fr/957-dofus/962-jeux-video) on
13 December 2026. All nine listing pages, twenty categories and all 194 product
detail pages were checked. Each article keeps its official URL, observation date,
verified prices and delivery list. Product IDs remain the official shop IDs;
delivered item IDs are independently matched against the native client data.

The server operator's selected conversion is **100 Jondo Coins per euro**. Decimal
euro strings are converted exactly to integer coins. Existing ogrine prices stay
unchanged. The ogrines credited here belong to this private server's account wallet.

| Official article | Official price | Private-server purchase |
| --- | --- | --- |
| [Archiduk](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-6276-archiduk) | €5.99 or 6,000 ogrines | 599 JC or 6,000 ogrines |
| [Lumino](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-5943-lumino) | €2.99 or 3,000 ogrines | 299 JC or 3,000 ogrines |
| [Egnos](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-17818-egnos) | €5.99 or 6,000 ogrines | 599 JC or 6,000 ogrines |
| [1,000 ogrines](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-4296-1-000-ogrines) | €2.00 | 200 JC |
| [13,000 ogrines](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-2395-13-000-ogrines) | €20.00 | 2,000 JC |
| [47,000 ogrines](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-2397-47-000-ogrines) | €60.00 | 6,000 JC |

The six observed promotions retain their displayed current and original prices.
For example, the official rounded amounts €1.80 and €3.00 are copied directly;
they are not recalculated from the advertised percentage. This is a dated
catalogue snapshot, not an automatic claim that future promotions are unchanged.

Pack contents are individual, verified deliverables. In particular:

- Colorivante #3 contains the advertised three items, without the additional
  shoulder items present in the native item-set definition.
- The autumn megapack contains all 103 individual components from its 31 sets
  and eighteen other appearances.
- The official Ailés product page explicitly records the rename from Ailocape
  to Les Duvailes in update 3.3; its real native item ID is preserved.
- Companion offers deliver their companion signs, not similarly named quest or
  collectible items. Mount offers described as appearances remain appearances.
  A mount appearance requires an equipped, ridden mount as its support; buying
  the appearance does not create an additional breeding mount.
- Account purchase limits and the verified 62/180/182/365-day binding durations
  are preserved. Permanent account bindings are represented separately.

## Compatibility is explicit

The current native client is **3.6.10.11**. It does not contain the new Bellascar,
Bellaphone, Sourcier, Otomaï appearance or Zabelle items in the December 2026
storefront. A missing component disables the entire offer. No purchase can charge
for a partial pack or a guessed substitute.

The catalogue also records unavailable official offers with a reason where the
private server cannot provide their actual service: physical merchandise,
transfers between official accounts/servers, deleted-character recovery without
a retained character, account-pseudonym selection, or recurring billing without
a cancellation/renewal interface. The standard non-recurring subscription packs
are separate products. Any DOFUS Retro entitlement included in an official pack
is outside this Unity server and is described as such.

Unavailable articles keep their real prices, source references and reasons in
the server catalogue and API for a future compatible client/content update. The
current native client filters their expired availability state out of its shop
listing. They cannot enter a payable cart. Free offers remain disabled unless
both their real contents and a bounded eligibility rule are verified.

## Payment and delivery guarantees

The native client uses its own categories, previews, article details and
confirmation controls. The `GO` payment mode in the embedded Shopi contract is
used internally for Jondo Coins; user-facing labels and prices identify JC.
`OG` continues to mean the private server's ogrines. No card payment or Ankama
payment session is created.
While local redirection is enabled, secondary links to the exact official store
host also return to this native catalogue. Unrelated external links are unchanged.

Jondo Coins retain the existing inventory item **20440**. A purchase debits the
active character belonging to the authenticated account, under the same session
turn lock as native inventory operations. Ogrines belong to the account.

Each checkout stores the currency debit, the immutable order receipt, every gift,
and any account entitlement in one SQLite transaction. Repeating the same
confirmed cart returns the stored receipt. It cannot grant or charge twice after
a timeout. A changed unpaid cart, catalogue or character requires a fresh confirmation.

Gift claims also commit the inventory insertion, pending-gift removal and claim
receipt together, before acknowledging success to the client. A disconnect can
therefore leave a pending claim or a completed claim, but cannot erase the gift
without the item. Item bindings use the stored purchase date and do not restart
when the client reconnects or retries.

All prices, item IDs, quantities and limits come from the server catalogue.
Authenticated requests cannot use another account's cart or receipt. Ogrine-only
currency packs cannot be purchased with ogrines. Unavailable deliveries, negative
quantities, unsupported payment modes, duplicate cart lines and exhausted quotas
are refused before a charge commits.

## Account services

Havre-Sac ownership is persistent and shared by the account. Kerubim and Amakna
are the free themes. New accounts start with two rooms, and purchased rooms stop
at twenty. The migration preserves every room, theme and decoration actually
saved by the old server. An already-owned theme cannot be purchased again. Native
theme-unlock items use the same entitlement store and atomic consumption path.

Purchased character slots are persistent account entitlements. Existing operator
configuration is preserved; the account limit is capped at thirty-two and is used
consistently when advertising slots, creating a character and listing heroes.

[Class](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-15869-changement-de-classe-niv-1-a-200)
and [sex](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-7806-changement-de-sexe)
potions now return the client to character selection immediately and open its
native remodeling screen. They do not create a replacement character. Potion
consumption and the pending service are committed in one database transaction;
a repeated use, stale inventory or a level outside the purchased tier spends nothing. The native
tier criterion is checked before consumption and the persisted character level
is checked again in that transaction. A pending service survives cancellation and
reconnection until valid choices are confirmed. The return happens under the
same session turn as consumption, and normal or hero entry is refused while the
service is pending. A cheaper tier therefore cannot be activated and then kept
while the character continues gaining levels. Cancelling the native editor keeps
the purchased right waiting; it neither spends another potion nor refunds one.

The server checks account and server ownership, the pending service, offline
status, active fights and hero sessions. Client-supplied change masks cannot
expand the purchased service. A sex service cannot change class. A class service
requires a different playable class present in both the current native look and
spell catalogues; numeric IDs are not assumed to be contiguous. Faces and bodies
must belong to the selected class/sex and be free or already unlocked. Both
services allow the advertised name, face and current color changes while
preserving additional saved palettes and account appearance unlocks.

Class confirmation preserves the same character ID, level, experience, kamas,
possessions, professions, achievements and scroll bonuses. Invested characteristic
points are returned to the level's available pool. Old class choices and spell
bars are cleared so normal entry builds the new class's spells; saved equipment
builds remain, with obsolete spell layouts removed. The character's Kolizéum
standing is reset. A sex change leaves characteristics and spells intact.

**Known difference from the official class service:** quest progress is preserved
for every quest, including class quests. The native catalogue has class criteria
but no reliable reset-on-class-change flag. Thirty-eight quests have a single
class requirement, while common quests also contain class checks inside
alternative branches. The implementation therefore does not delete quests merely
because their criterion mentions a class. It does not claim complete equivalence
with the official class-quest reset.

Guild and alliance potions retain their native editors. Leadership is checked
again on confirmation, so a former leader cannot consume a potion to change the
emblem after losing that permission while the editor is open.

## Isolated verification

Use the checked-in runner with an explicit directory outside the checkout and
the live installation:

```powershell
.\.github\scripts\Test-ShopIsolated.ps1 -QaRoot D:\Maintenance\QA\shop-check
```

The runner prepares a separate world database from committed `datos/world.zip`,
copies the catalogue/content and isolates application paths, build outputs,
temporary files and test results. Builds are limited to two logical processors.
It does not launch a server, deploy the PTS or write to a player's client.

The focused tests cover catalogue/template compatibility, official price
examples, complete bundle contents, refunds by rollback, concurrent duplicate
orders, wallet ownership, gift recovery, binding persistence, Havre-Sac ownership
and room limits, purchased slots, and permission changes during potion use.
Native-client and deployment observations are recorded separately from these
automated assertions; a passing unit test is not represented as an in-game test.

## Deployment

Deploy the server, `content/shop/catalogue.json` and the matching JondoFix build
together. The existing PTS integration must retain its quest, Heroes AI and
administration fixes. The public feature branch does not carry private QA ports,
accounts, credentials, native client binaries or the QA filesystem redirection.

A reverse proxy in front of HAAPI must permit the authenticated native shop
prefix, the authenticated access-token bootstrap and the two ogrine-balance endpoints. It must keep administrative and
test endpoints private. The PTS integration template includes the narrow routes
for `/json/Shop/v1/{language}/shops/DOFUS_UNITY_INGAME/`,
`/json/Ankama/v5/Account/GetAccessTokenFromAnkamaApiKey` and
`/json/Ankama/v5/Money/OgrinsAccount` / `OgrinsAmount`.
