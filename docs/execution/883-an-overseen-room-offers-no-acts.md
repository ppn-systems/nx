# 883 — A message in an overseen room offers only what reads

> **Type:** fix
> **Scope:** `client`
> **Depends on:** 878 merged. 872, 881 and 882 run at the same time in other parts of the app.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.Components/Views/Timeline/**`
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,chat-rules}/**`

**Skills:** `avalonia-client`, `chat-rules`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Somebody who oversees a room presses "Pin" and gets an error, in a room they were only meant to read.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A message in a room somebody only oversees offers acts that are refused (H4)

**What is wrong.** `MessageActionPolicy` reads `IsOverseeReadOnly` only for the recall of customer messages; `CanReply` is even true because of it, and the menu of a message in an overseen room lists "Pin" (test case in `MessageMenuListHeadlessTests`, review of https://github.com/ppn-systems/nx/pull/1187). Oversee mode is read-only (D13), and the server refuses these acts of somebody who is not a member.

**Checked by a second reader.** Read in the code. First find out for each act (reply, reaction, pin, edit, recall, share, follow-up, delete for me, answer of a poll, and what else a message offers by button, menu, sheet, swipe, double click or key) what the server answers to somebody who oversees the room and is no member, and put the table into the pull request.

**Do.** In a room with `IsOverseeReadOnly` a message offers only what reads or copies: no reply, reaction, pin, edit, recall or any other act that writes into the room or that the server refuses. The rule stands in one place of `MessageActionPolicy` and every surface follows it. An act that only changes the own device or another room stays if it works today. Where the menu would be empty it is not offered.

**Mind.** Copying, saving a file and looking at details stay possible, as today.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Rooms of which the person is a member stay as they are, also when they may oversee others.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One table test goes over every act of a message in an overseen room and in the same room as a member
- [ ] The case that asserts `Pin` for an overseen room now asserts that it is not there
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
