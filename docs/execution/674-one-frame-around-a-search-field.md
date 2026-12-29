# 674 — One frame around a search field

- **Type:** fix (client)
- **Scope:** how a text field that sits inside a drawn frame looks when it has the focus or the pointer
- **Depends on:** nothing. 666, 668, 670 and 671 are open; #879 changes `ConversationListView.axaml` elsewhere.
- **Declared paths:** `ui/Nx.UI.Components/Themes/ControlStyles.axaml`, the views under `ui/Nx.UI.Components/` that use `search inline`, `tests/app/Nx.UI.Tests/`

## Findings

- `TextBox.search.inline` clears background and border on the control only. Fluent sets both again on `PART_BorderElement` for `:pointerover` and `:focus`, so a focused search field shows a second frame with a fill of its own inside the drawn one, light and dark (seen in the pictures of #879, conversation list). `TextBox.bare` in the same file already clears them in every state.
- About 13 views use `search inline`.

## Decided

1. One set of rules for a field without a frame of its own: `search inline` and `bare` share it. No copy of the four state rules.
2. The person still sees which field has the focus: the drawn frame around the field takes the accent colour of the theme while the field in it has the focus. One rule in the styles, not code per view. The blue palette does not change.
3. Text, placeholder and icon keep their place in every state: nothing moves when the field gets the focus.

## Definition of done

- A headless test over every view that uses the class, found by walking the views and not from a list of names: no frame and no fill on the inner border in rest, hover and focus; the outer frame changes on focus.
- A test that the text does not move between rest and focus.
- Pictures of three of the fields, rest and focus, light and dark, in a comment on the PR.

## Verification

`Nx.UI.Tests` in parts, `Nx.Architecture.Tests`.
