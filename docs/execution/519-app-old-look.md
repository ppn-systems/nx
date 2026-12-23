# 519 — The chat app has its old blue look again

> **Type:** fix
> **Scope:** Avalonia client, appearance only
> **Depends on:** nothing. PR 677 (prompt 513) is open on the same views and on the label colours; merge `origin/master` when it is in
> **Declared paths:**
> - `ui/Nx.UI.Components/**` (`*.axaml`, and code that holds a colour)
> - `app/Nx.Shell/Theme/**`
> - `ui/Nx.UI.Core/Text/AvatarPalette.cs`
> - `tests/app/**`, `tests/architecture/**` (theme, colour and layout tests only)
> - `docs/assets/screenshots/**` (screenshots the README shows)
> - `.agents/skills/avalonia-client/SKILL.md` (one sentence, task 6)

Read the `avalonia-client`, `csharp-conventions` and `testing` skills first.

The owner decided on 2026-12-23: the app goes back to the colours it had before prompt 507; only the admin portal keeps the n12d look. This applies to the desktop and the phone heads, which share the views.

## Findings

Read on `master` at `71964601`. Prompt 507 is commit `df791677`; its parent holds the old look, and the old and new pictures are in commit `602a5f80988437fb1aed45236ce0a6666c82bebd620e4f080143cdc278560d5a` under `docs/assets/screenshots/507/`.

1. 507 changed the values of both palettes and the corner radii, and it moved some elements to another key: sender names, the icons of the room card, the current navigation entry and secondary buttons are no longer blue or lightly rounded.
2. 507 also brought things that are not taste: keys with one meaning each (`Nx.Link`, `Nx.ControlBorder`, `Nx.TextOnDanger`, `Nx.TextOnColor`, `Nx.DisabledFill`, `Nx.DisabledText`), the palette installed for the whole application with the Fluent accent from it, readable placeholders and disabled buttons, a primary button that keeps its colour under the pointer, no hard-coded colours, a failed send in red, and the tests of all that. A plain `git revert` would lose them, and later PRs build on them.
3. The old dark theme used two blues: `#0068FF` to fill a button (white text) and `#338BFF` for text and marks on a dark surface. One key `Nx.Accent` cannot be both.

## Tasks

1. Both palettes take the old values back, from `df791677^`. Where 507 split a key, each part gets the value of the key it came from. Finding 3 is solved with two keys, not with one compromise blue.
2. The elements 507 moved to a neutral key are blue again where they were: sender names, icons of the room card, selected tab and its line, selected conversation, current navigation entry (light blue or grey rounded square, no black or white pill), "strangers" tile, chosen reactions, own bubbles, buttons, switches and check boxes. Compare view by view with `df791677^`.
3. The shape goes back too: buttons, the navigation entry, inputs, cards and dialogs are as rounded as before. Keep the radius resources and set their values; add one where the old look needs it. Do not bring back hand-written radii.
4. Keep everything in finding 2. Remove keys that nothing uses any more.
5. The contrast tests stay and keep their limits. Where an old value misses a limit, change its lightness by the smallest step that passes and keep the hue, so that the eye sees the old colour; list each such value with old, new and ratio in the PR. The rule on own and other people's bubbles was written for the neutral look: state it so that it fits a difference in hue, and it must still fail when both bubbles have the same colour.
6. The comments in `ThemeResources.axaml` name the app's own palette. The `avalonia-client` skill says in one sentence that the app keeps its own blue palette and the n12d look belongs to the portal (owner, 2026-12-23).
7. The theme previews in the settings and the README screenshots show the restored look.
8. The label colours are the ones on `master` when you finish (PR 677 changes them). Layout, texts, behaviour and touch targets do not change.

## Constraints

- `wasm/` is not touched: the portal keeps its look.
- Do not take back what later PRs or fixes changed in the same views.

## Definition of done

- [ ] For each view 507 changed, the diff between `df791677^` and your head shows no difference in colour or shape that this prompt does not name
- [ ] The theme, key, contrast, colour-guard and button tests pass, none with a lower limit or a removed pair, unless its key is gone
- [ ] Pictures, looked at by you, light and dark, the look before 507 beside yours: sign-in, conversation list with a room, a customer conversation with a note and a failed reply, contacts, settings, a dialog, phone list and phone conversation. Commit them in one commit and remove them in the next, and name that commit in the PR
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- A new look, new features, another font, the application icon, `wasm/`.
