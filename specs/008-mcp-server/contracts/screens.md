# Contract: Window

All texts in six languages. Nothing here opens by itself in front of the person, except messages after an action of the person.

## Menu "Agents"

| Command | Available |
|---------|-----------|
| Access … | always |
| Show proposal … | a proposal waits for a decision |
| Stop access | access is on; acts at once |
| Show log | there is a log |

"Show log" shows the last entries in the program itself, the newest first, and names the file. The window starts no other program (Principle I).

## Dialog "Access of agents"

- Six boxes for the functions, each with one line on what it allows. "Write parameters" and "Change files" say that every change has to be confirmed here; "Change files" also that new files can be created in the folder. Changes apply at once while access is on.
- "Connection", beside the heading: *Directly* or *Through the bridge*; only the fields of the chosen kind are shown.
  - Direct: address (this computer first), port, "New token", "Settings for the agent …"; the key of an agent is called token in all windows, as in the bridge program. Another address asks before it is taken. A new token asks if an agent is connected.
  - Bridge: address, port, key (masked, with "Show"), "Remember the key".
- Folder for new files and backups, folder of the log, each with "Choose …".
- "Start access" / "Stop access" and the state in words; with the bridge: it is being called, connected with its name, or why not and that it is called again. What is missing or wrong in the chosen fields is told at the start. Fields of the connection and the folders are locked while access is on.
- Before the first start: an agent passes on what it reads to the provider of its language model; "Start" or "Cancel". "Cancel" is preselected.

"Settings for the agent" is the same dialog as in the bridge program.

## Bar in the main window

Only while access is on, below the toolbar, without a tab stop until it is clicked: state ("Agents: waiting", "Claude Code: reading, 40 of 350"), "Stop access". With the bridge also "calling the bridge" and "no connection to the bridge, calling again"; the dialog tells why. It turns to the warning colour if the log cannot be written or the connection is lost.

An open proposal adds: "Agent proposes 3 changes, 9 min left", "Show", "Refuse". The button of the window in the taskbar flashes once.

The title of the main window begins with "Agent access" while it is on, so that it can be seen when minimized.

## Dialog "Proposal of an agent"

Based on the dialog before a restore ([screens.md](../../003-user-interface/contracts/screens.md)), with the same device, list and decisions, and:

- first line: name of the agent, "says about itself"; its reason in a frame, plain text, at most 6 lines visible, scrollable;
- one box for **each** dangerous, communication or device-specific parameter; without it this parameter is not written, and the agent learns that;
- no way to decline the backup; its place is named; an incomplete one lists what is missing and needs a box;
- a note if the description is not verified or comes from an agent;
- "Write" and "Refuse"; "Refuse" is preselected; Esc only closes the dialog, and the proposal stays open;
- the time left; at its end "Write" is disabled and the reason shown.

For files: name of the file, place of the backup, differences of the values, or of the description line by line; above them each protection taken away in a list with a box of its own, and a box for values that the new version will not have. Characters that are not visible are shown as `\u200B`. Of the reason at most 4 lines are visible here.

After writing the usual report is shown, and the backup is named. For files a message names the new version and the copy of the file from before, or why nothing was changed.

## Other places

- A command of the person that needs the device while an agent searches or reads stays enabled, ends that work and then begins.
- Source line: "description from an agent, not verified". Each dialog before a write says the same.
- The bar of the agents names the last file that one has created, and how many there are.
- After opening a file whose description comes from an agent: the protections that it lacks compared with known descriptions of the same device, if there are any.
- The list of versions shows the name of the agent.
- Closing the program while an agent works or a proposal is being written: the existing question of a running write; otherwise access simply ends.
