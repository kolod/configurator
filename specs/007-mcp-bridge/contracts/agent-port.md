# Contract: Agent Port and Settings

## Address

`https://127.0.0.1:47504/mcp`, or another chosen local address. HTTP/1.1 over TLS 1.2, with the certificate in `ConfiguratorBridge.pem`. It is the transport "Streamable HTTP" of the MCP specification; versions, sessions and streams are those of the connected MCP server.

Each request needs `Authorization: Bearer <token>`.

## Answers of the bridge itself

Checked from top to bottom, first the head and then the body; only the 48 connections are counted before the body. Nothing of these requests reaches the MCP server.

| Status | Cause |
|--------|-------|
| 400 | not a request of HTTP/1.1, or its length or its chunks are unclear |
| 408 | the head was not complete within 10 s, or nothing more of the body came for 10 s |
| 431 | the head is longer than 32 KB; after the check of the token also when the fields to be passed on do not fit into one message of the [exchange](bridge-exchange.md#message), 16,384 bytes and 255 fields |
| 421 | `Host` names no address of this port |
| 403 | `Origin` is present: the request comes from a web page |
| 404 | path other than `/mcp` |
| 401 | token missing or wrong; after 1 s |
| 405 | method other than GET, POST, DELETE |
| 413 | body longer than 4 MB |
| 503 | no MCP server connected, 32 calls are open, or 48 connections with the right token are open |

Of a request that was passed on:

| Status | Cause |
|--------|-------|
| 502 | connection to the MCP server lost, or its answer cannot be used; **the result is unknown** |

Answers other than `text/event-stream` are sent only when they are complete, at most 4 MB, so this status is always possible for them. Of an event stream each event is sent as soon as it is complete. If a stream had begun, an event of which only a part has come is left out, and the same error comes as the last event.
A standing GET stream is only ended.

A 401 has the field `WWW-Authenticate: Bearer`, a 405 the field `Allow`. After an answer of the first table the connection ends, except after a 503 without an MCP server or with 32 calls, and a 431 after the check of the token.

The body after the check of the token is `{"jsonrpc":"2.0","error":{"code":-32000,"message":"…"}}`, in English; in the event with the `id` of the request. Before it there is no body.

A connection without a request is closed after 60 s, and so is one whose agent takes nothing of its answer for 60 s. Of the connections that have not shown the token yet 16 are possible; a further one takes the place of another.

## Settings for Claude Code

Two parts, shown and saved separately. The first contains the token.

For `.mcp.json` of a project, or the field `mcpServers` of the user configuration:

```json
{
  "mcpServers": {
    "configurator": {
      "type": "http",
      "url": "https://127.0.0.1:47504/mcp",
      "headers": { "Authorization": "Bearer <token>" }
    }
  }
}
```

For `settings.json` in the folder `.claude` of the user:

```json
{
  "env": { "NODE_EXTRA_CA_CERTS": "C:\\Tools\\ConfiguratorBridge.pem" }
}
```

Shown with them:

- Join them with what is already in these files. Do not put `.mcp.json` with the token into a repository.
- The second part belongs to the user. In the settings of a project Claude Code 2.1.175 did not use it ([research.md](../research.md), R-1).
- If `NODE_EXTRA_CA_CERTS` is already set, add the content of `ConfiguratorBridge.pem` to that file instead.
- Start Claude Code again afterwards. If the MCP server was not connected at its start, connect again with `/mcp`.
- When the program is moved to another folder, the second part has to be taken over again.

No command line with the token is offered, because other programs can see arguments.

## General settings

Address, token, name and value of the header field, path of the certificate file and its SHA-256 fingerprint, each to be copied singly. An agent that cannot trust a given certificate cannot be used; there is no way without the check.
