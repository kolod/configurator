# Contract: Exchange between MCP Server and Bridge, version 1

For whoever builds the MCP server. It *calls* and the bridge *waits*; the proposed port is 47503. Numbers have the high byte first. `text` is UTF-8 with 2 bytes for its length in front.

## Safety

The bridge neither checks nor limits what an agent asks for. The MCP server decides what is permitted, and a person confirms every write in its window. It must assume that an agent can send any request, also repeatedly.

## Protection

1. TCP, then TLS 1.2 at once, with a cipher of at least 128 bits. The bridge is the TLS server. Its certificate is not checked against an authority; the proof is bound to it.
2. The caller sends *hello*. The bridge answers *welcome*, or *version not supported* and ends the connection.
3. SCRAM-SHA-256-PLUS as in the [contract of the router](../../004-modbus-router/contracts/router-exchange.md#authentication), with the same rules for nonce, salt, iterations and password, but with the user name `configurator-mcp`. The caller checks the signature of the bridge before it sends anything else.
4. The caller sends *who I am*. The bridge answers *accepted* or *refused*. It refuses while another MCP server is connected; if that one does not answer *alive* within 3 s, the caller takes its place.

All this has to be done within 10 s. Until *accepted* a message to the bridge has at most 2,048 bytes; anything unexpected ends the connection without an answer. Of name and version the bridge shows at most 100 characters in one line.

## Message

| Bytes | Meaning |
|-------|---------|
| 4 | number of the bytes that follow, 5 to 16,389 |
| 1 | kind |
| 4 | number of the call; 0 if it belongs to none |
| rest | data, at most 16,384 bytes |

| Kind | From | Data |
|------|------|------|
| `01` hello | server | the bytes `configurator-mcp`, version (1) |
| `02` welcome | bridge | `00`; or `01` version not supported, highest supported one (1) |
| `03` proof | both | the texts of SCRAM in their order; the last one of the bridge has `00` in front, or is only `01`: wrong key, after 1 s |
| `04` who I am | server | name (text), version of the program (text) |
| `05` accepted | bridge | name of the bridge (text), version of the program (text) |
| `06` refused | bridge | `01` another MCP server is connected |
| `10` call | bridge | method (text), number of fields (1), for each: name (text), value (text) |
| `11` body | both | a part of the body of the call or of the answer |
| `12` end | both | nothing more comes for this call from this side |
| `13` answer | server | status (2), number of fields (1), fields as in `10` |
| `14` cancel | both | from the bridge: the agent has gone; from the server: the answer cannot be finished |
| `20` alive | both | – |
| `21` alive too | both | – |
| `22` farewell | both | reason (1): `01` stopped by the user, `02` the key was replaced; nothing comes after it. Whoever receives it closes the connection at once; whoever has sent it reads and ignores the rest until then, for at most 500 ms |

## Calls

- One call is one HTTP request at the [agent port](agent-port.md): `10`, any number of `11`, `12`. The answer: `13`, any number of `11`, `12`; its status is 200 to 599, and one with 204 or 304 has no body. An answer that is complete ends the call: if the body of the request is not finished then, the bridge leaves out the rest and its `12`. Calls run at the same time, and their messages may be mixed; those of one call keep their order.
- The content follows the MCP specification for HTTP ("Streamable HTTP"). The MCP server chooses the versions it supports. Each event of a stream is sent at once; the bridge passes it on when it is complete, however it is divided into messages.
- Fields to the server: `Accept`, `Content-Type`, `Last-Event-ID` and those that begin with `Mcp-`. From the server: `Content-Type`, `Cache-Control`, `Allow`, `Retry-After` and `Mcp-`; others are left out. Names do not depend on letter case. The bridge refuses line breaks and other control characters in fields.
- After `14` both sides send nothing more for the call and ignore what still arrives. Whether a request already begun is stopped is decided by the MCP server; a write that has begun is finished and reported in its own record.
- The bridge sends each call once. After a loss, running calls are unknown to the agent; they are **not** sent again after a new connection.
- A session of MCP belongs to the connection. After a new call the server answers requests with an unknown session number with 404 and **must not carry them out**: Claude Code then begins a new session and sends the same request again.
- At most 32 calls are open at a time. A body from the agent has at most 4 MB.
- Up to 4 MB of an answer wait in the bridge, for its end, for the end of an event or for a slow agent. Beyond that, or if status or fields cannot be used, the bridge sends `14`, and the agent gets a failure.
- An answer to a number that was never used, a second `13`, and `11` or `12` before `13` end the connection.

## Signs of life

Each side sends *alive* after 2 s without sending; the other answers at once. After 8 s without a complete message the connection is lost. The MCP server then calls again after 1, 2, 5 and 10 s and then every 10 s; after a wrong key or *refused* every 10 s.

## Changes

A change that an existing side would misunderstand gets a new version. Unknown kinds from `80` on are ignored; other unknown kinds end the connection.
