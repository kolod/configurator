# Contract: Exchange between Main Program and Router, version 1

For anybody who wants to build another router. It is an extension of Modbus TCP. All numbers have the high byte first; texts are UTF-8 with one byte for their length in front (`text`).

## Roles

The *main program* sends requests and the *router* answers, whoever opened the network connection. The proposed network port is 47502.

## Message

| Bytes | Meaning |
|-------|---------|
| 2 | transaction number; an answer repeats it. `0000` only in a notice |
| 2 | `0000` |
| 2 | number of the bytes that follow |
| 1 | unit identifier, always `FF` |
| 1 | function; in a refusal with bit `80` set |
| rest | data |

The third field is 2 to 254 before the protection and at most 1,200 afterwards. Anything else ends the connection. Requests other than "alive" and "withdraw" are sent one at a time.

## Before the protection

| Function | Request | Answer |
|----------|---------|--------|
| 43 (`2B`) | `0E 01 00`; transaction number `FE01` | as in the Modbus specification: `0E 01 01 00 00 03`, then object 0 `configurator`, object 1 `router`, object 2 the version of the exchange, `1` |
| 100 (`64`) | version that is wanted (1 byte) | `00` begin, or `01` version not supported, then the highest supported one (1 byte) |

Any other message: exception 1, and nothing else happens. After `01` the main program may ask again for another version. After the answer `00` the TLS handshake follows on the same connection: TLS 1.2, no other version, with a cipher of at least 128 bits; the router is the server, its certificate is made by itself, no certificate of the main program.
Without a finished authentication the router ends the connection after 10 s; it allows at most four such connections at a time.

Recognition as it goes over the network: `FE 01 00 00 00 05 FF 2B 0E 01 00`.

## Authentication

Function 101 (`65`) carries the texts of SCRAM-SHA-256-PLUS as in RFC 5802, 2 bytes of length in front of each:

| Request | Answer |
|---------|--------|
| client-first-message | server-first-message |
| client-final-message | `00` and server-final-message, or `01` wrong key |

- Channel binding `tls-server-end-point`: the SHA-256 hash of the certificate of the router. Header `p=tls-server-end-point,,`.
- User name `configurator`. Password: the 20 characters of the key in capital letters without hyphens (its form: research R-2). At least 4,096 iterations; the main program refuses fewer, and more than 100,000.
- The nonce of the main program has at least 18 characters, otherwise the router refuses it. That of the router begins with it and is longer, and the salt has at least 8 bytes, otherwise the main program refuses them.
- The main program checks the signature of the router before it sends anything else.
- The answer to a wrong key comes after 1 s, and the connection ends.
- If another main program is connected, the router refuses the first function after the authentication with code `02`.

## After the authentication

Every answer, also a refusal, begins with the clock of the router: milliseconds, 4 bytes, wrapping around. This clock never stands still or goes back while the router has a connection, also not while its processor sleeps; if that cannot be guaranteed, the router ends the connection after the sleep.

| Function | Request | Answer after the clock |
|----------|---------|--------|
| 102 (`66`) information | – | name of the router (text), version of its program (text), number of lines (1), for each: number (1), port, adapter name, serial, vid, pid (text; empty if not known) |
| 103 (`67`) open or set a line | line (1), speed (4), parity `N`, `E` or `O` (1), stop bits (1) | status (1), port failure |
| 104 (`68`) pass on | line (1), echo (1), time for the answer in ms (2), pause in ms (2), usual length of the answer (2), valid until (4), frame | status (1), port failure, number of late bytes (2), late bytes, received bytes |
| 109 (`6D`) pass on a frame of OVEN | as 104 | as 104 |
| 105 (`69`) release the line | – | – |
| 106 (`6A`) alive | – | – |
| 107 (`6B`) withdraw | transaction number (2) | – |

- **Status**: `00` done, `01` too late, not sent; `02` withdrawn, not sent; `03` port failed. **Port failure**: kind (1) and code of the operating system (4), only with status `03`. Kinds: `01` not found, `02` in use, `03` access denied, `04` removed, `05` other.
- **Refusal codes** after the clock: `01` unknown function, `02` in use by another main program, `03` wrong data.
- **Notice** 108 (`6C`) from the router with transaction number `0000`: reason (1): `01` the router is being stopped. It comes after the answer to the present request; then the connection ends.
- If the main program does not end the connection after the notice, the router does so after 500 ms.
- The main program waits up to 10 s for the information and up to 30 s for the answer to opening or releasing a line; then it ends the connection.
- Texts of the router have at most 100 bytes. Lines that do not fit into one message are left out. The main program ignores a line whose port name contains control characters or came before.
- Only one line is open at a time. A new connection begins without an open line; the end of a connection releases it.

### Passing on

1. If the clock is past "valid until", or the request was withdrawn: do not send it.
2. If an earlier request to the same address had no complete answer, wait until the line has been quiet for the time of an answer, or twice that time if a late answer has come before; what arrives is "late". After about 8 times that time, or more after several unanswered requests, go on nevertheless. Not needed if the same bytes with function 03 are sent again.
3. Wait until 3.5 characters (1.75 ms above 19200 bit/s), and at least "pause", have passed since the last byte, and, if the last request was for another address, since this one came. Check step 1 again right before sending. Send the frame exactly as it is, **once**.
4. Collect bytes until the answer is complete or the time is over. The time counts from the moment when the request has left the line. An answer that began in time gets the additional time that its usual length needs.
5. Answer with everything received, at most 1,024 bytes, and the newest late bytes, at most 160.

"Complete" means: the bytes contain, at any position, the address of the request with (a) its function plus `80` and 3 more bytes, (b) its function, a count and as many bytes, for functions 01 to 04, where the whole answer has the usual length if one is given, or (c) function 05, 06, 15 or 16 and 6 more bytes, each time with a right checksum. With echo `02` (the adapter repeats what is sent) or `00` (not known)
the bytes of the request itself are left out first; with `00` and nothing but these bytes, wait on. `01` means that there is no echo. A router that does not want to examine the content may simply wait until the time is over; it is then slow, but right.

The router refuses (`03`) a frame that is shorter than 4 or longer than 256 bytes, has a wrong checksum, or an address other than 1 to 247. It never sends a frame of its own and never repeats one.

### Passing on a frame of OVEN

Function 109 is there since feature 006; the version of the exchange stays 1. A router that does not know it refuses it with code `01`, as every
unknown function, and sends nothing; the main program then tells the user to update the router. All rules above hold, with these differences,
because the frames are those of the [protocol of OVEN](../../005-oven-protocol/contracts/oven-exchange.md):

- The frame is exactly one request: `#`, an even number of characters `G` to `V` for 6 to 21 bytes, CR, with a right length and checksum and the
  upper three bits of the second byte 0. Everything else is refused (`03`), also a frame of Modbus. Function 104 refuses frames of OVEN. The address is the
  first byte, 0 to 255.
- Step 2: "not needed" holds if the same bytes are sent again and the frame is a request to read (bit `10` of its second byte is set). The waiting must
  not be left out after a write: its acknowledgement is the same frame and looks like the answer to reading the value.
- "Complete" means: the bytes contain, at any position, an intact frame with the address of the request, with bit `10` of the second byte 0,
  and with the code of the request or the code `0233` (a refusal). An acknowledgement equals its request, so with echo `00` or `02` the first
  appearance of the request is left out as described above.
- A TPM138 damages the acknowledgement of a write that changes something. The router collects until the time is over and passes on what came.

Opening a line is the same for both protocols, and one open line can serve both.

### Valid until

The main program reckons: clock in the last answer + time since this answer arrived + 4,000, and 8 times the time for the answer more if step 2 may be needed. It gives a request up when its reckoning has passed this value + the time for sending the frame + the time for the answer with the addition for its usual length + 1,000, and not earlier. It then ends the connection.
If the connection ends before the answer, the main program takes the result as unknown only when "valid until" and the time for sending have passed: until then the request may still reach the router.

### Alive

The main program sends "alive" every 2 s, also while another request is running; the router answers without waiting for the line. Either side ends the connection after 8 s without a complete message.

## Recognising others

The main program treats an answer to the recognition that has the right transaction number, but other names or an exception, as that of a translating converter, and shows its names. Bytes that are no message are kept as a greeting, at most 100, and skipped.

## Changes

A change that an existing router or main program would misunderstand gets a new version number. Further data at the end of an answer is ignored.
