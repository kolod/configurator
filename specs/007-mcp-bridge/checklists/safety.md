# Safety Review: MCP Bridge

**Purpose**: review of the feature with Principles I and IV of the [constitution](../../../.specify/memory/constitution.md), above all of both open network ports
**Reviewed**: 2026-12-31, phases 1 to 8, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading `Core/Bridging`, the common parts in `Core/Routing` and the bridge program; breaking the rules in a temporary copy (109 violations,
see [data-model.md](../data-model.md#where-the-rules-are-tested)); and an MCP server and an agent made only from
[bridge-exchange.md](../contracts/bridge-exchange.md) and [agent-port.md](../contracts/agent-port.md) in another language, which worked with the code of the bridge (57 checks)

The bridge has no device, no description and no command that writes. What it makes possible is that an agent reaches the MCP server of the main program,
which is **not made yet**. The rules for it are named at the end; without them the bridge must not be connected to real equipment.

## Principle I

- [x] **No way to a write.** The bridge can use only the public members of the library, among which nothing can write a parameter without a confirmation
  (`TheProgramUsesOnlyPublicMembersOfTheLibrary`, `NoOtherPublicWayToAWrite`).
- [x] **Nothing is decided here.** The bridge passes on every request, whatever it asks for, and says so in the contract for the MCP server ("Safety"). It has no setting that
  permits or confirms something, so nobody can rely on it by mistake.
- [x] **At most once.** Each request is passed on once, also when either connection is cut before or after any message
  (`TheConnectionToTheMcpServerIsCutAnywhere`, `TheConnectionToTheAgentIsCutAnywhere`). Nothing is kept for later: without an MCP server a request is refused at once
  (`WithoutAnMcpServerTheAgentLearnsItAndCanGoOnLater`), so no write can happen long after it was wanted.
- [x] **Unknown stays unknown.** After a loss, a cancelled or an unusable answer the agent is told that the result is unknown, also in the middle of a stream
  (`EveryRunningRequestLearnsIt`, `AnUnusableAnswerIsAFailureWithAnUnknownResult`).
- [x] **Off by default, visible, ended at any time.** Starting the program opens nothing (`NothingIsOpenAtTheStart`, `ShowsItsWindow`). The window shows both connections and the
  numbers of requests; "Stop" acts at once and without a question (`StopAsksNothing`, `NobodyCanHoldUpTheStop`, `NothingIsPassedOnAfterwards`).
- [x] **The right equipment.** The window names the MCP server and its address. The agent sees only one bridge at a time; which device is meant is told by the MCP server.

## The outer port

- [x] **Nothing but TLS before the proof** (`NothingButTlsIsShownBeforeTheProof`). Only TLS 1.2 with at least 128 bits (`OlderVersionsOfTlsAreRefused`).
- [x] **Both sides prove the key**, bound to the certificate, so nobody in between is unnoticed (`SomebodyInBetweenIsNoticed`). The proof of a router is none here
  (`TheProofOfARouterIsNoProofHere`). The key has 95 random bits and is not sent (`NothingSecretIsReadableAnywhere`).
- [x] **Known methods only.** TLS of Windows and the SCRAM of feature 004, which did not change. There is no way without them and no setting.
- [x] **Strangers.** 32 places, 4 of one address, 10 s each, short messages only; a new caller always gets a place. The right MCP server comes in within 10 s in spite of 40 silent callers
  and a steady stream of new ones (`SilentCallersCannotKeepTheMcpServerOut`, `ASteadyStreamOfCallersCannotKeepItOutEither`, `RandomAndLongDataDoNotEndTheWaiting`).
- [x] **After the proof.** Wrong messages end the connection (`AWrongMcpServerIsSentAway`). An answer waits in at most 4 MB, 32 calls run at a time. Its fields are checked, so an
  MCP server cannot add something to the answers of the bridge. Its name is made harmless before it is shown (`TheNameIsMadeHarmless`).

## The agent port

- [x] **Only this computer** unless another local address is chosen after a warning; addresses of the internet are refused, also in the settings file and as an argument
  (`ThePortIsOpenOnlyAtTheChosenAddress`, `OnlyAddressesOfThisComputerOrALocalNetworkArePossible`).
- [x] **The agent recognises the bridge** by a certificate that is valid for these addresses only and is no authority (`IsOnlyForTheWantedAddressesAndNoAuthority`, `AnotherIdentityIsNotTrusted`). A
  program that takes the port before the bridge does not get the token.
- [x] **The bridge recognises the agent** by 256 random bits, checked before anything is passed on; a wrong token is answered late (`EveryRefusalComesInItsOrderAndNothingIsPassedOn`,
  `AWrongTokenIsAnsweredLate`). The token never goes to the MCP server (`OnlyPermittedFieldsArePassedOnAndNeverTheToken`).
- [x] **Web pages.** Every request with `Origin` is refused, and so is a foreign `Host`, by which a page could let a name of its own point to this computer.
- [x] **Requests that two programs could understand differently** are refused: unclear or double lengths, folded lines, bare line feeds (`WhatIsNotClearIsRefused`).
- [x] **Limits** of head, body, time and connections; those without a token have places of their own and cannot take those of agents (`ConnectionsWithoutATokenAreLimited`).

## Internet router (Principle IV)

- [x] **Only by choice**, after a warning, and only the outer port (`NothingIsSentIfItIsNotChosen`, `TheOuterPortIsForwardedUntilTheEnd`).
- [x] **Limited to an hour** and removed at the end. One without an end is noted before it is made, told, and removed by the next start
  (`OneWithoutAnEndIsNotedAndRemoved`, `OneLeftBehindIsRemovedAndTold`).
- [x] **Forwardings of others** are neither changed nor removed (`OtherPortsAreTriedAndForeignEntriesStay`).
- [x] **Untrusted answers** are limited in size and time and lead to no other host (`WrongAnswersEndNothing`, `NoOtherHostIsCalled`).

## Secrets and traces

- [x] **Key, token and identity** are in the settings file only encrypted for the user of Windows (`SecretsAreOnlyEncrypted`), and are refused as arguments (`SecretsAreRefusedAndNotRepeated`).
- [x] **Each of them can be replaced**; connections with the old one end (`ANewKeyEndsTheConnectionWithTheOldOne`, `ANewTokenEndsTheConnectionsWithTheOldOne`).
- [x] **Contents** are neither shown nor saved and in no message, also not after a failure (`NothingSecretIsReadableAnywhere`, `NoPublicMemberGivesContents`). The bridge reads only the `id` of a request, and only
  to tell a loss in the middle of a stream.
- [x] **Traces.** The two keys that Windows needs in its key store while the bridge runs are removed at the end, or after a kill at the next start (`TheKeyOfAnEndedBridgeIsRemoved`,
  `AfterAnEndByForceTheNextStartCleansUp`). This exception is in the "Complexity Tracking" of the [plan](../plan.md).
- [x] **One file, no installation, no rights of an administrator** (`IsSmall`, `TheManifestAsksForNoRights`, `WorksFromAnEmptyFolder`).

## Found and corrected in this phase

- **An event stream with mixed ends of lines** (LF, then CR LF) was passed on only with the next event. The end of an event is now recognised there too (`EventsStayWhole`).
- **The contracts** did not say what happens to a second MCP server while the first is silent, to the rest of a request that is answered early, and to answers that are too long, and named
  no status for a body that does not come. All of it is in the contracts now.
- **The name of the user in the programs.** Router and bridge contained the path of the folder in which they were built if the drive was written as "c:" (`DoesNotTellWhereItWasBuilt`).
- **Eleven gaps in the tests**, not in the program; see [data-model.md](../data-model.md#where-the-rules-are-tested).

## What the MCP server has to do

The bridge is only the way. The feature that makes the MCP server needs a review of its own with Principle I. It must assume that an agent errs, repeats, or has been misled by what it has read:

- offer tools that only read and propose; every write needs the confirmation of a person in the window of the main program;
- be off until the user switches it on, show that an agent has access, and end it at any time;
- keep back device passwords, keys and values that the description marks as secret;
- not carry out a request with a session number that it does not know.

## What remains

- **The computer of the bridge.** Whoever controls it, or runs programs as the same user of Windows, can read the messages, the key and the token. This cannot be avoided with two separate connections (FR-015)
  and stands in the README.
- **The provider of the language model** gets whatever the agent reads. This is a decision of the user; the README says so.
- **The settings of the agent** contain the token in readable form, and so does the clipboard after "Copy", including its history if Windows keeps one.
- **A certificate that the agent trusts for 20 years.** It is valid for the addresses of the bridge only, but the agent goes on trusting it after the bridge is no longer used, until the user removes the variable.
- **Names in the network.** Whoever can reach the outer port gets a certificate with the name "configurator". Length and time of the messages can be seen too.
- **Blocking.** The places at the outer port cannot be taken for good, but whoever fills the line of the internet connection can still disturb it.
- **IPv6.** Without a firewall in the internet router the outer port can be reached from the internet by IPv6 without a forwarding. The key protects it there in the same way.
- **UPnP itself has no protection.** Another program in the local network can remove or change the forwarding. It cannot get through the proof of the key.
- **Not tried**: a real internet router with this program, a call over the internet, two computers, a firewall, and Windows 7. These checks "By hand, before a release" in the
  [quickstart](../quickstart.md#by-hand-before-a-release) are due before a release (T052).
