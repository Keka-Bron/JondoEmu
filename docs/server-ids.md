# Client server IDs

The client uses a server ID to look up its displayed name and artwork. This table is extracted
from the server catalogue and the five language files of the **3.6.10.11** client. Other client
versions may differ. The `[!]` markers below are present in the language files.

| ID | French | English | Spanish | German | Portuguese |
|---:|---|---|---|---|---|
| 50 | Ombre | Shadow | Sombra | Schatten | Sombra |
| 99 | Tournois | Tournaments | Torneos | Tournaments | Torneios |
| 290 | Tal Kasha | Tal Kasha | Tal Kasha | Tal Kasha | Tal Kasha |
| 291 | Imagiro | Imagiro | Imagiro | Imagiro | Imagiro |
| 292 | Orukam | Orukam | Orukam | Orukam | Orukam |
| 293 | Tylezia | Tylezia | Tylezia | Tylezia | Tylezia |
| 294 | Hell Mina | Hell Mina | Hell Mina | Hell Mina | Hell Mina |
| 295 | Draconiros | Draconiros | Draconiros | Draconiros | Draconiros |
| 350 | Rafal | Rafal | Rafal | Rafal | Rafal |
| 351 | Brial | Brial | Brial | Brial | Brial |
| 352 | Salar | Salar | Salar | Salar | Salar |
| 353 | Dakal | Dakal | Dakal | Dakal | Dakal |
| 354 | Mikhal | Mikhal | Mikhal | Mikhal | Mikhal |
| 355 | Kourial | Kourial | Kourial | Kourial | Kourial |
| 501 | Kidibom | Kideebom | Kidibom | Kidibom | Kidibom |
| 502 | Tynril | Tynril | Tynril | Tynril | Tynril |
| 800 | Shukrute | [!] Shukrute | [!] Shukrute | [!] Shukrute | [!] Shukrute |
| 909 | Speed Rush 1 | Speed Rush 1 | Speed Rush 1 | Speed Rush 1 | Speed Rush 1 |
| 910 | Speed Rush 2 | Speed Rush 2 | Speed Rush 2 | Speed Rush 2 | Speed Rush 2 |
| 911 | Speed Rush 3 | Speed Rush 3 | Speed Rush 3 | Speed Rush 3 | Speed Rush 3 |
| 912 | Speed Rush 4 | Speed Rush 4 | Speed Rush 4 | Speed Rush 4 | Speed Rush 4 |
| 913 | Speed Rush 5 | Speed Rush 5 | Speed Rush 5 | Speed Rush 5 | Speed Rush 5 |
| 914 | Speed Rush 6 | Speed Rush 6 | Speed Rush 6 | Speed Rush 6 | Speed Rush 6 |
| 915 | Speed Rush 7 | Speed Rush 7 | Speed Rush 7 | [!] Speed Rush 7 | Speed Rush 7 |
| 916 | Speed Rush 8 | Speed Rush 8 | Speed Rush 8 | Speed Rush 8 | Speed Rush 8 |
| 917 | Speed Rush 9 | Speed Rush 9 | Speed Rush 9 | Speed Rush 9 | Speed Rush 9 |
| 918 | Speed Rush 10 | Speed Rush 10 | Speed Rush 10 | Speed Rush 10 | Speed Rush 10 |

An ID appearing in the client catalogue does not guarantee that its server type works with the
emulator. Set `"ServerId": 291` in `config/server_settings.json` and restart to advertise Imagiro.
When the field is absent the default is 290, or 50 on an [Epic server](epic-server.md). At startup, the previously joinable server's
characters, account jobs, banks, exchange data and deleted-character archives are migrated to the configured ID, and
the old server is made non-joinable. Accounts and global world data are not reset. Existing
pending character-restoration quotes are updated to match their migrated archives.

The migration is transactional and runs after the normal pre-migration database backup. Startup
stops without merging data if more than one server is joinable, the destination already contains
server data, or the migration cannot safely process existing data. If no server is joinable,
startup also stops when it cannot identify the old server from the existing data.

Changing the ID moves every character of the world to the new server. The open server is
advertised as a classic one (category 1), or an Epic one (5) with `EpicServer`, whatever its ID: in the official list 295 is mono-account
(0), 350-352 pioneer, 353-355 pioneer mono-account, 99 tournament and 50 epic, and a mono-account
category would limit how many accounts play at once. An older build cannot open a world moved to
another ID: before going back to one, set `"ServerId": 290` and start this build once. If
`server_settings.json` cannot be read at startup, the server stops rather than move the world back
to 290; a save from the settings window keeps the ID the server started with.

The client uses its own translations and artwork for the ID. The server-side name follows the
server interface language. In a headless Docker deployment, set `"WindowLanguage": "fr"` in
`config/server_settings.json` to select French explicitly.
