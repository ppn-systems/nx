# 20 — Register client push devices: wire packets, Host handler, Android FCM and iOS APNs token sources

> **Type:** feat
> **Scope:** `shared: contracts (identity band)` + `server/identity` push-device registration + `app` push token sources (Android, iOS)
> **Depends on:** 10
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`
> - `contracts/Nx.Contracts.Identity/PushDeviceProvider.cs`
> - `contracts/Nx.Contracts.Identity/PushDevicePlatform.cs`
> - `contracts/Nx.Contracts.Identity/C2S/RegisterPushDevice.cs`
> - `contracts/Nx.Contracts.Identity/C2S/UnregisterPushDevice.cs`
> - `contracts/Nx.Contracts.Identity/S2C/RegisterPushDeviceReply.cs`
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
> - `server/Nx.Abstractions/Identity/IPushDeviceService.cs`
> - `server/Nx.Abstractions/Persistence/IPushDeliveryStore.cs`
> - `server/Nx.Application/Identity/PushDeviceService.cs`
> - `server/Nx.Application/Identity/IdentitySessionService.cs`
> - `server/Nx.Infrastructure/Persistence/PostgresPushDeliveryStore.cs`
> - `server/Nx.Infrastructure/Persistence/PushSql.cs`
> - `server/Nx.Handlers/Identity/PushDeviceHandlers.cs`
> - `server/Nx.Host/Startup.cs`
> - `server/Nx.Host/Program.cs`
> - `app/Nx.Socket/Identity/**`
> - `app/Nx.Socket/Abstractions/**`
> - `ui/Nx.UI.Core/Abstractions/IPushTokenSource.cs`
> - `app/Nx.Shell/Push/**`
> - `app/Nx.Shell/ShellApplication.cs`
> - `app/Nx.Shell/Services/SocketWorkspaceSession.cs`
> - `app/Nx.Android/**`
> - `app/Nx.iOS/**`
> - `Directory.Packages.props`
> - `docs/deploy/push-providers.md`
> - `tests/server/Nx.Application.Tests/PushDevice*Tests.cs`
> - `tests/server/Nx.Application.Tests/PostgresPushDeliveryStoreIntegrationTests.cs`
> - `tests/server/Nx.Host.Tests/PushDeviceWebSocketIntegrationTests.cs`
> - `tests/server/Nx.Server.TestDoubles/**`
> - `tests/app/Nx.Socket.Tests/**`
> - `tests/app/Nx.UI.Tests/PushRegistration*Tests.cs`
> - `ui/Nx.UI.Core/Abstractions/**`
> - `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`
> - `server/Nx.Application/Identity/MemberAccountService.cs`
> - `tests/server/Nx.Application.Tests/StandaloneAuthAndRbacTests.cs`
> - `docs/execution/20-client-push-device-registration.md`

## Context

Prompt 10 shipped the `Nx.FCM` satellite: it reads `notification_outbox`, looks up `push_device` rows, and delivers through FCM (Android), APNs (iOS/macOS) or WNS (Windows) with payloads holding only ids and fixed localized text. Nothing writes `push_device` yet, so no phone ever receives a notification.

This prompt adds the client → server registration path:

- wire packets to register and unregister a device token;
- a Host handler that upserts `push_device` for the authenticated member and session;
- invalidation on sign-out and session revocation;
- client token sources for **Android (FCM)** and **iOS (APNs device token, provider `apns`)**, plus a shell coordinator that registers after authentication and whenever the token rotates.

Desktop (Windows WNS channel, macOS APNs) needs packaging/entitlement decisions and is a later prompt.

## Findings

- Verified: `push_device(organization_id, id, member_id, device_session_id NULL, provider smallint /*1 fcm, 2 apns, 3 wns*/, platform smallint /*1 android, 2 ios, 3 macos, 4 windows*/, token, app_id, locale DEFAULT 'vi-VN', …, invalidated_at)`, unique `(organization_id, provider, token)`, forced RLS — `server/Nx.Infrastructure/Migrations/Scripts/0003_push_delivery.sql:10-33`.
- Verified: `IPushDeliveryStore.UpsertDeviceAsync(PushDeviceRecord)` and `InvalidateDeviceAsync(org, deviceId)` exist; the WNS SSRF guard (`WnsChannelUri.IsValid`) is enforced in `UpsertDeviceAsync` — `server/Nx.Abstractions/Persistence/IPushDeliveryStore.cs`, `server/Nx.Domain/Push/WnsChannelUri.cs`, prompt 10 Task 5.
- Verified: domain enums `PushProvider`, `PushPlatform` — `server/Nx.Domain/Push/`. Wire enums must use the same numeric values.
- Verified: the identity opcode band ends at `UpdateOwnProfileReply = 0x101D`, with events at `0x1200+` — `contracts/Nx.Contracts.Identity/IdentityOpCode.cs`. New request opcodes: `RegisterPushDevice = 0x1020` / `RegisterPushDeviceReply = 0x1021`, and `UnregisterPushDevice = 0x1022` (→ `MutationResult`). This is additive; no `WireProtocol.Version` bump.
- Verified: identity handlers live in `server/Nx.Handlers/Identity/IdentityHandlers.cs`; sign-out and session revocation are in `server/Nx.Application/Identity/IdentitySessionService.cs`.
- Verified: `app/Nx.Android` has only `MainActivity.cs` + csproj (`ApplicationId com.nx.chat`, `net10.0-android`), and `app/Nx.iOS` only `AppDelegate.cs` (`AvaloniaAppDelegate<ShellApplication>`). CI builds neither mobile head (no workloads in `.github/workflows/ci.yml`).
- Decision (coordinator): iOS registers its **native APNs device token** (`provider = apns`, `platform = ios`) instead of embedding the Firebase iOS SDK. Prompt 10's `ApnsSender` already delivers to it, and this avoids a large native binding. Android uses FCM (`Xamarin.Firebase.Messaging`).
- Suspected: the Android Firebase binding package name and version for .NET 10 Android. Check nuget.org for the current `Xamarin.Firebase.Messaging` (or its successor) supporting `net10.0-android`, and pin it in `Directory.Packages.props`. `google-services.json` is **not committed**: the csproj includes it only when present (`Condition="Exists(...)"`), and `docs/deploy/push-providers.md` documents providing it at build time.

## Tasks

1. **Contracts** (identity band):
   - Enums `PushDeviceProvider : byte { Fcm = 1, Apns = 2, Wns = 3 }` and `PushDevicePlatform : byte { Android = 1, Ios = 2, MacOs = 3, Windows = 4 }`.
   - `RegisterPushDevice(Provider PushDeviceProvider, Platform PushDevicePlatform, Token string, AppId string, Locale string)` → `RegisterPushDeviceReply(Status OpStatus, DeviceId Guid)`.
   - `UnregisterPushDevice(DeviceId Guid)` → `MutationResult`.
   - Append the golden manifest lines (added lines only).
2. **Server:**
   - `IPushDeviceService` / `PushDeviceService`. The caller must be authenticated; it registers its own device only.
   - Validation:
     - token 1–4096 chars, no whitespace;
     - `AppId` ≤ 200;
     - `Locale` limited to `vi-VN` / `en-US`, with anything else → `vi-VN`;
     - provider/platform combos: fcm + android|ios, apns + ios|macos, wns + windows;
     - WNS channel URIs must pass `WnsChannelUri.IsValid`.
   - Upsert sets `member_id` = caller, `device_session_id` = the current device session, and `invalidated_at = NULL`. The same `(provider, token)` previously owned by another member of the org moves to the caller: a shared phone after a sign-in switch.
   - Cap 20 active devices per member; above that, invalidate the oldest by `updated_at`.
   - `UnregisterPushDevice` invalidates only a device owned by the caller; unknown ids are a no-op success.
   - Store additions: `InvalidateDevicesForSessionAsync(org, deviceSessionId)`, and `GetDeviceOwnerAsync` if needed. SQL lives in `PushSql.cs` with `organization_id` in every statement.
   - `IdentitySessionService`: on sign-out and on session revocation, call `InvalidateDevicesForSessionAsync`, so a signed-out phone stops receiving pushes. Local data is **not** wiped (the user's rule: logging out keeps local data).
   - `PushDeviceHandlers.cs`: attributes like the other identity handlers (authenticated, encrypted, rate limit ~10/min); register in `Startup.cs` and compose in `Program.cs`.
   - Never log tokens; log a short SHA-256 fingerprint. Hashing is fine in satellites, but `server/` forbids `System.Security.Cryptography`, so use Nalix `Keccak256` for the fingerprint, or log the device id only.
3. **Client:**
   - `IPushTokenSource` in `ui/Nx.UI.Core/Abstractions/`, with:
     - `PushDeviceProvider Provider`, `PushDevicePlatform Platform`;
     - `ValueTask<string?> GetTokenAsync(CancellationToken)`;
     - `event EventHandler<string>? TokenChanged`.
     - The default implementation is a no-op (`null` token) used on desktop for now.
   - `app/Nx.Socket/Identity/`: `RegisterPushDeviceAsync` / `UnregisterPushDeviceAsync` client calls following existing socket call patterns.
   - `app/Nx.Shell/Push/PushRegistrationCoordinator.cs`:
     - after successful authentication, get the token and register it;
     - persist the returned `DeviceId` per scope (server + member) in the existing local settings/store;
     - on `TokenChanged`, re-register;
     - on explicit sign-out, unregister (best-effort; the server also invalidates by session);
     - never block the UI;
     - retry with backoff on transient failures.
     - Wire it in `ShellApplication` and `SocketWorkspaceSession` lifecycle points.
   - **Android** (`app/Nx.Android/`):
     - add `AndroidManifest.xml` if missing, with `POST_NOTIFICATIONS` permission and request it at runtime on API 33+;
     - a `FirebaseMessagingService` subclass that raises `TokenChanged` on `OnNewToken`, and shows a local notification with the fixed text from the data payload when the app is in background (channel `nx_messages`);
     - `AndroidFcmTokenSource` via `FirebaseMessaging.Instance.GetToken()`;
     - `google-services.json` is optional (conditional include). Without it, the token source returns `null` and logs once.
   - **iOS** (`app/Nx.iOS/`):
     - request notification authorization (`UNUserNotificationCenter`) and call `RegisterForRemoteNotifications`;
     - `RegisteredForRemoteNotifications(NSData deviceToken)` → lowercase hex string → `IosApnsTokenSource.TokenChanged`; a failure callback → `null`;
     - add an `Entitlements.plist` with `aps-environment` (development) referenced only for device builds.
   - Neither platform reads message text from the push; the app fetches content over Nalix after the tap. Keep the payload contract from prompt 10.
4. **Docs** `docs/deploy/push-providers.md`, a "Client setup" section covering: providing `google-services.json` at build (CI secret as a file, never committed); the APNs bundle id, which must match `NX_APNS_BUNDLE_ID`; and an iOS note that APNs tokens are used directly (no Firebase on iOS).
5. **Tests:**
   - `PushDeviceServiceTests` (fakes):
     - validation matrix: bad combos refused; a WNS host outside `notify.windows.com` refused;
     - a token moves between members of the same org;
     - the 21st device invalidates the oldest;
     - unregistering another member's device is a no-op;
     - sign-out invalidates the session's devices.
   - `PostgresPushDeliveryStoreIntegrationTests`: `InvalidateDevicesForSessionAsync` touches only that session and org; cross-org isolation.
   - `PushDeviceWebSocketIntegrationTests` (real Nalix WebSocket): an authenticated member registers and gets a `DeviceId`; a row exists with its `device_session_id`; an unauthenticated connection is refused.
   - `Nx.Socket.Tests`: request/reply mapping.
   - `Nx.UI.Tests` `PushRegistrationCoordinatorTests` (fake token source and fake socket): registers after auth; re-registers on token change; unregisters on sign-out; a null token does nothing; failures retry without throwing on the UI thread.

## Constraints

- `AGENTS.md`:
  - all app commands go over Nalix packets (no HTTP registration endpoint on the Sidecar);
  - per-org isolation;
  - Native AOT for server projects;
  - no `System.Security.Cryptography` in `server/`;
  - never prefix types with `Nx`.
- Privacy (PDP Law 91/2025): push payloads never contain message text (unchanged); tokens are personal data, so never log raw tokens, and invalidate them on sign-out.
- `avalonia-client`: platform code stays in the platform heads; shared logic is in Shell/UI.Core and is testable headless. Logging out keeps local data.
- Plausible wrong fixes:
  - registering on app start before authentication, which binds the token to no member;
  - deleting `push_device` rows on sign-out (invalidate instead; the satellite relies on `invalidated_at`);
  - committing `google-services.json`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue.

## Definition of done

- [ ] `RegisterPushDevice` / `UnregisterPushDevice` exist with golden manifest lines appended only; `WireProtocol.Version` is unchanged.
- [ ] An authenticated member can register a token; the row carries `member_id`, `device_session_id`, provider and platform (WebSocket integration test).
- [ ] Sign-out and session revocation invalidate that session's devices (test).
- [ ] The client coordinator registers after auth and on token rotation, and unregisters on sign-out (headless tests).
- [ ] Android and iOS heads contain the token sources. If the build environment has the `android` / `ios` workloads, `dotnet build app/Nx.Android/Nx.Android.csproj -c Release` succeeds; otherwise state in the PR that mobile heads were not built and why.
- [ ] `dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64` succeeds with 0 warnings; `Nx.Architecture.Tests` passes.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish server/Nx.Host/Nx.Host.csproj -c Release -r linux-x64
```

## Out of scope

- Desktop push: Windows WNS channel (Windows App SDK / packaging) and macOS APNs (entitlements, signed bundle). That is a later prompt.
- Notification preferences (mute, DND), badge counts, rich notification actions.
- Omnichannel push reasons (later omnichannel prompt).
