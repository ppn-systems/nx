# 604 — An empty list says what to do next

> **Type:** feature (app)
> **Scope:** the conversation list when it has nothing to show
> **Depends on:** nothing. Start from `origin/master`.
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ConversationListView.axaml`, `.axaml.cs`, and a new part view beside it
> - `ui/Nx.UI.ViewModels/Workspace/Conversations/`, `ui/Nx.UI.ViewModels/Workspace/Loading/` (only the state "the first load has ended")
> - `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/`
> - `tests/app/Nx.UI.Tests/`
> - `docs/execution/604-an-empty-list-says-what-to-do-next.md`

## Findings (by reading)

- `ConversationListView.axaml` has no text for an empty `Conversations`. A new member in no group, an inbox without a channel account, a filter that matches nothing and a list that is still loading or could not be loaded all look the same: blank.

## Decided

Exactly one state at a time, in this order:

1. The first load runs and nothing is stored: a quiet "loading" line. No empty text may flash before the first answer.
2. The load failed and nothing is stored: what is already said today about the connection stays; the list says it could not be loaded, with "Try again" if a reload exists.
3. A filter, tab or label hides everything although there are conversations: "nothing matches", with a button that clears the filter. Texts of the search stay as they are.
4. Internal chat without conversations: one line and two actions, start a chat with a colleague and browse public groups; each only when the member may and the workspace already offers it.
5. Customer inbox without conversations, with the right to read it: "customers' messages appear here". When the server has told the app that no channel account is connected, say that an administrator connects one in the admin portal; when the app does not know, do not claim it. Add no request for this.

- Text and actions are reachable by keyboard and named for a screen reader. Both languages, short, in the tone of the existing texts.

## Definition of done

- View-model tests for every state, for the change from one to the next as a conversation arrives or leaves live, and for a member without the right to an action.
- Headless tests: each state shows its text and hides the others, in the wide and the compact layout; the actions open what they name.
- Each rule fails a test when taken out.

## Constraints

- D12, D11. No wire or server change. No picture added.
- Prompt 601 changes the dialogs in parallel; do not touch them.

## Verification

- `tests/app/Nx.UI.Tests`, `tests/architecture/Nx.Architecture.Tests`, build of `app/Nx.Desktop`.

## Out of scope

- A guided tour. Empty states of other screens.
