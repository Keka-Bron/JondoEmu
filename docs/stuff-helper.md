# StuffHelper

An optional mod with a window to plan a character's equipment. The set comes from Huz's, from a Dofusbook page, or is
made slot by slot; the window then shows what is already worn, what is stored and where, the bonuses, and the resources
needed to craft the rest. **Ctrl+F6** opens and closes it; the *Import* tab has a button to change the shortcut.

It is a server package with a client DLL, for the usual client only (3.6.10.x). It is off until the owner turns
`stuffhelper` on in the Mods page. From a checkout, build the client DLL first and then stage the package:

```sh
dotnet build ModSources/StuffHelper -c Release -p:DofusClientDir="D:\path\to\Dofus" -p:SkipModDeploy=true
dotnet build ModSources/StuffHelper.Server -c Release -p:StageServerMod=true
```

## Choosing a set

**Search** looks through Huz's sets on [huzounet.fr](https://huzounet.fr/equipments) and shows them in the window, each
item in the colours below. The filters start as the character is: its class, twenty levels around its own, and each
element it put points in (scrolls and equipment do not count). Several tags mean any of them. *Choose* makes a set the
current one.

- The site has sets for levels 20, 40, 60, 80, 110, 130, 160, 180, 199 and 200 (PvP: 120, 165, 199 and 200). The mod
  asks for those in the range, one request each, or for the nearest one when there is none in it.
- The budget only applies where the site has one: level 200, and PvP 199 and 200.
- Requests go from the player's computer, only on a press of the button, to the API the site's own page uses. They
  carry the filters and `User-Agent: StuffHelper/1.0`, nothing about the player. The API is not documented and may
  change. The site's legal notice forbids reusing its content without permission: ask its editor before shipping this
  widely.
- The site gives no characteristics. They are worked out from the client's own data: every roll from its lowest to its
  highest, plus set bonuses.
- Items are found by their French name, else by their picture. Those this client does not have are named and left out.

**Import** takes a set from Dofusbook. That site refuses requests from programs (403), so the mod opens the page in the
player's browser and reads what is copied:

1. Type a set's id (`17922892-sadi-terre-pvm-50`), its address or its short link (`https://d-bk.net/fr/d/...`) and
   press *Load*.
2. On its page: Ctrl+A, Ctrl+C. Back in the game the set is there. For ten minutes after opening a page, the mod looks
   at each new copy and takes those whose source is dofusbook.net or that name at least four items.
3. *Import from the clipboard* does it at any time, also with a plain list of item names. Here the names have to be in
   the game's language. A whole page pasted in the id field is imported the same way.

A ring named twice goes on both hands when it is of no set, as in the game. Each import writes one line in the
MelonLoader log with how much text was copied and how many items were named in it, never the text itself.

The set is kept per character on the player's computer, in `UserData/StuffHelper/<character id>.json` of the client.

## The session token

The launcher only gives the client the session token the mod needs when every mod the server offers is identical to
the launcher's own copy. When the log says `No session token from the launcher`, copy the server's
`mods/stuffhelper` into the `mods` folder of the launcher's installation, and do it again each time the DLL is rebuilt.

## What the window shows

| Colour | Equipment | Resources |
|---|---|---|
| Green | worn | in the bag |
| Yellow | in the bag, the haven bag or the bank (hover says which) | in the haven bag or the bank |
| Red | missing | missing |

The slots are placed as on the character sheet, and an empty one shows the same picture as there. The totals are the
rolls of the items from lowest to highest plus their set bonuses, not the character's own characteristics. The client
words them, with the icons of its own tooltips.

Resources are taken from the bag, then the haven bag, then the bank; one split between places has one line for each.
The pieces of the set that are owned are set apart first, so they are never counted as ingredients.

- **Sub-recipes**: an ingredient that is short is replaced by what crafts it, down to the raw resources. Intermediate
  items already owned are used, and only the rest is crafted.
- **Split by item to craft**: the ingredients under each item, intermediate ones included.
- **Missing only** (on by default): only the pieces not owned. Off, the whole set is worked out.

The cross in the corner of a slot empties it. A click on an empty slot lists the items it takes, to search by name and
choose from, so a set can also be changed or made by hand. An item the set already has is not offered again, except a
ring of no set for the other hand.

A click on a piece of equipment opens its encyclopedia page. A click on a resource opens the bestiary on the monsters
that drop it, or its encyclopedia page when none does (harvested or crafted resources).

## The code

- `ModSources/StuffHelper/Core` — crafts, slots, the item search, the huzounet.fr search, Dofusbook addresses and copies, the saved set. No client needed: the
  server package's tests compile it.
- `ModSources/StuffHelper/ClientNames.cs` — the only scrambled names, to find again for another client.
- `ModSources/StuffHelper.Server` — `POST /api/stuffhelper/storages`, authenticated by the launcher's token, answers
  what the account's character in the world owns. It reads through `IStorageWorld` and changes nothing.
