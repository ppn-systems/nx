# Prompt 636: a placeholder is never forwarded, and the last names and pictures follow at once

- Type: `fix`
- Scope: `client`
- Depends on: 631 (customer rows, merged). In parallel: 630 (local data, PR 819) touches the shell and `RoomStateCache.cs`.

**Declared paths**

```
ui/Nx.UI.ViewModels/Workspace/
ui/Nx.UI.Components/Views/Timeline/
ui/Nx.UI.Core/Resources/
tests/app/Nx.UI.Tests/
docs/execution/636-placeholders-are-not-forwarded.md
```

## Findings

1. A row whose whole body is a placeholder (`[chat.photo]`, `[unsupported]`, …) shows a sentence, but `MessageEntryViewModel.CanShare` is true and `MessageForwarder.ForwardedText` sends the raw body. A colleague or another customer then receives the text `[chat.photo]`.
2. The avatar button of a sender in a provider's group opens nothing, yet stays a tab stop announced as "View profile".
3. `MessageComposerViewModel.RefreshQuoteAuthor` compares with the cached row, whose name is the one it was mapped with; the rows on screen take the conversation's present title. After a customer is renamed the quote bar keeps the old name.
4. A member's picture that arrives only with a member reload (`SessionEvents/RoomSessionEvents`) shows at the next rebuild.
5. No test fails without: the colour in `TimelineEntryProjector.WithPresentSender`, the admin key drawn over a picture in `IncomingMessageRow.axaml`, `_picturesAsked.Clear()` in `MessageTimelineViewModel`.
6. `MergedCustomerAndRemovedTagTests.MergePushed_ToTheOpenConversation_ShowsAndSavesTheContactThatStays` failed once: it waits for `CanSaveCustomerInfo` and then asserts `DetailsCustomerHandle`, which `CustomerInfoViewModel.ApplyLoadedPhone` sets later.
7. `tests/app/Nx.UI.Tests/Fixtures/DiskCap.cs` runs SQL straight on the store's `_connection` from the test thread while the worker can still write (`RowsOnlyOnScreen_…(roomAgain: True)` calls `Free` right after a load). The command list of `SqliteConnection` is a plain `List`; a lost add leaves a null entry and `Close()` throws `NullReferenceException` (seen in CI on PR 818).

## Decided

- A placeholder row without a file offers no forwarding, on every platform and in every menu. `MessageForwarder` refuses it as well, before anything goes out, also when the message becomes one while the dialog is open. A placeholder with a file it can forward behaves as today.
- An avatar without an action is no tab stop, takes no pointer and is not announced as a button; it still shows name and picture.
- The quote bar names a direct customer as the rows do, through one shared rule.
- A member reload that changes a picture of the open room rebuilds the rows once, and one that changes nothing rebuilds nothing.
- In the client `ApplyLoadedPhone` lets the details count as loaded only after the handle is in place, so nobody can save an empty number over a held one in between. If that window cannot be reached in the client (everything on one thread, no await between), fix the test alone and say so.
- `DiskCap` runs every statement through the store's own work queue, so that it waits for what is queued and nothing else uses the connection meanwhile. No other test code touches a store's connection from outside; if some does, the same way.

## Definition of done

- [ ] A test for each decision, through the real view models, and through the view for the avatar and the admin key.
- [ ] Each line of finding 5 has a test that fails without it.
- [ ] The class of finding 6 passes 30 times under load.

## Constraints

Read `avalonia-client`, `omnichannel`, `csharp-conventions` and `testing`. No wire or storage change.

## Out of scope

Fetching a picture again that the connector could not load; a typed text that looks like a placeholder.
