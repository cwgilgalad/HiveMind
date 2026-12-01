# Usability test plan: Phase 0 mockups

This plan covers the short usability test that spec section 6.9 asks for before any Phase 1 UI
work. It tests the clickable mockups in [`design/mockups/`](../../design/mockups/README.md) with
Windows admins, and it checks them against the usability goal in spec section 2.

The owner runs the sessions and writes the results in `docs/ux/usability-results.md`.

**When:** as soon as the owner can find the participants. Phase 1 doesn't wait for them (decision
R85). Its first milestone builds the tree, the value list and the address bar, which these tasks
hardly test. The results should arrive before milestones M2 and M3 build Pending changes and
Search everything, and they must arrive before the first release. If they come after those
screens are built, run the same tasks on the build instead of the mockups.

## Goal and success criteria

Do admins understand the main window, Search everything and Pending changes well enough to find,
understand and change a registry value without help?

The success criteria come from spec section 2:

- **At least 90% task success** on the core find, understand and change tasks.
- **A System Usability Scale (SUS) score of 80 or more.**

How to count them:

- **Task success** is the number of tasks marked *success* divided by all task attempts, across all
  participants. A *partial* counts as not successful for the 90% figure, but report partials
  separately because they point at fixable problems. With 5 participants there are 25 attempts, so
  at most 2 can fall short. With 3 participants there are 15, so at most 1 can.
- **SUS** is the mean of the participants' SUS scores (see the questionnaire below).

## Participants

- **3 to 5 Windows admins.** Aim for a mix: desktop support, server admins, and at least one person
  who edits the registry weekly.
- They use regedit at least monthly, and none of them worked on HiveMind.
- Refer to them only as P1 to P5. Don't put names, employers or machine names in the results,
  because this repository is public.

## Setup

- **Length:** 45 minutes per session, one participant at a time, in person or over a screen share.
- **People:** a facilitator, and a note-taker if one is available.
- **Machine:** a current browser at 1440 x 900 or larger. Open `design/mockups/index.html` straight
  from disk. Nothing needs installing.
- **Theme:** ask the participant whether they prefer light or dark, and set it with View > Theme.
- **Reset between tasks:** reload `index.html`. Staged changes live only in the open page, so a
  reload clears them. The theme choice is remembered; View > Theme > System resets it.
- **Know the limits before you start:**
  - The data is fixed. Any search shows the same `tls` results, and the pending list always holds
    the same three changes.
  - Commands that aren't part of the tasks show a toast, "Not wired up in the mockup: ...". If a
    participant hits one, say "that part isn't built in the mockup", note what they expected, and
    let them carry on.

## Tasks

Read each scenario aloud, then hand over. Don't name buttons or menus. Give a hint only after two
minutes of no progress, and mark the task *partial* if a hint was needed.

| # | Task | Scenario to read aloud | Starts on | Success looks like |
|---|---|---|---|---|
| 1 | Find where inbound TLS 1.0 is controlled, by meaning. | "You need to check whether this server still accepts TLS 1.0 connections. Find the setting that controls that." | `index.html` | Opens Search everything (search box, `Ctrl+K` or Edit menu) and points to *SCHANNEL > Protocols > TLS 1.0 > Server > Enabled* in the SETTINGS section, or its preview in the Inspector. |
| 2 | Explain what `Start = 3` means for a service, using the Inspector. | "The Windows Time service has `Start` set to 3. Using what's on screen, tell me what that means." | `index.html` | Says 3 is Manual (the service starts on demand, not at boot) and says where that came from (the Inspector). Mentioning the medium risk or the service restart is a bonus. |
| 3 | Stage and apply a change with a ticket note. | "Change Windows Time so it starts automatically, under ticket CHG-1042, and apply it." | `index.html` | Stages `Start = 2`, opens Pending changes (tray, `Ctrl+Shift+Enter` or Edit menu), checks the Note / ticket field holds CHG-1042, and applies. The "Applied 3 changes" toast appears. |
| 4 | Revert yesterday's change from History. | "Someone changed the Windows Time start type yesterday. Undo that change." | `index.html` | Finds History (Inspector History tab or Go > History) and uses Revert on the "Yesterday, 16:42" entry, and says the revert waits in Pending changes. |
| 5 | Interpret an access-denied explanation. | "This search says some keys were skipped. Tell me why and what you could do about it." | `search.html` | Opens "Why was this denied?" and explains that the keys' permissions only let SYSTEM and Administrators read them, and that searching again as admin is the next step. |

Task 3's pending list always shows three changes. If the participant asks about the other two,
say they were staged earlier and ask whether the screen made that clear.

## Facilitator script

### Welcome (3 minutes)

> Thanks for helping. We're testing an early design for a registry editor, not testing you. If
> something is confusing, that's the design's fault, and it's exactly what we need to find.
>
> What you'll see is a clickable mockup. Some parts aren't built yet, and I'll tell you if you
> hit one. Nothing you do here touches a real registry.

### Consent and recording (2 minutes)

> I'd like to record the screen and audio so I don't miss anything. Only the project owner will
> see the recording, and it won't be published. Your name won't appear anywhere; you'll be P1, P2
> and so on. You can stop or skip a task at any time, and you can ask me to delete the recording
> afterwards. Is it OK to record?

Start the recording only after a clear yes. If the answer is no, take notes only.

### Thinking aloud (2 minutes)

> As you work, please think out loud: what you're looking for, what you expect to happen, and
> anything that surprises you. If you go quiet, I may ask "what are you thinking?" I can't answer
> questions about how it works during a task, but I'll answer them all at the end.

Neutral prompts to use during tasks: "What are you looking for?", "What do you expect that to
do?", "What would you do next?". Don't say whether an answer is right.

### Warm-up (3 minutes)

> Take a minute to look around this screen. Without clicking anything yet, tell me what you think
> it shows and what you could do here.

### Tasks (25 minutes)

Run tasks 1 to 5 in order, using the scenarios above. Reload the start page before each task.
Start timing when you finish reading the scenario. Stop when the participant says they're done or
at five minutes.

### Questionnaire (5 minutes)

Hand over the SUS questionnaire below. Ask the participant to answer quickly, with their first
reaction, and to answer every item.

### Debrief (5 minutes)

> - What was the easiest part? What was the hardest?
> - Was anything missing that you'd reach for in regedit?
> - When you saw the "known but not set" row, what did you think it was?
> - Would you trust the risk labels and sources in the side panel? Why?
> - Anything else you'd like to say?

Thank them and stop the recording.

## Observation sheet

Copy one sheet per participant.

Participant: P__  Date: ________  Role: ________  Theme: light / dark  Recorded: yes / no

| Task | Success / partial / fail | Time (m:ss) | Errors | Path used | Quotes |
|---|---|---|---|---|---|
| 1. Find where inbound TLS 1.0 is controlled, by meaning. | | | | | |
| 2. Explain what `Start = 3` means for a service, using the Inspector. | | | | | |
| 3. Stage and apply a change with a ticket note. | | | | | |
| 4. Revert yesterday's change from History. | | | | | |
| 5. Interpret an access-denied explanation. | | | | | |

- **Success / partial / fail:** *success* is done without a hint, *partial* is done with a hint or
  only partly, *fail* is not done or abandoned.
- **Errors:** count wrong turns (a wrong page, menu or control that the participant had to back out
  of) and note what they were.
- **Path used:** how they got there. Write one or more of: *menu*, *shortcut*, *command palette* or
  *mouse in the panes* (tree, value list, Inspector, tray or buttons).
- **Quotes:** short verbatim remarks, especially surprise, doubt or praise.

## System Usability Scale

Ask the participant to circle one number per statement, where 1 is *strongly disagree* and 5 is
*strongly agree*.

| # | Statement | 1 | 2 | 3 | 4 | 5 |
|---|---|---|---|---|---|---|
| 1 | I think that I would like to use this system frequently. | | | | | |
| 2 | I found the system unnecessarily complex. | | | | | |
| 3 | I thought the system was easy to use. | | | | | |
| 4 | I think that I would need the support of a technical person to be able to use this system. | | | | | |
| 5 | I found the various functions in this system were well integrated. | | | | | |
| 6 | I thought there was too much inconsistency in this system. | | | | | |
| 7 | I would imagine that most people would learn to use this system very quickly. | | | | | |
| 8 | I found the system very cumbersome to use. | | | | | |
| 9 | I felt very confident using the system. | | | | | |
| 10 | I needed to learn a lot of things before I could get going with this system. | | | | | |

**Scoring:**

1. For each odd-numbered item (1, 3, 5, 7, 9), the item score is the answer minus 1.
2. For each even-numbered item (2, 4, 6, 8, 10), the item score is 5 minus the answer.
3. Add the ten item scores and multiply the sum by 2.5. The result runs from 0 to 100.

For example, answers of 4 on every odd item and 2 on every even item give (5 x 3 + 5 x 3) x 2.5 =
75. The target is a mean of 80 or more across participants.

Credit: the System Usability Scale (SUS) by John Brooke, 1986.

## Results

The owner writes the results in `docs/ux/usability-results.md`. Suggested contents:

- the date, the number of participants and their roles (P1 to P5, no names)
- a table of task outcomes per participant, and the overall task success rate against the 90% target
- each participant's SUS score and the mean against the 80 target
- the paths participants used (menu, shortcut, command palette, mouse in the panes)
- the top problems, each with the task, how many participants hit it, and a proposed fix
- the decisions taken, for example a design change before Phase 1 or "no change"

If either target is missed, fix the design and repeat the affected tasks with new participants
before the screens they cover are built (decision R85).
