# 551 — Zalo.Net 1.1.2: a dead Zalo connection reconnects, and a lost connection is logged

> **Type:** fix (satellite)
> **Scope:** `Nx.Connector.Zalo`
> **Depends on:** `Zalo.Net` 1.1.2 on NuGet.org (published 2026-12-24; indexing can lag a few minutes)
> **Declared paths:**
> - `Directory.Packages.props`
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloAccountRuntime.cs`
> - `satellites/Nx.Connector.Zalo/Internal/Logging.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/`
> - `docs/execution/551-zalo-net-1-1-2.md`

## Findings (master 4a435a34)

1. With `Zalo.Net` 1.1.1 a connection whose path died without closing stays `Connected` in the library. `ZaloAccountRuntime` ends only a listener that is *not* connected and says nothing (`SilenceLimit`), so the account stays active and no message arrives until the operating system or a proxy closes the socket.
2. `Zalo.Net` 1.1.2 ends such a connection itself: once the server has answered three periodic syncs on a connection, three minutes without data count as a loss, and `RunWithReconnectAsync` logs in and connects again. It raises `Disconnected` (twice, as for a `WebSocketException`), `Reconnecting`, then `Connected`. `ReadStatusesAsync` already turns that into `Degraded`, `Active` and one backfill pass. The waits and requests of `RunWithReconnectAsync` did not change, so the calculation above `SilenceLimit` still holds; its text names 1.1.1.
3. The new limit could not be tried against a real account. If Zalo stopped answering syncs on a healthy, quiet connection, the account would log in again every few minutes, which carries account risk (D16). Nothing would show it: the connector logs neither a lost connection nor a reconnect, and the account's state is overwritten within seconds.

## Tasks

1. Move `Zalo.Net` to 1.1.2 and correct the version in the comment above `SilenceLimit`. The mention of 1.1.1 in `ZaloMessageSender.cs` says since when something is true and stays.
2. Log each loss of an established connection once, at Information, with the account id, how long the connection had lasted and how many losses this run has had. One loss is one line, whatever number of `Disconnected` and `Reconnecting` events the library raises for it, and a failed connect that follows is not another loss. Event id 5269 (check that it is free). Do not log the status event's message: it can hold a host or address of the proxy.
3. Do not set `ZaloWebClient.SilenceTimeout`: the library's default is meant.

## Definition of done

- [ ] The connector restores and builds with 1.1.2 without a new warning.
- [ ] A test shows one log line for a loss that raises `Disconnected`, `Disconnected`, `Reconnecting`, `Reconnecting`, `Connected`, the right duration on the fake clock, and a second line with count 2 for the next loss.
- [ ] A test shows no line for a runtime that never connected, and none for a normal stop or a terminal status.
- [ ] Each new test fails when its change is reverted.
- [ ] No message text, name, phone number, provider id or proxy address in the new log line.

## Constraints

- No I/O on the listener thread (`OnStatus`); measure the duration there or where the status is read, whichever is right when state writes are slow, and say why in the PR.
- No new state, column or contract value.

## Verification

`Nx.Connector.Zalo.Tests` and `Nx.Architecture.Tests` as `AGENTS.md` says. An AOT publish of the connector if clang is available here; otherwise CI does it.

## Out of scope

Showing reconnects in the app or the portal; a limit on how often an account may reconnect.
