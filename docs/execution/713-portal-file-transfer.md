# 713 — The portal moves files to and from one storage address, first for the organization's logo

> **Type:** feat
> **Scope:** `wasm`, storage tickets, portal deployment
> **Depends on:** none. In parallel: 709 (omnichannel contracts, migration `0061`) and 712 (staff records: identity contracts, migration `0062`). You add no migration, permission or audit action. You share the wire golden files, the portal's resx files, `AdminSession` and `AGENTS.md` D12 with them: add your lines beside, and merge `master` when told. 714 and 717 build on your server method and your transfer script.
> **Declared paths:**
> - `contracts/Nx.Contracts.Storage/`, `socket/Nx.Socket/Storage/`, `socket/Nx.Socket/Abstractions/IStorageSocketClient.cs`
> - `server/` (storage only: `Storage/` folders of `Nx.Abstractions`, `Nx.Application`, `Nx.Infrastructure`, `Nx.Domain` and `Nx.Handlers`, the storage wire mapper, `Nx.Host/Composition/`)
> - `wasm/`
> - `tests/`
> - `.github/workflows/deploy-admin.yml`, `scripts/gh-bootstrap-environments.sh`
> - `deploy/docker-compose.yml`, `deploy/docker-compose.dev.yml`, `deploy/seaweedfs/`, `deploy/.env.example` (comments only, no new key)
> - `docs/deploy/`
> - `AGENTS.md` (D12 only), `.agents/skills/admin-portal/SKILL.md`

## Context

The owner on 2026-12-30: the portal will keep files of staff records, and for that its CSP is opened for exactly one storage address, set when the portal is deployed. This prompt builds the way there, before staff records exist. Its first user is the organization's logo: D12 already gives the portal the organization's profile, the server has everything for a logo, and the settings page today only says that the logo is changed in the app (`Settings_Logo_InApp`).

In D12 and in its copy in the `admin-portal` skill add one closed sentence: the portal moves the organization's logo, and no other file, directly to and from the one storage address configured at its deployment (amended 2026-12-30). 712 adds staff records to the purposes, 714 their files to this sentence. Files of a conversation or a customer are never part of it. "Reaches `Nx.Host` only through `socket/Nx.Socket`" and "adds no HTTP endpoint" stay and stay true.

## Findings

- Verified: the app's flow needs **two** HTTP origins. The ticket reply holds `SidecarBaseUrl` and `PresignTicket`; the client posts the ticket to the Sidecar and sends the bytes to the object store. The Sidecar has no CORS, so a browser cannot do that, and "exactly one address" rules it out.
- Verified: the Host can redeem a ticket itself. `SidecarStoredObjectWriter.PresignDownloadAsync` does it for the data export, over `NX_SIDECAR_INTERNAL_URL`, which compose sets. Its private `PresignAsync` already receives the headers of a PUT. PUT and GET links are signed for `NX_S3_PUBLIC_ENDPOINT`, also when the Host asks.
- Verified: that call may take 10 s, while the storage handlers end after 5 s.
- Verified: a PUT signs `Content-Type`, `Content-Length` and `If-None-Match: *`. The type is the one the server normalized, not `file.type`. 412 means that the key exists; `SidecarStorageHttpClient` counts it as success, because `CompleteObjectUpload` checks the object anyway.
- Verified: a GET of a png, jpeg, gif or webp has no `Content-Disposition`, so navigating to the link replaces the portal by the picture. `nxFile.save` writes text as CSV only.
- Verified: `StorageService` lets only a holder of `OrganizationSettingsManage` upload a logo, takes raster types only and at most 10 MB and never refuses it because of the storage limit, though its bytes count towards the use. `SetOrganizationLogoAsync` is in the socket client; an empty id removes the logo, a replaced object is queued for deletion, and the change is audited.
- Verified: `AdminSession` drops the logo id everywhere: at sign-in, at restore, and in the profile event (`(name, _) => …`). `ApplyOrganizationName` returns early when the name did not change.
- Verified: the tracked policy is pinned as a whole in `CspGuardTests` **and** `LegalPagesTests`. `deploy-admin.yml` checks `connect-src` twice: exact text, then no `http:` or `https:`.
- Verified: `update.js` reloads the page for a new build unless a page reports unfinished work, and `Settings.razor` lists its own by hand (`HasUnfinishedWork`).
- Verified: the wire codec is positional and `WireProtocol.Version` stays 1. A field added to `RequestObjectUpload` or `RequestObjectDownload` would break every file transfer of the apps already installed.
- Verified: `BUILD_ID` is the commit alone, the service worker serves the shell from its cache **with its headers**, and an update starts only when the id in `version.json` changes. The same commit deployed again with another storage address would leave every returning browser on the old CSP.
- Verified: the service worker ignores other origins and everything but GET, so neither its routing nor `REVISION` changes.
- Verified: the Sidecar keeps files on disk only in Development, and those routes have no CORS; in production without S3 it answers 503. A browser needs a real store, also for development (`docker-compose.dev.yml`).
- Verified: no file of the repository sets bucket CORS, and `docs/deploy/README.md` says that R2 needs nothing more. That becomes wrong.
- Verified: CI skips a change of `deploy-admin.yml` alone and never runs the smoke script; `tests/deploy/admin-ref.test.sh` shows how to run one step of the workflow for real.
- Reported from upstream sources, not run here: SeaweedFS 4.58 answers CORS for every origin unless `-s3.allowedOrigins` is given (comma-separated, compared exactly, not trimmed; an empty value refuses all). R2 answers no browser until its bucket has a CORS policy, and an expired link gets a 403 without CORS headers, which a script sees as a network error. Check the first against the container.
- Known of browsers, not run here: `fetch` can refuse a redirect but reports no upload progress; `XMLHttpRequest` reports it but follows redirects.

## Decided

1. **The Host redeems the ticket, and the browser gets a finished link over Nalix**: URL, content type, headers to send. The browser talks to the store and to nobody else. No CORS and no route on the Sidecar.
2. **On the wire** two new requests with their replies, one for an upload link and one for a download link, in the storage band. The existing two and `CompleteObjectUpload` keep their shape, so installed apps go on working. Both ways share one path of checks, no second copy of `StorageService`.
3. **A finished link is given for a closed list of purposes, today the logo only**. Upload: any other purpose is `Invalid` before every other check of the purpose, before the quota and before a row. Download: the checks of today come first and keep their answers, so what the caller may not read stays `NotFound`; then a readable file of another purpose is `Invalid`. The portal must not become a way to files of chats or customers. 714 gets its own audited operations and reuses the method underneath, not this list.
4. No Sidecar address, no store, or no answer in time gives `Unavailable`, before a row is written where that is known. The inner time limit ends before the handler's.
5. **One new GitHub Variable, `ADMIN_STORAGE_ORIGIN`, optional.** `https://host` or `https://host:port`, ASCII. Refuse an upper-case letter (never convert it: the build id is made from the raw value), path, trailing slash, wildcard, user info, quotes, `;`, space, line break and `:443` (a browser drops it, and the comparison would fail). Test the whole value, not line by line: `grep '^…$'` accepts a value of which one line fits. An error names the variable, never the value.
6. **The tracked `_headers` stays byte for byte as it is.** The workflow adds the origin after `wss:` in the output only. The check stays strict: `connect-src` equals `'self' wss:`, or `'self' wss: <origin>` when the variable is set, and no other directive changed. The same value goes to `appsettings.json` as `Storage:Origin`. Keep this inside the workflow: a rollback checks out a tree that has no new script.
7. **The build id changes with the origin**: commit prefix plus a short hash of the origin when one is set, the commit prefix alone when not.
8. **The value is the origin of the signed link**, which is not always `NX_S3_PUBLIC_ENDPOINT`: without path style the bucket is part of the host. Do not derive it from the server's variables. Write in the docs how the operator finds it for R2 (account host, path style) and for self-host (`files-<env>.<domain>`, not `files.<domain>`, which is the Sidecar), and that one origin covers every bucket behind it: with a regional host shared by many customers of a provider, use the host that names the bucket.
9. **One script in `wwwroot/js` does every transfer**, behind a small service of `Nx.Web` and an interface the screen can fake. It compares the origin of the link with the configured one **before** any request and sends nothing when they differ; `http` is accepted only for `localhost`. It sends no cookies, sends exactly the type and headers of the reply, and takes the file from the input element rather than through .NET.
   - PUT with `XMLHttpRequest`, for its progress. `connect-src` also stops a redirect to a foreign origin; an answer whose `responseURL` has another origin than the link is a failure.
   - GET with `fetch`: `redirect: 'error'`, `cache: 'no-store'`, `credentials: 'omit'`, read as a stream.
   - Limits of the app: 60 s in which no bytes move; for an upload also 5 min plus the size at 20 KB/s, and after the last byte only that one. A PUT is sent once more only when the whole body had gone out and no answer came.
   - Leaving the page, signing out and locking stop it. From choosing the file until the logo is set or has failed, and while the removal waits for its confirmation, the page reports unfinished work, so that no update reloads it.
10. **What the page says**, in both languages: no origin configured, file transfer is not set up for this portal and the logo is changed in the app, no upload control; link of another origin (the user chose another server), files of this server cannot be moved from here; else too large, wrong type, refused, failed. An offline start (`Server:Unavailable`) is "unknown", not "not set up".
11. **The logo on the settings page**, for who may manage settings: shown, changed, removed after a confirmation. It follows the profile event, also when only the logo changed in the app. The picture is drawn as a `data:` image, which today's `img-src` allows; accept the four raster types only and stop reading above 10 MB.
12. **Bucket CORS.** Self-host: `object-storage` gets the existing `NX_WS_ALLOWED_ORIGINS`, and `entrypoint.sh` passes it as `-s3.allowedOrigins`, brought to the same form as in `HostOptions.ParseAllowedOrigins`: trimmed, lower case, without one trailing slash and the default port, empty entries dropped. Otherwise a value that works for the WebSocket fails in the store. Nothing left means no flag, as today. `.env.example` and both tables of `secrets-and-variables.md` name this second use. R2: an operator step in the docs, with the policy to paste: exact portal origins, `GET` and `PUT`, `content-type` and `if-none-match`. Do not automate it: the deployment token may only edit Pages.

## Constraints

- D3, D12: no endpoint anywhere, no `HttpClient` in the portal.
- The plausible wrong result: `https:` or a wildcard host in `connect-src`, storage or `blob:` in `img-src`, or a second origin for the Sidecar. Each breaks "exactly one address".
- The other plausible wrong result: everything works on a fresh browser and in unit tests, and fails for everybody who used the portal before, because the old shell with the old CSP is still served. Decision 7 is for them.
- A link is a credential: our code puts it in no log, console, exception text, page address, DOM attribute or browser storage. The browser's own line about a failed request cannot be prevented; the 5 minutes of the link limit it, and the README says so. File names are personal data and go nowhere but to the server.
- A test is no user: every new C# member has a caller in production; add no allow-list rows.
- Text in the skill and the README: name the one script as the exception to "no `HttpClient`" and "do not relax the CSP", with the exact policy. No real host in any file.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Server tests: a finished link for a logo carries the normalized type and every signed header; every other upload purpose gets `Invalid` and writes no row; a readable file of another purpose gets `Invalid` on download, an unreadable one and a data export `NotFound`; an upload by a member without the settings permission gets `Forbidden`; the download of another organization's logo gets `NotFound`; a silent Sidecar gives `Unavailable` before the handler's limit; the two existing requests make no call to the Sidecar, and their lines in the golden files are unchanged.
- [ ] A shell test in `tests/deploy/run.sh` runs the real steps of `deploy-admin.yml`: unset gives exactly today's production policy and the commit prefix as id; set gives one more source and nothing else changed; another origin gives another id; each bad value of decision 5, an upper-case letter and a second line among them, stops the run and is not printed; a policy with a foreign extra source fails the check.
- [ ] A shell test of `entrypoint.sh` with a stand-in for `weed`: one origin, several with spaces and trailing slashes, upper case, `:443`, an empty entry between commas, only commas, empty.
- [ ] `Nx.Sidecar.Tests` against SeaweedFS (Docker, else in CI): for an allowed origin the preflight of a PUT with both headers passes, and the signed PUT, its repeat (412) and the signed GET each answer with `Access-Control-Allow-Origin` for it; for a foreign origin none of them does.
- [ ] The script tested through Node like `theme.js`: headers sent, foreign origin and empty configuration send nothing, 412, one repeat and no repeat of a half-sent body, `responseURL` of another origin, stall, stop, too large, no link written to a recording console.
- [ ] `smoke.mjs` with a small server on another port that stands in for the Sidecar and the store, answers preflights and checks the signed headers. The smoke Host gets `NX_SIDECAR_INTERNAL_URL` for it, so it also serves the Host's own HEAD and DELETE. The served policy gets only `http://localhost:<port>` after `wss:` and keeps `ws://localhost:*`, the way to the smoke Host. The logo uploaded in the page arrives byte-equal, is shown, survives a reload, is removed; a raw `fetch` to a third origin is blocked by the CSP; when the store redirects a PUT or a GET to a third origin, nothing arrives there and the page says that it failed; without an origin the page says so and sends nothing. The script cuts query strings from the browser lines it prints. The run ends with `SMOKE PASSED`.
- [ ] `CspGuardTests` and `LegalPagesTests` pass without a change to the policy they expect.
- [ ] `ADMIN_STORAGE_ORIGIN` is in the catalog of `gh-bootstrap-environments.sh` and in both tables of `secrets-and-variables.md`. `docs/deploy/` covers setup, CORS per store, build id, faults ("blocked by CSP", "blocked by CORS", other server) and that a brand server without its own portal has no transfer.
- [ ] `docs/deploy/admin-portal.md` and the PR carry one ordered list for the owner, per environment: (1) self-host: check `NX_WS_ALLOWED_ORIGINS`; R2: paste the CORS policy on the bucket; (2) deploy the Host of this version, which on self-host starts the store anew with these origins; (3) read the origin from a signed link and set `ADMIN_STORAGE_ORIGIN`; (4) run Deploy admin portal; (5) change the logo in the portal.
- [ ] `python3 .agents/check_instructions.py` reports nothing new (8 findings on `master` at a246ed65).
- [ ] Every Verification command ends with 0 warnings and 0 errors.

## Verification

Build and test `Nx.Contracts.Tests`, `Nx.Application.Tests`, `Nx.Host.Tests`, `Nx.Socket.Tests`, `Nx.Sidecar.Tests`, `Nx.UI.Tests`, `Nx.Web.Tests` and `Nx.Architecture.Tests`; build `app/Nx.Desktop` and `wasm/Nx.Web`; `bash deploy/remote-deploy.test.sh`, `bash deploy/resolve-features.test.sh` and `bash tests/deploy/run.sh`; one whole `node wasm/Nx.Web/e2e/smoke.mjs`. Say in the PR what no test here can show: a real R2 bucket, and the Cloudflare tunnel in front of a self-host store.

## Out of scope

- Staff records and their files, a purpose for them, saving a file to disk under its name and any preview of a PDF (714, 717); other pictures (avatars, covers, rooms); the data export, which stays a plain link; CORS or routes of the Sidecar; setting CORS on R2 from a workflow; a portal for brand servers; the legal pages.
