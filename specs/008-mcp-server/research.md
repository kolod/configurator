# Research: MCP Server in the Main Program

References "007, R-n" are to the [research of the bridge](../007-mcp-bridge/research.md), "004, R-n" to that of the [router](../004-modbus-router/research.md). Facts about MCP and Claude Code are from their documentation, read on 2026-12-31;
the trials of the bridge with Claude Code 2.1.175 (007, R-1 and R-4) hold here too, because the same HTTPS server is used.

## R-1 Versions and form of MCP

**Decision**: the versions 2025-11-25 and 2025-06-18, with `initialize`, a session number and one POST for each message. GET is answered with 405, because the server sends nothing unasked. A request with another version gets 400 without an error code of the newer version. The version 2026-07-28 is not offered yet.

**Rationale**: Claude Code asks for 2025-11-25. According to the specification a client that knows both ways tries the newer one, finds a 400 without a known error, and falls back to `initialize`. One form is less code and fewer ways to go wrong. The session also gives what FR-030 needs: a request
with an unknown session is not carried out.

**Alternatives considered**: both forms at once (no agent known to us needs it; it can follow without a change of the tools); an MCP library (none for .NET Framework 4.8 without many further assemblies, and the program must stay one small file).

## R-2 One entrance for both ways

**Decision**: the direct port and the caller of the bridge both hand over the same thing: method, permitted header fields and body, and a writer for status, fields and parts of the answer. Behind it is one `McpEndpoint`. The HTTPS server of the bridge (`AgentListener`, `AgentAccess`, `HttpReader`, `HttpWriter`, certificate, token) is
used again; what it does with an admitted request becomes a parameter. For the bridge that is `AgentExchange` as before, here the endpoint.

**Rationale**: FR-017 holds by construction, and the checked protection of the port is not written a second time. The bridge keeps its behaviour, and all its tests stay unchanged.

**Alternatives considered**: running a bridge inside the main program, which calls itself (two more encryptions, a second port); a copy of the server (two places for each correction).

## R-3 Protection of the direct port

**Decision**: as at the agent port of the bridge: TLS 1.2 with a self-made certificate, a bearer token of 256 random bits, `Host` and `Origin` checked, only loopback by default, only private addresses by choice after a warning. Proposed port 47505. The public certificate is `ConfiguratorAgent.pem` beside the program. Token and private key are in
`Configurator.ini`, encrypted for the user of Windows. "Key for the client" in the specification is this token.

**Rationale**: tried with Claude Code (007, R-1). The ports 47502 to 47504 belong to router and bridge, which may run on the same computer.

**Consequence**: while the direct port is open, one key is in the key store of Windows, as with the router and the bridge ("Complexity Tracking" in the [plan](plan.md)). If the settings file cannot be read at the moment, nothing is written over it, as the bridge does.

## R-4 Calling the bridge

**Decision**: a `BridgeCaller` made from [bridge-exchange.md](../007-mcp-bridge/contracts/bridge-exchange.md): TCP by `RouteCaller`, TLS, `ScramClient` with the user name `configurator-mcp`, then calls. The reading and writing of messages (`BridgeMessage`) is completed for the other direction. Each call has a thread; at most 32 run, as the contract says. After a loss
it calls again in the times of the contract.

**Rationale**: both sides have the same rules for messages in one class. That the contract alone is enough was shown by an independent implementation in the review of the bridge (57 checks), so using common code hides no gap. The tests run the real bridge against it.

## R-5 Long work and time limits of agents

**Decision**: a tool that uses the device, and `get_proposal` with a waiting time, answers with an event stream that begins at once. If the agent gave a `progressToken`, progress is told at most once a second and at least every 10 s, otherwise a comment line every 10 s. All other answers are plain JSON. If the agent drops the request or sends `notifications/cancelled`, reading
and searching end after the present request to the device. The answer to a dropped request cannot be fetched later.

**Rationale**: Claude Code waits 60 s for the beginning of an answer and 5 minutes without a sign (documentation "Time limits on MCP tool calls"); loading a whole device can take longer. Tried with Claude Code 2.1.175: a reading of 77 s came through. The bridge passes each event on at once.

**Alternatives considered**: resuming a stream by `Last-Event-ID` (needs a store of answers; repeating a reading does no harm).

## R-6 A proposal does not wait inside a request

**Decision**: `propose_…` checks the proposal and answers at once with its number and the state `open`. The agent asks for the result with `get_proposal`, which can wait up to 30 s for a change. The result stays available until the session ends, also after the write.

**Rationale**: FR-029. A person may need minutes, and a break of the connection must not leave it unclear what happened. Asking again never writes.

**Repetitions** (FR-030): a session keeps the numbers of its JSON-RPC requests; a number that was used already is refused. A second proposal while one is open is refused, too. The same proposal under a new number after a decision is a new question to the person, never a write by itself.

## R-7 Two steps from the proposal to the write

**Decision**:

1. On arrival `ChangePlanner.CheckProposal` reads what the changes depend on and checks everything. It is not `PlanChanges`: for that one, naming an item is already the choice of the person, so it lets secret items pass and does not tell marked ones apart. Here a secret item is always excluded, and marked ones are told as such. An exclusion other than a mark that needs a choice (dangerous, communication, device-specific) refuses the whole proposal; so does a block of the plan. The person sees only valid proposals, as a bar in the main window, not as a dialog.
2. When the person presses "Show", all values are read, as before a restore. The dialog shows the list with these values. "Write" gives a `Confirmation`; the executor compares the device and the planned values once more, saves the copy, then writes and reads back.

The plan of step 2 is a third kind beside single change and restore: `ChangeKind.Proposal`. It has a copy as in a restore, which cannot be declined, and otherwise the rules of single changes. If the executor finds another present value, nothing is written, and step 2 begins again with the new values (FR-028).

**Time**: the 10 minutes run until the confirmation. If the list has to be shown again after it, at least 2 minutes are left. If the open file has unsaved changes, the copy goes into a new file, and the open one stays as it is.

**Rationale**: nothing opens in front of what the person is typing (FR-025). The copy is as fresh as before a restore. One place writes, as now, and the test `NoOtherPublicWayToAWrite` keeps guarding it.

**Alternatives considered**: a restore of an artificial version with the changed values (would treat missing values, unlocking and comparison like a restore, and lie about the origin); a full reading on arrival (a minute of traffic for a proposal that nobody looks at, and a copy up to 10 minutes old).

**Unlocking**: descriptions declare unlocking steps only for a restore. Single changes do not send them, and neither do proposals. If the device refuses, the report says so. No description can declare a write or a password for reading, so FR-019 needs no question today; a test guards that reading sends no write.

## R-8 Work together with the person

**Decision**: all tools act through `Workspace`, on the thread of the window, as the window itself does. So there is one connection and one operation at a time. `Workspace.IsReserved` is set by the window while one of its commands or dialogs runs. A tool that needs the device or changes the state waits up to 10 s for it and is then refused with `busy`. Tools that
only look at what is loaded do not wait.

The reverse: `IsBusy` would hold up the person while an agent searches or reads for minutes. So the window gives way for the person: if a command needs the device while an operation of an agent runs, `Workspace.YieldToPerson` cancels it after the present request, and the command begins when it has ended; the agent gets `cancelled` with the cause `person`. Commands stay enabled in this state. A write is never ended this way; then the command waits as during a write of the person.

If an agent names another description than that of the open file, `connect_device` and `search_devices` refuse with `other-description`.

New in `Workspace`: `ReadItems(keys)`, which reads chosen items anew and also shows them, `PlanProposal`, and the changes of the open file. `Connect` and `Search` are used as they are. If a file is open, its description is used, as for the person. A connection made by the agent looks like any other one; `disconnect_device` works only for that.

**Rationale**: FR-020 and FR-021 with the rules that exist (`CanDo`), instead of a second way to the device beside the first.

**Alternatives considered**: a workspace of its own for the agent (two users of one serial port; the person would not see what happens).

## R-9 JSON

**Decision**: requests are read by a small strict reader of its own (`JsonTree`) into a tree, with limits: 4 MB, depth 32, 20,000 values; a name that occurs twice is refused. Answers are written by a compact writer without line breaks. The existing `JsonNodeReader` stays for files.

**Rationale**: `JsonNodeReader` uses the YAML parser, which does not read all escapes of JSON in the same way, for example a pair `\ud83d\ude00`, as some agents send it. The reader of the class library (`JsonReaderWriterFactory`), planned at first, accepts an object without its end, a comma before the end and
a text behind the value (found by the tests of T004). A request that can be understood in two ways must not be carried out. The bridge reads only the number of a request with it, for its own error messages, so it is not concerned.

## R-10 What an agent gets

**Decision**: results are one text with compact JSON; mistakes that the agent can correct are results with `isError` and a code, not errors of the protocol, as the specification advises. Lists come in pages of at most 100 rows with `next`. All tools that the program has are always listed, whatever is permitted; one that is not permitted answers with the missing function. Texts of devices and files are only values in JSON, and the
`instructions` of the server say that they are data and never a request.

**Rationale**: Claude Code accepts 25,000 tokens in one result; 100 parameters need about half. A list that changes with the permissions would need unasked messages (R-1).

**Secrets**: one class, `AgentValues`, gives values to tools, proposals and log, and it never gives one of a secret item, whatever the state is. The raw text of a description has every value of a secret item replaced: its `default`, the constants of conditions on it, the values that steps of a restoration write into it, and the same value where it stands alone elsewhere. Such a description cannot be changed by an agent, because it would lose this value (`secret-default`). A secret item can neither be removed nor get another type by a proposal, whether a value is stored or not: the refusal would tell its size. None of the shipped descriptions is concerned.

## R-11 Marks for what comes from an agent

**Decision**: a saved version gets the optional field `agent` with the name that the agent told, beside the known origins (`before-restore` for the backup, `manual` for proposed values, `device` for values that the program itself read). A description needs `verified: false` and `agent: true` under `device`; without them a description from an agent is refused with this advice.

**Rationale**: in a version, earlier builds treat an unknown field as a warning and can still read the file; a new value of `origin` they would refuse. In a description an unknown field is a mistake, so earlier builds cannot open a file with `agent: true`. That is accepted: there is no release yet, and such a file must not lose the mark without notice. The program does not have to change the YAML text of others. Both contracts of feature 001 are completed.

## R-12 Changing the open file

**Decision**: `FileChangePlan` with its own confirmation, made only by the dialog. Values: a new version from a named one with some values replaced, checked like an entry by hand. Description: the new text is read; it is refused if it has errors, another device id, or if a stored value could no longer be found or fits no more. Before saving, the whole file is copied into the folder for backups, flushed
and compared. Then `ParameterArchive.AddVersion` or the new `ReplaceDescription` saves atomically, and refuses if the file on the disk is not the one that was shown. A description can be changed only offline and without unsaved changes, because connection and edits belong to the old one.

**Rationale**: constitution, Principle II. The strict rule about stored values keeps every version complete; a draft that has to change more can be created as a new file.

## R-13 Protections that a description takes away

**Decision**: `ProtectionComparer` compares item by item, by number and also by address, so that a new number for the same register hides nothing. Reported are: a lost mark (secret, dangerous, communication, device-specific), a wider access, any change of the write condition, limits, step or options, and any change of identification, firmware range, running state or restore rules. More marks are not
reported. Each point has a tick of its own in the dialog, and without all of them the change cannot be saved.

When a file with `agent: true` is opened, its description is compared in the same way with those of the same device id in the catalog, and the result is shown once. The source line of the main window says "from an agent, not verified" all the time, and so does every dialog before a write.

**Rationale**: a judgement whether a new limit is "safer" needs knowledge of the machine, so every change is shown.

**What remains**: a description for an unknown device can leave out a mark from the beginning. Nobody can notice that automatically; the note "not verified" is all.

## R-14 Log

**Decision**: one JSON object per line in `agent-log\agent-<date>-<number>.jsonl`. A request gives two lines with the same number: `request` before anything is done, with the decision, and `result` afterwards; the first one is flushed to the disk. A `request` without `result` was interrupted. A new file begins each day and at 10 MB; the oldest are deleted above 100 MB in all. A program that finds a file in use takes the next number.
Details in [agent-log.md](contracts/agent-log.md).

**Left out**: values of secret items and of numbers that no known description has, because they could be secret; the text of descriptions, of which length and SHA-256 are written; every occurrence of token and key. Answers over 64 KB are shortened with a mark. Refused callers are counted and written once a minute for each cause, so that many of one kind do not hide another.

**Without a log** (FR-043): if a line cannot be written, access goes on for reading with a warning in the window, and every tool that is not read-only is refused with `no-log`; a confirmed proposal is not written. The start already writes a line, so the warning comes before an agent does.

**Alternatives considered**: a text in columns (answers have structure); the event log of Windows (outside the folder, needs rights).

## R-15 Files that the agent creates

**Decision**: folder `agent` beside the program by default; backups of files in `agent\backups`. A name has 1 to 100 characters of letters of any language, digits, space and `. - _ ( )`, begins and ends with a letter, digit or bracket, and is none of the reserved names of Windows; `.dpar` is added. The resulting path is resolved and has to lie directly in the folder. A folder that is, contains or lies in the folder of descriptions is refused.
At most 50 files and 100 MB created by the agent during one access; backups do not count. Without a log nothing is created.

A value for a secret item is refused. The file gets its description and one version: values given by the agent, or, with the function to read, those just read from the connected device.

## R-16 Window

**Decision**: a menu "Agents" with "Access …", "Stop access", "Open log". While access is on, a bar under the toolbar shows state, agent and present work, with "Stop access", and an open proposal with "Show" and "Refuse". Before the first start a notice about the provider of the language model has to be accepted; this is remembered. Access never starts by itself.

**Rationale**: FR-006; the bar takes no keyboard focus. Details in [screens.md](contracts/screens.md).
