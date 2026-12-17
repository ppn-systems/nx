# OIDC Sign-in (Google, Microsoft Entra)

Sources distilled: Google "OpenID Connect" + "Verify the Google ID token" docs; Microsoft identity
platform "ID tokens", "Validate tokens", "Multitenant apps" docs; RFC 7636 (PKCE); RFC 8252
(OAuth for native apps); RFC 9700 (OAuth 2.0 Security BCP). Re-check vendor docs when implementing —
endpoints and claim guidance change.

## 1. Sign-in sequence (all platforms)

```
Client                         Nx server (Nalix)                  IdP              EYC
  | connect + handshake (pinned key) |                               |                |
  |--- AuthBegin{provider} --------->| mint nonce (bind conn, 5 min) |                |
  |<-- {nonce, client_id, authz_url params} |                        |                |
  |--- system browser: code+PKCE S256, state, nonce ---------------->|                |
  |<-- redirect (loopback / app link / universal link) with code -------|                |
  |--- AuthComplete{provider, code, code_verifier, redirect_uri} --->| token endpoint |
  |                                  |--- redeem code (TLS) -------->|                |
  |                                  |<-- id_token ------------------|                |
  |                                  | validate id_token (§3)        |                |
  |                                  |--- CheckOrganization/Account ----------------->|
  |                                  | bind identity, create device session           |
  |<-- {session_token, home_node?} --| raise connection.Level        |                |
```

- Variant B (platform SDKs that return only an ID token: Android Credential Manager "Sign in with
  Google", iOS Google Sign-In, MSAL on mobile): client sends `AuthComplete{provider, id_token}`;
  the token MUST carry the server-issued nonce. Same validation (§3).
- Preferred: variant A (server redeems code) for desktop; variant B allowed on mobile.
  TBD: final per-platform choice after prototyping Avalonia on iOS/Android.
- Never send IdP access/refresh tokens to the server unless a feature needs IdP APIs (TBD:
  directory sync). Nx does not keep IdP refresh tokens in v1.

## 2. Per-platform redirect rules (RFC 8252)

| Platform | Redirect | Notes |
|---|---|---|
| Windows / macOS desktop | Loopback `http://127.0.0.1:{ephemeral}/cb` | Bind 127.0.0.1 only; random port; close listener after one hit |
| Android | App Link (verified https) or reverse-DNS custom scheme | Prefer Credential Manager for Google (variant B) |
| iOS | Universal Link or custom scheme via `ASWebAuthenticationSession` | Never WKWebView |

- Google: one OAuth client per platform type → server keeps a set of accepted `aud` values.
  Google "Web application" clients need a `client_secret` at the token endpoint — the server holds
  it, which is another reason the server redeems codes (variant A).
- Entra: one multi-tenant app registration with platform redirects (Mobile/Desktop). Authority
  `https://login.microsoftonline.com/organizations/v2.0` (work/school only).
  TBD: allow personal Microsoft accounts (`/common`)? Default no.
- Always request `openid email profile`; Entra add nothing else in v1.

## 3. ID-token validation checklist (server)

Abstraction: `IOidcTokenVerifier`. For local sandbox development only, `SandboxOidcVerifier`
(`IOidcTokenVerifier`) may be used; it is strictly gated on `Environment == Development` and must
be refused at startup in `Production`.

Common:
1. Parse JWS; reject if header `alg` ∉ {RS256}; reject `none`, HS*, and embedded `jwk`/`jku`/`x5u`.
2. Resolve `kid` from the cached JWKS; on miss refetch once (≤ 1 refetch / 5 min / provider).
   Cache JWKS honoring `Cache-Control` max-age, floor 1 h, ceiling 24 h.
3. Verify signature; then `exp > now - skew`, `iat <= now + skew`, `nbf` if present; skew ≤ 300 s.
4. `aud` (string or array) contains one of our client IDs; if multiple audiences, `azp` must be ours.
5. `nonce` equals the outstanding server nonce for this connection; consume it atomically.
6. Token age (`now - iat`) ≤ 10 min.

Google:
- `iss` ∈ {`https://accounts.google.com`, `accounts.google.com`}.
- JWKS from discovery `https://accounts.google.com/.well-known/openid-configuration` (`jwks_uri`).
- `email_verified == true` required for invite binding.
- `hd` present and ∈ org's allowed Workspace domains when the org is domain-bound. Consumer Gmail
  accounts allowed only if the org explicitly allows them (TBD default: off for schools).
- Stable key: `sub`.

Entra:
- Discovery `https://login.microsoftonline.com/organizations/v2.0/.well-known/openid-configuration`;
  JWKS `https://login.microsoftonline.com/common/discovery/v2.0/keys`.
- `iss` must match `https://login.microsoftonline.com/{tid}/v2.0` where `{tid}` == `tid` claim
  (this replaces naive `ValidateIssuer=false`).
- `tid` ∈ org's allowed Entra tenant IDs (stored per org; set by the admin during org setup).
- `ver == "2.0"`.
- Stable key: `(tid, oid)`. `sub` is pairwise per app and also acceptable but pick one: use `oid`.
- `email` / `preferred_username` / `upn` are display hints only — not verified, mutable.

## 4. Identity binding

- Table `external_identities(org_id, provider, issuer_key, subject, account_id, bound_at, last_seen_at)`
  with unique `(provider, issuer_key, subject)` globally. `issuer_key` = `google` or Entra `tid`.
  Global uniqueness means one IdP identity belongs to at most one org on a node. TBD: same Google
  account in two orgs on different SaaS nodes — allowed (separate accounts) but client must let
  the user pick the org.
- First sign-in: no binding exists → find `accounts` row with `status='invited'` in an org whose
  IdP constraints (`hd` / `tid`) match, by normalized email (lowercase, NFC; no Gmail dot-stripping).
  Require Google `email_verified` / Entra tenant allow-list. Bind and mark invite consumed.
- Later sign-ins: lookup by binding only. Email changes at the IdP do not matter.
- No binding and no invite → `NOT_PROVISIONED` (generic message; do not reveal whether the org exists).
- Unbind/rebind is an audited admin action (e.g. student changed Google account).

## 5. Org resolution before EYC

- Org is determined from the binding/invite, never chosen by the client freely.
- If the client supplied an org hint (from the choose-server or org-picker UI) and it disagrees with
  the resolved org → deny.

## 6. Failure codes returned to client (packet enum)

`IDP_INVALID_TOKEN`, `IDP_NONCE_MISMATCH`, `IDP_TENANT_NOT_ALLOWED`, `NOT_PROVISIONED`,
`ACCOUNT_DISABLED`, `ORG_SUSPENDED`, `REGISTRY_UNAVAILABLE` (retryable), `RATE_LIMITED`,
`CLIENT_TOO_OLD`. Log the detailed reason server-side with a correlation id; show the user only
the coarse class.

## 7. Abuse controls

- Rate-limit `AuthBegin`/`AuthComplete` per IP and per connection (Nalix `[PacketRateLimit]`,
  `PacketRateLimitAttribute` read by `RateLimitMiddleware` — verify constructor args in Nalix source) and keep Nalix PoW enabled on the pre-auth path.
- Outstanding nonces per connection ≤ 3. Close the connection after 5 failed completions.
- AOT: parse JWT/JWKS with `System.Text.Json` source-generated contexts and
  `System.Security.Cryptography.RSA` (BCL). TBD: hand-rolled minimal JWS validator vs
  `Microsoft.IdentityModel.JsonWebTokens` — adopt the library only if it is trim/AOT-clean
  (verify warnings in a Native AOT publish).
