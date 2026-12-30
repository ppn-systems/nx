# 708 — Say that a proxy is advised when the server is abroad

> **Type:** feat
> **Scope:** deploy, omnichannel accounts, admin portal
> **Depends on:** none (520, 521 and 702 are merged)
> **Declared paths:**
> - `.github/workflows/deploy.yml`, `deploy/` (`.env.example`, `docker-compose.yml`, one new script and its test), `tests/deploy/`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/`
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/`, `contracts/Nx.Contracts.Omnichannel/Proxies/S2C/ListEgressProxiesReply.cs`
> - `server/Nx.Abstractions/Omnichannel/IEgressProxyService.cs`, `server/Nx.Application/Omnichannel/Accounts/EgressProxyService.cs`, `server/Nx.Handlers/Omnichannel/EgressProxyHandlers.cs`
> - `server/Nx.Host/Configuration/`, `server/Nx.Host/Composition/`, `server/Nx.Host/Startup.cs`
> - `socket/Nx.Socket/Omnichannel/`, `socket/Nx.Socket/Abstractions/IChannelAccountSocketClient.cs`
> - `wasm/`
> - `tests/`
> - `.agents/skills/omnichannel/SKILL.md` (the section "Egress proxy per account" only)

## Context

A QR sign-in of a Zalo account succeeded from a server in Vietnam and was refused from a server abroad. The owner decided on 2026-12-30: when the server is abroad and no proxy is chosen, the portal must say so before the sign-in and ask for a confirmation. It warns, it does not block: the proxy stays optional (owner decision 2026-12-23). The owner also decided that the deploy looks the country up by itself, with a value the operator can set by hand.

## Findings

- Verified: the portal can already choose a proxy for a new account (`QrLoginFlow.ProxyId`, `ProxyPicker` in `QrLoginDialog.razor`). An existing account signs in through its own assignment, and naming another one is refused; it is changed with "Đổi proxy" on the accounts page.
- Verified: `QrLoginFlow.CanStart` waits for `ProxyDirectory.IsRead` for a new account. For an existing account the list is read only when it has a proxy.
- Verified: `RetryAsync` starts a new sign-in at once, without going back to the step where a proxy is chosen.
- Verified: nothing on the server knows where it stands. A process behind Docker does not know its public address.
- Verified: `https://rdap.org/ip/<address>` redirects to the registry of the address and answers JSON with a `country` of two letters. Some registries leave `country` out. It is the country of the registration, which is usually but not always where the machine stands.
- Verified: `deploy.yml` writes the configuration from every key of `deploy/.env.example`, taken from the job's environment unless `deploy/resolve-features.sh` overrides it. `DEPLOY_HOST` is a secret and may be a name or an address.
- Suspected, not proven: that the country is what Zalo refuses. So every text says "có thể" and promises nothing.

## Decided

1. **`NX_SERVER_COUNTRY`**, an optional variable: two letters, read by the Host. Any case is accepted and kept as upper case. Unset or malformed means "unknown": one log line at start, as for `NX_CHANNEL_PROXY_KEY`, no failed start, and no notice in the portal.
2. **The deploy fills it when the operator has not.** A small script under `deploy/`, run on the runner, takes the host, resolves it, asks RDAP for that public address and prints two letters or nothing. A value of the GitHub variable always wins, and then nothing is asked. No answer, a private address, no `country` or anything that is not exactly two letters gives an empty value and a warning; it never fails or delays a deploy by more than about 20 seconds. The answer is untrusted input: only the two checked letters leave the script. Neither the host nor its address is printed, also not in an error of `curl`. Only the address is sent.
3. **The home country belongs to the platform.** `ChannelCapabilities` gets a field for the country a platform expects sign-ins from: `VN` for Zalo personal, empty for the others, empty meaning "no such expectation" (D15). No `ChannelKind` branch.
4. **`ListEgressProxiesReply` carries the server's country** as its last field, empty when unknown. No new packet. The same permission as the list.
5. **The notice** is shown on the first step of the dialog when all hold: the platform takes a proxy and has a home country, the server's country is known and differs from it, and no proxy is chosen (new account) or assigned (existing account). It has a checkbox of its own, and the code cannot be asked for until it is ticked or a proxy is chosen. Choosing a proxy hides the notice; going back to none shows it again, unticked. Opening the dialog again starts unticked.
6. **Existing account**: the list is read there too, to learn the country. While it is being read the start button waits. If the read fails, the sign-in goes on without the notice: a hint must not stop an administrator from bringing an account back.
7. **After a refusal** (`ZaloRefused` or `SessionNotConfirmed`) under the conditions of 5, the dialog adds the advice below the reason. For a new account "Thử lại" then leads back to the first step, with the acknowledgements kept, so that a proxy can be chosen; in every other case it behaves as today.
8. **Texts**, Vietnamese and English, `{0}` the platform's label from `ChannelPresentationTable`, `{1}` the server's country code:
   - Notice: "Máy chủ đang ở nước ngoài ({1}). {0} có thể từ chối đăng nhập từ đây. Nên dùng proxy đặt tại Việt Nam."
   - Checkbox: "Tôi vẫn muốn tiếp tục không dùng proxy"
   - Existing account, below the notice: "Để gán proxy, hãy đóng cửa sổ này rồi chọn “Đổi proxy” ở tài khoản."
   - After a refusal: "Máy chủ đang ở nước ngoài ({1}). Hãy thử lại qua một proxy đặt tại Việt Nam."
   For a new account the notice links to the page `proxies`. Take the label of "Đổi proxy" from the texts that exist.
9. The skill section gets two lines: the owner decision of 2026-12-30 (warn, never block), and that the country comes from the deploy or the operator and is never looked up by a running process.

## Constraints

- No process of Nx calls an address or location service; only the deploy workflow does (D3, D4). Do not detect the country in the Host or the connector.
- Nothing chooses, changes or suggests a particular proxy, and nothing retries a sign-in by itself (D16). A connected account is not touched.
- The server does not refuse a sign-in without a proxy. That would be the plausible wrong result.
- Nx cannot know where a proxy stands, so nothing claims that a chosen one is in Vietnam.
- No real server address in code, tests, documentation or the PR: use documentation addresses (RFC 5737).
- `QrLoginWarningVersion` stays: the terms-of-service text does not change.
- Shell tests need no network: the lookup is replaced by a stub.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Script tests: a country found, lower case, no `country`, a value that is not two letters, a time-out or error of `curl`, a private address, a host that does not resolve, a value set by hand (no lookup happens), and that no output holds the host or the address. They run in CI through `tests/deploy/run.sh` or beside the other `deploy/*.test.sh`.
- [ ] `NX_SERVER_COUNTRY` is in every place `DeploymentConfigParityTests` checks, and reaches only the `host` service. `docs/deploy` says what it does, when to set it by hand (the server leaves through another address, or is deployed without the workflow), and that each deploy without it sends the server's address to the public registry service.
- [ ] Host tests: set, lower case, unset, malformed; a member without the permission gets no country in the reply.
- [ ] Capability table test and the wire golden file updated.
- [ ] View-model tests for each condition of decision 5 (each one alone keeps the notice away), for choosing and dropping a proxy, for 6 including a failed read, and for 7 including where "Thử lại" leads. Taking out the new part of `CanStart` fails a test.
- [ ] The smoke script covers a server abroad: start disabled until ticked, and the advice after a refusal. The existing sign-in steps still pass.
- [ ] Pictures of the notice for a new and an existing account and of the refusal, light, 1440 and 360, in a PR comment and not on the branch.
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `wasm/Nx.Web` and `app/Nx.Desktop`; run `bash deploy/remote-deploy.test.sh`, `bash deploy/resolve-features.test.sh`, `bash tests/deploy/run.sh` and one whole `node wasm/Nx.Web/e2e/smoke.mjs` on the final code. Run the script once against a documentation address or a public DNS resolver to see a real answer, and say in the PR whether the network allowed it. Say which tests need Docker.

## Out of scope

- A change of Zalo.Net or of the sign-in itself, a second scan, the connector, the chat app's screens, a check of where a proxy stands, a notice for accounts that are already connected.
