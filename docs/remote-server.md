# Remote server and launcher relay

Jondo can run the server on another Windows or Linux machine while the launcher and Dofus stay on
the player's PC. The launcher creates an in-process TCP relay for traffic addressed to `127.0.0.1`:
JondoFix redirects it on Windows, and the native client configuration selects it on Linux.

Local installations do not change: every server listener remains loopback-only by default.
The launcher relays external servers, including loopback servers with remapped public ports.

## Server machine

Set `JONDO_PUBLIC_BIND=1` in the environment that starts `Jondo Server.exe` on Windows or `Jondo Server`
on Linux. The `ServerBinding` switch applies to the server listeners:

| Port | Service |
|---:|---|
| 5555 | connection and game server |
| 5556 | game node compatibility listener |
| 6337 | chat (Windows; unsupported in the native Linux workflow) |
| 8888 | HAAPI and launcher control API |
| 15881 | Zaap TCP, HTTP and WebSocket |

The named pipe also served by Zaap remains local to the server machine; remote clients use its TCP
endpoint through the relay.

On Windows, a non-administrator account may need an HTTP URL reservation for the wildcard HAAPI
listener. The server reports the operating-system error instead of claiming that its services are
online when the bind fails.

Allow the required ports through the server firewall. Port 5556 is not advertised to the normal
client and does not need to be exposed unless a separate compatibility setup uses it.

## Player machine

Pick **On another machine (VPS, LAN…)** in the installer, or later under **Server** in the
launcher's **Settings**, and type the server's address. The launcher keeps it in
`%APPDATA%\Jondo\lanzador.cfg` on Windows or `$XDG_CONFIG_HOME/Jondo/lanzador.cfg` on Linux
(normally `~/.config/Jondo/lanzador.cfg`), where it can also be written by hand:

```text
servidor=server.example.net
servidorModo=externo
```

An IPv4 address can be used instead of a DNS name. The mode controls automatic server startup
independently of the address: choose **On another machine** and `127.0.0.1` for a server managed
separately on this computer, such as Docker. Loopback connections with unchanged ports go directly
to that server. Existing settings without `servidorModo` retain their previous behavior based
on the address; a new installation defaults to **On this computer**.

### Saved servers

In **Settings → Server**, the dropdown lists saved server profiles. Select one to view or edit
its name, mode, address and public ports, then **Save**. **Add** starts a new profile; saving it
does not change the active connection. Save edits before selecting a different profile.
The active server's name is displayed in the header, alongside its online/offline status.
Opening the dropdown checks each saved server's API asynchronously, with at most four concurrent
checks: an animated indicator appears while checking, followed by a green/red availability dot.
These checks use the profile's HTTP/HTTPS address and API port, never account sessions or ICMP.
Closing the dropdown cancels pending checks.

Use **Connect to this server** to activate a saved profile. The launcher asks for confirmation
and switches connections without restarting the window. It cancels old status/account requests,
recreates its TCP relays, clears the previous session and loads the target profile's own accounts.
Changing the active profile's connection and deleting the active profile use the same live switch.
If relay setup or saving fails, the previous connection is restored and an error is shown.
Close game clients started
by this launcher before switching, changing the active connection or deleting the active profile.
If necessary, the launcher also asks before stopping a managed local server to free its ports.

Each profile keeps its own encrypted account sessions, even when two servers use the same account
names or IDs. Renaming a profile preserves its sessions; changing its address, mode or public ports
clears them so that old credentials are not reused against another endpoint. **Delete** removes
the profile and its saved launcher sessions, never server-side accounts or characters. At least
one profile must remain; deleting the active profile activates the first remaining one after confirmation.

Existing address, mode, public ports and saved accounts appear automatically as the first profile.
Migration is persisted when profiles or accounts are saved. The preferences file then uses
`serverProfiles` (JSON), `activeServerProfile` and encrypted `cuentas.<profile ID>` entries.
The old connection keys and `cuentas` remain compatibility mirrors of the active profile;
once migrated, editing those legacy keys does not override the saved profiles. Prefer the
launcher editor, or edit the corresponding profile in `serverProfiles` while the launcher is closed.
Other preferences, such as language and client installation, remain shared.

For a non-loopback address, the launcher listens only on
the player's loopback interface and forwards each connection to the configured public port on that host:

- Windows: 5555, 5556, 6337, 8888 and 15881.
- Linux: 5555, 5556, 8888 and 15881.

### Different public ports (Docker or NAT)

In **Settings → Server**, select the external-server mode and enter the public ports reachable
from the player's computer. Leaving a field empty keeps its default value. Saving changes to the
active connection applies them immediately without restarting; no server listener is reconfigured. Before migration to
saved profiles, these settings can also be written by hand:

```text
servidor=server.example.net
servidorModo=externo
serverPortGame=15555
serverPortGameNode=15556
serverPortChat=16337
serverPortHaapi=18888
serverPortZaap=25881
```

### HTTP and HTTPS server addresses

The server address also accepts an HTTP(S) origin:

| Address | Launcher API |
|---|---|
| `server.example.net` | HTTP on the configured HAAPI port (8888 by default) |
| `http://server.example.net` | HTTP on port 80 |
| `https://server.example.net` | HTTPS on port 443 |
| `https://server.example.net:8443` | HTTPS on port 8443 |

With an HTTP(S) URL, its port is displayed automatically in the editable HAAPI field.
Changing that field also updates the port in the URL, without changing its protocol or the
game ports. For example, enter `http://server.example.net` and set HAAPI to `32004` to use
`http://server.example.net:32004/`. Leaving HAAPI empty restores the protocol's default port.
Invalid explicit ports are rejected when saving, not replaced by the URL's previous port.
Only a host or an origin is accepted: no credentials,
application path, query string or fragment. A trailing slash is allowed.
Removing the URL prefix while editing restores the previously entered manual API port, rather
than keeping the URL's derived port. For a profile already saved as a URL, this restores the
legacy default; re-enter a custom published port if needed.

The launcher uses this origin for status, authentication, account services and mod downloads.
Only the hostname is used for the game's TCP connections, whose public ports remain independently
configurable. The client's fixed local HTTP endpoint is bridged to the same API origin; HTTPS
connections validate the server certificate and use its hostname for both TLS and HTTP routing.
No automatic downgrade from HTTPS to HTTP is attempted.

For an existing HTTPS reverse proxy, no additional Jondo listener or Docker port is needed:
the public HTTPS port forwards to the unchanged internal HTTP API port. The other game services
still need their normal public TCP routes. A loopback HTTPS API cannot occupy the client's own
local HTTP port, since both listeners would compete for it.

Port 5556 is optional compatibility traffic: ordinary clients do not need it published.
All configured ports must be valid, distinct TCP ports. Invalid values are reported, not silently
replaced. For Docker on `127.0.0.1`, only changed ports get a local relay; do not map a public
loopback destination onto another active local relay port.

The client always uses its fixed local endpoints. For example, `127.0.0.1:5555` is relayed to
`server.example.net:15555`, then NAT/Docker forwards it to the unchanged server port 5555.
The launcher calls the configured public HAAPI port directly, including for client-mod downloads.
Mod approval is scoped to the API origin (scheme, host and port); a different origin requires approval.
The managed-local-server mode ignores public-port overrides.

It does not install a Windows service, modify `netsh`, require
administrator rights or leave forwarding rules behind after it exits.

The launcher itself continues to call the control API directly on the configured host. The relay
exists for the client's loopback traffic and runs only while the launcher remains open.

Server status and active accounts are polled asynchronously every two seconds, without overlapping
polls. Both requests use the short probe timeout; a slow or unreachable server does not block the
window. Closing the launcher cancels an outstanding poll and ignores late replies.

See [Linux desktop setup](linux-desktop.md) for configuring the native client's `ConfigUrl`.

### Port definitions in the source

- [ClientPorts](../Jondo.Unity.Core/ClientPorts.cs): fixed client loopback endpoints and URLs.
  The .NET 6 client mods compile this same source file, without depending on the .NET 10 core.
- [LaunchPorts](../Jondo.Unity.Core/LaunchPorts.cs): those endpoints for one launch. They are the classic
  ones, except for a client started on the machine that hosts a
  [Temporis edition](../AssetImport/Osatopia/README.md): all five are then moved to the edition's own ports,
  without a relay, and the server's replies to that client advertise them.
- [ServerPorts](../Jondo.Unity.Core/ServerPorts.cs): fixed internal server listening ports.
- [PublicServerPorts](../Jondo.Unity.Core/PublicServerPorts.cs): configurable public destinations,
  defaulting to the server's internal ports. Launcher preferences store overrides.

Server replies advertise **client** ports, not public ports or internal listening ports. Public-port
changes belong only to the launcher and NAT/Docker configuration.

## Transport security

HTTPS protects API traffic, including authentication and downloads, when an HTTPS server address
is configured. A bare hostname retains unencrypted HTTP for compatibility. The other game relays
are still TCP forwarding, not a VPN: HTTPS on the API does **not** encrypt or authenticate those
connections. Use the public bind only on a trusted LAN or behind an encrypted VPN/tunnel, and
restrict the server firewall to the expected client addresses. Do not expose these ports
indiscriminately to the public internet.

This limitation is explicit because a working remote connection and a secure public deployment are
different claims. The relay solves address routing; the network owner remains responsible for a
trusted or encrypted path.
