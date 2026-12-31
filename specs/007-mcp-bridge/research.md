# Research: MCP Bridge

"Trial" means a small program for .NET Framework 4.8 with Claude Code 2.1.175 on Windows 11, run on 2026-12-31 with a configuration folder of its own; it is not part of the repository. References "004, R-n" are to the
[research of the router](../004-modbus-router/research.md).

## R-1 How the agent trusts the bridge

**Decision**: HTTPS with TLS 1.2 and a certificate that the bridge makes itself, for the addresses of the agent port only. It says that it is not an authority (basic constraints), and it has **no** key usage field. Its public part is in `ConfiguratorBridge.pem` beside
the program; Claude Code gets the path in `NODE_EXTRA_CA_CERTS`, in the field `env` of its `settings.json`.

**Rationale**: nothing in Windows is changed, no question of the system appears, and because the certificate cannot sign others, it cannot be misused to imitate other servers, even if its key is stolen.

| Certificate in the trial | Claude Code | Node.js 24 |
|--------------------------|-------------|------------|
| self-made, not an authority | connects | accepted |
| the same with extended key usage "server" | connects | accepted |
| the same with key usage "signature, key encipherment" | **refuses** | accepted |
| self-made, is an authority | connects | accepted |
| own authority and a certificate signed by it | connects | refused |
| any, without `NODE_EXTRA_CA_CERTS` | refuses | – |

The variable worked both from the environment and from `settings.json` in the configuration folder of the user. In the settings of a project (`.claude/settings.json`) it had no effect on `claude mcp list`, also when the folder was marked as trusted; so the second part belongs into the settings of the user.

Only one file can be named there. If the user already has one, the content of both files has to be joined; the bridge says so.

**Alternatives considered**: the certificate store of Windows (writes to the registry, forbidden by the constitution; trust for all programs); a small program between agent and bridge over standard input (FR-022 excludes it; it remains the way out if an agent cannot be made to trust);
HTTP without encryption within the computer (FR-014, FR-017).

## R-2 Identity and secrets over restarts

**Decision**: the private key of the certificate, the token and the key for the MCP server are in `ConfiguratorBridge.ini`, encrypted by Windows for the present user (`ProtectedData`). At the start the private key goes into a temporary key container as in 004, R-3. If they cannot be decrypted, for
example on another computer, new ones are made and the user is told that the settings of the agent have to be taken over again. The certificate is valid for 20 years and is replaced when the address of the agent port changes to one that it does not contain.

**Rationale**: FR-028. Trial: Claude Code connects with a key that was encrypted, decrypted and imported again, and no container is left at the end. Unlike the router the bridge runs at the desk of its user, so nobody needs its file on another computer.

**Alternatives considered**: a permanent key container (leaves a file outside the folder for ever); plain text as in the router (the token gives access to the equipment, and nothing here needs it readable).

## R-3 HTTP server

**Decision**: a small HTTP/1.1 server of our own over `SslStream`: requests with `Content-Length` or in chunks, several requests in one connection one after the other, answers with `Content-Length` or in chunks. Everything else is refused. Limits: head 32 KB, body 4 MB, 10 s for the head, 64 connections: 48 that have shown the right token, and 16 others, of which one has to make room for a further one as in R-7. A connection without a request is closed after 60 s.

**Rationale**: `HttpListener` needs administrator rights for HTTPS, because the certificate is bound to the port for the whole system. Without ALPN clients use HTTP/1.1. Trial: about 40 lines were enough for Claude Code.

**Alternatives considered**: `HttpListener` (above); an embedded web server (size, dependency).

## R-4 The bridge passes HTTP exchanges on, not MCP

**Decision**: each HTTP request of the agent becomes a call to the MCP server: method, permitted header fields and body; the answer comes back as status, header fields and parts of the body, those of an event stream at once, any other answer when it is complete (R-5). Permitted from the agent: `Accept`, `Content-Type`, `Last-Event-ID` and all
that begin with `Mcp-`; from the MCP server: `Content-Type`, `Cache-Control`, `Allow`, `Retry-After` and `Mcp-`. The token never goes on.

**Rationale**: the MCP versions differ much. Up to 2025-11-25 there is a handshake, a session number and a standing GET stream; 2026-07-28 has none of them, and there the end of a stream cancels its request. Claude Code 2.1.175 asked for 2025-11-25 in the trial and opened the
GET stream. If the bridge knew the messages, it would need both, and a change for each new version. This way only the MCP server decides which versions it speaks, and FR-023 and FR-029 hold by construction.

**Alternatives considered**: single MCP messages (above); passing the bytes of the TLS connection on (the user decided for two sections).

## R-5 Failures

**Decision**: a failure of the bridge is an HTTP status with a JSON-RPC error as the body, in English.

| Case | To the agent |
|------|--------------|
| no MCP server | 503, "No MCP server is connected to the bridge." |
| lost, answer not begun | 502, "The connection to the MCP server was lost. The result of the request is unknown." |
| lost, answer begun as an event stream | an event with this error and the `id` of the request, then the end |
| lost, other answer begun | 502 as above: such an answer is held back until it is complete, at most 4 MB, so nothing of it has been sent yet |
| lost, standing GET stream | the connection is ended; it has no result |

The `id` is read from the body only in the third case, by the JSON reader of the class library (`JsonReaderWriterFactory`). The bridge repeats nothing. If the agent ends its connection, the MCP server gets "cancel"; what this means depends on the version of MCP, so the MCP server decides.
After a loss the MCP server does not know former sessions; it answers 404 as MCP demands, and the agent begins a new session.

**Rationale**: trial: with 503 Claude Code records the text of the error word for word. With 401 it writes that the server rejected the configured `Authorization` header, and tries no login of its own. During the use of a tool the model gets the texts of 502, of 503 and of the last event, and tells that the result is unknown ([quickstart.md](quickstart.md), results).

**Alternatives considered**: holding requests until an MCP server calls (the agent would seem to hang, and a write could happen long after it was wanted).

## R-6 Port forwarding

**Decision**: UPnP by our own code: search by SSDP on the network card that has the way to the internet, then SOAP by `HttpWebRequest`, for `WANIPConnection` and `WANPPPConnection`. `AddPortMapping` for TCP with a duration of 3,600 s, renewed every 20 minutes and after a change of address; `DeletePortMapping` at the end.

- The search goes to the multicast address and, because of firewalls, also to the standard gateway itself, twice within 4 s. Of several connections of a router the one that is connected is used.
- Error 718 (taken): 5 ports are tried, beginning with the outer port; the one that was given is shown. Before each `AddPortMapping` a `GetSpecificPortMappingEntry` (714: free) tells whether an entry is our own by description, client and port. This is necessary: an entry of another program on the same computer is replaced without an error.
- Error 606: not allowed. 724 (both ports have to be the same) for another port counts as taken. Everything else is shown with its number.
- Error 725 (only unlimited): told to the user; duration 0. Router, port and target are noted in the settings before the entry is made, and without a note it is not made. The next start of the program or of the bridge removes the entry if its description and target are still ours. There is one note: if the computer was moved to a second such router before the first entry could be removed, only the second one is remembered.
- A failed renewal is tried again every 5 minutes and is told only when the time of the entry is over, because until then nothing has changed.
- `GetExternalIPAddress` gives the public address. Private addresses and 100.64.0.0/10 mean that a call from the internet will not arrive.
- Untrusted: only answers from the address of the standard gateway count; the addresses in them must have the same host; no redirection, no proxy, at most 256 KB, 5 s, XML without DTD. The answers are only used for display and for the forwarding itself.

**Rationale**: the COM interface of Windows (`NATUPnP`) knows no duration and depends on a service that is often switched off. The error codes are those of the UPnP specifications WANIPConnection:1 and :2 (606 only in :2; 724 and 725 also have to be understood with :2).

**Trial** (2026-12-31, with a small program, on a router with MiniUPnPd 2.1, Xiaomi MI-R3G V2 with firmware for RT-N56U): it answers a search in 0.05 s, by multicast and directly, and gives a port other than 1900 for its description and a relative address for the control. An entry for 120 s was made, read back, renewed by a second `AddPortMapping`, and removed. A missing entry gives status 500 with error 714; removing a missing entry is answered as a success. The errors 606, 718, 724 and 725 did not occur there; they are only simulated in the tests.

**Alternatives considered**: NAT-PMP and PCP (not asked for; can follow if many routers need them); a public server that tells the address (a connection that the user did not choose).

IPv6 needs no forwarding but often a rule in the internet router; this is only told.

## R-7 Protection of the outer port

**Decision**: as 004, R-1 (TLS 1.2, SCRAM-SHA-256-PLUS bound to the certificate, key as in 004, R-2), with the bridge as TLS and SCRAM server. Differences: TLS begins with the first byte, the version is told inside it, and the user name is `configurator-mcp`. The certificate is a new one at each start and is not that of the agent port.

**Rationale**: the outer port can be open to the whole internet, so before the proof it shows nothing but TLS. There are no foreign converters to be recognised here.

At most 32 callers without a proof, 4 of one address, 10 s each. If all places are taken, the oldest that is older than 3 s has to go, and if there is none, one chosen at random; the same among the callers of one address if these have all their places. Addresses of IPv6 with the same first 64 bits count as one. So a new caller always gets a place, and nobody can keep all of them; the right caller needs well under 1 s and calls again if it was unlucky. A wrong key is answered after 1 s. With 95 random bits guessing is hopeless anyway; the limits protect the computer.

**Alternatives considered**: a lock after wrong keys (a stranger could lock the right one out).

## R-8 A second MCP server

**Decision**: a caller with the right key while another is connected: the bridge asks the present one for a sign of life. Without an answer within 3 s the new one takes its place, otherwise it is refused as "in use".

**Rationale**: the MCP server often notices a broken connection before the bridge and calls again at once (FR-004).

## R-9 Checks at the agent port

**Decision**: in this order, before anything is passed on: field `Host` names an address of the agent port, otherwise 421; field `Origin` present: 403; path `/mcp`, otherwise 404; token right, otherwise 401 after 1 s; method GET, POST or DELETE, otherwise 405. The token has 32 random bytes and is compared in constant time.

**Rationale**: MCP demands the check of `Origin`. Trial: Claude Code sends none, and no agent supported here runs in a browser. `Host` stops web pages that let a name of theirs point to this computer.

## R-10 Ports

**Decision**: 47503 for the outer port and 47504 for the agent port are proposed. On 127.0.0.1 only, not on ::1, so that there is one address and one certificate.

**Rationale**: according to the list of IANA (2026-12-31) both are not assigned (47101 to 47556), and they lie below the range from which Windows takes ports for outgoing connections. They follow the 47502 of the router.

## R-11 Common code

**Decision**: from the router come `RouterKey`, `Scram`, `RouteWaiter`, `ReachableAddresses`, `SettingsFile`, the key container and the time limit of the handshake. `RouterMessage` stays with the router: its form comes from Modbus and is limited to 1,200 bytes. Tests with times and cut connections follow 004, R-18.
