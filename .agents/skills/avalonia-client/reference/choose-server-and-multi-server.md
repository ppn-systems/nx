# Choose server, sign-in, multi-server/multi-account, badges

The Tenant Registry registry is defined only as an abstract contract, owned by the auth/Tenant Registry skill. The client
side below assumes that contract. It must not assume any Tenant Registry implementation detail beyond it.

## Flow

```mermaid
flowchart TD
  A["Input: typed URL / QR / deep link"] --> B["Normalize to https origin"]
  B --> C["GET discovery doc from HTTP sidecar"]
  C --> D{"Tenant Registry activation statement valid?"}
  D -- no --> X["Reject: not a registered Nx server"]
  D -- yes --> E{"Online Tenant Registry check: serverId active, key matches?"}
  E -- revoked or mismatch --> X
  E -- unreachable --> F{"Cached positive check still fresh?"}
  F -- no --> X
  F -- yes --> G
  E -- ok --> G["Show server identity: org/server name, host, logo"]
  G --> H["User confirms"]
  H --> I["Pin X25519 key, AllowTofu=false"]
  I --> J["Choose sign-in: Google / Microsoft Entra"]
  J --> K["System browser + PKCE"]
  K --> L["Send IdP credential over Nalix packet"]
  L --> M{"Server: IdP ok + Tenant Registry org/account registered"}
  M -- no --> Y["Show reason: org not registered / account not invited"]
  M -- yes --> N["Create ServerScope, initial sync"]
```

## Input normalization

- Accept a bare host (`chat.school.edu.vn`), a full `https://` URL, a QR payload, or a deep link
  `nx://add-server?u=<https-url>`. Universal/App Links are TBD.
- Always resolve to an `https` origin. Reject `http` except in Debug builds against localhost.
- A deep link or QR never skips a step. It only pre-fills the input and opens the confirm
  screen. Rationale: anti-phishing.

## Discovery document (served by the sidecar)

- **Path:** `/.well-known/nx-chat` (served by `satellites/Nx.Sidecar`). Fetch it with a 10 s
  timeout, no redirects to other hosts, and a 64 KB size cap.
- **Parse** with a source-generated `JsonSerializerContext`.
- **Intended fields.** The schema is owned by the server/sidecar skill; keep this list in sync
  with it:
  - `schemaVersion`
  - `serverId`: Tenant Registry-issued and stable. It is the local identity of the server.
  - `displayName`, `logoFileUrl?`
  - `webSocketUrl`: Nalix `WebSocketSession` endpoint URL (`wss://` in production; `ws://` allowed only in local development).
  - `serverPublicKey`: X25519 hex, the key the Nalix handshake will prove.
  - `signIn`: a list of `{ provider: "google"|"entra", clientId, tenant?, scopes }`.
  - `minClientVersion`, `latestClientVersion`
  - `activation`: a Tenant Registry-signed statement
    `{ serverId, publicKeyHex, hostnames[], deployment: "saas"|"selfhost", issuedAt, expiresAt, sig }`.
- **Validity rules:**
  1. `activation.sig` verifies against the Tenant Registry signing key(s) embedded in the client build.
     Ship a key list to allow rotation.
  2. `activation.serverId == serverId`.
  3. The requested host is in `hostnames[]`.
  4. `publicKeyHex == serverPublicKey`.
  5. `expiresAt` is in the future.
- **Online check:**
  - Ask the Tenant Registry registry, through its client-facing query from the abstract contract, whether
    `serverId` is active and which key(s) it currently has.
  - If Tenant Registry is unreachable, accept only when a positive check for this exact
    (serverId, key) is cached and younger than the cache TTL (TBD, e.g. 7 days).
    Self-hosted / offline campuses need this.
  - A first-time add always requires a successful online check.
- If `minClientVersion` > the app version, block and show an update prompt. Do not attempt to
  connect.

## Key pinning

- Persist `{ serverId, pinnedKeyHex, previousKeyHex?, pinnedAt }` in the app-scope registry DB.
- Every connect builds `TransportOptions` with:
  - `ServerPublicKey = pinnedKeyHex`
  - `AllowTofu = false`
  - `PersistTofuKey = false`
  - `TofuKeyPersister = null`
- **Key change** (the handshake fails the server proof, or discovery shows a new key):
  - Re-run discovery and the Tenant Registry check.
  - Accept the new key only if Tenant Registry lists it as current for that `serverId`.
  - Otherwise hard-fail with a security warning and stop reconnect attempts. No override.
- Never trust `serverPublicKey` without the Tenant Registry statement. A fake server can serve any key.

## Sign-in

- **OAuth:** authorization code + PKCE in the **system browser**.
  - Desktop: loopback redirect on `127.0.0.1:<random>`.
  - Android: Custom Tabs + app link or custom scheme.
  - iOS: `ASWebAuthenticationSession`.
  - Never use an embedded WebView.
- **Which flow sends what** (TBD with the auth skill): who exchanges the code. The preferred
  option is that the server exchanges the code, so the client never holds the IdP client secret.
  The client sends `{ provider, code, codeVerifier, redirectUri }` or an ID token over an
  encrypted Nalix packet after the handshake.
- **Failure modes to render distinctly:**
  - IdP cancelled
  - IdP error
  - org not registered with Tenant Registry
  - account not registered/invited
  - account disabled
  - Tenant Registry unavailable (retry later)
  - clock skew
- **Protocol handshake:** immediately after connecting via `WebSocketSession` (`wss://` in production; `ws://` allowed only in local development), `Nx.Socket` sends `C2S/WireHello`
  (`0x7F01`, `ProtocolVersion`, `ClientPlatform`, `Build`) and expects `S2C/WireHelloReply`
  (`0x7F02`) with an exact `WireProtocol.Version ==` match before any auth or app opcode. On
  `VersionMismatch`, the server disconnects; prompt the user to update.
- **Session tokens:**
  - Store them only in the head's `ISecureStore`, keyed `nx/{serverId}/{orgId}/{accountId}/session`.
  - Use Nalix session resume (`ConnectWithResumeAsync`) on reconnect.
  - Hook `OnReauthenticateAsync` to re-present the app token when resume falls back to a fresh
    handshake.
- **No self sign-up UI.** "Not invited" shows the org admin contact if the server provides one.

## Multi-server / multi-account

- **Registry:** an app-scope `servers.db` (or JSON with a source-gen context).
  - Fields: list of servers (`serverId`, displayName, origin, `webSocketUrl`, pinned key, order,
    lastDiscoveryAt, lastRegistryCheckAt) plus the accounts per server (`orgId`, `accountId`, display
    name, avatar file id).
  - It contains no messages and no tokens.
- **Identity key:** `scopeKey = ServerScopeKey.Compute(serverId, orgId, memberId)` (16 lowercase hex
  chars, `ui/Nx.UI.Core/Models/ServerScopeKey.cs`). Use it for folder names and secure-store
  prefixes. Never put emails or names in paths.
- **Folder per scope:** `<appData>/PPNSystems/Nx/scopes/<scopeKey>/workspace.db` (rooms, messages,
  members, labels, drafts, saved attachments, per-room `highest_mod_seq`) and
  `<appData>/PPNSystems/Nx/media/<scopeKey>/<objectId>` (media disk cache). Logs are scrubbed.
- **Rail:** the server rail shows each server once. Multiple accounts on the same server
  (different orgs on SaaS) appear as stacked avatars with an account switcher. Each account is its
  own `ServerScope`.
- **Connections:**
  - Desktop: keep all signed-in scopes connected (cap TBD, e.g. 10; others idle-connect on focus).
  - Mobile: only the foreground scope stays connected; the rest rely on push.
- **Signing out (keeps local data):**
  1. Unregister the push token for that scope (best-effort).
  2. Send the logout packet and delete the session token from the secure store.
  3. Dispose the scope (close `workspace.db`, cancel downloads).
  4. Keep `workspace.db`, the media cache, and the scope's DB key: signing back in to the same
     (server, org, member) reopens them instantly and resumes delta sync from `highest_mod_seq`.
  5. Recompute badges.
- **Removing account data / removing a server / org admin remote wipe / account disabled:** steps
  1–3, then delete the scope folder, its media folder, and all secure-store entries for that scope
  (including the DB key), then recompute badges. Remote wipe and disable run when the server signals
  them (`chat-domain` / auth skill).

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
