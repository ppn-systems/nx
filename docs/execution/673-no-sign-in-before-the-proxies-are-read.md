# 673 — No sign-in before the proxies are read

- **Type:** fix (portal)
- **Scope:** starting a Zalo sign-in, and the duty page, while a list is not read
- **Depends on:** PR #878 (merged)
- **Declared paths:** `wasm/`, `tests/wasm/`

## Findings

- `QrLoginFlow.CanStart` asks for the phase, the tick and `MustChooseProxy` only. Since #878 the proxy picker has no choice while the list is read or after the read failed, so the start button works with `ProxyId` empty: the account signs in without a proxy although the organization has some. A sign-in from the wrong address is what the proxy is there to prevent.
- `AccountProxyFlow.CanSave`: check the same case.
- The duty page (`AvailabilityScreen`) tells the person that the figures are incomplete while a list changed by a pushed event is read again, though the last answer is still whole.

## Decided

1. Where the person may choose a proxy, a sign-in starts only after the list was read. While it is read and after it failed the button is disabled, and the picker already says why and offers to try again. This holds for a new sign-in and for "try again" after a failed one.
2. An account that has its own proxy signs in as today: the server uses it.
3. The dialog that changes an account's proxy saves only a choice made from a list that was read.
4. The duty page keeps the last whole answer without a warning while it reads again, and warns only when a read failed or a list is truly missing.

## Definition of done

- Tests of the flows and of the rendered dialogs: loading, failed, retried, empty list, list with proxies; new sign-in, sign-in again, retry.
- Tests of the duty page: a pushed event during a whole answer shows no warning; a failed read does.

## Constraints

- D12, CSP: no inline style or script. The look does not change. Texts in both resx files, short, without parentheses.

## Verification

`Nx.Web.Tests`, the portal's browser smoke test, `Nx.Architecture.Tests`.
