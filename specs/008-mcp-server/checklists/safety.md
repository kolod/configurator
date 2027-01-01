# Safety Review: Changes Proposed by an Agent

**Purpose**: Compare the plan and the execution of a proposal (T041, T042) with every rule of Principle I of the constitution, before anything uses them
**Reviewed**: 2027-01-01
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
