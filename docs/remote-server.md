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

For a non-loopback address, on its next start the launcher listens only on
the player's loopback interface and forwards each connection to the configured public port on that host:

- Windows: 5555, 5556, 6337, 8888 and 15881.
- Linux: 5555, 5556, 8888 and 15881.

### Different public ports (Docker or NAT)

In **Settings → Server**, select the external-server mode and enter the public ports reachable
from the player's computer. Leaving a field empty keeps its current default. Saving restarts the
launcher; no server listener is reconfigured. The settings can also be edited by hand:

```text
servidor=server.example.net
servidorModo=externo
serverPortGame=15555
serverPortGameNode=15556
serverPortChat=16337
serverPortHaapi=18888
serverPortZaap=25881
```

Port 5556 is optional compatibility traffic: ordinary clients do not need it published.
All configured ports must be valid, distinct TCP ports. Invalid values are reported, not silently
replaced. For Docker on `127.0.0.1`, only changed ports get a local relay; do not map a public
loopback destination onto another active local relay port.

The client always uses its fixed local endpoints. For example, `127.0.0.1:5555` is relayed to
`server.example.net:15555`, then NAT/Docker forwards it to the unchanged server port 5555.
The launcher calls the configured public HAAPI port directly, including for client-mod downloads.
Mod approval is scoped to the HTTP origin (host and HAAPI port); a different origin requires approval.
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
- [ServerPorts](../Jondo.Unity.Core/ServerPorts.cs): fixed internal server listening ports.
- [PublicServerPorts](../Jondo.Unity.Core/PublicServerPorts.cs): configurable public destinations,
  defaulting to the server's internal ports. Launcher preferences store overrides.

Server replies advertise **client** ports, not public ports or internal listening ports. Public-port
changes belong only to the launcher and NAT/Docker configuration.

## Transport security

The relay is TCP forwarding, not a VPN: it does **not** add encryption or authenticate the remote
machine. In particular, port 8888 carries launcher login and session data over HTTP. Use the public
bind only on a trusted LAN or behind an encrypted VPN/tunnel, and restrict the server firewall to
the expected client addresses. Do not expose these ports indiscriminately to the public internet.

This limitation is explicit because a working remote connection and a secure public deployment are
different claims. The relay solves address routing; the network owner remains responsible for a
trusted or encrypted path.
