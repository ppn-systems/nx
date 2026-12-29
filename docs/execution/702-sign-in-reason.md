# 702 — Say why a Zalo sign-in failed

- **Type:** feature, promised to the owner on 2026-12-29 after sign-ins that failed with no reason shown
- **Scope:** the reason of a failed QR sign-in travels from the connector to the portal as an enum. Nothing about how the sign-in itself works.
- **Depends on:** 930 (Zalo.Net 1.1.3, `ZaloLoginState.Failure`), merged
- **Declared paths:** `contracts/Nx.Contracts.Omnichannel/`, `server/Nx.{Domain,Handlers,Host}/` (QR sign-in only), `satellites/Nx.Connector.Zalo/Commands/`, `socket/Nx.Socket/Omnichannel/`, `wasm/Nx.Web.ViewModels/Screens/QrLoginFlow.cs`, `wasm/Nx.Web/` (the sign-in dialog and both resx files), `tests/`

## Findings

- `ZaloLoginCommandHandler` ends a failed sign-in with a `Reason` in the command's result: empty (the library failed or the phone declined), `proxy_unavailable`, `login_failed`, `material_missing`, `account_not_found`, `listener_unavailable`, `stopped`. `OmnichannelEventRelay` reads only `proxy_unavailable`; `QrLoginUpdatedEvent` carries one bool, `ProxyUnavailable`; the portal shows `Channels_Login_Failed` for all the others (`QrLoginFlow.cs`, `case QrLoginStatus.Failed`).
- Since Zalo.Net 1.1.3 the state has `Failure` (`Step`, `ErrorCode`, `HttpStatus`, `ErrorType`), which today goes only to log event 5270.
- `listener_unavailable` is not a failure for the person: the session is stored, the account is connecting and the sweep starts it. The portal still says that the sign-in failed.
- `QrLoginStatus.NotFound` (the attempt is unknown or already used) falls into the same text.

## Decided

1. A new enum `QrLoginFailure : byte` in `contracts/Nx.Contracts.Omnichannel/Linking/` replaces the bool in the event, at the same place in the layout. `None = 0` and `ProxyUnavailable = 1` keep the meaning of the bytes that false and true had, so a portal and a server from two releases still understand each other. The other values:
   - `ZaloUnreachable`: no answer from Zalo in time, a transport error, or HTTP 5xx.
   - `ZaloRefused`: Zalo answered and said no (its own error code, or HTTP 4xx).
   - `SessionNotConfirmed`: the phone confirmed, but the session Zalo gave could not be used afterwards (`material_missing`, `login_failed` by a refusal in `ConfirmSessionAsync`).
   - `StartingLater`: the account is stored and starts by itself (`listener_unavailable`).
   - `AccountGone`: `account_not_found`.
   - `Interrupted`: `stopped`.
   A portal that does not know a value shows the general text.
2. The connector decides, in one small function that maps failure to reason, tested as a table. The result json keeps a string per reason; the relay maps strings to the enum in one place, and an unknown string is `None`. A broken proxy still wins over the other reasons.
3. `StartingLater` is shown as good news, not as an error: the dialog says that the account is signed in and connects within a few minutes, and the list is read again.
4. Texts, Vietnamese and English, are short, without parentheses, and say what to do next. Vietnamese:
   - ZaloUnreachable: "Zalo chưa trả lời. Hãy thử lại sau ít phút."
   - ZaloRefused: "Zalo từ chối lần đăng nhập này. Hãy thử lại sau ít phút."
   - SessionNotConfirmed: "Đã quét mã nhưng Zalo chưa cho đăng nhập. Hãy tạo mã mới và quét lại."
   - StartingLater: "Đã đăng nhập. Tài khoản sẽ kết nối trong ít phút."
   - AccountGone: "Tài khoản này không còn trong danh sách."
   - Interrupted: "Bộ kết nối Zalo vừa khởi động lại. Hãy thử lại."
   The texts name a platform only through `ChannelPresentationTable`, as the existing ones do (D15).
5. No code, name, uid or text of Zalo reaches the wire, the result json, the portal or a new log line (D17). Codes stay in log event 5270.
6. The chat app does not use this event for its own texts; if a shared type changes, keep the app compiling and change nothing on its screens.

## Definition of done

- Every reason: a connector test from cause to result string, a relay test from string to enum, a portal test from enum to text. Taking out one mapping fails a test.
- The event's golden manifest is updated; a test shows that bytes 0 and 1 read as before.
- `StartingLater` closes as success and the list is read again.
- Pictures of the dialog for ZaloRefused, SessionNotConfirmed and StartingLater, light, 1440 and 360, in a PR comment and not on the branch.

## Verification

`Nx.Contracts.Tests`, `Nx.Connector.Zalo.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests`, `Nx.Architecture.Tests`, one whole smoke run on the final code. Say which tests need Docker.
