# 180 — Rename every `Org` abbreviation to `Organization` (mechanical, no behaviour change)

> **Coordinator decisions (binding, override anything below):**
> - All author decisions 1–8 are approved: the forward migration `0016` with `0001`–`0007` frozen; the env var, FCM data key, handler group and log renames with no compatibility shims; exclusions E1–E5; the gate regex enforced by `NamingTests`.
> - The PR body must contain an "Operator action" section listing every renamed environment variable and GitHub variable, old name → new name.
> - If the migration owner cannot update `room.managed_source` under forced RLS, use the prompt's fallback. Do not disable RLS permanently.
> - If any of 175, 176, 177 or #235 is still unmerged at start, open a `blocked` issue and stop. Merge origin/master and never rebase. Never raise an architecture budget.
> - Owner directive (2026-12-19): names must never abbreviate "Organization". The mapping is `Org`→`Organization`, `org`→`organization`, `org_`→`organization_`, `ORG`→`ORGANIZATION`, and nothing else is introduced.
> - This is a pure rename. No behaviour, no opcode, no numeric enum value, no `EventId`, no permission slug value, no budget changes. `WireProtocol.Version` stays `1`. Wire contracts and schema may change freely while Nx is in development, so type names in the wire manifests change in this PR.
> - SQL is renamed through a NEW forward migration `0016_rename_org_to_organization.sql`. Migrations `0001`–`0007` are never edited and `0007_org_unit_auto_groups.sql` is never renamed (see Findings: checksum guard and file-name history).
> - Never raise an architecture budget; line counts of any file pinned in `tests/architecture` must not grow. Merge origin/master before opening the PR and whenever master moves; never rebase.

> **Type:** refactor
> **Scope:** `shared: repository-wide naming` (contracts, server, satellites, client, ui, app, wasm, tests, deploy, skills, docs)
> **Depends on:** 176 (`fix/176-org-unit-hardening`), 177 (`fix/177-c2s-array-and-string-bounds`), 175 (`feat/175-portal-org-chat-privacy-settings`), PR #235 (`feat/165-pdp-data-subject-export-and-erasure`), all merged to `master`. Also merge-order aware of 179 (`feat/179-zalo-media-types-widening`) and of any prompt that claims migration `0015`; this prompt takes `0016`.
> **Declared paths:**
> - every tracked file outside the exclusions below that contains a match of the gate regex (Findings F1) on the merged `origin/master`, plus the files and folders renamed by Task 2 (their old and new paths)
> - `server/Nx.Infrastructure/Migrations/Scripts/0016_rename_org_to_organization.sql` (new)
> - `tests/architecture/Nx.Architecture.Tests/NamingTests.cs` (new)
> - `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`, `tests/contracts/Nx.Contracts.Tests/wire-dto-manifest.v1.txt`
> - `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt`
> - `.agents/skills/do-not-do/SKILL.md` (one added row), `AGENTS.md`, other `.agents/skills/**` and `docs/deploy/**` (rename only)
> - Never touched: `docs/execution/**` (history), `server/Nx.Infrastructure/Migrations/Scripts/0001`–`0007_*.sql` (frozen), `docs/assets/**`, `LICENSE`

## Context

The owner does not want the abbreviation "Org" anywhere in Nx names. Today it appears in roughly 280 `.cs` files, 4 `.resx` files, 3 `.razor` files, deploy/CI files, SQL and the skills, mostly as test locals (`org`, `orgA`, `SeedOrgAsync`), the org-unit feature (`OrgUnit*`, `org_unit`) and a few session/test helpers (`OrgId`, `NewOrg`). One concern, one PR: rename everything at once so no mixed state exists. It must run after the four in-flight branches land because they edit the same files (`OrgUnit*` hardening, C2S bounds, portal privacy settings, PDP erasure); running earlier guarantees conflicts and a stale inventory. Counts below were measured on `origin/master` at authoring time (2026-12-19) and WILL differ after those merges: Task 1 recomputes them and the mapping rules, not the counts, are authoritative.

## Findings

All verified on `origin/master` at authoring time unless marked suspected.

**F1. Gate regex (verified to separate abbreviation from words such as "organization", "organize", "forget", "Georgia").** PCRE, case-sensitive:
`(?<![A-Za-z])orgs?(?![a-z])|(?<![A-Za-z])org[ab](?![a-z])|Orgs?(?![a-z])|(?<![A-Za-z])ORGS?(?![A-Za-z])`
It matches `org`, `orgs`, `orgA`, `_orgId`, `s_orgA`, `org_unit`, `ix_member_org`, `OrgUnit`, `otherOrgAgent`, `Login_Org`, `NX_BOOTSTRAP_ORG_SLUG`, `<ORG-SLUG>`; it does not match `organization`, `forget`, `Organization`. On `origin/master` it hits 8115 lines outside `docs/execution` (tests/server/Nx.Application.Tests 5113, Nx.Host.Tests 1223, Zalo.Tests 380, Messenger.Tests 222, `.agents/skills` 215, server/Nx.Infrastructure 177, TestDoubles 124, UI.Tests 88, contracts tests 54, wasm tests 52, Sidecar tests 47, FCM satellite+tests 62, server/Nx.Handlers 27, deploy/docker 24, wasm/Nx.Web 21, others smaller). 318 distinct tokens, listed by Task 1's script.

**F2. Largest identifier families (counts from `git grep -ow` on `origin/master`):** bare `Org` 544 (test seed records, `s.Org`, `Key.Org`, a nested `private sealed record Org(...)` at `tests/server/Nx.Application.Tests/OrgUnitStoreIntegrationTests.cs:662`), `OrgId` 165, `OrgUnitKind` 157, `SeedOrgAsync` 103, `NewOrg` 82, `OrgUnitMutationOutcome` 80, `otherOrg` 63, `OrgA` 56, `OrgUnitWire` 32, `IOrgUnitSocketClient` 31, `s_otherOrg` 30, `OrgUnitHarness` 25, `SetOrgUnitMembers` 21, `OrgUnitSql` 20, `SeedOrgWithMemberAsync` 18, `OrgUnits` 15, `OtherOrgHolder` 13, `OrgUnitsScreen` 14, `OrgUnitMembersScreen` 13, `OrgUnitRow` 12, `crossOrg` 10, `otherOrgAgent` 9, `OtherOrgId` 8, `OrgScopeMiddleware` 6 (documentation only), lowercase `org` 4393 (locals, parameters, comments), `_org` 891, `_orgA` 460, `orgA` 412, `orgB` 320, `orgId` 309, `s_org` 426, `s_orgA` 100, `_orgB` 127.

**F3. Files named with the abbreviation (verified, non-`docs/execution` paths):**
- `client/Nx.Socket/Abstractions/IOrgUnitSocketClient.cs`, `client/Nx.Socket/Session/SocketSession.OrgUnits.cs`
- `contracts/Nx.Contracts.Common/OrgUnitKind.cs`
- `contracts/Nx.Contracts.Identity/OrgUnitWire.cs`, `.../C2S/{DeleteOrgUnit,ListOrgUnitMembers,ListOrgUnits,SetOrgUnitMembers,UpsertOrgUnit}.cs`, `.../S2C/{ListOrgUnitMembersReply,ListOrgUnitsReply,SetOrgUnitMembersReply,UpsertOrgUnitReply}.cs`
- `server/Nx.Abstractions/Identity/IOrgUnitService.cs`, `server/Nx.Abstractions/Persistence/OrgUnits/IOrgUnitStore.cs`
- `server/Nx.Application/Identity/OrgUnitService.cs`
- `server/Nx.Domain/Identity/{OrgUnitRecord,OrgUnitRules}.cs`
- `server/Nx.Handlers/Identity/OrgUnitHandlers.cs`
- `server/Nx.Infrastructure/Persistence/OrgUnits/{OrgUnitSql,PostgresOrgUnitStore}.cs` (folder `OrgUnits` itself)
- `server/Nx.Infrastructure/Migrations/Scripts/0007_org_unit_auto_groups.sql` (FROZEN, not renamed)
- `wasm/Nx.Web.ViewModels/Screens/{OrgUnitsScreen,OrgUnitMembersScreen,OrgUnitRow}.cs`
- tests: `tests/app/Nx.UI.Tests/OrgUnitBadgeTests.cs`, `tests/contracts/Nx.Contracts.Tests/OrgUnitContractTests.cs`, `tests/server/Nx.Application.Tests/{MentionOrgIsolationIntegrationTests,MessageActionOrgIsolationIntegrationTests,OrgUnitManagedRoomTests,OrgUnitServiceTests,OrgUnitStoreIntegrationTests}.cs`, `tests/server/Nx.Host.Tests/OrgUnitWebSocketIntegrationTests.cs`, `tests/server/Nx.Server.TestDoubles/InMemoryOrgUnitStore.cs`, `tests/wasm/Nx.Web.Tests/{OrgUnitMembersScreenTests,OrgUnitsScreenTests}.cs`
- Files that already say `Organization` (e.g. `OrganizationDbSession.cs`) are not part of this rename.

**F4. Non-C# surfaces (verified):**
- resx keys: `ManageOrgLabelsModalTitle`, `OrgLabelsSubtitle`, `ManageOrgLabelsButton` in `ui/Nx.UI.Core/Resources/Strings.resx:1560-1566` and `Strings.en.resx:1560-1566` (plus their accessors in `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`); `Login_Org` in `wasm/Nx.Web/Resources/Strings.resx:22` and `Strings.en.resx:22`.
- Razor: `wasm/Nx.Web/Layout/LoginForm.razor:16-17` (`@L["Login_Org"]`, element id `login-org`), `wasm/Nx.Web/Pages/Units.razor:86-148` and `UnitMembers.razor:101-108` (`OrgUnitKind`, `OrgUnitsScreen`, `OrgUnitMembersScreen`, `IOrgUnitSocketClient`, `OrgUnitDraft`). Route strings (`@page`) do not contain the abbreviation.
- `wasm/Nx.Web/e2e/smoke.mjs:38,273,274,418,566,854` (`const ORG`, `#login-org`, `NX_BOOTSTRAP_ORG_*`).
- Environment variables `NX_BOOTSTRAP_ORG_SLUG` and `NX_BOOTSTRAP_ORG_NAME` in `server/Nx.Host/Configuration/HostOptions.cs:124-125`, `deploy/docker-compose.yml:184-185`, `deploy/.env.example:41-42`, `.github/workflows/deploy.yml:78-79`, `scripts/gh-bootstrap-environments.sh:41-42`, `docs/deploy/secrets-and-variables.md:74-75,164-165`, `wasm/Nx.Web/e2e/smoke.mjs:273-274`. Placeholder `<ORG-SLUG>` in `docs/deploy/breach-notification-runbook.md:100-101`. jq variable `--arg org` / `$org` in `.github/workflows/deploy-admin.yml:100-101`.
- Persisted or wire-visible STRING VALUES (not just identifiers): `"org_unit:"`, `"org_unit:class"`, `"org_unit:campus"`, `"org_unit:team"` in `server/Nx.Domain/Identity/OrgUnitRules.cs:17-20` are stored in `room.managed_source` (`0001_baseline.sql:251`; read at `server/Nx.Infrastructure/Persistence/Chat/ChatSql.cs:251`); the FCM data key `"org"` in `satellites/Nx.FCM/Payload/PushPayloadBuilder.cs:14,30` (and test arrays in `tests/satellites/Nx.FCM.Tests/ProviderTests.cs:26,28,315`, `MentionPushPayloadTests.cs:71`); the unique-index name constant `"ux_org_unit_name"` in `PostgresOrgUnitStore.cs:28` (matched against the Postgres violation constraint name); `[PacketHandler("Nx.Identity.OrgUnits")]` in `server/Nx.Handlers/Identity/OrgUnitHandlers.cs:28`; log stage text `"routing_org_sweep"` in `server/Nx.Host/Omnichannel/OmnichannelRoutingWorker.cs:97`; log template `OrgId={OrganizationId}` in `satellites/Nx.Sidecar/Internal/Logging.cs:17`.
- No consumer of the FCM `org` key exists in `app/`, `ui/` or `client/` (`git grep '"org"'` finds only the satellite and its tests), so the key rename is producer + test only.

**F5. SQL objects containing an `org` segment (verified):**
- Tables (0007): `org_unit`, `org_unit_member`. Indexes: `ux_org_unit_name`, `ix_org_unit_member_by_member`. Auto-named constraints/indexes (verified in `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt:559-569`): `org_unit_kind_check`, `org_unit_name_check`, `org_unit_organization_id_created_by_fkey`, `org_unit_organization_id_fkey`, `org_unit_organization_id_room_id_fkey`, `org_unit_organization_id_room_id_key`, `org_unit_pkey`, `org_unit_member_organization_id_assigned_by_fkey`, `org_unit_member_organization_id_member_id_fkey`, `org_unit_member_organization_id_unit_id_fkey`, `org_unit_member_pkey`.
- Baseline indexes (0001): `ix_audit_log_org_at`, `ix_friendship_org_high`, `ix_member_org`, `ix_room_org_kind`, `ix_storage_object_org_uploader`, `ux_member_org_email`, `ux_omni_quick_reply_org_shortcut`.
- RLS policies named `nx_<table>_org_isolation`: 39 in the catalog (`schema-catalog.txt`, `^policy` lines; defined in 0001 (35), 0004 (1), 0006 (1), 0007 (2)). The regex `org_` does NOT catch trailing-`_org` index names; the F1 regex does.
- Column names are already `organization_id` everywhere (no `org_id` column; the 18 `org_id` text hits are variable or doc text, Task 1 lists them).

**F6. Migration guards (why a forward migration is mandatory):**
- `server/Nx.Infrastructure/Migrations/SqlMigrationRunner.cs:78-84` compares the Keccak-256 checksum of every applied script with `schema_migrations.checksum` and throws "checksum mismatch" for any edited script; `SqlMigrationRunner.cs:159-161` hashes the script text and uses the resource FILE NAME as the stored `version` (`resourceName[ScriptResourcePrefix.Length..]`). Editing `0001`–`0007` in place breaks every existing database; renaming `0007_org_unit_auto_groups.sql` makes existing databases re-run a "new" script. Both are forbidden.
- `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:76` and `SqlMigrationRunnerHistoryIntegrationTests.cs:67` pin the exact ordered list of embedded script names; `OrgUnitStoreIntegrationTests.cs:512` opens the file `0007_org_unit_auto_groups.sql` by name; `BaselineSchemaMigrationTests.cs:89` asserts `DROP POLICY IF EXISTS nx_{table}_org_isolation` inside the BASELINE text (still true after this prompt because 0001 is frozen). `SchemaCatalogSnapshotTests.cs` compares a golden catalog (single snapshot, `postgres:17-alpine` in the test fixtures; there is no separate PG16 golden).
- `server/Nx.Infrastructure/Nx.Infrastructure.csproj:20` embeds `Migrations\Scripts\*.sql`, so a new file is picked up automatically.
- Existing staging databases already have `0007` applied under the old names. Only a forward `0016` converges both fresh and existing databases to the same catalog.
- Migration numbers: `0004`–`0009`, `0011`, `0012` are taken or claimed; `0010`, `0013` unused; `0014` reserved; `0015` may be claimed by 179. This prompt uses `0016` (re-check with `git ls-remote origin "refs/heads/*/[0-9]*-*"` and `git ls-tree origin/master server/Nx.Infrastructure/Migrations/Scripts/` before writing; if `0016` is taken use the next free number and say so in the PR).

**F7. Name collisions on `origin/master` (new token already exists; verified by computing every old->new token and intersecting with all tokens of the tree):**

| Old | New (exists already) | Where | Resolution |
|:--|:--|:--|:--|
| `OrgId` (tuple element / record member / log template) | `OrganizationId` (the strong type `server/Nx.Domain/Identifiers/OrganizationId.cs`) | 28 files, e.g. `tests/server/Nx.Application.Tests/ChatOverseeServiceTests.cs:252` `(OrganizationId OrgId, RoomId RoomId, ...)`, `ChatRoomServiceTests.cs:475,477`, `ContactRelationshipLifecycleTests.cs:108,173`, `RoleChangeRefreshCharacterizationTests.cs` (19 old, 23 new), `satellites/Nx.Sidecar/Internal/Logging.cs:17` | `(OrganizationId OrganizationId, ...)` is legal C# (tuple element named like its type, same as `RoomId RoomId` already used). Keep it. If a scope also declares a SEPARATE local/member named `OrganizationId`, keep the existing one and name the renamed one by role (`SourceOrganizationId`, `OtherOrganizationId`); list each such case in the PR body. |
| `OrgScopeMiddleware` | `OrganizationScopeMiddleware` (real class `server/Nx.Handlers/Middleware/OrganizationScopeMiddleware.cs`) | skills only: `.agents/skills/nalix-core/SKILL.md:62,89`, `.../reference/handlers-and-middleware.md:112` (both names in one file), `.../hosting-and-transports.md:56` | The skill text is stale (the class is already `OrganizationScopeMiddleware`); the rename makes it correct. No duplicate paragraph needed; if a sentence now repeats the same name twice, merge it. |
| `orgSlug`, `_orgId`, `orgId`, `org`, `Org`, `SeedOrgAsync`, `otherOrg` | `organizationSlug`, `_organizationId`, `organizationId`, `organization`, `Organization`, `SeedOrganizationAsync`, `otherOrganization` | no same-file clash found for `SeedOrgAsync`/`_orgId`/`orgSlug`; `orgId`/`organizationId` co-occur in 19 files; `org`/`organization` in ~20 files (e.g. `server/Nx.Domain/Chat/RoomAuthorizer.cs`, `satellites/Nx.FCM/Delivery/PushWorker.cs`, `tests/server/Nx.Application.Tests/ConversationLabelServiceTests.cs`) | Co-occurrence is mostly parameter-versus-XML-doc prose. A real same-scope clash is a C# compile error (CS0128/CS0136/CS0100), found by the build. Resolve by role name (see above), never by numeric suffix. |
| nested `private sealed record Org(...)` at `OrgUnitStoreIntegrationTests.cs:662` | type named `Organization` | single test class | Compile-checked. If it clashes with a member named `Organization`, rename the TYPE to `SeededOrganization` (the only allowed extra name; list it). |
| `QuickReplyScope.Organization` (enum member) vs renamed locals | none | `QuickReplyStoreIntegrationTests.cs:78` etc. | Qualified access, no clash. |
| `NuGetConfig_MapsNalixOnlyToNuGetOrg` | proper name of nuget.org | `tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs:19` | Not an abbreviation of Organization: EXCLUSION E5. |

**F8. Exclusions found (not renamed; each must be in the allowlist of `NamingTests`):**
- E1: `docs/execution/**` (immutable history of past prompts; its text keeps old names).
- E2: frozen migration scripts `server/Nx.Infrastructure/Migrations/Scripts/0001_*.sql` … `0007_*.sql` (checksums), and every reference to the exact file name `0007_org_unit_auto_groups.sql` (`BaselineSchemaMigrationTests.cs:76`, `SqlMigrationRunnerHistoryIntegrationTests.cs:67`, `OrgUnitStoreIntegrationTests.cs:512`), plus `BaselineSchemaMigrationTests.cs:89` text `nx_{table}_org_isolation`.
- E3: the new migration `0016_rename_org_to_organization.sql` (it must spell the old names to rename them), and the new `NamingTests.cs` (it contains the regex).
- E4: third-party and standards text: `nuget.org` (`nuget.config`, `NuGetSourceTests.cs`, `docs/deploy/secrets-and-variables.md:9`), `apache.org` (`LICENSE:3,195`), `w3.org` (resx/svg xmlns in `ui/Nx.UI.Core/Resources/*.resx:62-63`, `wasm/Nx.Web/wwwroot/img/nav-*.svg`), OCI labels `org.opencontainers.image.*` in `deploy/docker/*.Dockerfile`, binary `docs/assets/logo-transparent.png`.
- E5: `NuGetConfig_MapsNalixOnlyToNuGetOrg` (proper name `nuget.org`).
- English words containing the letters are not matched by F1 (`organization`, `organize`, `forget`, `Georgia`); none exist as false negatives.
- No Nalix API, NuGet package id or `Nalix.*` identifier contains the abbreviation (verified: F1 finds no `Nalix` line outside E4/E5).

- Suspected: no wire framing depends on C# type names (opcodes are explicit; packets are source-generated). Confirm with `WireManifestGoldenTests`, `WireDtoManifestGoldenTests` and `OrgUnitContractTests` (renamed `OrganizationUnitContractTests`) after the rename; if a serializer hashes a type name, STOP and open a `blocked` issue.
- Suspected: the migration owner role bypasses `FORCE ROW LEVEL SECURITY` for the `UPDATE room` data fix. Confirm in the integration test of Task 5; if the UPDATE affects 0 rows under forced RLS, wrap it with `ALTER TABLE room NO FORCE ROW LEVEL SECURITY;` … `ALTER TABLE room FORCE ROW LEVEL SECURITY;` inside the same script and assert the catalog golden still shows forced RLS on `room`.

## Tasks

1. **Precheck, then inventory (stop here if the precheck fails).**
   a. `git fetch origin master`. For each of `fix/176-org-unit-hardening`, `fix/177-c2s-array-and-string-bounds`, `feat/175-portal-org-chat-privacy-settings` and PR #235 (`feat/165-pdp-data-subject-export-and-erasure`), prove it is merged: `gh api repos/ppn-systems/nx/pulls -f state=all -f head=ppn-systems:<branch>` shows `merged_at` not null, OR `git merge-base --is-ancestor origin/<branch> origin/master` exits 0. Also list open prompt branches `git ls-remote origin "refs/heads/*/[0-9]*-*"` and note any other open PR that edits the same files (`gh api repos/ppn-systems/nx/pulls?state=open` + file lists).
   b. If ANY of the four is not merged: change nothing, open ONE GitHub issue labelled `blocked` (`gh api repos/ppn-systems/nx/issues -f title='Prompt 180 blocked: <branch> not merged' -f 'labels[]=blocked' -f body=...`) naming the unmerged branches and stop. Do not "merge it in" yourself.
   c. Cut `refactor/180-rename-org-to-organization` from freshly fetched `origin/master`. If master moves later: `git merge origin/master`, resolve, re-run Task 1d and Task 3; never rebase or force-push.
   d. Inventory script (save output in the PR body, do not commit it): `git grep -ohP '<F1 regex around identifier chars>'` as below, then apply the rule table (Task 3) to produce `old<TAB>new` pairs, and abort on any collision not listed in F7:
      ```bash
      T='[A-Za-z0-9_@$-]*(?:(?<![A-Za-z])orgs?(?![a-z])|(?<![A-Za-z])org[ab](?![a-z])|Orgs?(?![a-z])|(?<![A-Za-z])ORGS?(?![A-Za-z]))[A-Za-z0-9_-]*'
      git grep -ohP "$T" -- . ':!docs/execution' ':!*.png' | sort | uniq -c | sort -rn > tokens.txt
      # new-token collision check: every NEW token that already exists as a whole token in the tree must be in F7
      ```
      Use the scratch directory for these files, not the repo.

2. **Rename files and folders first (history-preserving).** For every tracked path (excluding E1–E3 paths and the frozen `0007` script) whose basename or directory contains the F1 pattern, `git mv` it applying the Task 3 rules to the name: the 36 paths of F3, plus the folders `server/Nx.Infrastructure/Persistence/OrgUnits/` -> `OrganizationUnits/` and `server/Nx.Abstractions/Persistence/OrgUnits/` -> `OrganizationUnits/`. Examples: `OrgUnitKind.cs` -> `OrganizationUnitKind.cs`, `SocketSession.OrgUnits.cs` -> `SocketSession.OrganizationUnits.cs`, `OrgUnitsScreen.cs` -> `OrganizationUnitsScreen.cs`, `MentionOrgIsolationIntegrationTests.cs` -> `MentionOrganizationIsolationIntegrationTests.cs`. Update `.csproj`/`.slnx` references if any file is listed explicitly (`git grep` the old file names).

3. **Rewrite content with the single ordered rule set below** (Perl, applied to every tracked text file outside E1–E4 and E3 paths; `git ls-files -z | grep -zv ...` then `perl -pi`). Skip any line that contains `0007_org_unit_auto_groups` (E2) and `nx_{table}_org_isolation` inside `BaselineSchemaMigrationTests.cs`, and skip the E4/E5 tokens (`nuget.org`, `NuGetOrg`, `apache.org`, `w3.org`, `org.opencontainers`). Rules, in order:
   1. `s/Orgs(?![a-z])/Organizations/g`
   2. `s/Org(?![a-z])/Organization/g` (covers `OrgId`, `OrgUnit`, `OrgA`, `SeedOrgAsync`, `otherOrgAgent`, `Login_Org`, `NewOrg`, `isOrgAdmin`, ...)
   3. `s/(?<![A-Za-z])orgs(?![a-z])/organizations/g`
   4. `s/(?<![A-Za-z])orga(?![a-z])/organizationA/g` and `s/(?<![A-Za-z])orgb(?![a-z])/organizationB/g` (locals, 8 and 4 occurrences; check each in context first)
   5. `s/(?<![A-Za-z])org(?![a-z])/organization/g` (covers `org`, `orgA`, `_orgId`, `s_orgA`, `org_unit`, `ix_member_org`, `nx_*_org_isolation` in C# strings and docs, `login-org`)
   6. `s/(?<![A-Za-z])ORGS?(?![A-Za-z])/ORGANIZATION/g` (`NX_BOOTSTRAP_ORG_SLUG` -> `NX_BOOTSTRAP_ORGANIZATION_SLUG`, `ORG` -> `ORGANIZATION`, `<ORG-SLUG>` -> `<ORGANIZATION-SLUG>`)
   Then fix the places where blind replacement changes meaning, one by one (each is a Definition-of-done item): 
   - `server/Nx.Domain/Identity/OrganizationUnitRules.cs`: managed-source constants become `"organization_unit:"`, `"organization_unit:class"`, `"organization_unit:campus"`, `"organization_unit:team"` (Task 5 migrates stored rows).
   - `PostgresOrganizationUnitStore.cs`: `UnitNameIndex = "ux_organization_unit_name"` (matches Task 5); SQL in `OrganizationUnitSql.cs` uses `organization_unit`, `organization_unit_member`.
   - Every SQL string in `server/**/*.cs` and `tests/**/*.cs` that names `org_unit*` (including `pg_policies` assertions at `OrgUnitStoreIntegrationTests.cs:96`: `nx_organization_unit_organization_isolation`, `nx_organization_unit_member_organization_isolation`).
   - Policy and index names spelled in C# or docs: `nx_<table>_org_isolation` -> `nx_<table>_organization_isolation` (note: after rule 5 the doubled `organization_..._organization_isolation` is correct and intended; do not shorten).
   - `NX_BOOTSTRAP_ORG_{SLUG,NAME}` -> `NX_BOOTSTRAP_ORGANIZATION_{SLUG,NAME}` in all 8 files listed in F4. NO legacy fallback in `HostOptions.cs` (that would be new behaviour). Bootstrap is optional and idempotent, so an existing running deployment is unaffected; operators must rename the GitHub variable and `.env` key before the next fresh bootstrap. State this in the PR body and add one line to `docs/deploy/secrets-and-variables.md`.
   - FCM key `"org"` -> `"organization"` in `PushPayloadBuilder.AllowedKeys` and its entry (order preserved) and in the three test arrays/asserts; payload stays free of message text.
   - `.github/workflows/deploy-admin.yml:100-101`: `--arg organization ... OrganizationSlug: $organization`.
   - Log texts `routing_organization_sweep`, `OrganizationId={OrganizationId}` (Sidecar), `[PacketHandler("Nx.Identity.OrganizationUnits")]`: allowed, no `EventId` changes.
   - Test S3 key literal `"org/obj.bin"` and `"/nx-bucket/org/obj.bin"` (`tests/satellites/Nx.Sidecar.Tests/AwsS3ObjectUrlPresignerTests.cs:34-50`) are plain test data and may be renamed to `organization/obj.bin`; the presigner treats the key as opaque, verify the signature assertions still hold.
   - Prose in `.agents/skills/**`, `AGENTS.md`, `docs/deploy/**`, `README.md`, `.github/pull_request_template.md`, XML-doc and `//` comments is renamed too (`cross-org` -> `cross-organization`, `Org isolation` -> `Organization isolation`); fix grammar/line wrapping where "organization" makes a table or sentence ugly, never reword meaning. `AGENTS.md` row `chat-domain | Orgs, rooms, ...` becomes `Organizations, rooms, ...`.
   - Vietnamese resx VALUES are unchanged; only keys change (`ManageOrganizationLabelsModalTitle`, `OrganizationLabelsSubtitle`, `ManageOrganizationLabelsButton`, `Login_Organization`), and every `L["..."]`/`Strings.X` accessor in `LocalizationService.Strings.cs` and razor follows.
   - `wasm/Nx.Web/e2e/smoke.mjs`: `ORGANIZATION`, `#login-organization`, env names.
   Rebuild the solution after each family and fix collisions per F7.

4. **Wire manifests and contract tests.** Apply the same rules to `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt` (13 occurrences in the identity band, e.g. line 37 `0x1040 Nx.Contracts.Identity.C2S.ListOrgUnits` -> `...ListOrganizationUnits`) and `wire-dto-manifest.v1.txt`. Opcodes, field order, field types and every `0x....` value must be byte-identical; only type names change. Verify with `git diff --word-diff-regex='[^ |:]+' -- tests/contracts/...` that only name tokens differ. `WireProtocol.Version` stays `1` (`contracts/Nx.Contracts.Common`). `IdentityOpCode` member names follow the rename, numeric values do not. `AuditAction.OrgUnit*` enum members follow the rename; numeric values do not (stored as smallint).

5. **Migration `server/Nx.Infrastructure/Migrations/Scripts/0016_rename_org_to_organization.sql`** (2-line PPN Systems license comment like the other scripts; forward-only; no edits to 0001–0007). Statements, in this order, using `ALTER ... RENAME` only so data, grants, RLS enablement and dependencies are preserved:
   - Tables: `ALTER TABLE org_unit RENAME TO organization_unit;` and `ALTER TABLE org_unit_member RENAME TO organization_unit_member;`
   - Constraints (this also renames the backing pkey/unique indexes): `ALTER TABLE organization_unit RENAME CONSTRAINT <old> TO <new>;` for the 7 `org_unit_*` constraints of F5 on `organization_unit` (`kind_check`, `name_check`, three `_fkey`, `_key`, `_pkey`) and the 4 on `organization_unit_member` (three `_fkey` plus `_pkey`). New name = old name with the `org_unit` prefix replaced by `organization_unit` (e.g. `organization_unit_organization_id_room_id_key`; PostgreSQL's 63-byte limit: verify each new name is <= 63 bytes, shorten ONLY by the unit-member infix and list it, if one exceeds).
   - Indexes: `ALTER INDEX ux_org_unit_name RENAME TO ux_organization_unit_name;`, `ix_org_unit_member_by_member` -> `ix_organization_unit_member_by_member`, and the 7 baseline indexes of F5 (`ix_audit_log_org_at` -> `ix_audit_log_organization_at`, `ix_friendship_org_high` -> `ix_friendship_organization_high`, `ix_member_org` -> `ix_member_organization`, `ix_room_org_kind` -> `ix_room_organization_kind`, `ix_storage_object_org_uploader` -> `ix_storage_object_organization_uploader`, `ux_member_org_email` -> `ux_member_organization_email`, `ux_omni_quick_reply_org_shortcut` -> `ux_omni_quick_reply_organization_shortcut`). Check the 63-byte limit for every name; the longest are `nx_omni_conversation_tag_org_isolation`-class policy names.
   - Policies: for each of the 39 policies in the catalog, `ALTER POLICY nx_<table>_org_isolation ON <table> RENAME TO nx_<table>_organization_isolation;` (for the two unit tables use the NEW table name and `nx_organization_unit_organization_isolation`, `nx_organization_unit_member_organization_isolation`). Generate the list from the catalog golden (`grep '^policy'`), do not hand-type it; if a new name would exceed 63 bytes, STOP and open a `blocked` issue (do not invent an abbreviation).
   - Data: `UPDATE room SET managed_source = 'organization_unit:' || substr(managed_source, length('org_unit:') + 1) WHERE managed_source LIKE 'org_unit:%';` (see Findings suspected item about forced RLS).
   - Then: `tests/server/Nx.Application.Tests/BaselineSchemaMigrationTests.cs:76` and `SqlMigrationRunnerHistoryIntegrationTests.cs:67` get the new resource/script name `0016_rename_org_to_organization.sql` appended in sorted position (keep any entries merged from master); both files keep the `0007_org_unit_auto_groups.sql` entry unchanged (E2).
   - Regenerate `tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt` from the `SCHEMA-DRIFT` output of `SchemaCatalogSnapshotTests` (procedure in `docs/execution/87`): the diff must consist only of renamed tables, columns' owning table names, constraint/index/policy/grant names; no column, type, default or grant change. Review `git diff --stat` and spot-check.
   - New integration test `tests/server/Nx.Application.Tests/OrganizationRenameMigrationIntegrationTests.cs`: (a) apply scripts only up to `0007` using the runner's own resource list on an empty database, insert one `org_unit`/`org_unit_member` pair and one `room` with `managed_source = 'org_unit:class'`, then run the full `SqlMigrationRunner.MigrateAsync` and assert the rows are readable under the new table names with `managed_source = 'organization_unit:class'` and RLS still forced (`pg_class.relforcerowsecurity`); (b) `SELECT count(*) FROM pg_policies WHERE policyname LIKE '%\_org\_%'` is `0`, `pg_class`/`pg_indexes`/`pg_constraint` names matching `(^|_)org(_|$)` return `0`; (c) running `MigrateAsync` twice is a no-op (version recorded once).

6. **Architecture test `tests/architecture/Nx.Architecture.Tests/NamingTests.cs`** (namespace `Nx.Architecture.Tests`, picked up automatically by xUnit; the csproj needs no change). Test `NamingTests.NoOrgAbbreviation_AnywhereInTheRepository`: walk `RepositoryLayout.Root`, skipping directories `.git`, `bin`, `obj`, `node_modules`, `artifacts`, `TestResults`, binary extensions (`png`, `ico`, `dll`, `pdb`, `woff`, `woff2`), then flag any line matching the F1 regex (compiled `Regex`, `RegexOptions.CultureInvariant`) unless it is allowed by the exclusion table below. Exclusion table lives in the test as a `static readonly` array of `(string PathPrefixOrExact, string? LineContains)`; ONLY these entries: `docs/execution/` (any line), `server/Nx.Infrastructure/Migrations/Scripts/0001_` … `0007_` and `0016_` (any line), `tests/architecture/Nx.Architecture.Tests/NamingTests.cs` (any line), `LICENSE` (`apache.org`), `nuget.config`/`docs/deploy/secrets-and-variables.md`/`tests/architecture/Nx.Architecture.Tests/NuGetSourceTests.cs` (`nuget.org` or `NuGetOrg`), `deploy/docker/` (`org.opencontainers`), `ui/Nx.UI.Core/Resources/` and `wasm/Nx.Web/wwwroot/img/` (`w3.org`), and lines containing `0007_org_unit_auto_groups` or `nx_{table}_org_isolation` in the two test files of E2. The failure message lists up to 50 `path:line: text` entries. Also add `NamingTests.NoFileOrFolderNameContainsOrgAbbreviation`: every tracked path segment outside `docs/execution/` and the frozen `0007_org_unit_auto_groups.sql` script must not match F1 (apply the regex to file and directory names). Do not hard-code counts; the allowlist must not be a "grow silently" list: adding an entry needs a reason comment.
   - No numeric budget in `tests/architecture` may rise. If a pinned file name in a registry (e.g. `s_collaboratorCaps` in `RealtimeStructureTests.cs`, `IdentityAndPushBoundaryTests.cs:54,55,88,89,186`, `OmnichannelInboundWorkerStructureTests.cs:74`) contains the abbreviation or moves, only the name changes; `git diff` must show no changed integer.

7. **Skill and docs line.** In `.agents/skills/do-not-do/SKILL.md` add exactly one row to the first table (Tenancy & identity): `| Shorten the word Organization to a three-letter form in any identifier, file, folder, SQL object, resx key, environment variable, comment or doc | Always spell out `Organization` / `organization_` | `Nx.Architecture.Tests` (`NamingTests`) |`. Write it WITHOUT the three-letter form itself (the gate would flag it). Do not edit `prompt-author` beyond the mechanical rename. In the PR body list the exclusions E1–E5 and every F7 resolution actually taken.

8. **Format and finish.** Run `dotnet format` only if the repo's CI does (check `.github/workflows/*.yml`); do not reformat unrelated lines. `git diff --stat origin/master` must show only renames, name-token edits, the new migration, the new test files, the regenerated goldens and the one skill row.

## Constraints

- Skills: `do-not-do`, `csharp-aot`, `identity-and-deployment`, `testing`, `review-gates`, `nalix-core`, `avalonia-client`, `admin-portal`, `omnichannel`, `chat-domain` (all edited only for the rename). Read `review-gates` before opening the PR.
- C# discipline unchanged: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix`/`Avalonia` type prefixes, no `System.Security.Cryptography` in `server/`.
- The most plausible wrong fix: running a naive `sed s/org/organization/g`. It would corrupt `forget`, `nuget.org`, `org.opencontainers`, `w3.org`, `apache.org`, rewrite the frozen migrations (checksum mismatch on every existing database, `SqlMigrationRunner.cs:78-84`) and the pinned `0007` file name (`SqlMigrationRunner.cs:159-161`), and rename the policy names in the baseline text that `BaselineSchemaMigrationTests.cs:89` asserts. Use the lookaround regexes of Task 3 and the exclusions.
- The second plausible wrong fix: editing migration `0007`/`0001` "because dev may break schema". The checksum guard rejects it for every existing database; new schema names ship only in `0016`.
- Do not rename database COLUMNS (already `organization_id`), do not add compatibility aliases (`[Obsolete]` forwarders, dual env-var reads, dual push keys, `public` wrapper views), and do not change behaviour while there.
- Never change an opcode, an enum numeric value, an `EventId`, or any assertion value other than the renamed name; if a test asserts an exact string that contains a renamed name, change only that name.
- Never run parallel `dotnet` builds; never build `Nx.sln`.
- Stay strictly inside `Declared paths`; a required edit outside them (e.g. an unlisted exclusion) is a `blocked` issue, not an ad-hoc change.

## Definition of done

- [ ] On the branch, `git grep -nP '(?<![A-Za-z])orgs?(?![a-z])|(?<![A-Za-z])org[ab](?![a-z])|Orgs?(?![a-z])|(?<![A-Za-z])ORGS?(?![A-Za-z])' -- . ':!docs/execution' ':!*.png'` returns ONLY lines belonging to exclusions E2–E5 (frozen scripts `0001`–`0007`, `0016`, `NamingTests.cs`, `0007` file-name references, `nuget.org`/`NuGetOrg`, `apache.org`, `w3.org`, `org.opencontainers`); zero lines elsewhere.
- [ ] `git ls-files | grep -P '(?<![A-Za-z])orgs?(?![a-z])|Orgs?(?![a-z])'` returns only `docs/execution/*` and `server/Nx.Infrastructure/Migrations/Scripts/0007_org_unit_auto_groups.sql`.
- [ ] `NamingTests.NoOrgAbbreviation_AnywhereInTheRepository` and `NamingTests.NoFileOrFolderNameContainsOrgAbbreviation` pass; temporarily adding `int orgX = 0;` to any production file makes the first fail with that `path:line` (check once, then remove).
- [ ] `UpsertOrganizationUnit` (opcode `0x1042`), `UpsertOrganizationUnitReply` (`0x1043`), `DeleteOrganizationUnit` (`0x1044`), `ListOrganizationUnitMembers` (`0x1046`), `ListOrganizationUnitMembersReply` (`0x1047`), `SetOrganizationUnitMembers` (`0x1048`), `SetOrganizationUnitMembersReply` (`0x1049`), `ListOrganizationUnits` (`0x1040`) and `ListOrganizationUnitsReply` (`0x1041`) appear in `wire-manifest.v1.txt` with unchanged opcodes and field lists; `WireManifestGoldenTests`, `WireDtoManifestGoldenTests` and `OrganizationUnitContractTests.OrganizationUnitOpCodes_AreUniqueAcrossAllOpCodeClasses` (renamed from `OrgUnitOpCodes_...`) pass; `WireProtocol.Version == 1`.
- [ ] `SqlMigrationRunnerHistoryIntegrationTests.Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder` records `0007_org_unit_auto_groups.sql` and `0016_rename_org_to_organization.sql` in order; `schema_migrations` rows for `0001`–`0007` keep their original checksums (the runner does not throw "checksum mismatch").
- [ ] After `MigrateAsync` from empty: `SELECT count(*) FROM pg_tables WHERE tablename IN ('org_unit','org_unit_member')` is `0` and `organization_unit`, `organization_unit_member` exist with `relforcerowsecurity = true`; `SELECT count(*) FROM pg_policies WHERE policyname ~ '(^|_)org(_|$)'` is `0`; the same query on `pg_indexes.indexname` and `pg_constraint.conname` is `0`; `SELECT count(*) FROM pg_policies WHERE policyname LIKE 'nx\_%\_organization\_isolation'` is `39` (or the catalog count after the merged branches).
- [ ] `OrganizationRenameMigrationIntegrationTests` passes: a database migrated only to `0007` with one unit, one assignment and a room with `managed_source = 'org_unit:class'` is upgraded by `0016` with row counts unchanged and `managed_source = 'organization_unit:class'`.
- [ ] `SchemaCatalogSnapshotTests.Catalog_AfterMigrateFromEmpty_MatchesGolden` passes against the regenerated `schema-catalog.txt`, and the diff of that file contains only renamed object names (no column, type, default, grant or count of objects changed).
- [ ] `OrganizationUnitStoreIntegrationTests` (renamed) and `OrganizationUnitWebSocketIntegrationTests` pass; a duplicate unit name still returns the same `OpStatus` as before (the unique-violation match uses `ux_organization_unit_name`, `PostgresOrganizationUnitStore.cs:28`).
- [ ] `PushPayloadBuilder.AllowedKeys` equals `["v", "kind", "organization", "room", "seq", "reason"]` and `ProviderTests`/`MentionPushPayloadTests` pass; no push payload test shows message text.
- [ ] `HostOptions.cs` reads `NX_BOOTSTRAP_ORGANIZATION_SLUG` and `NX_BOOTSTRAP_ORGANIZATION_NAME`; `deploy/docker-compose.yml`, `deploy/.env.example`, `.github/workflows/deploy.yml`, `scripts/gh-bootstrap-environments.sh`, `docs/deploy/secrets-and-variables.md`, `wasm/Nx.Web/e2e/smoke.mjs` use the same two names; `DeploymentConfigParityTests` and `DeployHardeningTests` pass.
- [ ] Resx keys renamed in both `ui/Nx.UI.Core/Resources/Strings*.resx` and `wasm/Nx.Web/Resources/Strings*.resx` with identical values; every localization test (key parity between `Strings.resx` and `Strings.en.resx`) passes.
- [ ] `git diff origin/master -- tests/architecture` shows no increased integer literal and no added file other than `NamingTests.cs`; every file pinned by a line-count budget has the same or fewer lines than on `origin/master`.
- [ ] `.agents/skills/do-not-do/SKILL.md` has exactly one new row (`git diff --numstat` shows `1 0` for that file besides rename-only changes).
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` and zero failed tests.

## Verification

```pwsh
# Run sequentially. Never build Nx.sln and never run dotnet commands in parallel.
# 1. Gate and file-name checks (also enforced by NamingTests)
git grep -nP '(?<![A-Za-z])orgs?(?![a-z])|(?<![A-Za-z])org[ab](?![a-z])|Orgs?(?![a-z])|(?<![A-Za-z])ORGS?(?![A-Za-z])' -- . ':!docs/execution' ':!*.png'

# 2. Builds, bottom-up
dotnet build contracts/Nx.Contracts.Common/Nx.Contracts.Common.csproj -c Release
dotnet build contracts/Nx.Contracts.Identity/Nx.Contracts.Identity.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build client/Nx.Socket/Nx.Socket.csproj -c Release
dotnet build ui/Nx.UI.ViewModels/Nx.UI.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build app/Nx.Shell/Nx.Shell.csproj -c Release

# 3. Tests
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Sidecar.Tests/Nx.Sidecar.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.FCM.Tests/Nx.FCM.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

(Application and Host tests need Docker for Testcontainers PostgreSQL 17. If Docker is unavailable, open a `blocked` issue for the schema goldens and the migration test rather than hand-editing `schema-catalog.txt`.)

## Out of scope

- Any behaviour, opcode, enum value, `EventId`, permission slug value, schema column, or `WireProtocol.Version` change.
- Editing, renaming or re-checksumming migrations `0001`–`0007`; a squash of migrations.
- Rewriting `docs/execution/**` (historical prompts keep old names; executors of still-open prompts must apply the new names when they merge master).
- Compatibility shims: legacy env-var names, legacy FCM `org` key, `[Obsolete]` aliases, SQL views under the old table names.
- Renaming other abbreviations (`Msg`, `Conv`, `Acct`, ...); only the `Org` abbreviation is in scope.
- Reformatting, `using` cleanup, or any refactor beyond what a name change forces.
- Third-party, Nalix and package identifiers; the `Nalix.*` APIs are unchanged.
