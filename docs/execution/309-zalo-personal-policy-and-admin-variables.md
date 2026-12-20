# 309 — Align the Zalo personal reference with the 2026-12-20 scope decision and mark the admin portal server variables optional

> **Coordinator decisions (binding):**
> - Docs only. No code, no test, no wire-contract change, no migration; `WireProtocol.Version` stays `1`. Branch `docs/309-zalo-personal-policy-and-admin-variables`. Never rebase: bring in `origin/master` with `git merge origin/master`.
> - Never write the abbreviation "Org" (write "Organization"), never add a per-file line-count pin or cap.
> - Prompt 305 owns `AGENTS.md`, `.agents/skills/omnichannel/SKILL.md`, `.agents/skills/omnichannel/reference/channel-adapter-contract.md`, `.agents/skills/do-not-do/SKILL.md`, `.agents/skills/review-gates/SKILL.md` and the architecture test `OmnichannelPlatformPolicyDocsTests`. Prompt 308 owns `docs/deploy/admin-portal.md`, `.github/workflows/deploy-admin.yml` and the portal sources. This prompt touches none of them.

> **Type:** docs
> **Scope:** `.agents/skills/omnichannel/reference`, `docs/deploy`
> **Depends on:** none (prompt 308 changes the portal behaviour this prompt documents; wording below is written to be true once 308 merges; if 308 is not merged when you open the PR, say so in the PR body)
> **Declared paths:**
> - `.agents/skills/omnichannel/reference/zalo-personal.md`
> - `docs/deploy/secrets-and-variables.md`

## Context

On 2026-12-20 the owner widened the Zalo personal scope. `.agents/skills/omnichannel/reference/zalo-personal.md` still says friend/group APIs are avoided, group threads are dropped and there is no auto-friend or scraping; two of these now contradict policy. Separately, prompt 308 makes `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY` optional for the admin portal build, but `docs/deploy/secrets-and-variables.md` still calls them "Required for admin portal". Only wording changes; the connector code is not changed here and still drops groups.

## Findings

- Verified: `zalo-personal.md:34` ("Avoid" row) lists `friend/group admin APIs` and `labels/quick-message APIs` as avoided and calls mutating the customer-facing account out of scope — contradicts the new scope for friends, find-by-phone and label sync.
- Verified: `zalo-personal.md:41` says `ThreadType == Group` is dropped in v1 (log counter only) — contradicts the new group-chat scope.
- Verified: `zalo-personal.md:114` ("Product limits" bullet) says "no broadcast, no auto-friend, no scraping contact lists, outbound only in reply to existing threads (TBD: allow agent-initiated first message ...), conservative send rate, no bots in v1" — the issue is the "no auto-friend" wording and the reply-only rule, which now needs the manual agent-initiated friend-request exception. (The task brief cited line ~107; the section header "ToS risk" is at line 107, the bullet at 114.)
- Verified: current code still drops groups, so the policy is "allowed, not yet implemented": `satellites/Nx.Connector.Zalo/Inbound/ZaloInboundMapper.cs:77-80` (`ToPayload` returns `null` for `ZaloThreadType.Group`), `ZaloInboundMapper.cs:147-152` (live path increments `_droppedGroups`, logs `GroupDropped`, returns `InboundOutcome.DroppedGroup`), `ZaloInboundMapper.cs:128` (history entries map `IsGroup` to `ZaloThreadType.Group`). `satellites/Nx.Connector.Zalo/Runtime/ZaloClientFactory.cs:56,59,71,83,86,92` hard-code `ZaloThreadType.User` for send text, send attachment, quote, reaction, recall and seen, so no outbound call can address a group today.
- Verified: the prompt 304 content (classifier `ZaloContentClassifier`, `[sticker]`, `[call.missed]`, `[call.answered]`, `[unsupported]` placeholders, `NX_ZALO_LOG_CONTENT_SHAPES=1` names-only flag) is already documented at `zalo-personal.md:44-51`. Do not duplicate it; at most correct it if it disagrees with the code (re-check the flag name in `satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs` and the placeholders in `satellites/Nx.Connector.Zalo/Inbound/ZaloContentClassifier.cs`).
- Verified: `docs/deploy/secrets-and-variables.md:100-101` and `:190-191` (staging and production sections) mark `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY` "Required for admin portal". Other rows already use the wording `Optional` / `Optional (<note>)` (for example line 28, 40).
- Verified: no test pins text of `zalo-personal.md`. Tests that read `secrets-and-variables.md` (`DeploymentConfigParityTests.cs:94,148,159`, `MessengerDeploymentWiringTests.cs:293,311`, `DeployHardeningTests.cs:25`, `NuGetSourceTests.cs:13`, `NamingTests.cs:44`) key on row prefixes `| \`KEY\` |`, the `Secret`/`Variable` column and specific keys; none mention `ADMIN_*`. Keep each row's format `| \`KEY\` | Variable | ... |` unchanged.
- Suspected: another doc mentions "Required for admin portal" for these two keys (for example `docs/deploy/README.md`). Check with `grep -rn "ADMIN_WEBSOCKET_URL\|ADMIN_SERVER_PUBLIC_KEY" docs .agents`; if the hit is outside Declared paths, do not edit it, list it in the PR body.

## Tasks

1. `zalo-personal.md`, add a new section `## Scope policy (owner decision 2026-12-20)` directly before `## ToS risk — mandatory UI and policy`, containing:
   - **Allowed:** Zalo group chat (receive and reply in groups the account already belongs to; show members and participants; no group administration); friend requests and find-by-phone, only manual and agent-initiated, with a per-channel-account daily cap and a per-contact cooldown, and the phone number never logged; syncing conversation pin, mute and labels, **default OFF** until verified on a real account.
   - **Still forbidden:** bulk or marketing messaging, bots or auto-replies, contact-list scraping, bulk phone-lookup sweeps, group administration (create, rename, add/remove members, change roles, disband).
   - **Risk statement:** each allowed capability raises the chance Zalo restricts or locks the personal account (unofficial client, see ToS section) and handles personal data of third parties (Vietnam PDP Law 91/2025 + Decree 356/2025), so caps and the default-OFF sync flags are mandatory, not tuning.
   - **Implementation status:** "allowed by policy, not yet implemented". Cite `ZaloInboundMapper.cs:77-80`, `:147-152` and `ZaloClientFactory.cs:56-92` (all `ZaloThreadType.User`) as what currently blocks groups.
2. `zalo-personal.md:34` ("Avoid" row): rewrite to `Avoid` = `LoginByPasswordAsync`, `UpdateProfileAsync`, group administration APIs, bulk phone-lookup and contact-list enumeration APIs; and state friend request / find-by-phone and conversation pin/mute/label sync are policy-allowed per the new section but unimplemented, with label sync default OFF. Keep the sentence that Nx keeps tags and quick replies in its own DB (labels are not the source of truth).
3. `zalo-personal.md:41`: replace the "drop in v1" line with: group threads are currently dropped by `ZaloInboundMapper` (log counter only) although policy now allows group chat; link to the new section.
4. `zalo-personal.md:114` (Product limits bullet): replace with the new limits: no broadcast or marketing, no bots or auto-replies, no scraping or bulk lookup, no group administration; outbound is a reply to an existing thread, plus the manual agent-initiated friend request / find-by-phone under daily caps and cooldowns; conservative send rate. Remove the "no auto-friend" and "no scraping contact lists" wording only as far as the new policy requires (auto-friend stays forbidden because requests must be manual and agent-initiated).
5. `zalo-personal.md:44-51`: only if the re-check in Findings finds a mismatch with the code, correct it; otherwise leave unchanged and say "304 already documented" in the PR body.
6. `secrets-and-variables.md:100-101` and `:190-191`: change the second column text `Required for admin portal` to `Optional (khuyến nghị cho production)` for `ADMIN_WEBSOCKET_URL` and `ADMIN_SERVER_PUBLIC_KEY`, and extend the description cell: URL: "để trống thì portal mở màn hình chọn server; nếu đặt, phải là `wss://` hợp lệ (được kiểm tra nghiêm ngặt khi build)"; key: "để trống thì trình duyệt yêu cầu xác nhận khóa của server; nếu đặt, phải là 64 ký tự hex (kiểm tra nghiêm ngặt khi build)". Leave `ADMIN_PAGES_PROJECT` ("Required for admin portal") and `ADMIN_ORGANIZATION_SLUG` unchanged. Keep the doc's Vietnamese and keep the row prefix and `Variable` column exactly.

## Constraints

- Follow `omnichannel` (Zalo personal is an unofficial connection, ToS risk stays mandatory), `identity-and-deployment` (PDP) and `do-not-do`; do not contradict `AGENTS.md` v1 scope text, which prompt 305 is updating — describe the new policy only in `zalo-personal.md` and do not edit `AGENTS.md`.
- Docs must say "allowed by policy, not yet implemented"; the plausible wrong fix is stating groups or friend requests as shipped, or deleting the ToS/risk language. Also wrong: removing the "default OFF" qualifier for pin/mute/label sync.
- Do not claim exact cap numbers; the caps are "per-channel-account daily cap" and "per-contact cooldown" with values left to the implementing prompt.
- Do not edit any file outside Declared paths, in particular not `docs/deploy/admin-portal.md` (308) or the files 305 owns; list any further stale mention in the PR body instead.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `zalo-personal.md` contains the heading `## Scope policy (owner decision 2026-12-20)` before `## ToS risk — mandatory UI and policy`, naming the allowed set, the forbidden set (bulk/marketing, bots/auto-replies, contact-list scraping, bulk phone-lookup sweeps, group administration), the ban/PDP risk, and the text "allowed by policy, not yet implemented" with citations to `ZaloInboundMapper.cs` and `ZaloClientFactory.cs`.
- [ ] `zalo-personal.md` no longer contains the strings `group admin APIs` listed as the only friend/group stance, "drop in v1", or "no auto-friend, no scraping contact lists" in their old contradicting form (`grep -n "drop in v1\|no auto-friend" .agents/skills/omnichannel/reference/zalo-personal.md` returns nothing).
- [ ] `secrets-and-variables.md` has no row for `ADMIN_WEBSOCKET_URL` or `ADMIN_SERVER_PUBLIC_KEY` containing "Required for admin portal" (`grep -n "ADMIN_WEBSOCKET_URL\|ADMIN_SERVER_PUBLIC_KEY"` shows 4 rows, all `Optional (khuyến nghị cho production)`), and `ADMIN_PAGES_PROJECT` still says "Required for admin portal".
- [ ] `DeploymentConfigParityTests`, `MessengerDeploymentWiringTests`, `DeployHardeningTests`, `NuGetSourceTests` and `NamingTests` in the architecture project pass unchanged.
- [ ] `git diff --stat origin/master` lists only the two Declared paths.

## Verification

```pwsh
# Docs only; run sequentially:
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Implementing group receive/reply, friend requests, find-by-phone, or pin/mute/label sync, and any packet, opcode, option or migration for them (separate prompts, each with its own handler and client use).
- `AGENTS.md`, omnichannel `SKILL.md`, `channel-adapter-contract.md`, `do-not-do`, `review-gates` (prompt 305); `docs/deploy/admin-portal.md` and portal code (prompt 308).
- Changing `ADMIN_PAGES_PROJECT` or `ADMIN_ORGANIZATION_SLUG` rows.
