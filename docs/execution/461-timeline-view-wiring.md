# 461 — Tests for the wiring of the timeline and composer views

> **Type:** test
> **Scope:** tests
> **Depends on:** PR #604 (on `master`)
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Timeline/**`, `tests/app/Nx.UI.Tests/Composer/**`, and shared headless helpers in `tests/app/Nx.UI.Tests/**`
> - `ui/Nx.UI.Components/Views/Timeline/**`, `ui/Nx.UI.Components/Views/Composer/**` only for a fault a new test finds

## Findings

The review of #604 broke these together and all 2723 UI tests still passed. They work today, but the next change can drop one without anybody noticing:

- `MessageListView`: new entries keep the list at the bottom when it is there; "scroll to entry" brings that row into view.
- `ComposerInputView`: a focus request focuses the text box; a format request changes the selected text; pasting files and pictures reaches the composer.
- `MessageActionsBar.MenuPlacement`: the menu opens to the inner side for incoming and outgoing messages.

## Tasks

1. A headless test for each behaviour above, through the view as the user or the view model triggers it, not through private members.
2. The opposite cases that matter: a list scrolled up does not jump when a message arrives; paste of plain text stays with the text box; a second attach of the view, or another view model, does not double or lose a subscription.
3. Look for other handlers of these views that no test covers, and cover those a user would miss. List the ones you left out, with the reason.

## Constraints

- A test asserts what the user sees, not the text of a file. No sleeping on real time; use the helpers of the existing headless tests.
- Tests that need a control find it as the existing ones do; no production change only to make a test easier.
- A fault you find is fixed here only if the fix is a few lines; otherwise it is an issue with the label `blocked` or a follow-up in the PR.

## Definition of done

- [ ] For each behaviour, the PR names the line you removed and the test that failed.
- [ ] The suite was run three times in a row without a failure.
- [ ] Every `Verification` command exits `0`.

## Verification

```bash
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Real input methods, screenshots, other views.
