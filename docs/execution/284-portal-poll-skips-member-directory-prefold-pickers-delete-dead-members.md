# 284 — Portal: stop the data-request poll refetching the member directory, prefold the unit-member and manager pickers, delete dead members

> **Type:** refactor
> **Scope:** `wasm/portal` (`wasm/Nx.Web`, `wasm/Nx.Web.ViewModels`) plus their tests
> **Depends on:** none
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/DataRequestsScreen.cs`
> - `wasm/Nx.Web/Pages/DataRequests.razor`
> - `wasm/Nx.Web.ViewModels/Screens/OrganizationUnitMembersScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/ChannelManagerPicker.cs`
> - `wasm/Nx.Web.ViewModels/Text/VietnameseText.cs`
> - `wasm/Nx.Web.ViewModels/Session/PermissionSet.cs`
> - `tests/wasm/Nx.Web.Tests/DataRequestsScreenTests.cs`
> - `tests/wasm/Nx.Web.Tests/OrganizationUnitMembersScreenTests.cs`
> - `tests/wasm/Nx.Web.Tests/ChannelManagerPickerTests.cs`
> - `tests/wasm/Nx.Web.Tests/VietnameseTextTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalRenderPathStructureTests.cs`

## Context

Standing owner request: refactor toward DDD/SOLID, optimise hot paths, delete dead code, and lock every change with tests. Prompt 271 already cached the members and units list renders. A second survey of `wasm/Nx.Web` and `wasm/Nx.Web.ViewModels` (every public member of the view models and services was word-counted across `wasm/` and `tests/wasm/`; every list request site and every `@bind`/`oninput` filter was read) found three provable items: (1) the data-request page re-downloads the whole member directory on every 10 s poll tick although only the request list can change; (2) two more per-keystroke filters still fold the query and every row on each call (the unit-members page also re-sorts with `Fold` inside the comparer on every render, twice per render); (3) one public member has no reference at all and one helper becomes production-dead once (2) lands. No wire change, no new endpoint, no schema change, behaviour identical. Duplicated rules between view models were evaluated and rejected: `"owner"` is declared once in `server/Nx.Domain/Identity/SystemRoleCatalog.cs:20` and once as `MembersScreen.OwnerSlug`, but `wasm/` must not reference `server/` (`admin-portal` skill) and no contract carries it, so there is no shared home. The error-handling survey found every list load already routed through `LoadSequence.RunAsync` (prompt 244).

## Findings

- Verified: `DataRequests.razor` polls every 10 s while a request is queued or running and each tick calls `_screen!.LoadAsync(cts.Token)` — `wasm/Nx.Web/Pages/DataRequests.razor:136-148`.
- Verified: `DataRequestsScreen.LoadAsync` always ends with `LoadNamesAsync`, which calls `ListMembersForAdminAsync` (the full member directory) and rebuilds `_names`; the poll therefore repeats that request per tick for as long as an export or erasure runs — `wasm/Nx.Web.ViewModels/Screens/DataRequestsScreen.cs:74-110` (call at `:109`), `:178-191`.
- Verified: names matter only when a request appears or changes state (an erasure turns the subject's row into "deleted user" when it completes), and `SubjectName` reads `_names` only — `DataRequestsScreen.cs:60-64`. The existing test `Polling_StopsWhenNothingIsActive` and `Refresh_KeepsOlderLoadedPages` call `LoadAsync` and must pass unedited — `tests/wasm/Nx.Web.Tests/DataRequestsScreenTests.cs:90-126`.
- Verified: `OrganizationUnitMembersScreen.Assigned` and `.Candidates` are computed getters that run `Rows(...)` on every access; `UnitMembers.razor` reads both per render, and `@bind="_screen.Query" @bind:event="oninput"` re-renders on every keystroke — `wasm/Nx.Web.ViewModels/Screens/OrganizationUnitMembersScreen.cs:87,90`, `wasm/Nx.Web/Pages/UnitMembers.razor:23,57,81`. `Rows` calls `VietnameseText.ContainsFolded` twice per row (each call folds the query and the haystack) and sorts with `VietnameseText.Fold(a.DisplayName)` / `Fold(b.DisplayName)` inside the comparer, so each render does O(n) folds for the filter plus O(n log n) folds for the sort, for both tables — `OrganizationUnitMembersScreen.cs:197-210`.
- Verified: `_directory` is assigned only in `LoadAsync` (`:124`); `_selected` changes only in `LoadAsync` (`:126-131`), `Add` (`:146`) and `Remove` (`:153`); `Query` is an auto-property (`:51`).
- Verified: `ChannelManagerPicker.Refilter` runs per keystroke (`SetQuery` `:154-160`) and calls `ContainsFolded` twice per member (up to 200 members, capped by the server) — `wasm/Nx.Web.ViewModels/Screens/ChannelManagerPicker.cs:242-247`. `_members` is assigned only in `EnsureMembersAsync` (`:92`, `:114`) and read by `Refilter` and the id map (`:116-119`).
- Verified: `VietnameseText.FoldQuery` and `ContainsPrefolded` already exist (added by 271) — `wasm/Nx.Web.ViewModels/Text/VietnameseText.cs:43-52`. After this prompt the only remaining production callers of `VietnameseText.ContainsFolded` (`:54-59`) are gone (today: `OrganizationUnitMembersScreen.cs:202`, `ChannelManagerPicker.cs:245`; `MembersScreen` already dropped it). Its only other reader is the reference oracle in `tests/wasm/Nx.Web.Tests/VietnameseTextTests.cs:32`.
- Verified: `PermissionSet.IsEmpty` has no reference anywhere in the repository (word search over `wasm/` and `tests/` finds only the declaration) — `wasm/Nx.Web.ViewModels/Session/PermissionSet.cs:44`.
- Verified: `PortalRenderPathStructureTests` (271) is the home for portal render-path text guards — `tests/architecture/Nx.Architecture.Tests/PortalRenderPathStructureTests.cs:12-58`.
- Suspected: none. If a line number drifted, locate the member by name; the rules are unchanged. `OrganizationUnitMembersScreen.SelectedCount` is read only by `tests/wasm/Nx.Web.Tests/PortalLimitGuardTests.cs:33`; it is left alone (see Out of scope).

## Tasks

1. `DataRequestsScreen.cs`: keep `LoadAsync` public behaviour exactly (always reloads the names; the Reload button and first load use it). Add `public Task RefreshAsync(CancellationToken ct = default)` for the poll: it runs the same newest-page load, but calls `LoadNamesAsync` only when (a) names were never loaded successfully (`private bool _namesLoaded`, set `true` in `LoadNamesAsync` when `status == OpStatus.Ok`), or (b) the merged `_items` differ from the previous `_items` in request ids or in any request's `Status` (compute a `Dictionary<Guid, DataSubjectRequestStatus>` of the previous items before `_items = [.. page, .. older]` and compare after). Implement both public methods over one private `LoadCoreAsync(bool alwaysRefreshNames, CancellationToken ct)`; no copy of the body. Add XML docs.
2. `DataRequests.razor`: in `PollAsync` replace `_screen!.LoadAsync(cts.Token)` with `_screen!.RefreshAsync(cts.Token)`. `OnInitializedAsync` and `ReloadAsync` keep `LoadAsync`.
3. `OrganizationUnitMembersScreen.cs`: stop recomputing per access.
   - Replace the `Query` auto-property with a property whose setter stores `_query`, recomputes `_foldedQuery = VietnameseText.FoldQuery(value)` and calls `Rebuild()` (getter returns `_query`; null input is stored as `string.Empty`).
   - On a successful load, store the directory ordered once by folded display name (`string.CompareOrdinal`-equivalent, `StringComparison.Ordinal`, stable: use `OrderBy` on a precomputed key) and fill parallel arrays `_foldedNames` / `_foldedEmails` (`VietnameseText.Fold` once per row); then `Rebuild()`.
   - `Rebuild()` walks `_directory` once, builds `MemberRow` only for rows that pass `ContainsPrefolded(_foldedNames[i], _foldedQuery) || ContainsPrefolded(_foldedEmails[i], _foldedQuery)`, and writes them to `_assigned` (selected) or `_candidates` (not selected) in directory order (already sorted, so no sort and no `Fold` in `Rebuild`). `Assigned` / `Candidates` return the cached lists. Call `Rebuild()` from `Add` and `Remove` only when `_selected` really changed (the early `TooManyMembers` return stays untouched).
   - Remove `Rows(...)`. Row contents, the `MemberRow` constructor arguments, the disabled-member exclusion and the ordering rule (ordinal compare of folded display names) stay identical.
4. `ChannelManagerPicker.cs`: add `string[] _foldedNames` / `_foldedEmails` filled together with `_members` by one private `SetMembers(IReadOnlyList<OrganizationMemberSnapshot>)` (used at both `_members =` sites); `Refilter` computes `VietnameseText.FoldQuery(this.Query)` once and keeps the member when `ContainsPrefolded(_foldedNames[i], q) || ContainsPrefolded(_foldedEmails[i], q)`, then keeps the existing `OrderBy(static m => m.DisplayName, StringComparer.CurrentCultureIgnoreCase)`. The arrays must always be the same length as `_members` (empty when the load failed), because `OpenAsync` calls `Refilter` before the members load.
5. `VietnameseText.cs`: delete `ContainsFolded` (no production caller remains). `Fold`, `FoldQuery`, `ContainsPrefolded` stay.
6. `PermissionSet.cs`: delete `IsEmpty`. Do not touch any other member.
7. Tests (xUnit, explicit types, no `var`, `this.` on instance members, 2-line header on new files; nothing is weakened or skipped):
   - `DataRequestsScreenTests`: `Refresh_UnchangedStatuses_DoesNotRefetchMemberDirectory` (`LoadAsync` once, then `RefreshAsync` three times with an unchanged `Running` item: `client.Received(1).ListMembersForAdminAsync(...)`); `Refresh_StatusChanged_RefetchesMemberDirectory` (item goes `Running` to `Completed` between two calls: received twice, and `SubjectName` follows the new directory); `Refresh_BeforeNamesLoaded_FetchesThem` (first call is `RefreshAsync`: received once and `SubjectName` resolves); `Load_AlwaysRefetchesMemberDirectory` (two `LoadAsync` calls: received twice).
   - `OrganizationUnitMembersScreenTests`: `Query_Cleared_RestoresFullLists` (set a query, then `string.Empty`: `Assigned` and `Candidates` equal the unfiltered split); `Add_MovesRowFromCandidatesToAssigned_KeepingNameOrder` (directory of three active members whose accented names sort differently from raw ordinal, e.g. "Đỗ Dũng", "Dương An", "Bùi Bình": after `Add`, `Assigned` and `Candidates` are in folded-name order); `AssignedAndCandidates_ReturnSameInstanceUntilStateChanges` (`Assert.Same(screen.Assigned, screen.Assigned)` and same for `Candidates`, then `Assert.NotSame` after `Remove`); existing `Search_IsUnaccented`, `Load_SplitsAssignedAndCandidates_ExcludingDisabled` pass unedited.
   - `ChannelManagerPickerTests`: `SetQuery_ThenClear_RestoresAllMembersInNameOrder` (query to one member, then empty: `Filtered` holds all active members, ordered by `OrderBy(CurrentCultureIgnoreCase)`); `OpenAsync_BeforeMembersLoad_FiltersWithoutThrowing` (picker whose `ListOrganizationMembersAsync` is slow or failing: `Filtered` is empty and no exception); existing accent and email tests pass unedited.
   - `VietnameseTextTests`: change `ContainsPrefolded_MatchesContainsFolded` so the oracle is a private static `Reference(string? haystack, string? query)` in the test class that returns `Fold(query).Trim()` empty or `Fold(haystack).Contains(...)` exactly as the deleted method did; rename it `ContainsPrefolded_MatchesReferenceImplementation`; inline data unchanged.
   - `PortalRenderPathStructureTests` (add, same style as the existing facts): `UnitMembersScreen_DoesNotFoldOrSortPerAccess` (the `Assigned` / `Candidates` members and `Rebuild` contain none of `Fold(`, `Sort(`, `OrderBy(`, `ContainsFolded(`, `Where(`; the file contains `FoldQuery(` and `ContainsPrefolded(`); `ChannelManagerPicker_RefilterUsesPrefoldedHelpers` (file has `FoldQuery(` and `ContainsPrefolded(`, not `ContainsFolded(`); `VietnameseText_HasNoUnusedContainsFolded` (file text lacks `ContainsFolded(`); `DataRequestsPage_PollRefreshesWithoutReloadingNames` (text of `DataRequests.razor` from `private async Task PollAsync` to the end contains `RefreshAsync(` and not `LoadAsync(`); `PermissionSet_HasNoUnreferencedIsEmpty` (`PermissionSet.cs` lacks `IsEmpty`).

## Constraints

- Skills: `admin-portal`, `csharp-aot`, `testing`, `review-gates`, `do-not-do`. Read `admin-portal` "Session rules" first: the portal stores no password or message text in browser storage; nothing in this prompt adds storage, logging, JS interop, an `HttpClient` or any HTTP endpoint; no TOFU in the browser.
- No new wire packet, no contract edit, no default interface member, no schema change. `WireProtocol.Version` is untouched.
- C# 14 / Native AOT discipline in the touched files: 2-line PPN Systems Apache-2.0 header on new files, explicit types (no `var` in C#; existing `.razor` `var` is left as is), `this.` on instance members where the file already does, XML docs on every public member (`GenerateDocumentationFile`), no `Nx` type prefix, IDE0005 / IDE0051 / IDE0052 / IDE0060 / CA1812 stay errors (remove a `using` the moment it becomes unused, e.g. `System.Linq` if nothing else uses it).
- Plausible wrong fix 1: dropping the name fetch from the poll entirely, or caching names for the page lifetime. Wrong: when an erasure completes the portal would keep showing the erased subject's name until a manual reload; the status-change trigger in task 1 is what preserves today's behaviour.
- Plausible wrong fix 2: moving the filter into the Razor page or memoising in the page. Wrong: rules and caches live in the view model (`Nx.Web.ViewModels` has no Blazor).
- Plausible wrong fix 3: keeping `ContainsFolded` "because tests use it". Its only reader is the oracle in `VietnameseTextTests`; the oracle moves into the test.
- Do not add or edit any per-file line-count cap or pin (owner decision, prompt 215); every new guard here is structural text/behaviour.
- Executors have no Docker; this prompt needs none. Never use `Nx.sln`; run builds and tests one at a time.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change. Use `git merge origin/master` if the branch falls behind.

## Definition of done

- [ ] After `LoadAsync` plus three `RefreshAsync` calls with an unchanged `Running` request, the substitute `IIdentitySocketClient` has received exactly one `ListMembersForAdminAsync` (`DataRequestsScreenTests.Refresh_UnchangedStatuses_DoesNotRefetchMemberDirectory`).
- [ ] When a request moves `Running` to `Completed`, `RefreshAsync` fetches the directory again (`Refresh_StatusChanged_RefetchesMemberDirectory`), `LoadAsync` always does (`Load_AlwaysRefetchesMemberDirectory`), and a `RefreshAsync` before any successful names load fetches them (`Refresh_BeforeNamesLoaded_FetchesThem`).
- [ ] `DataRequests.razor` `PollAsync` calls `RefreshAsync` and no `LoadAsync` (`PortalRenderPathStructureTests.DataRequestsPage_PollRefreshesWithoutReloadingNames`).
- [ ] `OrganizationUnitMembersScreen.Assigned` and `.Candidates` return the same list instance on repeated reads (`AssignedAndCandidates_ReturnSameInstanceUntilStateChanges`), keep folded-name order after `Add` (`Add_MovesRowFromCandidatesToAssigned_KeepingNameOrder`), and the file has no `Fold(`, `Sort(`, `OrderBy(`, `ContainsFolded(` or `Where(` in those members (`UnitMembersScreen_DoesNotFoldOrSortPerAccess`).
- [ ] `ChannelManagerPicker.Refilter` folds the query once and uses `ContainsPrefolded` (`ChannelManagerPicker_RefilterUsesPrefoldedHelpers`); `OpenAsync` before the members load yields an empty `Filtered` without throwing (`OpenAsync_BeforeMembersLoad_FiltersWithoutThrowing`).
- [ ] `VietnameseText.ContainsFolded` and `PermissionSet.IsEmpty` no longer exist anywhere in the repository (`VietnameseText_HasNoUnusedContainsFolded`, `PermissionSet_HasNoUnreferencedIsEmpty`), and `VietnameseTextTests.ContainsPrefolded_MatchesReferenceImplementation` passes on all 11 inline rows.
- [ ] All existing tests of the touched screens pass unedited, except the one renamed oracle test.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel; target .csproj files, never Nx.sln.
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

If `Nx.Web` fails to build on a clone whose git object format SourceLink cannot read, add `-p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false` (see `admin-portal`). The Playwright `smoke.mjs` needs a real host and PostgreSQL and is not run by executors.

## Out of scope

- `OrganizationUnitMembersScreen.SelectedCount` (read only by `PortalLimitGuardTests.cs:33`, which asserts the 5000 cap): a test-only accessor, but deleting it forces rewriting a limit guard for no gain.
- A shared "owner slug" or other cross-project rule: `wasm/` cannot reference `server/`, and no contract carries it.
- `MembersScreen`, `OrganizationUnitsScreen`, `RoutingScreen`, `AuditLogScreen` (their member-list requests are one request per page load, not per item) and any Razor page other than `DataRequests.razor`.
- The portal's `UnitMembers.razor` markup; no virtualisation.
- Service worker, `_headers`, vault and session code.
- Any file under `ui/Nx.UI.Core`, `ui/Nx.UI.Storage`, `app/Nx.Shell/Services`, `tests/app` (prompt 282) or `server/Nx.Handlers`, `server/Nx.Application` chat (prompt 285).
