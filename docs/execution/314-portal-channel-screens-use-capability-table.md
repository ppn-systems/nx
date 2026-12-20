# 314 — Drive the admin portal channel-account screens from the capability table, not `ChannelKind` members

> **Owner requirement (binding):** OOP, DDD and SOLID. Platform differences live in `ChannelCapabilitiesTable`; the portal asks `ChannelCapabilitiesTable.For(kind).Linking` instead of comparing against a named `ChannelKind` member. A new platform needs one capability-table row, one presentation-table row and its own linking screen, and no edit to the row-action logic.
>
> **Coordinator decisions (binding):**
> - Dev phase; `WireProtocol.Version` stays 1. **No wire packet, DTO or opcode change**, no migration, no golden-manifest change.
> - Never write "Org" for Organization; no new project names with `Admin`/`Core`; no `Nx` type prefix; no new `partial` class; never add or pin a line-count or file-count test (non-vacuity and liveness assertions only).
> - No new analyzer suppressions. Never skip or weaken an existing test. The executor has no Docker: run only the `Verification` commands.
> - Prompt 313 runs in parallel and owns `server/`, `satellites/`, `ui/`, `app/`, `contracts/`: do not touch them, and do not touch `ChannelKindSwitchGuardTests.cs` or `ClientChannelKindGuardTests.cs`.

> **Type:** refactor
> **Scope:** `wasm/Nx.Web.ViewModels` (channel screens), `wasm/Nx.Web` (`Channels.razor`, resx), `tests/wasm/Nx.Web.Tests`, and the shared `ChannelKind` architecture scanner.
> **Depends on:** 301, 306, 312 (all merged: capability table, client presentation table, shared scanner).
> **Branch:** `refactor/314-portal-channel-screens-use-capability-table`
> **Commit read:** current `origin/master` (includes 301-312). If master moved, re-run each quoted `grep` before editing.
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/ChannelPresentationTable.cs` (new)
> - `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs`
> - `wasm/Nx.Web.ViewModels/Screens/FacebookPageConnectFlow.cs`
> - `wasm/Nx.Web/Pages/Channels.razor`
> - `wasm/Nx.Web/Resources/Strings.resx`
> - `wasm/Nx.Web/Resources/Strings.en.resx`
> - `tests/wasm/Nx.Web.Tests/ChannelLinkingSelectionTests.cs` (new)
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindUsageScanner.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalChannelKindGuardTests.cs` (new)

## Context

Prompts 301/306 put per-platform behaviour (`Recall`, `Attachments`, `Linking`) in `ChannelCapabilitiesTable` and made the Avalonia client read it; 312 made the architecture guard for `server/` complete and non-vacuous. The admin portal still decides which row action and which linking dialog to offer by comparing `row.Kind` with `ChannelKind.ZaloPersonal` / `ChannelKind.FacebookPage`, in four static methods, one flow class and three places in `Channels.razor`. All of these sit outside every current guard root (`wasm/` is not scanned). This prompt converts them to `ChannelCapabilitiesTable.For(kind).Linking` (QR flow for `AccountLinking.QrLogin`, page-token flow for `AccountLinking.AccessToken`, nothing for `None`), moves the only remaining platform names (the human-readable kind label) into one portal presentation table, and extends the shared scanner and a new guard to `wasm/` (including `.razor`) so a regression fails the build.

## Findings

- Verified: `ChannelAccountsScreen.CanReconnect` is `row.Kind == ChannelKind.ZaloPersonal && row.State == ChannelAccountState.Degraded` — `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs:123`.
- Verified: `CanUpdateToken` is `row.Kind == ChannelKind.FacebookPage` — `ChannelAccountsScreen.cs:130`.
- Verified: `CanRelogin` (`:144`) and `NeedsUnavailableRelogin` (`:153`) both start with `row.Kind == ChannelKind.ZaloPersonal && row.State is NeedsRelogin or Disabled`, and `CanRelogin` also requires `ChannelClientCapabilities.ZaloRelogin` (`client/Nx.Socket/Omnichannel/ChannelAccounts.cs:33`, a server-readiness flag that is not a platform comparison and stays).
- Verified: `CanDisconnect` (`:133-137`) is state-only and names no kind; it stays unchanged.
- Verified: `FacebookPageConnectFlow.OpenUpdate` ignores any row that is not `ChannelKind.FacebookPage` — `wasm/Nx.Web.ViewModels/Screens/FacebookPageConnectFlow.cs:112`.
- Verified: `Channels.razor` names members three times: the kind label `row.Kind == ChannelKind.FacebookPage ? L["Channels_Kind_Messenger"] : L["Channels_Kind_Zalo"]` (`wasm/Nx.Web/Pages/Channels.razor:44`, so an unknown kind is shown as "Zalo"), the token-rejected hint `row.Kind == ChannelKind.FacebookPage && row.State == ChannelAccountState.NeedsRelogin` (`:78`), and the disconnect note `pending.Kind == ChannelKind.FacebookPage` (`:146`). A grep of `ChannelKind` under `wasm/` finds only these three files; `Nx.Web.ViewModels/Screens/ZaloLoginFlow.cs` and the other screens do not name a member.
- Verified: `ChannelCapabilitiesTable.For(kind)` returns a non-null row and, for an undefined kind, `ChannelCapabilities.Unsupported(kind)` with `Linking == AccountLinking.None` — `contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilitiesTable.cs:50-55`, `ChannelCapabilities.cs` (`Unsupported`). `AccountLinking` is `None = 0`, `QrLogin = 1` (agent scans a QR code, a connector session holds the login), `AccessToken = 2` (stored token, no connector session) — `contracts/Nx.Contracts.Omnichannel/Capabilities/AccountLinking.cs`.
- Verified: `Nx.Web.ViewModels` already compiles against `Nx.Contracts.Omnichannel` through `Nx.Socket` (`wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj` references only `client/Nx.Socket`, which references `contracts/Nx.Contracts.Omnichannel`; the screen already imports `Nx.Contracts.Omnichannel`, `ChannelAccountsScreen.cs:10`). No new project reference is needed.
- Verified: the shell never offers "reconnect" for Facebook: `CanReconnect_FacebookDegraded_IsFalse`, `CanUpdateToken_OnlyFacebook`, `CanRelogin_FollowsCapabilityFlag` (including the Facebook `NeedsRelogin` row) in `tests/wasm/Nx.Web.Tests/ChannelAccountsScreenTests.cs:175-185,604-613`. These tests must keep passing unchanged.
- Verified: the client already has the model to copy: `ui/Nx.UI.Core/Channels/ChannelPresentationTable.cs` (one explicit table, `For(kind)` returns a neutral row for an undefined kind). `wasm/` must not reference `ui/`, so the portal gets its own small table.
- Verified: `ChannelKindUsageScanner` (`tests/architecture/Nx.Architecture.Tests/ChannelKindUsageScanner.cs`) has `HasComparison`, `EnumerateSourceFiles(params string[] relativeRoots)` (only `*.cs`, excludes `obj`/`bin`) and `Relative`. Razor markup is a plain-text file, so `HasComparison` already works on it; only the file enumeration is `*.cs`-only.
- Verified: the channel-account header buttons `#channels-add` (`Channels_AddZalo`) and `#channels-add-fb` (`Channels_AddFacebook`) at `Channels.razor:17-18` open the platform linking dialogs directly and compare nothing; they are the "linking screen" entry points and are not in scope.
- Suspected: no other portal file compares a `ChannelKind` (for example a `Kind` property compared as an integer or a string). Confirm with `grep -rnE "\.Kind\b" wasm --include=*.cs --include=*.razor` and `grep -rn "ChannelKind" wasm --include=*.cs --include=*.razor`; if a further file names a member, convert it the same way and add it to Declared paths in the PR description as a deviation (it is a blocker only if it is outside `wasm/`).

## Tasks

1. **Presentation table** — create `wasm/Nx.Web.ViewModels/Screens/ChannelPresentationTable.cs` (2-line PPN Systems Apache-2.0 header, explicit types, no `var`, `this.` on instance members, namespace `Nx.Web.ViewModels.Screens`):
   - `public sealed record ChannelPresentation(ChannelKind Kind, string KindLabelKey)`.
   - `public static class ChannelPresentationTable` with private static rows `s_zalo = new(ChannelKind.ZaloPersonal, "Channels_Kind_Zalo")` and `s_facebook = new(ChannelKind.FacebookPage, "Channels_Kind_Messenger")`, `private static readonly ChannelPresentation[] s_all = [s_zalo, s_facebook]`, `public static IReadOnlyList<ChannelPresentation> All => s_all`, a `public static ChannelPresentation Unknown { get; } = new(default, "Channels_Kind_Unknown")`, and `public static ChannelPresentation For(ChannelKind kind)` that loops `s_all` comparing `s_all[i].Kind == kind` (a variable comparison, not a member) and returns `Unknown` when no row matches. Explicit registration only, no reflection. Doc comment: this table and nothing else in `wasm/` names a `ChannelKind` member.
   - Add `Channels_Kind_Unknown` to `wasm/Nx.Web/Resources/Strings.resx` (`Kênh khác`) and `wasm/Nx.Web/Resources/Strings.en.resx` (`Other channel`), next to `Channels_Kind_Messenger` (`Strings.resx:189`, `Strings.en.resx:189`).
2. **`ChannelAccountsScreen` selects by linking** (`wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs`):
   - Add `public static AccountLinking LinkingOf(ChannelAccountSnapshot row)` (null-check, then `ChannelCapabilitiesTable.For(row.Kind).Linking`).
   - `CanReconnect` (`:123`): `LinkingOf(row) == AccountLinking.QrLogin && row.State == ChannelAccountState.Degraded` (only a connector-session platform has a session to reconnect; an access-token platform never does). Update its doc comment.
   - `CanUpdateToken` (`:130`): `LinkingOf(row) == AccountLinking.AccessToken`.
   - `CanRelogin` (`:144`) and `NeedsUnavailableRelogin` (`:153`): replace the kind comparison with `LinkingOf(row) == AccountLinking.QrLogin`; keep the state test and the `ChannelClientCapabilities.ZaloRelogin` term exactly as they are.
   - Add `public static bool ShowsTokenRejectedHint(ChannelAccountSnapshot row)` = `LinkingOf(row) == AccountLinking.AccessToken && row.State == ChannelAccountState.NeedsRelogin`, and `public static string? DisconnectNoteKey(ChannelAccountSnapshot row)` = `"Channels_Fb_Disconnect_Note"` when `LinkingOf(row) == AccountLinking.AccessToken`, else `null`. These replace the two razor member comparisons; keep the resource key names unchanged.
   - Do not touch `CanDisconnect`, `StateBadge`, `ReasonKey`, the poll, or any QR rule in the `admin-portal` skill.
3. **`FacebookPageConnectFlow.OpenUpdate`** (`wasm/Nx.Web.ViewModels/Screens/FacebookPageConnectFlow.cs:112`): `if (ChannelAccountsScreen.LinkingOf(row) != AccountLinking.AccessToken) { return; }`. Update the doc comment ("accounts that link by access token; other rows are ignored"). The flow keeps its no-storage / no-logging / no-JS-interop rule.
4. **`Channels.razor`** (`wasm/Nx.Web/Pages/Channels.razor`): line 44 becomes `@L[ChannelPresentationTable.For(row.Kind).KindLabelKey]`; line 78 becomes `@if (ChannelAccountsScreen.ShowsTokenRejectedHint(row))`; line 146 becomes `@if (ChannelAccountsScreen.DisconnectNoteKey(pending) is { } noteKey)` with the paragraph printing `@L[noteKey]`. Add `@using Nx.Web.ViewModels.Screens` only if the page does not already resolve `ChannelAccountsScreen` (it does today, line 3 injects it; mirror whatever namespace import makes that compile). The page must end up with no `ChannelKind.` text. Leave the header buttons and every `act-*` class unchanged (the Playwright smoke selects them).
5. **Shared scanner** (`tests/architecture/Nx.Architecture.Tests/ChannelKindUsageScanner.cs`): add `public static string[] EnumerateFiles(string searchPattern, params string[] relativeRoots)` with the same `obj`/`bin` exclusion; make `EnumerateSourceFiles` call it with `"*.cs"`. Add `public static string[] EnumeratePortalFiles()` returning the `*.cs` and `*.razor` files under `wasm/Nx.Web.ViewModels` and `wasm/Nx.Web`. No change to `HasComparison`.
6. **Portal guard** — create `tests/architecture/Nx.Architecture.Tests/PortalChannelKindGuardTests.cs` (`public sealed class PortalChannelKindGuardTests`, header, no `var`). Tests:
   - `Portal_DoesNotBranchOnChannelKind_OutsideThePresentationTable`: scan `EnumeratePortalFiles()`, assert non-empty and that the list contains `wasm/Nx.Web.ViewModels/Screens/ChannelAccountsScreen.cs` and `wasm/Nx.Web/Pages/Channels.razor` (by `Relative`), then assert no file other than the single allow-listed `wasm/Nx.Web.ViewModels/Screens/ChannelPresentationTable.cs` satisfies `HasComparison(File.ReadAllText(f))`.
   - `Portal_NamesNoPlatformMember_OutsideThePresentationTable`: use `string.Contains` for the two literal names `ChannelKind.ZaloPersonal` and `ChannelKind.FacebookPage` (no regex, no new partial class), as `ChannelKindSwitchGuardTests.OnlyTheCapabilityTable_NamesKindsAsLookupKeys_InContracts` does, over the same files, same allow-list. This catches uses `HasComparison` cannot see (for example `new ChannelAccountSnapshot(…, ChannelKind.ZaloPersonal, …)` in production code).
   - `AllowList_EntryIsLive`: the allow-listed file exists, `HasComparison` is true for it (the `For` loop is a variable comparison, so the live proof is that it still names both members; assert `Contains("ChannelKind.ZaloPersonal")` and `Contains("ChannelKind.FacebookPage")` instead) — fails when the table file is deleted or emptied.
   - `PresentationTable_CoversEveryCapabilityRow` (reference of `Nx.Contracts.Omnichannel` is already used by this test project; if `Nx.Web.ViewModels` is not referenced by the architecture project, assert via text instead: for each `ChannelKind` in `Enum.GetValues<ChannelKind>()` the table source contains `"ChannelKind." + kind` — this makes adding a platform fail until the presentation row exists). Do not add a project reference just for this.
   - Theory `Scanner_DetectsRazorShapes` with fixtures `@(row.Kind == ChannelKind.FacebookPage ? L["a"] : L["b"])`, `@if (row.Kind != ChannelKind.ZaloPersonal && x)`, `@if (pending.Kind is ChannelKind.FacebookPage)`, `@switch (row.Kind) { case ChannelKind.ZaloPersonal: break; }`, all expected `true`; and Theory `Scanner_IgnoresRazorNonComparisons` with `@using Nx.Contracts.Omnichannel`, `@L[ChannelPresentationTable.For(row.Kind).KindLabelKey]`, `new ChannelPresentation(ChannelKind.ZaloPersonal, "k")` expected `false`.
7. **Behaviour tests** — create `tests/wasm/Nx.Web.Tests/ChannelLinkingSelectionTests.cs` (`public sealed class ChannelLinkingSelectionTests`, uses `ChannelTestSupport.Account(name, state, kind: …)`):
   - `QrKind_SelectsQrFlow`: for `ChannelKind.ZaloPersonal` rows (`ChannelTestSupport.Account("Z", …)`): `LinkingOf == AccountLinking.QrLogin`; `CanRelogin` true for `NeedsRelogin` and `Disabled` (with the `ChannelClientCapabilities.ZaloRelogin` term, assert `Assert.Equal(ChannelClientCapabilities.ZaloRelogin, …)`); `CanReconnect` true only for `Degraded`; `CanUpdateToken` false; `ShowsTokenRejectedHint` false; `DisconnectNoteKey` null.
   - `AccessTokenKind_SelectsPageTokenFlow`: for `ChannelKind.FacebookPage` rows: `LinkingOf == AccountLinking.AccessToken`; `CanUpdateToken` true for `Active`, `NeedsRelogin` and `Disabled`; `CanRelogin` / `NeedsUnavailableRelogin` / `CanReconnect` false in every state; `ShowsTokenRejectedHint` true only for `NeedsRelogin`; `DisconnectNoteKey == "Channels_Fb_Disconnect_Note"`.
   - `UndefinedKind_OffersNoLinkingAction`: row with `kind: (ChannelKind)99` in every `ChannelAccountState` value: `LinkingOf == AccountLinking.None`; `CanRelogin`, `NeedsUnavailableRelogin`, `CanReconnect`, `CanUpdateToken`, `ShowsTokenRejectedHint` all false; `DisconnectNoteKey` null; `CanDisconnect` still follows state alone (true for `Active`, false for `Disabled`).
   - `FacebookPageConnectFlow_OpenUpdate_IgnoresAnUndefinedKindAndAZaloRow`: build the flow the same way `FacebookPageConnectFlowTests` does (`tests/wasm/Nx.Web.Tests/FacebookPageConnectFlowTests.cs`, copy its constructor setup), call `OpenUpdate` with a Zalo row and with a `(ChannelKind)99` row and assert `IsOpen` stays `false`; with the Facebook row (`ChannelTestSupport.Account("P", ChannelAccountState.Active, kind: ChannelKind.FacebookPage)`) assert `IsOpen` is `true` and `TargetAccountId == row.ChannelAccountId`.
   - `ChannelPresentationTable_NamesEveryCapabilityRow_AndFallsBackForUnknown`: for each `ChannelCapabilities` in `ChannelCapabilitiesTable.All`, `ChannelPresentationTable.For(row.Kind)` is not `Unknown` and has a non-empty key; `For((ChannelKind)99)` is `Unknown` with key `Channels_Kind_Unknown`; `For(ChannelKind.ZaloPersonal).KindLabelKey == "Channels_Kind_Zalo"` and `For(ChannelKind.FacebookPage).KindLabelKey == "Channels_Kind_Messenger"`.
   - Existing `ChannelAccountsScreenTests` and `FacebookPageConnectFlowTests` stay untouched and must pass.

## Constraints

- Skills to load: `admin-portal`, `omnichannel`, `csharp-aot`, `testing`, `do-not-do`, `review-gates`.
- The portal stores no password or message text in browser storage and adds no HTTP endpoint. This prompt touches no storage, JS interop, logging or network code. `FacebookPageConnectFlow` must still use no storage, logging or JS interop (the Page token is write-only), and the QR image rules in the `admin-portal` skill do not change.
- Plausible wrong fix 1: replacing `row.Kind == ChannelKind.ZaloPersonal` with a new `IsZalo(row)` / `IsFacebook(row)` helper or a `switch` on kind. That only hides the member name; the decision must come from `ChannelCapabilitiesTable.For(kind).Linking` so a new platform with `QrLogin` or `AccessToken` linking works with no portal edit.
- Plausible wrong fix 2: copying the capability data (for example "Facebook has no recall") into the presentation table. The presentation table holds display keys only; capability facts stay in `ChannelCapabilitiesTable`.
- Plausible wrong fix 3: reading `ChannelClientCapabilities.ZaloRelogin` as a platform test. It is a server-readiness flag and stays as an extra `&&` term on the QR path.
- Do not add a project reference from `Nx.Web.ViewModels` to `ui/` or `app/`, and do not add `Nalix.*` packages to `wasm/`.
- Do not add a new wire packet, a new `Nx.Socket` method or a new contracts type.
- Keep the guard's allow-list to the single presentation-table file; it is read by `AllowList_EntryIsLive`. Do not add the guard's own file or any `tests/` path to a scan root.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `grep -rnE "ChannelKind\.(ZaloPersonal|FacebookPage)" wasm --include=*.cs --include=*.razor` returns matches only in `wasm/Nx.Web.ViewModels/Screens/ChannelPresentationTable.cs`.
- [ ] `ChannelAccountsScreen.CanReconnect` is `true` for a `ZaloPersonal` row in `Degraded` and `false` for `FacebookPage` in every state and for `(ChannelKind)99` in every state (test `ChannelLinkingSelectionTests.QrKind_SelectsQrFlow`, `.AccessTokenKind_SelectsPageTokenFlow`, `.UndefinedKind_OffersNoLinkingAction`).
- [ ] `CanUpdateToken` is `true` for `FacebookPage` in `Active`, `NeedsRelogin` and `Disabled`, and `false` for `ZaloPersonal` and `(ChannelKind)99`.
- [ ] A `(ChannelKind)99` row offers no linking action: `CanRelogin`, `NeedsUnavailableRelogin`, `CanReconnect`, `CanUpdateToken`, `ShowsTokenRejectedHint` are `false` and `DisconnectNoteKey` is `null`; `CanDisconnect` still follows state.
- [ ] `FacebookPageConnectFlow.OpenUpdate` leaves `IsOpen == false` for a Zalo row and an undefined-kind row (test `FacebookPageConnectFlow_OpenUpdate_IgnoresAnUndefinedKindAndAZaloRow`).
- [ ] `ChannelPresentationTable.For((ChannelKind)99).KindLabelKey == "Channels_Kind_Unknown"` and the key exists in both `Strings.resx` and `Strings.en.resx`; an undefined kind is no longer labelled "Zalo".
- [ ] `PortalChannelKindGuardTests.Portal_DoesNotBranchOnChannelKind_OutsideThePresentationTable` scans a non-empty file set that includes `Channels.razor` and `ChannelAccountsScreen.cs`, and fails if a comparison such as `row.Kind == ChannelKind.FacebookPage` is reintroduced in any portal `*.cs` or `*.razor` file (proved by `Scanner_DetectsRazorShapes`); `AllowList_EntryIsLive` fails when the presentation table stops naming the two members.
- [ ] `PresentationTable_CoversEveryCapabilityRow` fails when a `ChannelKind` member exists without a presentation row.
- [ ] Existing `ChannelAccountsScreenTests`, `FacebookPageConnectFlowTests` and every other `Nx.Web.Tests` test pass unchanged.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel, and target .csproj files directly:
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
# On a clone whose git object format SourceLink cannot read, add: -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- The header "add" buttons (`#channels-add`, `#channels-add-fb`) and per-platform labels `Channels_AddZalo` / `Channels_AddFacebook`: a new platform still adds its own button with its linking dialog. Driving them from the tables is a later prompt.
- Recall and attachment display in the portal: the portal shows neither today (it has no conversation or message screens), so no capability read is added for them.
- `ZaloLoginFlow` and the QR rules, routing, manager picker, polling, resource-key mapping of `StateReason`.
- `server/`, `satellites/`, `ui/`, `app/`, `contracts/` (prompt 313), `ChannelKindSwitchGuardTests.cs`, `ClientChannelKindGuardTests.cs`, any wire contract, migration or golden manifest.
- Updating `.agents/skills/admin-portal/SKILL.md` prose; a follow-up docs pass can mention `ChannelPresentationTable`.
- A Playwright smoke change (`wasm/Nx.Web/e2e/smoke.mjs`); the DOM ids and `act-*` classes are unchanged.
