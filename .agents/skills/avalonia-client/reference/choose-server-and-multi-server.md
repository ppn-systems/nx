# Choose server, sign-in, multi-server/multi-account, badges

The EYC registry is defined only as an abstract contract, owned by the auth/EYC skill. The client
side below assumes that contract. It must not assume any EYC implementation detail beyond it.

## Flow

```mermaid
flowchart TD
  A["Input: typed URL / QR / deep link"] --> B["Normalize to https origin"]
  B --> C["GET discovery doc from HTTP sidecar"]
  C --> D{"EYC activation statement valid?"}
  D -- no --> X["Reject: not a registered Nx server"]
  D -- yes --> E{"Online EYC check: serverId active, key matches?"}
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
  L --> M{"Server: IdP ok + EYC org/account registered"}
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

- **Path TBD:** `/.well-known/nx/discovery`. Fetch it with a 10 s timeout, no redirects to other
  hosts, and a 64 KB size cap.
- **Browser:** the sidecar must send CORS headers for the official web-client origin(s).
- **Parse** with a source-generated `JsonSerializerContext`.
- **Intended fields.** The schema is owned by the server/sidecar skill; keep this list in sync
  with it:
  - `schemaVersion`
  - `serverId`: EYC-issued and stable. It is the local identity of the server.
  - `displayName`, `logoFileUrl?`
  - `nalix`: a list of endpoints `{ transport: "ws"|"tcp", url|host, port, path?, tls }`.
    Browser uses only `ws` + `tls=true`.
  - `serverPublicKey`: X25519 hex, the key the Nalix handshake will prove.
  - `signIn`: a list of `{ provider: "google"|"entra", clientId, tenant?, scopes }`.
  - `minClientVersion`, `latestClientVersion`
  - `eycActivation`: an EYC-signed statement
    `{ serverId, publicKeyHex, hostnames[], deployment: "saas"|"selfhost", issuedAt, expiresAt, sig }`.
- **Validity rules:**
  1. `eycActivation.sig` verifies against the EYC signing key(s) embedded in the client build.
     Ship a key list to allow rotation.
  2. `eycActivation.serverId == serverId`.
  3. The requested host is in `hostnames[]`.
  4. `publicKeyHex == serverPublicKey`.
  5. `expiresAt` is in the future.
- **Online check:**
  - Ask the EYC registry, through its client-facing query from the abstract contract, whether
    `serverId` is active and which key(s) it currently has.
  - If EYC is unreachable, accept only when a positive check for this exact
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
  - Re-run discovery and the EYC check.
  - Accept the new key only if EYC lists it as current for that `serverId`.
  - Otherwise hard-fail with a security warning and stop reconnect attempts. No override.
- **Browser:** the browser terminates TLS and cannot pin certificates. The Nalix handshake with
  the pinned X25519 key is the anti-MitM pin there, so encrypted Nalix packets stay mandatory
  even over `wss`. Verify the encryption flags per packet with the protocol skill.
- Never trust `serverPublicKey` without the EYC statement. A fake server can serve any key.

## Sign-in

- **OAuth:** authorization code + PKCE in the **system browser**.
  - Desktop: loopback redirect on `127.0.0.1:<random>`.
  - Android: Custom Tabs + app link or custom scheme.
  - iOS: `ASWebAuthenticationSession`.
  - Browser: top-level redirect or popup.
  - Never use an embedded WebView.
- **Which flow sends what** (TBD with the auth skill): who exchanges the code. The preferred
  option is that the server exchanges the code, so the client never holds the IdP client secret.
  The client sends `{ provider, code, codeVerifier, redirectUri }` or an ID token over an
  encrypted Nalix packet after the handshake.
- **Failure modes to render distinctly:**
  - IdP cancelled
  - IdP error
  - org not registered with EYC
  - account not registered/invited
  - account disabled
  - EYC unavailable (retry later)
  - clock skew
- **Session tokens:**
  - Store them only in the head's `ISecureStore`, keyed `nx/{serverId}/{orgId}/{accountId}/session`.
  - Use Nalix session resume (`ConnectWithResumeAsync`) on reconnect.
  - Hook `OnReauthenticateAsync` to re-present the app token when resume falls back to a fresh
    handshake.
- **No self sign-up UI.** "Not invited" shows the org admin contact if the server provides one.

## Multi-server / multi-account

- **Registry:** an app-scope `servers.db` (or JSON with a source-gen context).
  - Fields: list of servers (`serverId`, displayName, origin, endpoints, pinned key, order,
    lastDiscoveryAt, lastEycCheckAt) plus the accounts per server (`orgId`, `accountId`, display
    name, avatar file id).
  - It contains no messages and no tokens.
- **Identity key:** `scopeKey = hex(SHA-256(serverId|orgId|accountId))[0..16]`. Use it for folder
  names and secure-store prefixes. Never put emails or names in paths.
- **Folder per scope:** `<appData>/Nx/scopes/<scopeKey>/` containing `chat.db`, `media/`,
  `drafts` (in DB), and `logs/` (scrubbed).
- **Rail:** the server rail shows each server once. Multiple accounts on the same server
  (different orgs on SaaS) appear as stacked avatars with an account switcher. Each account is its
  own `ServerScope`.
- **Connections:**
  - Desktop: keep all signed-in scopes connected (cap TBD, e.g. 10; others idle-connect on focus).
  - Mobile: only the foreground scope stays connected; the rest rely on push.
  - Browser: only the active scope (TBD: allow 2–3).
- **Removing a server or signing out:**
  1. Unregister the push token for that scope (best-effort).
  2. Send the logout packet.
  3. Dispose the scope.
  4. Delete the scope folder and secure-store entries.
  5. Recompute badges.
- **Org admin remote wipe / account disabled:** perform the same wipe when the server signals it
  (`chat-domain` / auth skill).

## Unread badges across servers

- Each scope tracks per-room `unreadCount` and `mentionCount`, plus a scope total. Two sources:
  - authoritative server counters in sync responses, and
  - local increments between syncs.
- **Server rail:** a red badge with the number for mentions/DMs, and a dot for plain unread.
- **Global totals** (app icon/dock/taskbar/browser tab title) = the sum over all scopes of
  `mentionCount + DM unread`.
  - Windows taskbar overlay, macOS dock badge, Android launcher (via notification count), iOS
    badge (set by the APNs payload and updated locally when the app is foreground), Browser
    `document.title` prefix plus favicon dot.
- **Disconnected scopes** show their last known counts with a stale indicator. Push payloads may
  carry the per-scope badge number. That is not message text, so it is allowed.
- Reading on another device clears the counts via the read-receipt sync. Never reset counts
  locally without telling the server.
