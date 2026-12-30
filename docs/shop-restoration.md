# Native shop restoration

This feature restores the shop inside the existing DOFUS Unity client. It adds a
server-owned catalogue, the native Shopi API adapter, a local purchase confirmation,
an account ogrine wallet and durable deliveries. The shop does not open a real-money
checkout.

## Jondo cosmetic selection for 3.6

The 188 offers with keys starting with `jondo_cosmetic_` are a local selection.
Their names, item IDs, icons and appearance types come from the 3.6.10.11 item
templates, French client text and cosmetic registry. The DofusDB links identify
the items. They do not document official sale dates or prices.

| Appearance | Offers | Jondo Coins | Ogrines |
|---|---:|---:|---:|
| Petsmount | 103 | 599 | 6,000 |
| Pet | 61 | 299 | 3,000 |
| Shield | 24 | 199 | 2,000 |

Mount prices follow Egnos, Loubar and Ulcerf. Pet prices follow Chienchien Roux
and Pandauge. Shields use a lower local estimate. The local coin field is
mutually exclusive with official euro prices. Each offer delivers one appearance.

Keep category IDs within signed 16-bit range for the Unity 3.6 category request.
The native image loader inserts a size before the first literal PNG extension.
For 118 articles the Ankama item CDN provides sized images. The remaining 70
use a 128 px DofusDB icon with the path extension encoded and a disposable
query suffix so the client leaves the filename intact. JondoFix centers these
icons at native size. The tile and carousel preserve the aspect ratio.

Authenticated browsing reuses serialized public pages on the same catalogue
snapshot. A reload replaces this cache. Timed catalogues, searches, balances,
cart operations and purchases bypass it.

## Jondo shop expansion for 3.6

The 247 additional offers use the prefix `jondo_style_`. The 3.6 item database,
cosmetics registry and French translations establish the available appearances.
An item entry alone cannot establish that it was sold on a particular date.

| Category | New offers | Ogrines | Pricing basis |
|---|---:|---:|---|
| Attitudes | 20 | 4,000–5,000 | Nine historical prices, eleven local estimates |
| Mount harnesses | 99 | 3,000 | Dragodinde Neutro |
| Wings | 32 | 4,000 | Feuilles d'automne |
| Shoulder pieces | 93 | 2,000 | Épaulières du messager |
| Class packs | 3 | 10,000 | Eight-item local selections using the lower class-pack tier |

[DofusPourLesNoobs](https://www.dofuspourlesnoobs.com/attitudes.html) lists
Écrire at 4,000 ogrines, Téméraire, Criminel, Richissime, Explosif and Intemporel
at 4,500, and Balistique, Sylvestre and Transcendant at 5,000. These historical
Grand Bazar references do not establish continuous availability in 3.6. Each
scroll uses effect 10 and a distinct attitude ID. Jondo Coin prices are local.

The [Pilote and Sufokien promotion](https://www.dofuspourlesnoobs.com/news/harnachements-pilotedd-et-sufokien-muldo-dans-les-ogrines)
originally bundled these appearances with ogrine purchases. The individual
offers here are local. Harnesses require a compatible mount. See also the
[JeuxOnline guide](https://dofus.jeuxonline.info/article/13334/dragodindes)
and [Unity harness overview](https://www.youtube.com/watch?v=wy2MYqf2-Q4).

The class shelf includes the sixteen existing classic packs and three new
selections for Pandawa, Enutrof and Forgelance. Each new pack delivers one
hat, cape, shield, pet appearance, three harnesses and one attitude scroll.
Individual items may also appear in a bundle. Preview images use the hat.

The native menu requests categories once. Serve up to 100 by default and
honor explicit page sizes. The archive category moved to 30401 to fit signed
16-bit requests. Article IDs and historical prices stay unchanged.

## Prices and catalogue provenance

The catalogue in `content/shop/catalogue.json` was reviewed against the public
[official DOFUS shop](https://store.ankama.com/fr/957-dofus/962-jeux-video) on
13 December 2026. All nine listing pages, twenty categories and all 194 product
detail pages were checked. Each article keeps its official URL, observation date,
verified prices and delivery list. These 194 product IDs remain the official shop
IDs; delivered item IDs are independently matched against the native client data.
The later [account-services extension](account-services.md) adds two functional
services and nine explicitly dated historical offers, for 203 references and 182
available offers. Historical offers use real official article IDs when known and
clearly reserved server IDs otherwise.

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
transfers between official accounts/servers or recurring billing without
a cancellation/renewal interface. Account-pseudonym changes and restoration from
retained character archives now have their own parameterized launcher checkout. The standard non-recurring subscription packs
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

See [Account services and historical shop offers](account-services.md) for the
account nickname and deleted-character restoration workflow, prices, eligibility,
transaction/replay guarantees and archive limitations.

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

## Private Kama/Ogrine exchange, banking and dynamic catalogue

The in-client Bourse's course and bank links now open within the existing native
BaK panel instead of sending the player to a public Ankama website. The client
obtains the **current authenticated game server ID** from
`GET /json/Dofus/v3/Bak/Server/GetCurrent`; it does not guess server 290 or use
an environment variable that may refer to a different PTS. All balances, offers
and daily rates are scoped to that server. A disconnected character cannot
assert a server ID through this endpoint.

The **private bank** displays the player's own offers, Kama escrow and the
currently connected character's **server-authoritative** Kama balance. Its
bank screen separates available funds, live offers and historical offers into
readable panels; the course screen uses market data, without fabricated rates.
The deposit/withdraw controls require a positive amount, available funds and a
separate visible **Confirm / Cancel** choice before calling authenticated
`PushKamasToBuffer` or `ConsumeBufferKamas`. Cancellation of an active bid
also uses a dedicated confirmation. Debit, credit and persistence are
server-transactional. If the HTTP response is lost, the client asks the
player to refresh rather than automatically paying twice. Offer lists apply
server and status filtering **before pagination**, so active orders remain
visible even after more than 200 old canceled orders. This is a private,
DOFUS-inspired screen and does **not** claim pixel-identical official styling.

Both directions of the local Bourse use real, account-bound offers with
escrow, receipt replay and linked-ogrine rules. The course and history use
actual trades; an empty market is displayed without fictional quotes.
A two-session **loopback game-server integration test** verifies native
Kama listing, authenticated reverse sale, balances and replay. This does
**not** replace a final manual pass with two graphical DOFUS clients.

The catalogue is now read through a **validated hot-reload cache**. The server
checks file metadata at most once every five seconds, parses the next complete
`content/shop/catalogue.json` and atomically publishes an immutable version
only after successful validation. Seasonal `availableFrom` / `availableUntil`
windows continue to take effect at their specified time. Operators should
write the new JSON to a temporary file and atomically replace the catalogue.
Malformed/missing updates retain the last verified snapshot and log an error
type, avoiding partially priced checkout. Cart fingerprints reject unpaid
stale orders after price changes; previously paid receipts remain valid.
Unavailable official products remain disabled until their actual assets and
delivery mechanics are implemented, never assigned invented prices/items.

## Codes cadeaux privés et livraison sûre

Le launcher propose un champ **Code cadeau** dans **Services du compte**.
Le code est activé pour le compte sélectionné et authentifié, puis le cadeau
apparaît dans l'onglet **Cadeaux** du client natif. La récupération en
inventaire réutilise le mécanisme de cadeaux et ses reçus transactionnels.
Le client conserve le serveur d'origine de l'authentification ; changer de
serveur bloque l'envoi du jeton et un double clic ne crée pas deux demandes.

Les administrateurs peuvent émettre un code depuis l'API du contrôle :

- `POST /api/shop/gift-code/create` (rôle administrateur) :
  `{"token":"…","gid":1523,"quantity":1,"maxRedemptions":100,"title":"Récompense","expiresInHours":72}`.
- `POST /api/shop/gift-code/redeem` (compte authentifié) :
  `{"token":"…","code":"DIF-…"}`.

Le préfixe exact des routes est celui de `ControlApi.Prefijo`. L'émission
vérifie l'existence de l'objet dans les données natives, les limites de
quantité, la durée de validité et le rôle staff côté serveur. Les codes
sont générés à partir de **144 bits aléatoires** et le serveur ne stocke
que leur empreinte SHA-256. Le code en clair n'est renvoyé qu'à sa création,
pour être distribué par un canal adapté, sans journalisation.

Une transaction SQLite réserve l'utilisation globale, enregistre au maximum
**un cadeau par code et par compte** et ajoute la livraison en attente. Un
conflit de stockage annule également l'utilisation du code. Les confirmations
répétées reprennent le reçu existant, même après expiration du code ou
épuisement du stock ; la récupération du cadeau après ouverture de session
reste gérée par `GiftHandler`.

Il s'agit de **codes privés émis pour Dofus Infinite**, pas d'une acceptation
automatique des codes promotionnels d'Ankama. Les boîtes mystères, les coffrets
non compatibles et les offres physiques restent désactivés tant que leur
contenu réel n'est pas compatible avec le client du PTS.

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

## Native client verification – December 14, 2026

A native DOFUS client was connected to a separate, non-admin test account on
an isolated server, account database, ports, launcher profile and Windows
desktop. The player's PTS client and launcher were **not** restarted or changed.

- The bank panel shows authoritative connected-character Kamas and escrow in
  separate cards, with separate deposit, retrieve, cancel, current-offers and
  offer-history areas. Each money movement has an explicit confirmation.
- Deposited 5,000 Kamas (character 1,000,000 -> 995,000; reserve 0 -> 5,000),
  then retrieved 2,500 (character -> 997,500; reserve -> 2,500). The native
  currency header reconciles with the authoritative amount.
- Without market offers, the rate correctly displays "—", rather than the
  client fallback 650 K/OG. Course screen and no-trade history render.
- Opened the native product grid and a multi-item product detail, bought
  one 999-JC pack on the QA account (30,000 -> 29,001 JC), found its five
  components under Gifts, and successfully claimed all. After reconnecting,
  no pending duplicates remained. Ogrines and Services sections opened.
- Real-client testing found a native IL2CPP null-reference when assigning
  `DofusButtonCustom.text` during product detail rendering. The client now
  edits only an existing visible coin-label child, preserving native button
  handlers. Reopened the detail and observed a correct "999 JC" label and
  zero corresponding errors.

These are selected, genuinely exercised pathways, **not** evidence that every
catalogue offer or operation matches the official service. The 21 offers
disabled for incompatible assets/unsupported recurring or physical mechanisms
remain disabled. Two *graphical* clients exchanging reciprocal BaK offers,
automatic recurring purchases, Ankama gift codes and full pixel/asset parity
still require additional work. Do not copy these QA binaries over a live PTS.

### Native Kama reserve header and live offers (additional QA)

The native BaK header previously displayed a **fabricated 100,000 Kamas** plus
an ineffective disabled "RÉCUPÉRER" button. On the private server this header
now uses authenticated `BufferKamasList` data, hides itself when the reserve
is zero, and provides a functional gold "RÉCUPÉRER" action. The button opens
the in-client bank with a **separate confirmation** for withdrawing the
*entire* server-authoritative reserve to the currently connected character.
It does not silently debit the bank or trust the client-side placeholder;
the withdrawal is executed by `ConsumeBufferKamas` and reconciles the
balance once acknowledged.

Verified in the *separate native QA client*:
- Created a Kamas sell offer for **100 Ogrines at 650 K/OG**, and saw the
  actual escrow debit of 65,000 Kamas with an active bid in `Ma banque`.
- Canceled the active offer via confirmation: no active bids remained,
  the canceled order appeared in history, and **65,000 Kamas returned** to
  the bank reserve (2,500 -> 67,500).
- The native BaK header displayed **67,500 Kamas**, never the fake 100,000.
  Clicking the new recover control produced an explicit confirmation.
  Confirming transferred **67,500 Kamas** (character 932,500 -> 1,000,000;
  reserve 67,500 -> 0), and the native header disappeared on refresh.
- Opened and inspected both native tabs, **Acheter des Ogrines** and
  **Acheter des Kamas**, including their order-entry and order-book panels.

Screen evidence and logs are stored exclusively under
`D:\DofusInfinite\Maintenance\QA\shop-ui-bank-polish-20261214\native-own\play-proofs`.
All the QA client/server PIDs were subsequently stopped by exact executable
path; the user's live `D:\DofusInfinite\Dofus\Client\Dofus.exe` was
still running, and the PTS launcher remains untouched.

## Public contribution of final December 14 shop changes

This branch ports the latest private shop/bank feature set on top of current
JondoEmu main rather than replacing the upstream server. It includes
server-side wallet and offer integrity, native bank and actual market rates,
validated seasonal catalogue reload, account services, and separately
confirmed gift-code redemption. The sample PTS gateway allowlist is not part
of the upstream public repository: deployers must configure only authenticated
user routes and deny administrative issuance/test endpoints separately.

A matching PTS integration compiled the server, native client mod and launcher
and passed 275 focused tests. Release packaging and public in-game validation
are separate operational acceptance gates.

### Heroes regression tests and purchased character slots

The account-services integration restores the server-authoritative maximum
character-slot allowance. Older Heroes module tests shared the same fixed
account ID across separate xUnit cases and left generated characters behind;
after reaching the five-slot allowance, five unrelated Hero tests attempted to
enter the game with a failed CharacterId=0. Each Heroes test fixture now uses
a separate reserved account range. No production character-slot limit is
relaxed, and the test deliberately exercising a full account still tests the
same server-enforced limit. This closes an automated release-gate regression
without affecting player accounts.
