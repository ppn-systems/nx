# 521 — Proxies in the portal

> **Type:** feat
> **Scope:** admin portal
> **Depends on:** 520 (merged as `56ba15f8`) (no migration, no audit action, no new packet)
> **Declared paths:**
> - `wasm/**`, `tests/wasm/**`
> - `socket/Nx.Socket/Omnichannel/**`, `tests/socket/**` (only if a client method hides something the page needs)

Read the `admin-portal`, `omnichannel`, `csharp-conventions` and `testing` skills first, and `docs/execution/520-channel-account-proxy.md`.

## Findings

1. (Read at `56ba15f8`.) The server side is ready: `IChannelAccountSocketClient` lists, creates, changes, deletes, checks and assigns proxies, and `StartQrLoginAsync` takes a proxy. All of it needs `omnichannel.channel_account.manage`. Nothing in the portal calls it.
2. Credentials are write-only: a list says only whether there are any. Without the key on the server (`CanStoreCredentials` false) a proxy with a password cannot be saved.
3. Changing host, port or protocol of a proxy with credentials needs them again, or their removal.
4. A check is queued; its outcome (`EgressProxyCheckOutcome`) shows in a later list. An account whose proxy fails is Degraded with the reason `proxy_unavailable`, and a QR login can end as failed with the same reason.
5. An existing account signs in through its own proxy; naming another one is refused.

## Tasks

1. A page "Proxy" in the channels area: name, protocol, address, "có mật khẩu" or not, number of accounts, the last check with its time and its outcome in words that say what to do. Add, change, delete, check now.
2. The form: protocol, host, port, name, optional user name and password. Pasting `host:port`, `host:port:user:password` or `http://user:password@host:port` (and `socks5://`) into the host box fills the fields. An existing password shows as "đã lưu", with "đổi" and "bỏ mật khẩu". Changing the address asks for it again, before the server has to refuse. Without the server's key the password fields are off, with one sentence for the operator.
3. After "Kiểm tra" the page shows that it is running and reads the list again with growing pauses for at most a minute, only while the page is open.
4. Each account that supports a proxy (the capability field, never a platform name) shows its proxy on the accounts page and has "Đổi proxy": choose one or none. Say that the account reconnects for a moment. A failing proxy shows in the account's state with a link to the page.
5. The QR dialog for a new account offers the choice of a proxy before the code is asked for, with "không dùng proxy" as default. For an existing account it shows its proxy as text. A login that ended because of the proxy says so.
6. Deleting a proxy in use is prevented with the number of accounts, and a refusal of the server is still explained. The same for the limit of 100 and a name in use, as far as the server tells them apart.

## Constraints

- The password lives in the form's field only: not in a log, a toast, an address, browser storage or a kept draft, and it is cleared when the dialog closes, is sent or the connection is replaced.
- The CSP and the owner's rules for the portal stay. No inline style or script; existing components (`wasm/Nx.Web/README.md`); texts in both resx files, plain Vietnamese for a school administrator who has bought a proxy and knows little about it.
- Logic goes into `wasm/Nx.Web.ViewModels` with tests; a page only binds. One request opens a page.
- Prompts 522 to 527 change the portal at the same time. Keep edits to shared files small and grouped.

## Definition of done

- [ ] Every parsed paste form, wrong ones too: IPv6 in brackets, no port, a `:` or `@` in a password, spaces
- [ ] A member without the permission sees neither the page nor the actions
- [ ] Change of address with a stored password; removal; no key on the server
- [ ] A check that works, each failing outcome, one that never ends, leaving the page during it, a reconnect during it
- [ ] Assign, change and remove for an account; an account of a platform without the capability shows nothing
- [ ] QR login with and without a proxy, and one that ends because of it
- [ ] A test proves the password is gone from the view model after sending, closing and a replaced connection
- [ ] The smoke script covers the page, the assignment and the QR choice, and prints `SMOKE PASSED`
- [ ] Screenshots, light and dark, 1280 and 400 px, looked at by you, on a private page linked in the PR
- [ ] Every command of the verification section exits `0`

## Verification

Build `wasm/Nx.Web`; build and test `Nx.Web.Tests`, `Nx.Architecture.Tests`, and `Nx.Socket.Tests` if it changed; run `node wasm/Nx.Web/e2e/smoke.mjs` (if it cannot run here, say so).

## Out of scope

- Importing a list of proxies, rotating proxies, a proxy for Messenger, buying proxies, any change of the server.
