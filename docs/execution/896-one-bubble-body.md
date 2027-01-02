# 896 — Incoming and outgoing messages share one bubble body (a trial)

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 891 and 892 merged. 895 runs at the same time and changes text keys in view models and views; it was told that the rows of messages are yours: use `L.…` bindings as they are.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Timeline/Rows/**`
> - `ui/Nx.UI.Components/Views/Timeline/**` and `ui/Nx.UI.Components/Styles/**` or where the styles of the bubbles live: only what the shared body needs
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`

**Skills:** `avalonia-client`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Every change of what a message shows has to be made in two files, and nearly every commit so far changed both.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. One bubble body for incoming and outgoing messages (CU9)

**What is wrong.** ui/Nx.UI.Components/Views/Timeline/Rows/IncomingMessageRow.axaml and OutgoingMessageRow.axaml share 145 of about 235 non-blank lines (runs of 37, 28 and 28). Before the folder split, 7 of their 8 and 7 commits changed both. They differ in brushes, sender header and delivery ticks.

**Checked by a second reader.** The diff of the two rows shows only brushes, the header, IsOutgoing, the ticks and the action slot. The cost in a recycled list is the real question, and the finding names it. Seven test files search inside the rows.

**Do.** As a trial: `MessageBubbleContentView` with quote, text, polls, attachment, the removed and the recalled state and the line of time and marks; one `IsOutgoing` property or style class sets the colours; header of the sender, avatar, ticks and the slot of the actions stay in the rows. Before the first edit, measure on `master`: time and memory to build a row, to fill a timeline of 500 mixed messages and to scroll through it, with the performance tests that exist (`tests/app/Nx.UI.Tests/Performance`) or a small one beside them, five runs each, median and spread. Measure the same after. If the median of building or scrolling is worse by more than the spread of the runs, do not force it: report the numbers in the pull request, leave it a draft and say "not worth it". That is a good result too.

**Mind.** One more control in a virtualized, recycled row: measure scrolling before and after; row-reuse tests apply. Drop it if the measurement worsens.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Nobody sees a difference: pictures before and after of a timeline with every kind of content (text, quote, poll, picture, file, video, edited, recalled, file removed, failed send, note, Zalo and Messenger rows), incoming and outgoing, light and dark, desktop and phone width, invented names, compared by script; 0 pixels differ or each difference is named. Do not commit them.
- Rows are recycled: a row that showed a poll and then shows a text must hold nothing of the poll. The reuse tests stay and cover the shared body for both sides.
- What a screen reader says for a message, the long press, the menu and the selection of text stay.
- Content that is built only when it is needed stays so: a text message must not build a poll.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The pull request holds the table of measurements before and after with the command that made them, and a plain verdict
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
