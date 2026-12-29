# 680 — The customer panel shows the step, the next task and the outcome (app)

- **Type:** feature, third part of sales care (owner decision D14, amended 2026-12-29)
- **Scope:** one compact card in the customer panel, and two small marks in the conversation list. Desktop and phone.
- **Depends on:** 678 (PR #896, `ISocketSession.Deals`, `ConversationSnapshot.OpenDealStageId`) and 679 (PR #894, `ISocketSession.FollowUps`, `ConversationSnapshot.FollowUpDueAtUnixMs`). Their contracts and socket clients are pushed, their servers are not finished. Start by merging both branches into yours; when they are on master I tell you to merge master, and there every file you did not write is master's version.
- **Declared paths:** `ui/`, `socket/Nx.Socket.Sessions/`, `app/Nx.Shell/`, `tests/ui/`, `tests/socket/` (sessions), `tests/architecture/Nx.Architecture.Tests` allow-lists that name members this prompt starts to use

## The card

```text
│ Mới › Tư vấn › Báo giá       │   steps; the current one filled, tap to move
│ ⏰ Gọi lại · 9:00 mai      ✓ │   next task; red when overdue
│ Khóa học buổi tối · 5.000.000│   need and amount
│ [ Có đơn ]    [ Không mua ]  │
│ Lịch sử                    › │
```

## Decided

1. The card stands in `OverviewPaneView` directly under the identity card, only for a single customer (not a group, not an internal room). Its own view and its own view model in `Workspace/Omnichannel/`; `CustomerInfoViewModel` and `WorkspaceViewModel` only hold it. The channels card and the rest keep their order.
2. **Compact:** a row without a value is not there, except one quiet row that offers it: `Thêm việc`, `Thêm nhu cầu`. Without an open deal the card is one button `Mở cơ hội`, plus the task row and history. Nothing says "Chưa có".
3. **Steps** use the organization's names and colours, wrap or scroll sideways without cutting a word at the panel's narrowest width and on a 360 px phone. Moving is one tap; the old step comes back when the server refuses.
4. **Task:** `Thêm việc` opens a small flyout (a sheet on the phone): kind (Nhắn tin, Gọi, Gặp, Khác), one-tap times `Chiều nay`, `Sáng mai`, `3 ngày`, `Tuần sau` and an own date and time, a note, and another member if the caller may assign. Quick times are 15:00 and 9:00 local; one that is already past is not offered. Reuse `ReminderTimeViewModel` and its controls where they fit. ✓ finishes the task and offers the next one in the same flyout; the agent may say no.
5. If the platform has a reply window and the time chosen is after it closes, one line says that the message can no longer be sent then. Read it from the capability and `ReplyWindowViewModel`, never from the platform's name.
6. **Có đơn** asks for the amount only, prefilled from the deal. **Không mua** offers the five reasons as one tap each; after `Chưa cần` the task flyout opens with 30 days preset. Both can be undone from the history (`Mở lại`).
7. **Amounts** are whole đồng, grouped as typed (`5.000.000`), digits only, no currency choice.
8. **Need** is edited in place, 200 characters, Vietnamese IME safe like the other fields.
9. **Stale and refused writes:** take the deal the server returns, keep what the agent typed, one short line. Without the handle permission the card is read-only; without the read permission it is not there.
10. **Realtime:** changed deals, steps and tasks update an open card without a jump and without losing text being typed. A reply for a customer who is no longer open is dropped.
11. **List:** a customer row shows a small dot in the colour of its step, and a bell when its task is due today, red when overdue. Accessible names say both. No extra request per row, and no new line in the row. Time passes: a row turns red without a new event.
12. **Due event:** the desktop app shows its own notification (`IDesktopNotifier`) with the customer's name and the kind of task, under the same setting and lock rules as messages; the toast in the app the same way. A tap opens the customer.
13. The blue look of the app stays. Texts are short, in both resx files, without parentheses. Labels: Vietnamese "cơ hội", "việc", "có đơn", "không mua". Every control has an accessible name and keyboard order; touch targets 44 px on the phone.
14. Nothing of deals or tasks goes into the local store in this prompt.
15. The showcase session has a customer in every state, so that the pictures and tests need no server.

## Definition of done

- Headless tests for: each action through the view, refusal, stale, change of customer during a request, realtime during typing, permission, group and internal room without the card, the row turning red by the clock, notification rules (locked, setting off).
- Wiring tested through the real session adapter, not only the showcase.
- Pictures in one PR comment, light and dark: desktop with an open deal, without a deal, overdue, the task flyout, `Có đơn`, `Không mua`, history; phone 390 and 360 px; the list with dots and bells.
- No binding errors; no per-frame work; the list keeps its virtualization.

## Verification

UI tests in parts by filter, socket session tests, Architecture tests.
