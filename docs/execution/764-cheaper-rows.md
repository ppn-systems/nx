# 764 — Rows of the lists cost less to build

> **Type:** perf
> **Scope:** `ui`
> **Depends on:** 759 (merged). 761 owns `ConversationListView.axaml`; 765 owns the timeline's loading states; 760 edits another line of `MessageListView.axaml`
> **Declared paths:**
> - `ui/Nx.UI.Components/Themes/MotionStyles.axaml`, `Behaviors/DialogBehavior.cs`
> - `ui/Nx.UI.Components/Views/Timeline/IncomingMessageRow.axaml`, `SenderAvatarView.axaml(.cs)`, `SenderPictureConverter.cs`, `MessageListView.axaml` (`CacheLength` only)
> - `ui/Nx.UI.Components/Views/Contacts/FriendsTabView.axaml(.cs)`, `Views/Customers/CustomerBookView.axaml`, `CustomerColumnView.axaml`, `CustomerClosedColumnView.axaml`
> - `ui/Nx.UI.Components/Views/ProfileModalView.axaml`, `Converters/ByteArrayToBitmapConverter.cs`, `Controls/` and `Media/` (picture decoding only)
> - `tests/app/`, `tests/architecture/` (an allow-list entry of a file you remove)

## Context

The owner finds the app not smooth, most of all on phones (2026-12-31). Scrolling was measured on headless views of the real shell at 390x844. Allocations repeat within 1 %; times on that shared machine vary up to twofold and serve only to compare. This prompt takes the safe cuts. Reusing rows is a later prompt.

| List | KB per new row now | with these cuts in the trial |
|:--|--:|--:|
| Messages | 1185 | 820 |
| Contacts | 524 | 367 |
| Customers | 1308 | 511 |

## Findings (master 08b46034)

- `MotionStyles.axaml:30` selects `:is(Control)[(behaviors|DialogBehavior.IsDialog)=True]`. It is tried on every control of the app: 748 to 516 KB for one incoming row without it.
- `IncomingMessageRow.axaml:36` and `:40` build the sender's picture twice, one of them hidden: 175 KB per row.
- `CustomerBookView.axaml:202` and `:221` build the table row and the phone row for every customer.
- `FriendsTabView.axaml:268-294`: every contact builds the content of its "..." flyout before anybody opens it. It is a `Flyout`, not a `MenuFlyout`, and it carries `MenuBehavior.ClosesOnChoice` since 759.
- `CacheLength="1.5"` builds about 1.5 screens of rows in one frame. At 0.5 the worst message frame fell by about half, and 50 messages received one by one took 2.4 to 2.7 s in place of 6.5 to 7.2 s. At 0 a fast fling is worse.
- `SenderPictureConverter.cs:28-47` and the cover (`ByteArrayToBitmapConverter.cs:21`, `ProfileModalView.axaml:72`) decode on the UI thread: 2 to 4 ms per sender, 10 to 85 ms per cover. `ThumbnailImage` and `AvatarBadgeControl` already decode in the background.

## Tasks

1. No style of the whole app matches on every control. Preferred: `DialogBehavior` starts the fade on its dialog root each time it is shown. The fade itself, its length and its start at every opening stay, and input works from the first moment.
2. One sender picture per row. Same place, same accessible name, and no tab stop when there is no profile to open. It must follow a row whose sender or action changes.
3. The customer book builds the layout of its width only, and follows a change of width without losing the selection or the place.
4. The contact's flyout content is built at the first opening, by tap and by keyboard. `ClosesOnChoice` stays, and the focus returns to the button.
5. `CacheLength` 0.5 in the five lists above. `ConversationListView` is not yours: name it in the PR as left.
6. The sender's picture and the cover are decoded off the UI thread at the shown size times the scale. Initials stand there meanwhile. Never the picture of the former sender, not even for a frame, and it is let go at lock like the others.

No behaviour and no look changes otherwise.

## Definition of done

- Tests on counts: exactly one sender picture per incoming row that shows one; one layout per customer row at both widths; no built flyout content after showing 200 friends (assert the content itself, since a test on `MenuFlyoutPresenter` passes today); a guard over `Themes/` against a selector that begins with an untyped `:is(Control)`.
- A test on allocated bytes per new row after warm-up, median, with limits of 1.5 to 2 times what you measure (goal: messages at most 1000 KB, contacts 450, customers 750). State both numbers in the PR. No test on milliseconds.
- Decode thread is not the UI thread (pattern: `Timeline/PictureDecodeThreadHeadlessTests`); a sender changed while decoding shows no wrong picture.
- The dialog's fade is proved to start at each opening. Dialog, keyboard and focus tests pass unchanged.
- Pictures before and after are equal: messages, contacts, customers at 390 and 1320, light and dark. State the numbers before and after, measured in the same run.
- UI tests and `tests/architecture/Nx.Architecture.Tests` pass, in parts by filter if one run ends the test host; list every part. A draft pull request with green `CI gate`.
