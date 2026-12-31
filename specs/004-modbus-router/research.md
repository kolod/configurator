# Research: Modbus RTU through a Router

What common converters do is in [converters.md](converters.md). "Trial" means a small program for .NET Framework 4.8 that was run on
Windows 11 (build 26300) on 2026-12-29; it is not part of the repository. The protected connection was tried on Windows 7 SP1 on 2026-12-30 (see [quickstart.md](quickstart.md)).

## R-1 A common key together with TLS

**Decision**: TLS 1.2 by `SslStream` with a certificate that the router makes at each start. Inside it both sides prove that they have the key with
SCRAM-SHA-256-PLUS (RFC 5802, RFC 7677), bound to the certificate (`tls-server-end-point`, RFC 5929). The router is always the TLS server and the SCRAM server,
whoever opened the network connection. The certificate itself is not checked against any authority: the bound proof replaces that.

**Rationale**: `SslStream` knows certificates only, no common keys. With the bound proof somebody in between has another certificate, so the proof they receive is useless
to them and the one they send is wrong. Every part is a published method; only hash, HMAC and PBKDF2 of the class library are called.
The key is random with 95 bits (R-2), so also a recorded proof cannot be used to guess it.

Trial: the handshake takes 27 ms on one computer, both with the router as the waiting and as the calling side; a message of 20 bytes there and back takes 0.04 ms;
the binding is the SHA-256 hash of the certificate, which can be calculated without the binding interface of Windows. PBKDF2 gives the value of the example in RFC 7677.

- `SslProtocols.Tls12` is given explicitly, because Windows 7 knows TLS 1.2 but does not use it by default.
- RFC 7677 asks for the session hash extension or no resumption of sessions. `SslStream` does not tell about the first, so resumption is prevented: each connection
  uses a new random server name.

**Alternatives considered**: TLS with a pre-shared key (needs a cryptographic library of about the size of the whole allowed executable); own encryption with AES and HMAC (forbidden by
the constitution); certificates that the user has to carry over (cannot be read out by phone); no encryption (decided against by the user).

## R-2 Form of the key

**Decision**: 20 characters in five groups of four, `XXXX-XXXX-XXXX-XXXX-XXXX`, digits and capital letters without I, L, O and U. 19 characters are random, the last one is a check
character. Letter case, spaces and hyphens are ignored; I and L are read as 1, O as 0. No other keys are accepted.

The characters stand for the numbers 0 to 31 in the order `0123456789ABCDEFGHJKMNPQRSTVWXYZ`. Reckoning in GF(32) with x^5 + x^2 + 1: beginning with 0, for each of the 20 characters the sum is
doubled and the number of the character is added (exclusive or). At the end it has to be 0. Every single wrong character and every exchange of two different characters is noticed.
Example: `0123-4567-89AB-CDEF-GHJT`.

**Rationale**: it can be read out by phone, a typing mistake is noticed before connecting, and a weak key cannot be chosen (FR-017a).

**Alternatives considered**: words chosen by the user (can be guessed from a recorded proof, and would need a judgement of their strength).

## R-3 The private key of the certificate

**Decision**: an RSA key of 2048 bits in a key container of the present user named `ConfiguratorRouter-<process id>-<random part>`, so that several routers in one process, as in tests, do not share one; it is removed when the router ends. At each start the router removes containers
with this prefix whose process does not exist any more.

**Rationale**: a key that is only in memory does not work: Windows answers "No credentials are available in the security package" (trial). The container is a small file in the profile of the
user. Trial: it is gone after a normal end; after a killed process it stays, and it was found by its name and removed.

**Alternatives considered**: one key built into the program (public, so the binding of R-1 would prove nothing); a permanent certificate (leaves a file outside the folder for ever).

## R-4 Where the way to the device is divided

**Decision**: `ModbusMaster` is divided into two parts. The part at the line waits for the silent interval, takes away late answers, sends, and collects bytes until an answer is
complete or the time is over. The other part repeats reads, judges the answer, knows the echo mode and keeps the record. Between them is the new interface `ILine`. The part at the line runs in the main program for a direct connection and in
the router otherwise: the same class `SerialLine`.

| Way | Class |
|-----|-------|
| direct | `SerialLine` over `Win32SerialPort` |
| router | `RouterLine` in the main program → network → `SerialLine` over `Win32SerialPort` in the router |
| transparent converter | `SerialLine` over `NetworkChannel`, a TCP connection used as a serial port |
| translating converter | `ConverterLine`, which exchanges Modbus TCP messages |

**Rationale**: times of the line must not contain delays of the network (FR-009, FR-013). Planning, reading, writing, restore and report stay untouched, so their safety rules hold for every way. The main
program judges every answer itself; the router only decides when to stop waiting.

**Alternatives considered**: sending single bytes through the router (the network would change pauses and answer times); running the whole session in the router (it would have to know
the description, and every change would need two new programs).

## R-5 The exchange between main program and router

**Decision**: messages framed as in Modbus TCP, unit identifier 0xFF, function 43/14 for recognition, and function codes 100 to 108 for the rest; see
[contracts/router-exchange.md](contracts/router-exchange.md). After the protection has begun a message may be longer than the 260 bytes of Modbus TCP, up to 1,206 bytes.

**Rationale**: Modbus leaves these codes free for own use. The limit of 260 bytes comes from the serial line; here a whole serial answer of 255 bytes, perhaps with an echo, has to fit. No other program ever
sees these messages, because they are encrypted.

**Alternatives considered**: fewer registers in one request (other requests than with a direct connection); answers in several parts (more states for nothing).

## R-6 No request is sent too late or twice

**Decision**: the router tells its clock (milliseconds since its start) in every answer. The main program reckons with this clock and gives each request the time until which it may begin on the line, 4 s ahead. The router refuses a
request that comes later. A request is never sent again by the main program on its own after the connection was lost. A request can also be withdrawn.
The main program gives a request up when, by its reckoning, "valid until" and after it the time for sending and for the longest answer are over, plus 1 s for the network. It then gives up the connection too, as `ConnectionLost`, never as a silent device.
While a late answer to an earlier request may still come, the router waits for it before it sends, and "valid until" is later by that time. If the connection breaks before the answer, the main program tells the result only after "valid until".

**Rationale**: the main program knows the clock of the router only from messages that were already under way, so its reckoning is never ahead of the real clock. When it gives a request up after this time, the
real clock is past it as well, whatever is still stuck in the network (FR-012). It needs no equal clocks of the computers. The clock has to count the time in which the computer sleeps, otherwise a
request received before the sleep could look fresh after it; `Stopwatch` does so on Windows.

**Alternatives considered**: a lifetime counted from the arrival (does not notice the time spent in the network); a limit by the time of day (clocks of computers differ).

## R-7 Noticing a lost connection

**Decision**: the main program sends "alive" every 2 s, also while a request is running; the router answers at once. Each side gives the connection up after 8 s without any message. The router tells before it stops.

**Rationale**: SC-006 asks for 10 s. The network may stand still for some seconds without harm. The own signs of life of TCP come after hours by default.

## R-8 Recognition

**Decision**: the first message is always "Read Device Identification" (43/14) with unit identifier 0xFF and the fixed transaction number `0xFE01`. Our router answers with `configurator` and `router` and the version of the exchange. No such answer
within 2 s means: not a router.

**Rationale**: the request only reads. If a transparent converter puts it on the line as it is, the first byte 0xFE is an address that Modbus reserves, not the broadcast 0, and the last two bytes are not the checksum of the others; a test
proves both. Whether another product gives the same names does not matter: without the key nothing goes on.

**Alternatives considered**: beginning with TLS (random bytes on the line of a transparent converter); an own function code (not unique; 43/14 may also give the name of a foreign converter, which FR-020b wants).

## R-9 Kind of a foreign converter

**Decision**: any well-formed Modbus TCP answer to the recognition, also a refusal, means "translating". Otherwise the search treats the converter as two lines, one of each kind, and leaves the other
one out as soon as a device answers on one. At port 502 "translating" comes first, otherwise "transparent"; a kind known from the previous session comes first in any case. Changing the kind needs a new network connection.
A calling converter would have to call again for each change, so with it all other addresses are asked in the form that was used last. A converter that tells that no device has answered has shown its kind too.

**Rationale**: `SearchPlan` already does exactly this with several ports. A new connection is needed because a translating converter takes a raw request for the beginning of a longer message and waits. If the converter is the calling side, the program
opens its network port again and waits until it calls again from the same address; many do so after some seconds. The dialog shows this and can stop it.

**Alternatives considered**: asking the user (decided against); sending both forms on one connection (confuses the converter).

## R-10 Speed and frame behind a foreign converter

**Decision**: they are not known and not asked. For calculations the lowest speed of the description is used. In a file these values are written, because the format requires them, and the kind of the way
says that they have no meaning. The search asks only addresses. The time for an answer is that of the description or the user, plus 1 s for the network and the converter.

**Rationale**: the speed is only needed for how long a long answer may take, so the lowest one is safe. Earlier builds of the program can still open such a file.

## R-11 Late and foreign answers behind converters

**Decision**: translating: only the answer with the transaction number of the request counts. Transparent: while working with a device that was found, the network connection is renewed after a missing answer if the program is the calling side. During a search, and if the converter calls, the rule of the direct
connection applies: silence for the time of an answer, with the allowance of R-10. After a renewed connection this silence is kept as well: some converters send an answer to every connection that they have at that moment, also to a new one.
The number of a request to a translating converter lies between 0xF800 and 0xFDFF, so that it is harmless on a line if the converter is transparent (R-8).
A write without an answer is "unknown", because what is read afterwards may come from a memory. Exceptions 0x0A and 0x0B count as "no answer".

**Rationale**: these are the only means that the converters give. A search has up to 247 silent addresses, and so many connections one after the other are too much for a small device; an answer from another address is recognised there anyway. What remains is the case of FR-021e that another program asks the same device for the same number of registers at the same moment; the assumption that the main program is alone excludes it.

## R-12 Values from the memory of a converter

**Decision**: it cannot be recognised reliably, so it is told (FR-021c): a decision before the first write in a connection, and a line in every report. The result "written and verified" of a translating converter gets the words "according to the converter".

**Rationale**: measuring how fast an answer comes does not separate a fast line from a memory. Reading back later would only help if the time of the memory were known.

## R-13 One file with a window and a command line

**Decision**: the router is a console program with the manifest entry `consoleAllocationPolicy` = `detached`. Without arguments it leaves a console that belongs to it alone and shows the window.

**Rationale**: only for a console program shells wait, take the exit code and pass Ctrl+C on. Trial: started on its own there is no console window; from cmd and PowerShell the text and the exit code arrive and the shell waits.
Before Windows 11 24H2 the entry is not known; there a console window appears for a moment when the router is started by a double click. That is accepted.

**Alternatives considered**: a window program that joins the console (the shell does not wait and mixes its prompt with the output); two files (FR-024 wants one).

Texts go to the console in UTF-8; the former code page is restored at the end.

## R-14 Network port

**Decision**: 47502 is proposed in both programs; 502 when the user connects to a converter is only offered as a choice in the list of ports. The waiting side listens on IPv4 and IPv6 and takes the port for itself alone.

**Rationale**: according to the list of IANA (2026-12-29) 47502 is not assigned, and it lies below the range from which Windows takes ports for outgoing connections. 502 and 802 have another meaning.

## R-15 Keeping the key

**Decision**: the router keeps its key in `ConfiguratorRouter.ini` as text. The main program keeps one only if the user ticks a box, encrypted by Windows for the present user (`ProtectedData`); on another computer it is
asked again. On the command line the key comes from the settings file or from a file named by `--key-file`.

**Rationale**: the router must start without anybody, and its folder can be prepared and sent. The main program often travels on a stick.

## R-16 Code common to both programs

**Decision**: everything about the exchange is in `Configurator.Core`. The router is a new project `Configurator.Router` that compiles the few common files of the window (`LocalizedForm`, `UiFont`, `AppText`, `EmbeddedLibraries`, `ErrorDialog`, `TextDialog`, `QuestionDialog`) as links and has text tables of its own.

**Rationale**: no file moves, and no further library has to be embedded. The router uses only public members of the library, among which nothing can write a parameter.

**Since feature 007** a third program, `Configurator.Bridge`, links the same files of the window, and `ConsoleEnd`, `NativeMethods` and `QuestionForm` of the router. In the library, what router and bridge both need moved into files of its own: the key container from `RouterCertificate` to `KeyContainer`, and the time limit
and the check of the encryption from `ProtectedStream` to `Protection`. `RouteWaiter` can also listen on one given address. The behaviour of the router did not change.

## R-17 Connection kept between search and work

**Decision**: a connection to a router or converter belongs to the `Workspace`, not to a search or session. It lives from the dialog until going offline or until the dialog is closed without connecting; only the serial port is opened and released in between.

**Rationale**: a router that calls would otherwise have to call again after each search.

## R-18 Clocks in the tests

**Decision**: the simulated line keeps its virtual clock, which `SerialLine` gets. `RouterHost` and `RouteConnection` get a clock and their times (alive, loss, valid until, limits before the proof) from outside through internal constructors; tests use the real clock with times shortened in proportion,
and a clock moved by hand for late requests. SC-002 is a test of its own: a line that takes as long as 19200 bit/s really does, once directly and once through the router.

**Rationale**: the network in the tests is real and cannot follow a virtual clock; with a virtual line a comparison of times would show only the network.
