# Account services

The launcher exposes **Account services** for the selected authenticated account. It offers an account nickname change and restoration of a genuinely archived character. Both use a server quote followed by an explicit confirmation. They do not open a web payment page.

## Offers and official behavior

| Official article | Service | Local payment |
| --- | --- | --- |
| 9402 | Account nickname change | 500 Jondo Coins or 2,000 ogrines |
| 1205 | Character restoration | 5,000 ogrines |

Prices were observed in the official DOFUS catalogue on 2026-12-13. The local convention is 100 Jondo Coins for €1, making the observed €5 nickname price 500 Jondo Coins. No euro price was verified for restoration, so it has no Jondo Coin payment option.

Sources:

- [Official nickname offer](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-9402-changement-de-pseudo-de-compte)
- [Official restoration offer](https://store.ankama.com/fr/957-dofus/962-jeux-video/a-1205-restauration-de-personnage)
- [Ankama: changing an account nickname](https://support.ankama.com/hc/fr/articles/201139546-Modifier-mon-pseudo)
- [Ankama: choosing an account nickname](https://support.ankama.com/hc/fr/articles/360020460277-Choisir-un-pseudo-de-compte)
- [Ankama: restoring a DOFUS character](https://support.ankama.com/hc/fr/articles/201188726--DOFUS-Restaurer-un-personnage)

The nickname service reserves a valid requested name for one hour and permits one completed change every 30 days. A new tag is generated in the range 1000–9999. Reconnect the game to refresh the public account identity. This service does not rename any character or change the account login, password or role.

The local public-name lookup still uses a unique normalized nickname. Unlike the official nickname-plus-tag system, two local accounts cannot purchase the same nickname with different tags. The accepted local form is 3–24 letters, digits, underscores or hyphens, beginning with a letter; reserved staff names are refused.

Restoration requires a character above level 20, on its original account and original server, with a free character slot. If its original name is occupied, the same service allows a valid replacement character name without an additional charge. A replacement is only requested for a collision.

## Player flow

1. Open **Account services** in the launcher's Play panel and select the intended account.
2. Choose a service and payment currency. For Jondo Coins, connect the character whose bag will pay.
3. Enter the requested nickname or select an eligible archived character. Supply a replacement character name only when required.
4. Request a quote and review its exact service, amount, currency and, for Jondo Coins, named payer.
5. Confirm that quote. On an uncertain network response, retry the same quote to recover its receipt.

The launcher retains the selected account's token and server origin for this flow. It does not use a mutable global account token or put credentials in a URL. Changing the server or the form invalidates the corresponding review state.

The native shop recognizes these two articles as parameterized account services. Its generic checkout refuses them with `account_service_parameters_required` before creating a payable cart. The launcher provides the required account-specific parameters and confirmation.

## API contract

These ordinary account routes require POST and a token in the JSON body:

| Route | Purpose |
| --- | --- |
| `/api/account-services/state` | Public identity, wallets, service prices, slot counts and owned archive metadata |
| `/api/account-services/quote` | Validate and persist immutable service parameters, price and one-hour expiry |
| `/api/account-services/purchase` | Confirm the quoted currency and amount, apply once, or return its existing receipt |

An optional `accountId` must match the account resolved from the token. A caller cannot supply another account or choose an arbitrary paying character.

A Jondo Coin quote requires `expectedActiveCharacterId`, obtained from the displayed state. The backend compares it with the authenticated account's current active session and returns `payerCharacterId` and `payerCharacterName` in the quote. Payment verifies the same payer again. Ogrine quotes have no character payer and work while the account is outside the game.

The state list contains at most the latest 500 unrestored archive metadata records and exposes `deletedCharactersTruncated`. Older archives remain stored and become visible as newer ones are restored. Listing performs only indicative level/server/slot checks; the quote and payment validate the full snapshot before spending. Slot counts use the active server, or the configured default server while offline.

## Transactions and retries

Account service tables live in the world database:

- `AccountPublicIdentities`: effective public nickname, normalized lookup key, tag and last completed change.
- `AccountServiceQuotes`: account, service, immutable parameters, catalogue fingerprint, amount, currency, payer and expiry.
- `AccountServiceReceipts`: one immutable receipt per paid quote.
- `DeletedCharacterArchives`: typed snapshot, original ownership/server, generation, integrity hash, reserved item UID maximum and restoration receipt.

The account authentication database is read for identity existence and legacy display names. Paid nickname changes do not write authentication data. The public identity override, payment and receipt commit together in the world database. Login and public-name lookups use this effective identity; a renamed account's old nickname is excluded from the legacy lookup fallback.

A purchase rechecks ownership, current offer, catalogue fingerprint, expiry, parameters and relevant service limits before committing. Wallet debit and the service effect share one SQLite transaction. A failure rolls back both. A paid quote is looked up before current catalogue, expiry or session requirements, so retries remain safe after disconnect, restart, catalogue changes or later deletion of a restored character.

Jondo Coins are deducted from the active character's bag under its game-session turn. The server updates both inventory caches before releasing that turn; if refresh fails after commit, it disconnects the stale session instead of letting it save the old balance. Ogrines use the account wallet and need no active character.

Registration and nickname reservation share a synchronization boundary. Registrations cannot take a reserved or paid public nickname. Character creation and restoration both check their slot allowance inside the world write transaction, preventing a stale count from overfilling the account.

## Archive scope and limits

Only a normal player deletion performed after this feature is installed creates a restoration archive. Earlier deletions without a snapshot cannot be recovered by this service. Maintenance/test purges remain unarchived unless explicitly opted in.

A deletion copies the character row and the character-owned rows that its cleanup will remove in the same transaction as deletion. Integer, real, string, binary and null values are retained with their SQL types. The snapshot preserves character progression, inventory and item effects, quests, presets, colors and owned Haven Bag state. A selected primary character or hero cannot be deleted while its live session could still save that state.

Successful deletion then removes guild and alliance membership through their existing cleanup paths. The guild path retains the deleted name/account identity for its log and house-sharing cleanup. Restoration does not recreate those memberships or replay account-wide resources such as the shared wallet and bank.

Restoration inserts the original retired character ID; it never uses an overwrite operation. The retired ID remains reserved against ordinary character creation. Archived item UIDs also contribute to the allocator's persisted high-water mark across restarts.

Every new deletion replaces that character's archive generation. An older unpaid restoration quote therefore cannot restore a later snapshot. A paid receipt can still be replayed for acknowledgement without restoring the character a second time.

Snapshots are capped at 32 MiB and validated against their hash, metadata, ownership and current table/column schema. Missing or conflicting data is refused before spending where detectable; any insertion failure rolls back the debit and all inserted rows. This service does not invent data for absent archives or automatically translate incompatible future schemas.

## Historical official offers

The shop now contains **203 offers: 182 available and 21 unavailable with recorded reasons**. The 194 current official product references are retained; nine compatible historical offers are added under **Archives officielles**. These dated prices do not imply that the retired offers are still sold by the official store today.

| Offer | Local price | Official price date | Evidence |
| --- | ---: | --- | --- |
| Havre-Sac Nowel | 5,000 ogrines | 2015-12-03 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/445067-havres-sacs-boutique) |
| Havre-Sac Wabbit | 3,500 ogrines | 2017-09-08 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/753621-havre-sac-wabbit-vente-flash) |
| Havre-Sac Été | 3,500 ogrines | 2017-08-08 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/738217-vente-flash-havre-sac) |
| Havre-Sac Fin Patraque | 3,500 ogrines | 2017-03-10 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/658171-votre-havre-sac-fin-patraque) |
| Havre-Sac Casino | 3,500 ogrines | 2017-11-28 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/804552-havre-sac-casino-vente-flash) |
| Sakochère | 7,000 ogrines | 2016-04-26 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/491691-sakochere-charge-boutique) |
| Pack Sakochère + 7 jours | 1,000 JC | 2016-04-26 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/491691-sakochere-charge-boutique) |
| Pack Kougnard + 14 jours | 1,500 JC | 2016-06-09 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/533163-kougnard-prend-envol) |
| Tifoux | 7,000 ogrines | 2017-09-28 | [Official announcement](https://www.dofus.com/fr/mmorpg/actualites/news/762301-familier-tifoux-retour) |

All delivered theme IDs/maps and pet IDs were matched to the native 3.6.10.11 data. Missing euro or ogrine prices remain absent; no conversion between ogrines and coins is invented. Historical pet statistics are not copied into descriptions; delivered pets use the current native templates.

Four archived offers keep their known official article IDs. Five use explicitly reserved server IDs and official_archive_ keys; an announcement ID is never presented as a shop product ID. The file content/shop/archive-evidence.json records source dates, native mappings and image evidence.

## Verification

The focused storage and HTTP-handler tests use invented account/character IDs and two private SQLite files per fixture. They cover the two currencies, authorization, reservations, cooldown, price/payer changes, insufficient funds, paid retries, concurrent confirmation, original server and ID, slot/name collisions, snapshot corruption, rollback after an insert failure and the bounded metadata listing.

The launcher integration scenario connects the real window, client JSON and account API to an injected store with synthetic databases. Native potion-based character remodeling is a separate service and has its own validation.

A native palette regression exposed stale ColorSet.originalColor1..6 fields left at zero after editing. The client now serializes the six current color1..6 values displayed by the picker. RGB zero remains a valid black value; the server does not reject or reinterpret black to hide a client serialization error.

A consumed character-name potion now uses the native selection remodeling editor with required=1 and allowed=1. The previous world-entry message only supplied a suggestion to an already open input and could leave the purchased rename pending without a window. Existing pending name services are recovered by the selection flow without consuming another potion. A successful transaction updates only the character name and clears that pending right; an invalid or occupied name leaves it available for correction.

The native shop's BakApiTokenRequest now receives a BakApiKeyEvent containing the authenticated account's existing, validated launcher key. The initial map-entry notification uses the same lookup. A missing or invalid launch produces an empty key, and an unauthenticated connection receives no credential. No key is minted for this exchange. This completes the native RefreshKey continuation before its existing authenticated HTTP bootstrap. Diagnostic copies of the BAK key/token events are redacted, including opaque non-hex keys; the wire message sent to the owning session remains intact.

The launcher integration test exercises the real JSON dispatcher and transactional store through an injected transport; it does not claim to test a TCP socket or Nginx. Public HTTPS routing and packaged native-client observations are verified separately during release validation.
