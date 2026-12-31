# 781 — An open CRM screen asks for totals only when they can have changed

> **Type:** perf
> **Scope:** ui crm
> **Depends on:** none. 778, 779, 780, 782, 783, 784 run beside this one and share no file with it; 751, 762, 764, 765, 772, 774 and 777 are in flight
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Customers/CustomerListViewModel.cs`
> - `tests/app/Nx.UI.Tests/Omnichannel/CustomerListViewModelTests.cs`
> - `tests/app/Nx.UI.Tests/Omnichannel/CustomerPipelineViewModelTests.cs`
> - a new test class beside the named ones, if a new test fits none of them

Read the `avalonia-client`, `omnichannel`, `csharp-conventions` and `testing` skills first.

Part of the refactoring and performance work the owner asked for on 2026-12-31. The numbers were measured on a throwaway PostgreSQL 16 with 100,000 conversations and 930,000 chat messages, or counted in the code; check them before you build on them.

## Findings (read at `d49a80e6`)

- **Where:** ui/Nx.UI.ViewModels/Workspace/Customers/CustomerListViewModel.cs:1160-1167 (OnConversationPushed), 1830-1885 (ReadTotalsAsync, AskTotals)
- **What:** While the board or list is open, every pushed omnichannel conversation calls AskTotals, also when only a new message arrived. The comment gives one reason: 'A customer handed to the member shows in no push of a deal or a task'. ReadTotalsAsync then makes one request for all pipelines and, when one pipeline is chosen, a second one that starts only after the first answered. On the server, PostgresCustomerListStore.CountAsync runs two count statements per request. ConversationRoomItem already carries AssigneeMemberIds and OpenDealStageId, so the client can see whether the push matters.
- **Checked by a second reader:** With the CRM board or list open, a steady flow of customer messages costs up to 30 totals rounds a minute: 30 requests and 60 count statements, or double that when the organization has several pipelines and one is shown. Change: remember per CONVERSATION (RoomId, not contact, because one contact can have two conversations with different assignees and would flip back and forth) the contact id, the assignees and OpenDealStageId, and ask only when one of them differs or the conversation is new. Clear the memory when the view opens; where possible seed it from the rooms already held, otherwise the first message of each conversation still asks once. Start the two reads together. A member losing a conversation comes as a removal event, which does not reach this code today either, so nothing is lost there. ReadStale is not at risk: a column is marked stale only in the deal push, which asks by itself. About 5 lines removed, 25 added, plus 2 tests. The section Change below decides where the two differ.

## Goal

an open CRM screen in the app asks for totals only when a push can change them, not for every customer message.

## Change

- Remember per conversation (`RoomId`, not contact) the contact id, assignees and `OpenDealStageId`. Ask only when one differs or the conversation is new. Clear the memory when the view opens.
- Start the two totals reads together.
- Keep the 2-second gap; the column refresh uses it too.

## Definition of done

- [ ] Measured before and after, in the PR: count `TotalsRequests` in the existing fake for 30 plain messages in one conversation spread over a minute. Now up to 30 rounds (60 requests with one pipeline chosen) (counted); after, at most 1 round.
- [ ] These tests pass unchanged: NewTotals_AreAskedAtMostOnceInTwoSeconds and every other existing case.
- [ ] New tests, each of which fails without the change: a plain message asks nothing; a new assignee asks once; a changed step asks once; two conversations of one contact do not alternate.
- [ ] No test asserts milliseconds. Few and short tests: no case that another test already proves, no test of a constant or of its own set-up
- [ ] No migration, no change of a packet, a permission, a retention period or an owner decision. If one is needed, open a `blocked` issue
- [ ] Every command below exits `0`

## Verification

Build `app/Nx.Desktop`; build and test `tests/app/Nx.UI.Tests` (the changed namespaces first, then all, in parts by `scripts/test-in-parts.py` if memory is short), and `tests/architecture/Nx.Architecture.Tests`. A script that fills a database for the measurement stays outside the repository; its SQL goes into the PR. PostgreSQL 18 is what the servers run; say which version you measured on.

## Out of scope

- Other findings you meet on the way: name them in the PR in one line each.
