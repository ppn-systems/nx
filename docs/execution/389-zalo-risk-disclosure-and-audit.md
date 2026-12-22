# 389 — Audit friend requests and show the Zalo account risk

> **Type:** feat
> **Scope:** omnichannel
> **Depends on:** none (387 runs in parallel and also adds a field to `ChannelCapabilities`; the later merge combines both)
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Audit/AuditAction.cs`, `contracts/Nx.Contracts.Omnichannel/Capabilities/**`
> - `server/Nx.{Domain,Abstractions,Application,Infrastructure,Host}/**`: only friend-request, channel-account and audit code
> - `wasm/**`: only the audit texts and the QR login warning
> - `ui/Nx.UI.{Core,ViewModels,Components,Showcase}/**`: only the badge and its texts
> - `tests/**`: tests, test doubles and golden files of the code above
> - `.agents/skills/omnichannel/**`: only the sentences that say these parts are not built

## Context

Owner decision D16 allows friend requests and find-by-phone on personal Zalo accounts under conditions. Three of them were never built. The owner approved closing the gap on 2026-12-22.

## Findings

- Verified: `ChannelFriendRequestService` writes log lines but no audit row for a lookup, a request or a withdrawal. `AuditAction` ends at 44 and has no value for them.
- Verified: `PostgresChannelFriendRequestStore` reserves in one transaction under an account lock; `AuditLogWriter.InsertAuditLogAsync` writes an audit row in an existing session.
- Verified: `ChannelAccountService.QrLoginWarningVersion` is 1 and is stored with who and when on the login command. The portal texts `Channels_Login_Warning_1` to `_3` do not mention friend requests, find-by-phone or groups.
- Verified: no Zalo conversation shows a risk badge in the client.
- Verified: the portal shows an audit entry through `Audit_Name_<n>` and `Audit_Sentence_<n>` in both languages and through `AuditText.KnownActions`.

## Tasks

1. Add audit actions for: lookup started, friend request started, friend request withdrawn, and an attempt refused by the daily cap, the cooldown or the account pause. The first three are written in the same transaction as the reservation, so neither exists without the other. The refusal row carries the refusal code.
2. An audit row holds ids and codes only: actor, channel account, request id. Never a phone number, a provider user id, a name or the greeting.
3. Show the new actions in the portal's audit log, with filter, name and sentence, in `vi-VN` and `en-US`.
4. Extend the QR login warning: the risk also covers find-by-phone, friend requests and group chat, and the account can be locked for them. Raise `QrLoginWarningVersion` to 2.
5. Add a capability that says the platform is connected without an official interface: true for Zalo personal, false for Facebook Page and `Unsupported`. While it is true, every conversation of that channel shows a small badge in the conversation header that cannot be dismissed, with a sentence that explains the risk. It must fit on a phone and must be readable by a screen reader.

## Constraints

- No branch on `ChannelKind` outside the capability table and the two presentation tables (D15).
- No change to caps, cooldowns or permissions, and no wire change except the new enum values.
- A failure to write the audit row fails the operation before a connector command exists.
- No new acknowledgement for accounts that are already connected: there is no production deployment yet.

## Definition of done

- [ ] Integration or store tests show: one audit row per started lookup, request and withdrawal; none when the transaction rolls back; one with the refusal code for cap, cooldown and pause; rows of one organization are invisible to another.
- [ ] A test puts a known phone number, name, greeting and provider id through all paths and finds none of them in the audit rows.
- [ ] Portal tests show the new actions in both languages.
- [ ] UI tests show the badge for a channel with the capability and none for one without it.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Marker sync per account, group administration and any new Zalo feature.
