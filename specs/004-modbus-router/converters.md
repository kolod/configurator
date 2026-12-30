# Common Serial-to-Network Converters

Research for [spec.md](spec.md), 2026-12-29. It is based on published manuals and specifications; no converter was tried.

## What they do

| Property | Seen in | Consequence |
|---|---|---|
| Two kinds: translation between Modbus TCP and Modbus RTU, or bytes passed on unchanged | Waveshare [1], USR [2], Moxa [3][4] | Both kinds are supported (FR-021) |
| Port 502 when translating; transparent ports differ (Waveshare: 4196) | [1][5] | 502 is proposed only for the translating kind (FR-002) |
| The converter waits or calls, for both kinds | [1][2] | Both directions (FR-021) |
| A calling converter may first send a greeting (its MAC address or free text, up to 33 bytes) and later signs of life | [1][2] | Not taken for answers (FR-021e), but shown if it names the converter (FR-020b) |
| **Values are answered from memory.** Waveshare: on by default when set by its own configuration program, off when set in the browser, never when it is the calling side; a command is repeated on the line until 5 s after the last question. Moxa: agent mode and learned commands | [1][3] | A value read back may be old (FR-021c) |
| A silent device: exceptions 0x0A and 0x0B can be switched off; then there is no answer at all. 0x0B is also sent for an answer with a wrong checksum | Lantronix [6], Moxa [3] | Silence and 0x0B both mean "unknown" after a write (FR-021e) |
| Transparent: an answer is sent to all connected programs; answers carry no mark | USR [2], Waveshare [1] | After a missing answer an old one must not be taken for the next (FR-021e) |
| Unit identifier 0 may be turned into device 1 | Lantronix [6] | 0 is never used, not for recognition either (FR-020a) |
| Requests sent ahead are queued | Lantronix [6], Moxa [3] | One request at a time |
| Line settings can be changed over the network (RFC 2217) in a separate mode | Moxa NPort 6000 [4] | Not every converter, and not in the Modbus mode: out of scope |

## What the specifications allow

- Function codes 65-72 and 100-110 are free for own use, but not guaranteed to be unique [7]. An answer to an own code alone therefore does not prove that the other side is our router.
- Function 43/14 reads the identification of a device: manufacturer, product, version [7]. It only reads.
- Unit identifier 0xFF is recommended for the addressed station itself; for a gateway the other values are devices on the line [8].
- A Modbus TCP message carries 253 bytes, a serial frame has 256 with address and checksum [7]. A whole serial frame inside an own function is therefore a little shorter than the longest one.
- Modbus/TCP Security requires TLS 1.2 or newer with certificates on both sides, on port 802 [9]. It knows no common key.

## Directions for the plan

1. Recognition: a read-only identification request to unit 0xFF, before encryption starts. An encrypted greeting must not be sent first: a transparent converter would put it on the
   line as random bytes. The bytes of the request must also be harmless on the line, that is, not form a valid serial frame.
2. Our router answers with its product name and the version of the exchange; the encrypted part begins only after that. An attacker could suppress the answer, therefore the
   warning of FR-021a.
3. To be decided: how the common key is joined with TLS in .NET Framework on Windows 7, where TLS 1.2 may have to be requested explicitly and keys instead of certificates are not offered by the class library.
4. Transparent kind: the end of an answer is found by its length and checksum, not by pauses, because a network splits and joins data.
5. To be checked on real converters: limits for the number of registers in one request, and unusual refusals of devices.
6. Kind of a foreign converter: the same read request is sent to a device in both forms, and the form of the answer decides. Each form needs a new network connection, because a
   translating converter would take the first bytes of a raw request for a header and wait for the rest. A Modbus TCP request must not form a valid serial frame on the line of a transparent
   converter.
7. Showing which converter is connected: the answer to function 43/14 or the greeting. The manuals read here do not say that converters answer 43/14 for themselves, so many will stay
   unknown.

## Sources

1. [Waveshare, UART/RS485 TO ETH (B) user manual](https://files.waveshare.com/upload/5/5f/Uart-to-eth-b-user-manual-en-v1.pdf), chapters 4.7, 7 and 8
2. [USR-N510 user manual](https://cdn.shopify.com/s/files/1/1386/3791/files/User_Manual_USR-N510-User-Manual_V1.0.8.01.pdf), chapters 2.2 and 2.4
3. [Moxa MGate MB3660 user manual](https://moxa.com/getmedia/e268c7b0-8b21-47ac-9610-250a877e88cc/moxa-mgate-mb3660-series-manual-v6.4.pdf)
4. [Moxa NPort 6000 user manual](https://moxa.com/getmedia/c722bdc3-87a9-4a13-aaef-ccbd8f70df2a/moxa-nport-6000-series-manual-v17.4.pdf), RFC2217 mode
5. [Waveshare wiki, RS485 TO ETH (B)](https://www.waveshare.com/wiki/RS485_TO_ETH_%28B%29)
6. [Lantronix, Modbus Protocol User Guide](https://www.lantronix.com/pdf/Modbus_Protocol_UG.pdf), chapter 3
7. [Modbus Application Protocol V1.1b](https://cars.uchicago.edu/software/epics/Modbus_Application_Protocol_V1_1b.pdf)
8. [Modbus Messaging on TCP/IP Implementation Guide](https://www.modbus.org/file/secure/messagingimplementationguide.pdf)
9. [Modbus/TCP Security](https://www.modbus.org/file/secure/modbussecurityprotocol.pdf)
