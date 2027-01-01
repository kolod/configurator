# Safety Review: MCP Server in the Main Program

**Purpose**: Compare the feature with the Principles I, II, IV and VIII of the constitution
**Reviewed**: 2027-01-01, by the one who wrote the code; an independent review is still due

# Part 1: Changes Proposed by an Agent

Before anything used them: the plan and the execution of a proposal (T041, T042) and every rule of Principle I.

**Code**: `ChangePlanner.CheckProposal`, `ChangePlanner.PlanProposal`, `ChangePlanner.WithIncluded`, `ProposalCheck`, `ChangePlan`, `ChangeExecutor`, `ArchiveTarget`

## Rules of Principle I

- [x] **Reading writes nothing.** `CheckProposal` and `PlanProposal` only read; every test of `ProposalPlanTests` looks at the writes of the device afterwards.
- [x] **Started by the user, after the display.** The executor takes only a `Confirmation`, and only `ChangePlan.Confirm` makes one. The result of `CheckProposal` is not a plan and cannot be confirmed. A plan has device, connection, present and new values. That a person sees it is the matter of T045 to T048 and of the test `NoOtherPublicWayToAWrite`.
- [x] **Device fits the description.** A known mismatch blocks the check on arrival and the plan; an unknown model needs `Decision.ModelConfirmed`. The executor identifies the device again and stops with `DeviceChanged` before the copy.
- [x] **Values are checked, never corrected.** Type, range, step, options and limits by other values are checked on arrival, for the plan and again by the executor, with the same `ValueConverter` as for a person. On arrival the values of marked items are checked too.
- [x] **Read-only never, marked ones only by choice.** `FindReason` is the one of a restore. That an agent names an item is not a choice: on arrival the marks are told, and the plan leaves the items out until the person has named each.
- [x] **Not while running.** The condition is checked on arrival, for the plan and by reading just before each write. If it is unknown, the person has to accept it for each item.
- [x] **No commands.** Unlocking and commit steps are not sent for a proposal. A parameter that resets the device or starts something is marked `dangerous` in its description; it is written only if the person has ticked this parameter. The tools for agents have no command of their own.
- [x] **Copy first.** It has all values that can be read. It cannot be declined: `Confirm` ignores `CopyDeclined` for this kind, also as an answer to `IncompleteCopyAccepted`, and the executor refuses to start without a target. If saving fails, nothing is written. A new file never replaces another one.
- [x] **Read back.** As for all writes; an unknown result stays unknown.
- [x] **An error stops, and the report is complete.** Tests break the connection at every request of a confirmed proposal in three ways and compare the report with the registers of the device.
- [x] **Router and converter.** The same session and the same line. A converter needs `Decision.ConverterAccepted`.
- [x] **Secrets.** A secret item is refused on arrival, also if the device has this value already, because the answer would tell it. It is refused again in the plan, whatever was chosen. The copy goes to a file and never to the agent, and secret values are left out of it. The person is not asked whether to include them, which FR-033 permits.

## Findings

| # | Finding | Result |
|---|---------|--------|
| 1 | A write-only item passes for a single change of a person, with an unknown present value. For a proposal this would break FR-034: its value is not in the copy | corrected: `PresentValueUnknown` for this kind, on arrival and in the plan |
| 2 | `IncompleteCopyAccepted` counted as answered if the copy was declined | corrected for this kind; tested |
| 3 | The list of changes could be altered by the caller after the plan was made | corrected: the plan has its own list; tested |
| 4 | A plan of the kind `Change` needs no copy. If the code for agents used `PlanChanges`, the copy would be missing without an error | `NoOtherPublicWayToAWrite` looks that nothing in `Configurator.Core.Agents` calls `PlanChanges`, `PlanRestore` or `Confirm` (T038) |
| 5 | The copy is as old as the display, at most 12 minutes. The executor compares again only the changed values and those that they depend on | accepted, as for a restore; research R-7 |

# Part 2: The Whole Feature

After all tools were there (T071). In brackets the tests; the rules one by one are in [data-model.md](../data-model.md#tests-of-the-rules).

## Principle I: the person decides

- [x] **No agent can write.** The part for agents can neither make a confirmation nor call a plan without a copy (`NoOtherPublicWayToAWrite`, `NoOtherWayToAChangeOfTheOpenFile`). A confirmation comes only from a dialog, for exactly the list that was shown, and works once.
- [x] **No confirmation by accident.** "Refuse" is preselected, Enter in a list accepts nothing, Esc decides nothing, and no dialog opens by itself (`AProposalIsShownConfirmedAndReported`, `EscLeavesItOpenAndRefusingEndsIt`).
- [x] **The words of the agent** are plain text, shortened, and marked as its own (`TheWordsOfTheAgentArePlainText`). What is written is told by the list, not by the reason.
- [x] **Nothing happens twice.** A repeated request, an unknown session and a cut connection lead to at most one proposal and one write (`ARepeatedRequestDoesNotProposeAgain`, `AConnectionThatIsCutBeforeTheAnswerLosesAndDoublesNothing`).
- [x] **Off at the start**, no function permitted at first, visible while on, ended by one action; a function taken away ends its requests and its proposal (`AccessBeginsOnlyAfterTheNoticeAndEndsWithTheProgram`, `NothingIsPermittedAtFirst`, `TakingAFunctionAwayEndsWhatIsRunning`).
- [x] **The person comes first.** A command of the person ends reading and searching for an agent, but never a confirmed write (`ACommandOfThePersonComesFirst`, `TheEndOfTheAccessDoesNotStopAConfirmedWrite`).
- [x] **A description from an agent** can be wrong in a way that harms the device. It is marked, every dialog before a write says so, each lost protection has a box of its own, and after opening such a file the protections that known descriptions have and it has not are named (`EachLostProtectionIsAcceptedByItself`, `EveryDialogBeforeAWriteNamesTheAgent`, `AfterOpeningTheMissingProtectionsAreNamed`).

## Principle II: files

- [x] **Versions stay.** Changed values are a new version; a new description leaves every version byte for byte and is refused if a stored value would be lost (`ADescriptionIsReplacedAndTheVersionsStay`).
- [x] **A copy of the whole file first**, compared with the original; without it nothing is changed (`WithoutTheCopyNothingIsChanged`). A file that another program has changed is not touched (`AFileThatWasChangedIsNotTouched`).
- [x] **Secret values** are not saved because of an agent: neither in the backup before a proposal nor in a new version or a new file. The copy of the whole file is an exception that loses nothing: it has what the file had before.
- [x] **Incomplete backups** are marked and need a decision before the write.
- [x] **Limits** against a flood of files: 50 files and 100 MB in one access (`TheNumberAndSizeAreLimited`, `TheSizeOfAllFilesIsLimited`).

## Principle IV: both ways of connection

- [x] **Direct.** The port is open only while access is on, for this computer unless another local address was chosen after a warning; never forwarded. TLS 1.2, a certificate for these addresses, a token of 256 bits; `Origin` and a foreign `Host` are refused (`ThePortIsOpenOnlyWhileAccessIsOn`, `TheRefusalsOfTheBridgeHoldHereToo`, `AddressesOfTheInternetAreRefused`).
- [x] **Through the bridge.** The program only calls and opens no port; both sides prove that they know the key (`TheProgramOpensNoPort`, `SomebodyInBetweenIsNoticed`).
- [x] **The same work gives the same** answers, log and requests to the device in both ways (`AnswersLogAndRequestsToTheDeviceAreTheSame`).
- [x] **Strangers** cannot keep the agent out, and a new token ends the old one at once (`StrangersCannotKeepTheAgentOut`, `ANewKeyEndsTheFormerOneAtOnce`).
- [x] **Keys** are in the settings file only encrypted for the user of Windows (`SecretsAreOnlyEncrypted`), and in no log.
- [x] **One file, nothing left behind.** Under 5 MB, without the place of its build (`IsSmall`, `TellsNoPlaceOfTheBuild`). The one exception, a key in the key store while the port is open, is in the "Complexity Tracking" of the [plan](../plan.md) (`NoKeyIsLeftInTheKeyStore`).

## Principle VIII: limits of the access

- [x] **Files.** An agent reaches the open file, the descriptions that the program offers, and new files in one folder by name only. The folder of descriptions is out of reach for writing, also if the settings file was changed by hand (`AnyOtherFileIsOutOfReach`, `WrongNames`, `TheFolderOfDescriptionsStaysUntouched`).
- [x] **No language model** in the program, and no connection to one.
- [x] **The log** records the work of agents, not process values; it is limited to 100 MB and deletes only its own files (`SizeIsLimited`).

## Log

- [x] **Before the action.** Request, confirmation and backup are on the disk before the next step; without the log nothing is changed (`WithoutTheLogNothingIsWritten`, `AnInterruptedRequestCanBeRecognised`).
- [x] **Without secrets** (`NoSecretValueLeavesTheProgram`, `KeysAreNotInTheLogEvenIfTheAgentWritesThem`), and no agent gets it (`TheLogIsNotOfferedToAgents`).
- [x] **Readable by others.** A reader made from [agent-log.md](../contracts/agent-log.md) alone understood every line (T069).

## Found and corrected in this phase

| # | Finding | Result |
|---|---------|--------|
| 1 | No test failed if the backup went into the open file in spite of edits that were not saved, if it had secret values there, if a replaced token was written into the log, or if the size of new files had no limit | tests added; the program was right |
| 2 | [mcp-tools.md](../contracts/mcp-tools.md) described many results only in words, and not that `disconnect_device` is refused while the device has changed values that are in no file, and that a description can be changed only without a connection | added |
| 3 | [agent-log.md](../contracts/agent-log.md) did not name the reasons of a refusal, `length`, and when an answer is shortened | added |
| 4 | A test compared whether an answer came as a stream, which depends on the load of the computer | corrected |

## What remains

- **The person can be persuaded.** An agent, or a text that it has read, can give a wrong reason. The program shows device, values and limits, but whether a value is right only the person can tell. Whoever confirms without reading has no protection but the limits of the description.
- **The provider of the language model** gets whatever the agent reads; the program asks once before the first start, and the README says so.
- **Secret is only what the description marks.** The value of a parameter without the mark goes to the agent and into the log. An agent learns that secret parameters exist, and their names.
- **What the description says in free text** is given to the agent. Values of secret parameters are replaced there only if they have at least three characters.
- **The same user of Windows.** Another program of this user can read token, settings and log, and could press buttons in the window. This cannot be prevented by a program without more rights.
- **With the bridge** the messages are readable in the memory of the computer of the bridge; see its [review](../../007-mcp-bridge/checklists/safety.md).
- **The token is readable** in the settings of the agent and, after "Copy", in the clipboard.
- **The agent can be wrong about the result** if it does not ask for it. The log and the window have the right one.
- **Not tried**: a real device, the bridge on a second computer, Windows 7, a firewall, a person who does not know this part. These are the checks of T073 in the [quickstart](../quickstart.md#by-hand-before-a-release).
