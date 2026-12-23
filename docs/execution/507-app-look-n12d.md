# 507 — The chat app takes the colours and shape of n12d

> **Type:** feat
> **Scope:** Avalonia client, appearance only
> **Depends on:** nothing open
> **Declared paths:**
> - `ui/Nx.UI.Components/**` (`*.axaml`, and code that holds a colour)
> - `app/Nx.Shell/**` (theme set-up and colours only)
> - `ui/Nx.UI.Core/Text/AvatarPalette.cs`
> - `tests/app/**`, `tests/architecture/**` (guard for hard-coded colours)
> - `docs/assets/screenshots/**` (screenshots the README shows), `.agents/skills/avalonia-client/SKILL.md` (only if a rule becomes wrong)

Read the `avalonia-client`, `csharp-conventions` and `testing` skills first.

The owner wants the app to look like the n12d console, as the admin portal does since prompt 471. The palette to use is in `wasm/Nx.Web/wwwroot/css/tokens.css`, light and dark; the shape rules are in `wasm/Nx.Web/README.md`. Take values only.

## Findings

1. `ThemeResources.axaml` holds two "Zalo Desktop" palettes: blue accent `#0068FF`, blue-grey surfaces, blue own bubbles. All views use its keys, so most of the change is there.
2. Several views and controls hold colours of their own: `PhotoViewerView` (about 40), `ThemeSettingsView` (its previews show the old look), `ComposerMobileToolsView`, `NotificationSettingsView`, `UtilitiesSettingsView`, `ProfileModalView`, `StorageSettingsView` and others.
3. An ink accent is light in the dark theme. `Nx.TextOnAccent` is white in both themes and is used in 47 places, some of them on a red badge or a platform colour rather than on the accent. Changing the accent alone makes white text on a near-white button.
4. `Nx.Accent` (123 uses) serves buttons, links, selected icons, ticks and focus. In n12d these are two things: ink for what is operated or chosen, blue for links and information.
5. Corner radii are written by hand with more than ten values.

## Tasks

1. Set both palettes from the tokens. Surfaces are told apart by lightness; borders only where lightness is not enough. Primary buttons and the chosen entry are ink; links, mentions and "seen" ticks stay blue; green, amber and red only say a state. Internal notes, the oversee banner, delivery failures and unread badges must stay unmistakable.
2. Separate the keys where one key serves two meanings (findings 3 and 4). Remove keys nothing uses. The Fluent theme's own accent (check boxes, switches, selection, caret, progress) follows the new palette.
3. Own and other people's bubbles are clearly told apart in both themes without the old blue, with readable quotes, links, mentions, time and ticks inside.
4. Primary and secondary buttons and segmented choices are pill-shaped, inputs and inner blocks 12, panels and dialogs 20, menu entries 8. Put the radii in resources and use them; do not touch bubbles' tail corners or circular avatars. The main navigation shows the current entry the way n12d does: a filled ink pill.
5. Replace hard-coded colours with keys. What must stay fixed (the photo viewer on black, the snip overlay, platform and file-type colours, label colours) is named in one list with its reason, and an architecture or UI test fails on a new one.
6. The theme previews in the settings show the new look.
7. Layout, texts, behaviour and touch targets do not change. The Vietnamese input rules of the composer are untouched.

## Definition of done

- [ ] A test computes contrast from the palettes in both themes: text at least 4.5:1 on every surface it is used on (bubbles, badges, banners, buttons), control borders, icons that carry meaning and focus at least 3:1
- [ ] Tests that every key exists in both themes and is used, and that no colour is hard-coded outside the list
- [ ] Screenshots from the showcase, looked at by you, light and dark: sign-in, conversation list with a room, a customer conversation with a note and a failed reply, contacts, settings, a dialog, and the phone layout. Linked in the PR, with the old look beside the new one for the first three
- [ ] The PR lists every key that was split, added or removed
- [ ] Every command below exits `0`

## Verification

Build and test `tests/app/Nx.UI.Tests` and `tests/architecture/Nx.Architecture.Tests`, and build `app/Nx.Desktop`, as `AGENTS.md` describes.

## Out of scope

- New features, a new layout, another font, the application icon, `wasm/`. PR 655 is open on the timeline view models: do not edit view models.
