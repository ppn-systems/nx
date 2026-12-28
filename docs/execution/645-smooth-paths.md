# 645 — Start, open, type and scroll without hitches

- **Type:** perf (client)
- **Scope:** `ui/`, `app/Nx.Shell`, `socket/Nx.Socket.Sessions`
- **Depends on:** nothing. Prompts 643 (phone keyboard: root view, composer views, header) and 644 (Android AOT: project and workflow files) run at the same time; stay out of what they own where you can.
- **Declared paths:** `ui/Nx.UI.Components/`, `ui/Nx.UI.ViewModels/`, `ui/Nx.UI.Storage/`, `ui/Nx.UI.Core/`, `app/Nx.Shell/`, `socket/Nx.Socket.Sessions/`, `tests/app/`

## Findings

- The owner uses the app on a mid-range phone and wants it as smooth as possible. Everything on the UI thread costs several times what it costs on a desktop.
- PRs #831 and #833 took the section switch from about 660 to 84 ms until the list shows, and a room's opening block from about 190 to 135 ms (headless, 200 messages). With every row replaced by an empty box the opening still took 63 to 69 ms: about half of what is left lies **outside** the message rows and was not looked into.
- Not measured so far: the start until the first list is on screen from local data, scrolling the conversation list, typing in the composer, a burst of incoming messages while reading, pictures arriving while scrolling, and the phone layout (360 to 412 px wide) at all.

Where the time goes is not known. Do not take a guess for a finding.

## Decided

1. **Measure first**, headless in the phone layout and in the wide one, with a large account (300 conversations, 200 messages with pictures, reactions and quotes in the open one), master as the base:
   opening a room (outside the rows), scrolling the conversation list, ten letters typed into the composer (including a Vietnamese composition), twenty messages arriving in the open room and twenty in others, start from local data to the first list, five pictures arriving during a scroll. For each: the longest UI-thread block, layout passes, controls created, allocations.
2. Fix the **three to five biggest** and leave the rest. The table shows which and why. What proves cheap stays as it is.
3. Fixes remove work: not building what is hidden, not refilling what did not change, not laying out twice, decoding and reading off the UI thread, one update for a burst. No delay, no "load later" that makes content jump, no lower picture quality that can be seen.
4. Order, unread counts, read receipts, drafts and the scroll position behave as today.

## Definition of done

- The table before and after, two alternating runs each, and what is left with where it goes.
- Each fix has a test that counts work (controls, passes, refills, decodes) and fails without the fix; never one that measures time.
- For each fix a test that the content still appears and changes as before.

## Constraints

- Tests run on the single UI thread fixture; the full UI run needs about 12 GB, so nothing beside it.
- No new package. No change of a wire type or of the local schema.
- Privacy stays: a locked account's data is not kept in a new cache, and a cache is emptied where the old one was.

## Verification

`Nx.UI.Tests`, the shell, storage and session tests and `Nx.Architecture.Tests` in full.

## Out of scope

The Android build (644), the keyboard (643), the server, tree reuse in rows (left out in 642 with reason), anchoring the message list at its end (#832).
