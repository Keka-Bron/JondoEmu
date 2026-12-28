# Native launcher and eight-client teams

How the Avalonia launcher stores a team of accounts, starts up to eight independent Dofus
processes and preserves account identity through Zaap, authentication and the game socket.

It runs on Windows and Linux. See [Linux desktop setup](linux-desktop.md) for native-client
configuration, and `sessions.md` for the game-session implementation.

---

## 1. User workflow

The launcher no longer represents one "last logged-in account". It maintains a persistent team of
up to eight account profiles.

The intended workflow is:

1. sign in to add an account to the team;
2. use **Add another account** to return to the login form without discarding the team;
3. click account rows to select any subset;
4. use **Select all / Deselect all** when appropriate;
5. press **Launch selected** to start one Dofus process per selected inactive account.

Selection and connection state are separate. A selected account is one the user wants to launch;
an account marked `in game` already owns a running Dofus process and is skipped. The same account
cannot be launched twice concurrently.

Selected inactive accounts may be removed from the team. Active accounts are protected from
removal until their client process exits.

### Choosing the version of the game

The **Game version** dropdown above the play button offers the versions in
`Jondo.Unity.Core/GameVersion.cs`: the stable client 3.6.10.11 and the experimental 3.8.2.5. One
launcher plays both. Each has a client and a server of its own:

- **Client.** Looked for at the path chosen for that version, then in a `Cliente <version>` folder
  beside the emulator. When there is none, or it is another version, a card says so with its size, and
  the big button downloads it from Ankama's CDN; *I already have it* points at one on the disk. The
  official Ankama launcher's own client is refused for the experimental version: that client reaches
  the emulator through the `ConfigUrl` in its `version` file, and changing it there would take the
  player out of the official servers.
- **Server.** The stable one is the emulator's folder. The experimental one is
  `Experimental 3.8.2.5/` inside it, with its own data, settings and saves, put together by
  `Setup/VersionSetup.cs`: what both versions share is copied from the emulator, the rest comes from a
  small zip in the release. Its `bases/accounts.path` names the emulator's account database, so the
  accounts are the same and the characters are not. An emulator update leaves it to be updated too.

- **Mods.** The experimental version has its own, in its folder and never the stable one's: `mods/` with
  Heroes, Headhunters, Playerbots and Dynamic economy, each client DLL built for that client, plus
  `JondoFix/` and `JondoModLoader/`. On Windows the installer puts MelonLoader and `JondoFix` in the
  client; at every launch the launcher hands it the mods its server gives out, as with the stable one.
  Without MelonLoader the game is played with no client mods. The Linux package brings the same ones, for
  the Windows client under Wine once it has MelonLoader; the native Linux client is played without them.
- **A mod of another client is never loaded.** Every client DLL says which client it was built for, and one
  that uses the game's code and says none is taken for the stable client's. The server does not give out
  the others and its Mods page says so, and the launcher leaves them out and sets aside the copies of ours
  somebody put by hand in the client's `Mods/`. NPC portraits and Open world have no 3.8.2.5 build.

Both servers use the same ports, so one runs at a time: choosing a version, or pressing play, closes
the other's, after asking when somebody is playing. With an external server there is nothing to choose:
the launcher takes the version that server says it speaks (`protocolo` in the control API's status).

---

## Standalone portable protocol builds

A standalone protocol build may place a `.jondo-profile` file beside the launcher executable.
Its text is a profile directory, resolved relative to that executable, for example `../Profil`.
The launcher sets `JONDO_PROFILE_ROOT` before reading preferences and passes that environment to
its server and clients. An explicit `JONDO_PROFILE_ROOT` retains precedence. Nothing is copied
into the default desktop profile.

For this layout the compiled protocol's server is the executable beside the launcher, rather
than an additional nested installation. Other protocol versions keep separate directories.
The matching bundled client mods are enabled for that standalone build and still pass the normal
manifest/content checks before session credentials are supplied. Without the marker, the normal
multi-version launcher layout is unchanged.

A 3.8.2.5 profile sets `juego=experimental` and `cliente-3.8.2.5=<path to>\Dofus.exe`.
Open `Jondo Emulator Launcher.exe` directly; no CMD or PowerShell launch wrapper is needed.

---

## 2. Persistent preferences

File: `Jondo.Unity.Launcher/UI/LauncherPreferences.cs`

Preferences live outside the emulator installation:

- Windows: `%APPDATA%\Jondo\lanzador.cfg`.
- Linux: `$XDG_CONFIG_HOME/Jondo/lanzador.cfg`, normally `~/.config/Jondo/lanzador.cfg`.

The file remembers:

- the launcher language (`es`, `en` or `fr`);
- the game language (`idiomaJuego`): any pack the client ships, empty to follow the launcher;
- the version of the game (`juego`), `stable` or `experimental`;
- an explicitly selected client executable (`Dofus.exe` on Windows, `Dofus.x64` on Linux), one per
  version: `cliente` and `cliente-3.8.2.5`;
- the Linux client's shared preferences directory (`clientConfig`, passed as `XDG_CONFIG_HOME`);
- at most eight account profiles;
- each profile's account id, login, nickname, token and selection state.

The account list is serialized as JSON and encrypted into the `cuentas` setting by the shared
`Jondo.Unity.Contract/Security/SecretStore.cs`: DPAPI on Windows, AES-GCM with a separate owner-only
`clave.bin` in the configuration directory on Linux. Older Base64-only account lists are read and
rewritten encrypted. Passwords are not stored; saved session and refresh tokens remain private user data.

After the window opens, saved profiles are restored and their tokens checked with the server through
`LauncherService.RememberSession`. Expired sessions are marked for sign-in. A malformed account payload
is ignored rather than preventing the launcher from opening. A stored client path is used only while
the file still exists; `JONDO_CLIENT_EXECUTABLE` can override discovery for all desktop tools.

---

## 3. Team UI state

Files: `Jondo.Unity.Launcher/UI/MainWindow.axaml` and `MainWindow.axaml.cs`.

Each row displays the nickname and account id, its selection checkbox and an `in game` marker when
`LauncherService.IsActive(accountId)` is true. This combines the server's latest active-account
response with processes started by this launcher. The summary distinguishes saved accounts,
selected accounts and active Dofus processes.

The maximum is checked while adding a profile and while launching. Re-authenticating an account
already in the list refreshes its token instead of creating a duplicate row.

`JugarAsync` takes a snapshot of the selected rows and calls `LauncherService.LaunchClient` once
for each inactive account. A failure for one account is reported with that nickname and does not
erase or silently substitute the other accounts.

---

## 4. Authentication in the launcher

File: `Jondo.Unity.Launcher/LauncherService.cs`

`SignIn` sends the `entrar` operation through `Jondo.Unity.Launcher/ControlClient.cs` to the server's
HTTP control API on port 8888. `Jondo.Unity.Server/Network/ControlApi.cs` owns credential validation,
database updates and registration of the account's session token. On success the launcher:

1. receives the account id, nickname, token and role;
2. sets the control session token used by subsequent window operations;
3. returns the account details to the UI, which adds or refreshes that account's team row.

There is deliberately no `ActiveAccount` field. Every later operation starts from the token of the
specific team row being launched.

Account creation uses the same boundary: `LauncherService.RegisterAccount` sends `crear-cuenta` to
the control API. The launcher does not read `auth.db` or reference the server implementation.

---

## 5. Starting a client process

`LauncherService.LaunchClient(token)`:

1. resolves the configured client executable and validates native Linux client settings;
2. checks that the server is answering;
3. sends `lanzamiento` with the selected row's token and language to the control API;
4. receives an account id, unique `InstanceId`, hash and role from the server, which owns registration
   and rejects duplicate active accounts or the address's ninth active client;
5. builds the platform-specific `ProcessStartInfo` and starts Dofus;
6. reports release once if launch preparation/process creation fails or when the process exits,
   using that account's token, the allocated instance ID and the random launch hash. A delayed
   notification cannot release a replacement launch, including after a server restart reuses an
   instance number. `fin-de-lanzamiento` requires `token`, `instancia` and `hash`; account IDs
   supplied by callers do not authorize a release.

Important arguments include:

```text
--instanceId <unique integer>
--hash <random per-launch hash>
--port 15881
--connectionPort 5555
--langCode <es|en|fr|de|pt|...>
```

`--langCode` is the game language from Settings → Game language. The dropdown lists every text
pack in the client's `Dofus_Data/StreamingAssets/Content/I18n/` (`es`, `en`, `fr`, `de` and `pt`
in 3.6), so it can be one the launcher itself has no texts for. A remembered choice the selected
client does not have falls back to the launcher language. The server keeps the code for the Zaap
`language` setting and answers its own messages in English when it has no texts in that language.

The texture-pack arguments (`--hdReady`, `--4kReady`) follow the connection arguments, and only for a
pack the player turned on in Settings → Graphics that is installed and verified for the client's
own version and platform. How the packs are downloaded from Ankama's CDN and verified is in
`client-graphics.md`.

Equivalent `ZAAP_PORT`, `ZAAP_HASH`, `ZAAP_GAME`, `ZAAP_RELEASE`, `ZAAP_INSTANCE_ID` and
`ZAAP_CAN_AUTH` environment variables are set for the child. Every client receives its own hash
and instance id even though all clients use the same local listeners.

The process starts with the launcher screen's working dimensions, falling back to 1920×1080 when
no screen is available. `Dofus.exe` requires MelonLoader on Windows and under Wine. On native
Linux, the launcher preloads MelonLoader when enabled in Settings and installed in the
client folder. Modded launches install the release copy of `JondoFix.dll` into `Mods/` and
use the server manifest for optional client DLLs. A native launch without MelonLoader uses the
`ConfigUrl` patch and skips manifest sync. Native Linux launches use a unique `player.log`
directory and the configured client preferences directory. On Windows the launcher retains
Direct3D options and waits briefly to maximize the client window. Launching stops launcher music.

---

## 6. Identity flow from row to socket

```text
saved team row
  -> launcher token
  -> Launch(AccountId, InstanceId, Hash)
  -> local Zaap connect(InstanceId, Hash)
  -> random Zaap gameSession
  -> auth_getGameToken(gameSession)
  -> account-specific game token
  -> connection-server authentication on port 5555
  -> single-use Ticket(AccountId, ServerId)
  -> fresh game TCP connection on port 5555
  -> GameSession owning that NetworkStream
  -> ticket redemption and BindAccount(AccountId, ServerId)
  -> account-owned character selection
```

Each arrow is keyed by data belonging to that launch. None means "use the last account that logged
in".

### Local Zaap service

File: `Jondo.Unity.Server/Network/ZaapServer.cs`

`connect` accepts only a registered `(InstanceId, Hash)` pair and creates a random `gameSession`.
`auth_getGameToken`, `userInfo_get` and language settings resolve that session back to the same
launch and account.

### Connection and game service

File: `Jondo.Unity.Server/Network/GameServerProxy.cs`

Port 5555 auto-detects two phases. The first connection authenticates and issues the single-use
ticket. The second contains wrapped game messages; it creates a `GameSession`, binds it to that
socket and passes both to the game dispatcher. See `sessions.md` for state and packet isolation.

---

## 7. Limits and lifecycles

The profile and per-address launch limits are eight:

- `LauncherPreferences` stores no more than eight profiles;
- `MainWindow` refuses a ninth profile;
- the server's `ClientLaunchRegistry` refuses a ninth active launch per address and a duplicate active account.

`SessionRegistry` separately enforces the server-wide game-session capacity (`Contract.ClientesEnTotal`).

The profile list and active connection list are different. A profile survives launcher restarts;
an active launch exists while its Dofus process runs; a game session exists while its game socket
is connected. Closing one client does not alter the other seven profiles, processes or sockets.

---

## 8. Troubleshooting

### A selected account does not launch

- Confirm that the server status is online and the selected client executable still exists.
- If the account is marked `in game`, close its existing process first.
- Sign in to that profile again if its stored token no longer resolves.

### Two clients show the same character or map

Treat this as a socket/session binding bug, not an account-row UI bug. Check for a distinct line per
client:

```text
[Game Server] Socket bound to session <UUID>
```

A real game connection must never enter the dispatcher through the socketless
`SessionContext.Suelta` fallback.

### The ninth client is rejected

This is expected. Close one active Dofus process before launching another account.

### A closed client remains marked active briefly

The launcher marker follows the process exit event, while the world session follows the TCP
connection. They normally disappear together but are intentionally independent. Closing the launcher
leaves the server and client processes running; a remote relay ends with the launcher, so remote
clients depend on it remaining open.

---

## 9. Regression checks

`RegressionGuardTests` checks launch identity isolation and the eight-client boundary at startup.
Runtime validation should select at least two profiles, alternate movement, map changes and
interactions, and confirm a different socket-session UUID and correct character for each client.
