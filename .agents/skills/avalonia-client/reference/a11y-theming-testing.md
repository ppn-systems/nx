# Accessibility, theming, localization, UI testing

## Accessibility basics (all heads)

- **Icon-only buttons** (send, attach, emoji, react, more) set `AutomationProperties.Name`
  (localized). Avatars set the person's name.
- **Message rows** expose an accessible name. Compose it in the ViewModel, e.g.
  "Nguyễn An, 10:42, <text>, 3 reactions, edited". Do not rely on the visual tree.
- **New incoming messages** in the open room: announce them through a hidden status element with
  `AutomationProperties.LiveSetting = Polite`, throttled to at most one announcement per few
  seconds. Mentions use `Assertive`.
- **Keyboard (desktop):**
  - Full Tab order: rail → room list → message list → composer.
  - `Ctrl/Cmd+K` quick switcher.
  - `Alt+↑/↓` previous/next room; `Alt+Shift+↑/↓` previous/next unread.
  - `Esc` closes popups/edit.
  - `Up` on an empty composer edits the last message.
  - Focus is always visible. Never remove the focus adorner without replacing it.
- **Touch targets** are ≥ 44×44 (iOS) / 48×48 dp (Android).
- **Text scaling:** respect the OS font scale. Layouts must survive 200% text without clipping
  the composer or the room names.
- **Contrast:** body text WCAG AA (4.5:1) in both themes. Never use color alone for state
  (unread, mention, failed send, internal note). Always add an icon or label.
- **Motion:** honor reduced-motion. No forced animations on scroll-to-message highlight.
- **Accessibility check per release:** run Narrator (Windows), VoiceOver (macOS/iOS), and
  TalkBack (Android) on the four core paths: choose server, open room, read, send.

## Theming

- `FluentTheme` is the base, set up in the code-first `App.Initialize`.
- Nx tokens live in resource dictionaries per `ThemeVariant` (`Light`, `Dark`), merged in
  `ThemeDictionaries`.
- **Tokens are semantic, not literal:** `Nx.Surface`, `Nx.SurfaceRaised`, `Nx.TextPrimary`,
  `Nx.TextMuted`, `Nx.Accent`, `Nx.Mention`, `Nx.InternalNoteBackground`, `Nx.Danger`,
  `Nx.BubbleMine`, `Nx.BubbleOther`.
- Controls reference tokens via `DynamicResource` only. No hard-coded colors in views.
- **Theme mode:** System (default) / Light / Dark. Follow `PlatformSettings` color-value changes
  live by setting `Application.RequestedThemeVariant`. The value is stored in app-scope settings.
- **Per-organization branding** (TBD scope): at most an accent color and a logo from the discovery
  document. It applies only while that scope is active. Validate contrast; fall back to the
  default accent if contrast fails.
- **Density:** comfortable (default) / compact, applied through style classes on the message list.
- **Fonts:** Inter (embedded in `app/Nx.Shell` via `Avalonia.Fonts.Inter`) is the default UI
  family on all heads. Use a monospace family for code. Emoji follow the OS color emoji fallback
  in `message-list-and-composer.md`.

## Localization

- `vi-VN` is the default and `en-US` is secondary. Strings live in `.resx` in `ui/Nx.UI.Components`
  (ResourceManager is trim-safe), accessed through a `LocalizationService` that raises change
  notifications for live switching.
- Never concatenate localized fragments. Use format strings with named placeholders. Vietnamese
  has no plural forms, but English does, so use plural-aware helpers.
- **Dates/times:** use the culture's format, relative times ("vừa xong", "5 phút trước"), and
  the server timestamps converted to local time. Use Nalix time sync (`TimeSyncEnabled`) to
  correct the clock offset in "x minutes ago".

## UI testing

- **ViewModels & views (`tests/app/Nx.UI.Tests`):** uses `xunit` 2.9.x + `xunit.runner.visualstudio`
  with `Avalonia.Headless` + `Avalonia.Skia` (NOT `xunit.v3` or `Avalonia.Headless.XUnit`).
  - ViewModel tests use a fake `IUIDispatcher` (synchronous), a fake transport, and an in-memory
    SQLite.
  - Headless view tests cover:
    - compiled-binding smoke (every view instantiates with its design-time VM),
    - message list anchor behavior on prepend (assert the anchor item's screen Y is unchanged
      within 1 px),
    - stick-to-bottom on append,
    - composer Enter/preedit logic with simulated text input.
- **Snapshot tests:** render key screens in Light/Dark at 100%/200% text scale and diff them
  (TBD tooling).
- **Manual matrix per release:** the IME matrix, the accessibility check, and push on real devices
  (Android + iOS, app killed/background/foreground).
