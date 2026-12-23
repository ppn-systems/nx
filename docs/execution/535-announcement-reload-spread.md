# 535 — Spread the reload after an announcement changes

> **Type:** perf
> **Scope:** ui
> **Depends on:** 527
> **Declared paths:**
> - `docs/execution/535-announcement-reload-spread.md`
> - `ui/Nx.UI.ViewModels/Workspace/AnnouncementsViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/WorkspaceViewModel.cs`, only the construction of `AnnouncementsViewModel`
> - `tests/app/Nx.UI.Tests/**`

## Findings

1. `AnnouncementsChanged` goes to every connected client of the organization, and `AnnouncementsViewModel.OnChanged` asks for the list at once. With 5,000 connected clients, one published or withdrawn announcement is 5,000 requests in the same moment.
2. Several changes in a row cause one request each, although only the last answer is used (`_loads`).
3. The same event also tells an account's other devices that an announcement was closed on one of them. It carries no payload, so the client cannot tell the two apart.

## Tasks

1. After `AnnouncementsChanged`, wait a random time between zero and 10 seconds (one named constant) before asking. Use the injected `TimeProvider` and an injectable `Random` with `Random.Shared` as default, as `MemberDirectoryService` does.
2. While such a wait runs, further events start nothing: the request at its end covers them. An event that arrives after that request was sent starts a new wait, so the last change is always read.
3. The first load, "try again" and the reload after `NotFound` stay immediate. A pending wait may still run afterwards.
4. `Dispose` cancels the wait. Nothing is asked for after it.

## Definition of done

- Tests with `FakeTimeProvider` and a fixed `Random`: no request before the drawn delay and exactly one at it; three events during one wait give one request; an event during the request in flight leads to one more request; dispose during the wait gives none; first load and retry are immediate. Each fails when its rule is removed.
- The drawn delay is never above the constant.

## Constraints

- Skills: `avalonia-client`, `csharp-conventions`, `testing`. View-model tests with background work use `[SingleThreadFact]`.
- State changes stay on the UI dispatcher. No new public type unless a rule needs it.

## Verification

Build `ui/Nx.UI.ViewModels` and `app/Nx.Desktop`; build and test `Nx.UI.Tests` and `Nx.Architecture.Tests`.

## Out of scope

- The server, the packet and the portal.
- What clients ask for after a reconnect.
- An announcement closed on another device of the same account disappears up to 10 seconds later. That is accepted.
