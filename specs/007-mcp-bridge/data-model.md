# Data Model: MCP Bridge

## Entities

| Entity | Fields | Rules |
|--------|--------|-------|
| BridgeSettings | name, outer port, agent address, agent port, forwarding wanted, key, token, identity, forwarding left behind, language, window, certificate path | `ConfiguratorBridge.ini`; every field optional; an unusable value counts as missing. The two ports differ. Key, token and identity are encrypted for the user (R-2). The certificate path is where the public certificate was written last; if it is another one now, the program was moved and the user is told (FR-028) |
| Key | as `RouterKey` | for the MCP server only |
| AgentToken | 32 random bytes | written as base64url, 43 characters; independent of the key |
| BridgeIdentity | certificate, private key, addresses in it | made at the first start for 127.0.0.1 and the agent address; replaced when the agent address changes to one that is not in it. Public part in `ConfiguratorBridge.pem` |
| AgentAddress | IPv4 address | 127.0.0.1 by default; otherwise one of this computer in 10/8, 172.16/12, 192.168/16 or 169.254/16; anything else is refused (FR-021) |
| ServerConnection | name, version, address, since, state | at most one. Name and version are told by the other side: at most 100 characters, control characters replaced |
| Call | number, method, fields, body, state | belongs to one HTTP request of an agent; numbers are not used again within a connection |
| Forwarding | public address, public port, end, limited or not, state, failure | only for the outer port (FR-008) |
| BridgeStatus | states of both ports, server, agent sessions, forwarding, numbers of requests, answers and failures, time of the last request, last refusal, number of refusals since the last MCP server, failure | for window and command line; never contents (FR-030) |

An *agent session* is shown as "connected" while a connection of an agent with the right token is open or was used within the last 30 s, because agents close connections between requests. Only POST requests are counted; the standing GET stream is not.

"Access data" in the specification is the token, and "identity of the bridge" is its certificate for the agent port with the private key.

## State of the bridge

```text
Stopped → Waiting → Connected → Waiting …
   ↑__________|__________|   by "Stop", closing, or a port that cannot be opened
```

- "Start" opens both ports; if one cannot be opened, the other is closed again and the cause is told.
- Waiting: agents are answered with 503. Connected: calls are passed on.
- A loss is noticed after 8 s without a message. The time in which the computer sleeps counts, so after waking up the connection is lost at once. Running calls end as in R-5.
- A new key ends the connection of the MCP server, a new token those of the agents (FR-016). Both ask first if somebody is connected.

## State of a call

```text
New → Passed on → Answer begun → Done
 │        └────────────┴→ Cancelled (agent gone) | Lost (MCP server gone: result unknown)
 └→ Refused (no MCP server, too many calls, body too large): nothing reached the MCP server
```

A call is passed on once. Up to 4 MB of an answer wait for a slow agent or for the end of an answer that is no event stream; then the call is cancelled and fails with 502, so that it does not hold up the others.

## State of the forwarding

```text
Off | Searching → Active → Off
          └→ Failed: not found, refused, taken, cannot be noted, unusable answers, other
```

A failure never ends the waiting. After every failure and a failed renewal the bridge tries again every 5 minutes. A renewal is not shown; "Active" becomes "Failed" only when the time of the forwarding is over. A missing or private public address is no failure, but is told as a warning beside "Active".

What has become of an unlimited forwarding of an earlier run is told separately: none, removed, remaining.
