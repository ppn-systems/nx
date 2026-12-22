# Message list and composer

## Message list: structure

- Use `ListBox` (or `ItemsControl`) with a `VirtualizingStackPanel` items panel.
  - Items stay in **chronological order**: oldest at index 0, newest last.
  - Do not use the `ScaleY=-1` flip trick. It inverts wheel/touch direction, breaks
    accessibility order, and breaks text selection.
- Turn off selection visuals when using `ListBox`. Selection is driven by explicit actions such
  as long-press or the context menu, not by click.
- **Item kinds**, each with its own `DataTemplate` and `x:DataType`. Never toggle visibility
  inside one giant template:
  - message, date separator, "new messages" divider, system event, loading spinner, gap marker.
- **Grouping:** consecutive messages from the same sender within N minutes collapse the
  avatar/name. Compute this in the ViewModel (an `IsContinuation` flag), not in a converter.
- **Stable keys:** item identity is the server message id. For optimistic items it is the
  client message id until the server ack arrives. Then replace the item in place. Never
  remove+add, because that resets the container and loses the anchor.
- **Replies:** inline quote-replies (Zalo/Telegram style via `ReplyToMessageId`) in the main
  timeline instead of a separate Slack-style thread side pane. Tapping the quote header jumps to
  the referenced message.
- Set `VirtualizingStackPanel.CacheLength` modestly (e.g. 1–2 viewport heights) so fast scroll
  stays smooth without realizing hundreds of containers. Tune per head; mobile uses less.

## Incremental history loading

- Open a room at the user's last read position:
  - If it has unread messages, use the "new messages" divider. Otherwise open at the bottom.
  - Load one page around that point from the local store first, then reconcile with the server.
- **Load older messages:**
  - Trigger when `VirtualizingStackPanel.FirstRealizedIndex` falls below a threshold (e.g. 10).
  - Request a page *before* the oldest known server id.
  - Allow one page request in flight per direction.
  - Insert the page with **one** ranged insert.
- **Load newer messages** (after a jump or a gap): use the symmetric logic on
  `LastRealizedIndex`.
- **Gaps:**
  - If the local store has a hole (e.g. offline for days), render a gap marker item.
  - Fill the gap only when it scrolls into view.
  - Never block opening the room on a full backfill.
- **Jump to message** (search hit, pinned, reply quote, push tap):
  - Load a page *around* the target id.
  - Replace the collection window, call `ScrollIntoView(item)`, and highlight the message briefly.
  - Keep the older/newer paging working from that window.
- Cap the in-memory window (e.g. 300–500 items). Trim the far side when the user scrolls far
  away. The local store stays the source of truth.

## Scroll anchor rules

- **Stick-to-bottom state:** `IsAtBottom` = viewport bottom within ~one line of the extent
  bottom. Recompute it on `ScrollChanged`.
  - New message while `IsAtBottom` → scroll to end after layout.
  - New message while scrolled up → do not move. Increment the "N new messages ↓" pill.
- **Prepending history:**
  - Before insert, record the anchor: the first fully visible item plus its offset from the
    viewport top.
  - After the insert and the next layout pass, restore the offset so the anchor item stays at
    the same screen position.
- Avalonia 12 provides `IScrollAnchorProvider` / `ScrollViewer.RegisterAnchorCandidate(Control)`.
  Try it first. Verify its behavior with `VirtualizingStackPanel` and variable heights; keep the
  manual offset restore as the fallback.
- **Height changes after layout** (image loads, link preview, edit, reaction added):
  - Above the anchor: compensate the offset so the content does not move under the reader.
  - Below the anchor: no compensation.
- **Reserve media size up front** using `width/height` from the message metadata. Content must
  never change height when it loads.
- Focus/keyboard: set `ScrollViewer.BringIntoViewOnFocusChange` to `false` on the message list,
  so focusing a message does not yank the scroll position.

## Rich text / markdown

- Supported subset for v1: bold, italic, strike, inline code, code block, block quote, links,
  line breaks, `@user`/`@all` mentions, `#channel` refs, `:shortcode:` emoji. No HTML, no
  tables, no headings beyond bold.
- **Parse once, off the UI thread.** Cache the render model (spans list) on the message item.
  Re-parse only when the message is edited.
- Render to `SelectableTextBlock` with `Inlines` (`Run`, `Bold`/`Italic` spans, inline UI
  containers for mention chips). Code blocks use a monospace font in a bordered container with
  a copy button.
- **Mentions** render as chips with the resolved display name from the organization directory cache.
  - Unknown ids show a placeholder.
  - A mention of the current user or `@all` highlights the whole message row.
- **Links:**
  - Open via `ILauncher.LaunchUriAsync` only for `http`/`https`/`mailto`.
  - Ask for confirmation when the displayed text differs from the target host.
  - Never auto-fetch link previews on the client. Previews, if any, come from the server.
- **Edited and recalled messages:**
  - An edited message shows an "(edited)" marker.
  - A recalled (unsent) message renders a tombstone ("Message was recalled") with no original text.
  - The client must drop recalled content from its local store too (`chat-domain`).

## Emoji and reactions

- **Font fallback:**
  - Desktop/mobile rely on the system color emoji font through Avalonia font fallback. Verify on
    each OS (Segoe UI Emoji, Apple Color Emoji, Noto Color Emoji).
- The emoji picker uses a virtualized grid and the recent/frequent list stored per account.
  Search covers names in vi + en.
- Reaction bar: chips with count. The current user's reactions are highlighted. Tooltip/long-press
  lists who reacted. Toggling a reaction is optimistic with rollback on failure.

## Images, files, video

- **Image keys:**
  - Cache key = Nx file id + variant (thumb/full). Never the presigned URL.
  - Presigned URLs are short-lived. Request a fresh URL via packet when one expires (HTTP 403).
- **Decoding:**
  - Decode off-thread with `Bitmap.DecodeToWidth(stream, targetWidth)` at device-pixel width.
    Never decode full-resolution images for thumbnails.
  - Use an LRU memory cache (bounded by bytes) plus the per-server disk cache.
- **Placeholders:** use a reserved box with the dominant color or a blurhash (TBD).
- **Large images:**
  - Tap opens a viewer with pinch/zoom on mobile.
  - Animated GIF/WebP: TBD. Render the first frame in v1 if there is no reliable animated decoder.
- **Video:** v1 shows the server-generated thumbnail and duration. Play by opening the system
  player. TBD: in-app player.
- **Uploads** (detail in `offline-sync-and-storage.md`):
  1. Request presign via packet.
  2. PUT directly to object storage.
  3. Confirm via packet.
  4. Show progress and allow cancel.
  5. Strip EXIF GPS from photos client-side before upload (privacy; Decree 356/2025 data
     minimization).

## Composer

- **Input:** a multiline `TextBox` with `AcceptsReturn=true`. Set `TextInputOptions` attached
  properties:
  - `ContentType` = normal text, `Multiline=true`, `ShowSuggestions=true`.
  - `LocaleHints` = `["vi-VN","en-US"]` where supported.
  - `ReturnKeyType`: Send on mobile only if Enter-to-send is enabled.
- **Enter behavior:**
  - Desktop: Enter sends, Shift+Enter inserts a newline. Configurable.
  - Mobile: the Return key inserts a newline; the Send button sends.
- **Drafts:** saved per room (debounced 500 ms, plus on room switch and on app background).
  Restored on open. A draft holds text, the reply target, and pending attachments (attachment
  references only).
- **Mentions/emoji autocomplete:** triggered by `@`, `:`, `/`, `#`.
  - Popup list filtered with diacritic-insensitive matching ("nguyen" matches "Nguyễn"). Use a
    folded key computed with Unicode normalization (FormD) and mark stripping, plus `đ→d`.
  - Insert on selection only, never while a preedit is active.
- **Paste and drag-drop:** images/files become attachments via `IClipboard.TryGetDataAsync` and
  Avalonia 12's data-transfer APIs. The legacy `IDataObject` is gone in 12. Large pasted text
  stays text.
- **Edit mode:** Up-arrow on an empty composer edits your last message (desktop). Esc cancels.
- **Inline quote-reply:** shown as a quote header above the composer (sets `ReplyToMessageId`;
  no separate thread side pane).
- **Oversee (read-only) mode:** hide the composer entirely and show the audit banner.
- **Omnichannel:** a reply/note toggle with distinct background color and a label. Notes never
  leave Nx. Quick replies open with `/` and expand into the composer for review before send.
  They are never auto-sent.

## Vietnamese IME — rules

- **Composition paths by platform:**
  - **Windows:** Telex/VNI through UniKey/EVKey/OpenKey often do not use TSF composition. They
    send synthetic Backspace + replacement characters. The Windows built-in Vietnamese keyboard
    and some modes use TSF preedit.
  - **macOS:** Vietnamese Telex/VNI use marked text (preedit).
  - **Android:** Gboard/Laban Key use composing regions.
  - **iOS:** the system Vietnamese keyboard uses marked text.
- Therefore:
  1. Never handle `Backspace` in `KeyDown`/`TextInput` handlers on the composer. Synthetic
     backspaces from UniKey must reach the `TextBox` untouched.
  2. Enter-to-send must check that no preedit is active.
     - The preedit lives on `TextPresenter.PreeditText` (Avalonia 12) and is fed by
       `TextInputMethodClient.SetPreeditText`.
     - If it is non-empty, let Enter commit the composition instead of sending.
     - Verify how to read composition state from `TextBox` in Avalonia source. Expose it through
       a small attached behavior.
  3. Do not mutate `Text` (trim, autocorrect, mention replace) while a preedit is active, nor
     inside the same dispatcher tick as a `TextInput` event. The one exception is the Send commit
     step (rule 8).
  4. Do not set `Text` from the ViewModel while the user is typing (two-way binding feedback
     loops reset the caret and break composition). Draft restore happens only on room open.
  5. Send normalized text: NFC-normalize on send (macOS IMEs may emit NFD). Store and search use
     NFC; search folding is separate.
  6. Do not force `InvariantGlobalization=true` on client heads. Casing and comparison of
     Vietnamese need culture data.
  7. **Send state includes the preedit.** With a preedit keyboard (iOS, macOS, Windows IMM) the
     word being typed is not in `TextBox.Text` until Space. Push `PreeditText` to the ViewModel
     and derive the Send button's visibility and enablement from the text as it will be after the
     commit (`ComposerCommit.Apply`, one set of rules). Android writes composing text into `Text`.
  8. **Send commits first** (`ComposerKeyboardBehavior.CommitComposition`):
     - A pointer press on Send must not move focus (cancel `LosingFocus`): Avalonia clears the
       preedit on focus loss without committing it.
     - Read the preedit and selection, move focus to a non-text ancestor, then write `Text`, then
       focus the composer again. Leaving focus ends the native composition; on iOS
       `ITextInputMethodImpl.Reset()` does nothing and the responder keeps its own copy of the
       word, so writing `Text` under a live session can insert it twice.
     - Never commit on each preedit change (breaks Telex tone placement).
- **Fonts:** every head must render all Vietnamese precomposed and combining characters. Inter
  covers Vietnamese. Embed it (`Avalonia.Fonts.Inter`) in `app/Nx.Shell` and set it as the
  default family.

## IME verification matrix (run before merging any composer/text change)

| Head | Input methods | Must pass |
| :--- | :--- | :--- |
| Windows 10/11 | UniKey (Telex, VNI), EVKey, OpenKey, Windows Vietnamese Telex | A–F |
| macOS | Apple Vietnamese Telex, VNI; OpenKey/EVKey for macOS | A–F |
| Android | Gboard Vietnamese (Telex + tap), Laban Key, Samsung Keyboard | A–F |
| iOS | Apple Vietnamese (Telex/VNI), Laban Key | A–F |

Cases:
- **A.** "Tiếng Việt có dấu đầy đủ" typed fast, then sent: the text arrives NFC and byte-exact.
- **B.** Mid-word edit: move the caret into a word and change the tone ("viêt" → "việt"). No
  duplicated or dropped characters.
- **C.** Enter while composing commits and does not send. A second Enter sends (desktop
  Enter-to-send on). Pressing Send while composing sends the whole word once, leaves the composer
  empty and keeps the on-screen keyboard open.
- **D.** `@ngu` shows "Nguyễn …" in the mention popup. Selecting it inserts the chip with no
  leftover characters.
- **E.** Undo/redo and Backspace across composed characters behave like a native text field.
- **F.** Paste Vietnamese from Word or a browser. NFD input is normalized and renders correctly.

Automate what headless tests can (A, D, F with simulated `TextInput`). B, C, and E require manual
runs on real IMEs. Record results per release.
