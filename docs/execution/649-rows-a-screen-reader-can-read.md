# 649 — A screen reader reads the rows of a conversation as people see them

- **Type:** fix (client)
- **Scope:** accessible names of list rows and of the top row of the conversation list
- **Depends on:** nothing (647 changes fixtures under `tests/app/Nx.UI.Tests/Timeline/`; merge master when told)
- **Declared paths:** `ui/Nx.UI.Components/Views/`, `ui/Nx.UI.Components/Controls/`, `ui/Nx.UI.ViewModels/Workspace/Timeline/`, `ui/Nx.UI.Core/Localization/` (both resx files and their accessor), `tests/app/Nx.UI.Tests/`, `tests/architecture/Nx.Architecture.Tests/`, `.agents/skills/avalonia-client/SKILL.md` (one line)

## Findings

- The accessibility tree of an Android emulator (CI run 52285347817, a group with one message) holds two nodes named `Nx.UI.ViewModels.Workspace.Timeline.GroupWelcomeEntryViewModel` and `Nx.UI.ViewModels.Workspace.Timeline.DateSeparatorEntryViewModel`: a row without a name of its own gets the `ToString()` of its item. TalkBack, and Narrator on Windows, would read that type name. Message rows are named well ("Owner, 11:38, xinchao646").
- Four views have a `ListBox`: `FriendsTabView`, `ConversationListView`, `ComposerContextView`, `MessageListView`. Which other rows, menu entries and combo boxes have the same fault is not known.
- The same emulator runs (prompts 644 and 646): the top row of the conversation list (search box and the plus button) is drawn and works by touch, but has no node in the tree, so a TalkBack user cannot reach search or "new group". The cause is not known.

## Decided

1. Every row of every list has the name a sighted person reads: the date for a date line, the welcome text for the group's first line, the text of a system line, the unread line, and so on. No name repeats what a child of the row already says in a way that makes it read twice, as far as the automation peers show it.
2. A test walks the automation peers of the real views with every kind of row and fails for a name that is a type name or empty. It takes the kinds from the types, so that a new entry type without a name fails.
3. The top row: find the cause in the tree of automation peers (headless) first. If the cause is in our XAML, fix it. If it is Avalonia's Android backend, say so with the place in its source, change nothing for it and report it to me; no workaround by guess.
4. Texts go through both resx files. No layout, look or order of focus changes.

## Definition of done

- [ ] The test of point 2 is red on the code of today and green after the change.
- [ ] Each list and drop-down of the app is named in the PR as fixed or as already right.
- [ ] The cause of the missing top row, with proof, and its fix or the report.

## Constraints

- Message rows are made in great numbers: a name is a binding to a text that exists already, never something that is put together on each layout.

## Verification

`Nx.UI.Tests`, `Nx.Architecture.Tests`. No screen reader runs here: say so.

## Out of scope

The admin portal. Contrast and text size.
