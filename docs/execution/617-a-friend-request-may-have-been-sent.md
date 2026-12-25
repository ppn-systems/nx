# 617 — a friend request that may have been sent says so, and one account makes one friend call at a time

- **Type:** fix
- **Scope:** Zalo connector and client (friend requests)
- **Depends on:** none
- **Declared paths:**
  - `satellites/Nx.Connector.Zalo/Commands/ZaloFriendCommandHandler.cs`
  - `satellites/Nx.Connector.Zalo/Commands/ZaloCommandProcessor.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/ChannelFriendRequestPoller.cs`
  - `ui/Nx.UI.ViewModels/Workspace/Omnichannel/ChannelFriendRequestModalViewModel.cs`
  - `ui/Nx.UI.Core/Channels/FriendRequestOutcomeText.cs`
  - `ui/Nx.UI.Core/Resources/Strings.resx`, `Strings.en.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
  - `tests/satellites/Nx.Connector.Zalo.Tests/**`, `tests/app/Nx.UI.Tests/**`

Read the `omnichannel` skill (owner decision D16) first: these calls carry account-ban risk.

## Findings (read on `origin/master` 9ced957b; nothing was reproduced)

1. **A request that may have arrived is shown as "failed, please try again".** After a provider timeout the row stays pending on purpose and the Host expires it; after a dropped connection it is `Failed` with `provider_error`. The app then shows `FriendRequestExpired` or `FriendRequestFailedGeneric`, and both ask to try again. The agent spends another lookup and may send a second request to the same person.
2. **One failed poll ends the wait.** `ChannelFriendRequestPoller.WaitAsync` returns on any status but `Ok`. A reconnect or a rate limit during the wait shows a failure although the command is still running, and a request that is then sent does not appear in the list of sent ones, so it cannot be withdrawn.
3. **Waiting commands get past the pause after a block.** `ZaloCommandProcessor.ProcessOrganizationAsync` starts every claimed command without waiting, and `ZaloFriendCommandHandler.RunAsync` reads the block streak before the call. Several friend commands of one account all read "no block", then all call Zalo, even when the first is answered with 429.

## Decided

- Whoever sent a request and does not learn the outcome (expired, `provider_error`, window over, still faulting at the end) is told: it is not known whether the request arrived; look in Zalo before sending again. Own text, both languages. The same for a withdrawal, with its own wording. A lookup keeps today's texts: repeating it is harmless apart from the limit. Outcomes with a known cause keep their texts.
- The poll goes on through a fault, a rate limit and a lost connection until the window ends, at the normal interval. `Forbidden`, `Unauthorized`, `NotFound` and `Unavailable` end it at once. Closing the dialog still ends it. The start of a request that faulted is unknown too and gets the same text; it is never sent again by itself.
- In the connector the check of the pause, the call and the writing of its outcome form one step per channel account; the next friend command of that account starts after it. Other accounts and other kinds of commands do not wait. Whoever waited checks again whether its command has expired, whether the row is still pending and whether the account is paused. A stop of the connector while a command waits must not lose it: it has made no call, so it goes back to pending as unstarted ones do today.
- The outcome of a block is on record before the next command reads the streak.

## Definition of done

- [ ] Client: each unknown outcome of a send and of a withdrawal with its text; a lookup unchanged; fault, rate limit and timeout during the wait followed by "sent" puts the request in the list with "withdraw"; refusals end at once; closing ends the poll.
- [ ] Connector: two and more commands of one account where the first is blocked: the others make no call and are answered `account_paused`; two accounts run side by side; a command that expired while waiting makes no call; stop while waiting returns it to pending; no gate is left behind held after an exception.
- [ ] Each test fails when its production line is reverted.

## Constraints

- No wire, server or SQL change. No call to Zalo is ever repeated by the program. No phone number, provider id or name in logs or errors.

## Verification

`Nx.Connector.Zalo.Tests`, `Nx.UI.Tests`, `Nx.Architecture.Tests`, plus a build of `app/Nx.Desktop`.

## Out of scope

Limits and cool-downs, erasure and retention of friend requests.
