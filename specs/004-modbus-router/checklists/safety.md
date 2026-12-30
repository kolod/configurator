# Safety Review: Modbus Router

**Purpose**: review of the feature with Principle I and with the protection required by Principle IV of the
[constitution](../../../.specify/memory/constitution.md)
**Reviewed**: 2026-12-30, phases 1 to 8, by Claude (AI) together with the implementation; no independent person has reviewed it yet
**Method**: reading `Core/Routing`, `SerialLine`, `ModbusMaster`, `ChangePlan`, `ChangeExecutor`, `Workspace`, the dialogs and the router program;
breaking the rules in a temporary copy (216 violations, each noticed by a test, see [data-model.md](../data-model.md#where-the-rules-are-tested)); and a main program made only from
[router-exchange.md](../contracts/router-exchange.md) in another language, which worked with the real router program (38 checks)

The ways to a write are in the reviews of [002](../../002-modbus-rtu/checklists/safety.md) and
[003](../../003-user-interface/checklists/safety.md) and did not change. This one covers what lies between the program and the device.

## Principle I

- [x] **No new way to a write.** `ChangeExecutor` with a `Confirmation` is still the only one (`NoOtherPublicWayToAWrite`,
  `TheProgramUsesOnlyPublicMembersOfTheLibrary`). The router knows no parameters and has no command that writes.
- [x] **Nothing is sent without the user.** Choosing a way, connecting to a router and recognising a converter send nothing to a line. The
  recognition is no valid frame if a transparent converter puts it there, and its first byte is no address
  (`TheRecognitionIsNoFrameOfALine`, `NothingIsAValidFrameByChance`).
- [x] **The right line.** Router and serial port are named wherever the device is, in particular before every write
  (`TheMainWindowNamesTheRouterEverywhere`). The router keeps a port under the name under which it was chosen, and recognises its adapter by the
  serial number after it was plugged in again (`AnAdapterIsRecognisedUnderAnotherName`). The identity of the device is compared
  as with a direct connection.
- [x] **Sent at most once.** The router sends a frame unchanged and once, and never one of its own (`EveryRequestIsSentOnce`,
  `WrongRequestsAreRefusedAndNeverSent`). The main program never repeats a write or a message.
- [x] **Not sent too late.** Every request has a time until which it is valid, measured by the clock of the router; it is checked again right
  before sending. The end of the connection withdraws it (`ARequestThatComesTooLateIsNotSent`, `ARequestIsNotSentAfterTheEndOfTheConnection`,
  `AWriteThatIsHeldUpIsNotSentLater`).
- [x] **Unknown stays unknown.** The connection was cut before and after every message of a restore: the report agrees with the registers, and
  a write without a result is unknown (`ReportAgreesWithTheDeviceWhereverTheConnectionBreaks`). After a loss the program waits until the
  router cannot send the request any more before it tells the result.
- [x] **Right answers.** Late answers are not mixed up (`LateAnswersAreNotMixedUp`). A slow network does not make a device look silent, and
  a lost connection is not told as a silent device (`ASlowNetworkDoesNotMakeADeviceSilent`, `ANetworkThatStandsStillIsNoticed`).
- [x] **Cancellation and stop.** A request can be withdrawn until it is sent. Stopping the router finishes the present request, tells the
  main program and releases the ports; the window asks first if a main program is connected
  (`StoppingFinishesTheRequestAndTellsTheMainProgram`, `AsksBeforeAMainProgramLosesTheDevice`).

## Foreign converters

- [x] **Only what a direct connection sends**, apart from the recognition. The program never changes their settings.
- [x] **The kind is found by reading.** Nothing is written before a device has answered a read.
- [x] **Memory.** Before the first write in each connection the user has to accept that the converter may answer from its memory
  (`AConverterHasToBeAccepted`). The report says "written, according to the converter" (`TheReportTellsWhoConfirmed`).
- [x] **Missing and wrong answers.** Exceptions 0A and 0B and silence are not told as a refusal by the device. A write without an answer is
  unknown, and a late answer is not taken for the next one (`AMissingAnswerIsNoRefusal`, `AWriteWithoutAnAnswerStaysUnknown`,
  `ALateAnswerIsNotTakenForTheNext`).
- [x] **Communication settings.** Before such a change the program says that the converter must be changed by hand afterwards
  (`CommunicationSettingsNeedTheToolsOfTheConverter`).

## The protection (Principle IV, FR-017 to FR-019)

- [x] **Only known methods.** TLS 1.2 of Windows and SCRAM-SHA-256-PLUS (RFC 5802, RFC 7677), bound to the certificate. SCRAM is written here,
  because .NET Framework has none; it uses the hash functions of .NET, and the example of the standard is a test (`ExampleOfTheStandard`).
- [x] **Both sides prove the key.** Somebody in between with another certificate, a router without the key and a main program without it are
  refused (`SomebodyInBetweenIsNoticed`, `ARouterWithoutTheKeyIsNotUsed`, `AWrongKeyIsRefused`).
- [x] **No way out.** `ProtectedStream` is the only connection to a router; there is no setting, and a failure ends the connection. Without a
  key a router is refused.
- [x] **The key.** 95 random bits, so trying out has no prospect of success. It is not sent and is not in archives, records, messages or
  exceptions (`TheKeyIsInNoMessage`, `ARecordOfTheTrafficTellsNothing`, `TheKeyIsNotInItsDescription`). As an argument it is refused.
- [x] **Before the proof** the router tells only what it is and the version of the exchange. A wrong key is answered after 1 s; at most
  four callers are examined at a time, 10 s each (`OnlyFourCallersWithoutProofAtATime`, `TheTimeIsLimitedInEveryStep`).
- [x] **Foreign data** end only their own connection and cause nothing on the line (`RandomDataEndsTheConnection`,
  `ForeignRequestsAreRefused`, `RandomDataDoesNotEndTheWaiting`).
- [x] **Network ports** are opened only by a command, and closed when a router has connected or waiting ends
  (`TheNetworkPortIsOpenOnlyWhileWaiting`, `NothingIsOpenAtTheStart`, `ChoosingToWaitOpensNothing`).
- [x] **Only the address that was given** is called (`TheRouterCallsOnlyTheAddressGiven`).
- [x] **No stranger by mistake.** A converter needs the consent of the user, with a separate warning if a router was expected. While waiting
  with a key it is refused without a question (`WaitingWithAKeyRefusesItWithoutAQuestion`, `AnExpectedRouterIsASeparateQuestion`).
- [x] **The router shows no contents**, only numbers of requests and answers (`TheStatusTellsWhatHappens`).
- [x] **Traces.** The key of the certificate is removed at the end, and one left by a killed router at the next start
  (`TheKeyOfAnEndedRouterIsRemoved`). This exception is in the "Complexity Tracking" of the [plan](../plan.md).

## Gaps found by breaking the rules

Three gaps in the tests, not in the programs. Tests were added.

- A request that came too late for the router could have been told as a silent device
  (`ARequestThatWasTooLateForTheRouterIsALostConnection`).
- The router could have ignored the pause that a device needs (`TheLineGetsTheRequestWithItsTimes`).
- The main program could have depended on the router to notice a silent network (`EachSideNoticesTheSilenceByItself`).

Found in the review and corrected: both programs contained the path of the folder in which they were built, and with it the name of the
user (`DoesNotTellWhereItWasBuilt`).

## What remains

- **The key in the settings.** The router keeps it readable in `ConfiguratorRouter.ini`, the main program in `Configurator.ini` if the user
  wants that. Whoever can read these files, for example on a lost USB stick, can use the router.
- **Names in the network.** Whoever can reach the port learns that a router of this project runs there. Length and time of the messages can be
  seen too.
- **Blocking.** Somebody who occupies all four places can keep the right main program out for as long as they go on. Nothing reaches the
  line, but the router cannot be used.
- **Other programs on the line.** The router opens its port alone, but a converter may serve several programs at a time. The program cannot
  notice that.
- **Memory of converters.** A value that was read back may come from it; the program can only say so.
- **Equipment out of sight.** Through a router the user does not see the machine. The confirmation names router and device, but nobody can
  check from afar whether somebody stands beside it. Agree on every change with a person at the equipment.
- **Not tried**: a real network between two computers, a firewall, real converters, and writing to a real device in any way. These checks
  "By hand" in the [quickstart](../quickstart.md) are due before a release (T059).
