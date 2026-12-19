# Choose server, sign-in, multi-server/multi-account, badges

## Flow

```mermaid
flowchart TD
  A["Input: typed URL / QR / deep link"] --> B["Normalize endpoint"]
  B --> C["ServerProbeClient.ProbeAsync (Nalix WebSocket)"]
  C --> D{"ServerProbeStatus"}
  D -- "InvalidEndpoint / TlsRequired / NetworkError / ProtocolVersionMismatch" --> X["Show reason, stop"]
  D -- "HostKeyMismatch" --> Z["Hard stop: security warning, no override"]
  D -- "TrustedPinned" --> H["Key already pinned in IKnownHostStore"]
  D -- "TofuConfirmationRequired" --> F["Show key fingerprint"]
  F --> G["User confirms"]
  G --> I["Pin X25519 key in IKnownHostStore, AllowTofu=false"]
  I --> H
  H --> J["Sign in with Email + Password"]
  J --> N["Create ServerScope, initial sync"]
```

## Input normalization

- Accept a bare host (`chat.school.edu.vn`), a full `https://` URL, a QR payload, or a deep link
  `nx://add-server?u=<https-url>`. Universal/App Links are TBD.
- Always resolve to an `https` origin. Reject `http` except in Debug builds against localhost.
- A deep link or QR never skips a step. It only pre-fills the input and opens the confirm
  screen. Rationale: anti-phishing.

## Key pinning

- Persist `{ pinnedKeyHex, pinnedAt }` per server in `IKnownHostStore`.
- Every connect builds `TransportOptions` with:
  - `ServerPublicKey = pinnedKeyHex`
  - `AllowTofu = false`
  - `PersistTofuKey = false`
  - `TofuKeyPersister = null`
- **Key change** (`ServerProbeStatus.HostKeyMismatch`): hard-fail with a security warning and stop reconnect attempts. No override.

## Sign-in

- **Email + Password** for members pre-provisioned by organization admins; the client sends the credentials over an
  encrypted Nalix packet after the handshake.
- **Failure modes to render distinctly:**
  - wrong credentials / unknown account (same message)
  - account disabled
- **Protocol handshake:** immediately after connecting via `WebSocketSession` (`wss://` in production; `ws://` allowed only in local development), `Nx.Socket` sends `C2S/WireHello`
  (`0x7F01`, `ProtocolVersion`, `ClientPlatform`, `Build`) and expects `S2C/WireHelloReply`
  (`0x7F02`) with an exact `WireProtocol.Version ==` match before any auth or app opcode. On
  `VersionMismatch`, the server disconnects; prompt the user to update.
- **Session tokens:**
  - Store them only in the head's `ISecureStore`, keyed `nx/{serverId}/{organizationId}/{accountId}/session`.
  - Use Nalix session resume (`ConnectWithResumeAsync`) on reconnect.
  - Hook `OnReauthenticateAsync` to re-present the app token when resume falls back to a fresh
    handshake.
- **No self sign-up UI.** "Not invited" shows the organization admin contact if the server provides one.

## Multi-server / multi-account

- **Registry:** an app-scope `servers.db` (or JSON with a source-gen context).
  - Fields: list of servers (`serverId`, displayName, origin, `webSocketUrl`, pinned key, order,
    lastProbeAt) plus the accounts per server (`organizationId`, `accountId`, display
    name, avatar file id).
  - It contains no messages and no tokens.
- **Identity key:** `scopeKey` = 16 lowercase hex characters of FNV-1a 64 over `serverId|organizationId|memberId`
  (`ServerScopeKey.Compute`, `ui/Nx.UI.Core/Models/ServerScopeKey.cs`). Use it for folder
  names and secure-store prefixes. Never put emails or names in paths.
- **On disk:** `<appData>/scopes/<scopeKey>/workspace.db` (SQLite, encrypted) and
  `<appData>/media/<scopeKey>/<objectId:N>` (encrypted media cache); `<appData>` is
  `%LocalAppData%/PPNSystems/Nx` (`ClientStoragePaths`). Drafts live in the database.
- **Rail:** the server rail shows each server once. Multiple accounts on the same server
  (different organizations on SaaS) appear as stacked avatars with an account switcher. Each account is its
  own `ServerScope`.
- **Connections:**
  - Desktop: keep all signed-in scopes connected (cap TBD, e.g. 10; others idle-connect on focus).
  - Mobile: only the foreground scope stays connected; the rest rely on push.
- **Removing a server or signing out:** (this is `AppShellViewModel.SignOutActiveScopeAsync`, `ui/Nx.UI.ViewModels/Shell/AppShellViewModel.cs`)
  1. Unregister the push token for that scope (best-effort).
  2. Send the sign-out packet.
  3. Dispose the scope (workspace, connection).
  4. Remove only the session token from the vault. **Never delete the scope folder, the SQLite database, its key (`db.key`) or the media cache on sign-out**; they stay on disk, encrypted, so signing in again finds the same data.
  5. Recompute badges.
- **Organization admin remote wipe / account disabled:** not implemented. Do not add deletion of local data without an owner decision (see `offline-sync-and-storage.md`, "Retention and local data").

## Unread badges across servers

- Each scope tracks per-room `unreadCount` and `mentionCount`, plus a scope total. Two sources:
  - authoritative server counters in sync responses, and
  - local increments between syncs.
- **Server rail:** a red badge with the number for mentions/DMs, and a dot for plain unread.
- **Global totals** (app icon/dock/taskbar) = the sum over all scopes of
  `mentionCount + DM unread`.
  - Windows taskbar overlay, macOS dock badge, Android launcher (via notification count), iOS
    badge (set by the APNs payload and updated locally when the app is foreground).
- **Disconnected scopes** show their last known counts with a stale indicator. Push payloads may
  carry the per-scope badge number. That is not message text, so it is allowed.
- Reading on another device clears the counts via the read-receipt sync. Never reset counts
  locally without telling the server.
