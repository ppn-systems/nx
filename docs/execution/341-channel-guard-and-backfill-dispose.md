# 341 — Close the multi-line ternary gap in the ChannelKind comparison scanner

> **Type:** test
> **Scope:** `tests/architecture` (shared `ChannelKindUsageScanner` and its fixtures). No production code, no schema, no wire change.
> **Depends on:** none
> **Declared paths:**
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindUsageScanner.cs`
> - `tests/architecture/Nx.Architecture.Tests/ChannelKindSwitchGuardTests.cs`

## Context

The review notes behind this prompt listed three scanner misses (`.Equals(...)`, ternary `? :`, `<`/`>`), one scan without a `NotEmpty` guard, a vacuous `Assert.NotNull(tail)`, and a `ZaloBackfillCoordinator` Request/Dispose race. Verified against master `8cf86c09`, almost all are already fixed (see Findings), so this prompt only closes the one remaining scanner gap: a ternary whose `:` arm starts a new line. Every guard that uses the scanner (`ChannelKindSwitchGuardTests`, `ChannelKindProductionGuardTests`, `PortalChannelKindGuardTests`) would stay blind to that shape, and the repository's formatting puts long ternaries on three lines. No migration; latest stays `0028` (`0029` belongs to PR #443).

## Findings

- Verified, ALREADY FIXED (do not touch): `.Equals(` before and after the member, `<`, `>`, `<=`, `>=`, `is`/`not`/`or`/`and`/`case`, `=>`, property patterns, casts and comparing calls are all detected — `tests/architecture/Nx.Architecture.Tests/ChannelKindUsageScanner.cs:14-17,86-146`. Fixtures lock each shape — `ChannelKindSwitchGuardTests.cs:165-188`.
- Verified, ALREADY FIXED: every scan asserts a non-empty file set. `ChannelKindSwitchGuardTests.cs:35-37,98-100,106-108` (`AssertScannedChannelKind` asserts `NotEmpty` and that a scanned file mentions `ChannelKind`), `ChannelKindProductionGuardTests.cs:67-68,87,106`, `PortalChannelKindGuardTests.cs` (`Assert.NotEmpty(files)` plus named-file `Contains`), `ZaloGroupReceiveStructureTests.cs:57,74,121`, `ZaloThreadTypeGuardTests.cs:21`. No scan was found without a guard.
- Verified, ALREADY FIXED: the allow-list is exactly `FacebookPageAccountService` (`ChannelKindSwitchGuardTests.cs:17-21`) and `FacebookPageAccountService` + `PostgresChannelAccountStore` for named platform members (`ChannelKindProductionGuardTests.cs:56-63`); Host and Handlers have no comparison allow-list (`ChannelKindSwitchGuardTests.cs:93-103`). No real violation exists in `server/Nx.Host` or `server/Nx.Handlers` (production named members there are only the two `Kind =>` overrides, `ZaloInboundHandler.cs:26`, `MessengerInboundHandler.cs:31`).
- Verified, ALREADY FIXED: `OmnichannelPermissionsChangedOnlyStructureTests` has no `Assert.NotNull(tail)` (grep over `tests/` finds none); `IOmnichannelWorkspaceSession_EventIsAbstract` asserts `IsAbstract` on both accessors (`OmnichannelPermissionsChangedOnlyStructureTests.cs:35-41`). Dropped.
- Verified, ALREADY FIXED: `ZaloBackfillCoordinator.Request` takes the token inside `try/catch (ObjectDisposedException)` before the compare-and-swap, rechecks `_disposed` after claiming the slot and releases it, and `DisposeAsync` sets the flag first — `satellites/Nx.Connector.Zalo/Runtime/ZaloBackfillCoordinator.cs:99-130,155-175`. Covered by `ZaloBackfillCoordinatorTests.Request_RacingDispose_NeverThrowsAndReleasesTheSlot` (`:295`) and `Request_AfterDispose_ReturnsFalse` (`:286`). Dropped.
- Verified, STILL OPEN: for `ChannelKind.X` preceded by `:`, the scanner treats it as a ternary arm only when the same line contains ` ? ` — `ChannelKindUsageScanner.cs:132-136` (`text.LastIndexOf('\n', index)` then `Contains(" ? ")`). A ternary laid out as
  ```
  ChannelKind k = flag
      ? other
      : ChannelKind.ZaloPersonal;
  ```
  puts `: ChannelKind.ZaloPersonal` on a line with no `?`, so `HasComparison` returns `false`. The `?`-before arm is caught (`:127`), the else-arm is not. The existing fixture `ChannelKindSwitchGuardTests.cs:177` only covers the single-line form.
- Verified: the property-pattern branch runs first for `:` (`ChannelKindUsageScanner.cs:129-131`, `IsPropertyPatternMember`), so a multi-line ternary inside an object initializer brace is already a (lucky) positive; the gap is ternaries outside braces, e.g. in a `return`, a variable initializer or call arguments.
- Verified: platform-specific satellites legitimately compare their own kind (`satellites/Nx.Connector.Messenger/Outbound/MessengerMessageSender.cs:100`, `satellites/Nx.Sidecar/Messenger/MessengerWebhookProcessor.cs:167`), so satellites must NOT be added to a comparison root.
- Suspected: none.

## Tasks

1. In `ChannelKindUsageScanner.cs`, replace the same-line check at `:132-136` with a new private method `IsTernaryElseArm(string before)`. It scans backwards from the end of `before` (which already ends with `:`), tracking bracket depth over `)`/`]`/`}` versus `(`/`[`/`{` exactly as `IsComparingCallArgument` does, and returns:
   - `true` on a depth-0 standalone `?` (a `?` that is not part of `??`, `?.`, `?[`, and not directly followed by `>`/`,`/`)` as in a nullable type `ChannelKind?`; require whitespace or line break on both sides);
   - `false` on a depth-0 `,` or `;`, or on an unmatched opener (`(`, `[`, `{`) — this keeps the named argument `Foo(flag ? a : b, kind: ChannelKind.X)` and `Foo(kind: ChannelKind.X)` negative.
   Call it from the `before.EndsWith(':')` branch instead of the line-based `Contains(" ? ")`. Keep `IsPropertyPatternMember` ahead of it. Do not change any other branch, `s_*` array or public signature.
2. In `ChannelKindSwitchGuardTests.cs`, add `[InlineData]` rows to `ChannelKindUsageScanner_DetectsEveryComparisonShape`:
   - `"ChannelKind k = flag\n    ? other\n    : ChannelKind.ZaloPersonal;"`
   - `"return flag\n    ? ChannelKind.ZaloPersonal\n    : ChannelKind.FacebookPage;"`
   - `"Foo(first,\n    flag\n    ? other\n    : ChannelKind.FacebookPage);"` (else-arm inside call parentheses, after an earlier argument)
   and rows to `ChannelKindUsageScanner_IgnoresPlainAssignments`:
   - `"Foo(flag ? 1 : 2, kind: ChannelKind.FacebookPage);"`
   - `"Foo(\n    first: 1,\n    kind: ChannelKind.FacebookPage);"`
   - `"ChannelKind? k = null;\nBar(kind: ChannelKind.ZaloPersonal);"`
   Use `\n` inside the string literals (the file is read with LF/CRLF-agnostic whitespace handling; the scanner trims, so both work).
3. Run the whole architecture project. If the hardened scanner now flags a real production file, fix that file by routing through `ChannelCapabilitiesTable.For(...)` / `ConversationOutboundPolicy` (add that file to Declared paths in the PR description as a deviation), never by extending an allow-list. If it flags a test double or a file outside the scanned roots, that is a bug in your detector: tighten the detector, not the roots.

## Constraints

- `testing`, `do-not-do`, `review-gates`, `csharp-aot` (2-line PPN Systems Apache-2.0 header kept, explicit types, no `var`, `this.` on instance members — the scanner is static so n/a).
- Owner rules: no per-file line-count pin or cap, no new constructor parameters/overloads, no default interface members, no new analyzer suppressions in production code (this prompt changes no production code); never write "Org" for Organization.
- Plausible wrong fix: widening the existing line check (for example "any `?` anywhere in the previous 200 characters"). That flags `kind: ChannelKind.X` named arguments after an unrelated ternary and would force allow-list entries. The depth-aware backwards scan above is the intended shape.
- Do not add satellites, contracts or `server/Nx.Host`/`server/Nx.Handlers` comparison roots to `ChannelKindProductionGuardTests` (Host/Handlers are already scanned by `ChannelKindSwitchGuardTests.HostAndHandlers_DoNotBranchOnChannelKind`; satellites legitimately name their own kind).
- Stay strictly inside Declared paths; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `ChannelKindUsageScanner.HasComparison("ChannelKind k = flag\n    ? other\n    : ChannelKind.ZaloPersonal;")` returns `true` (theory row passes), as do the other two new positive rows.
- [ ] `HasComparison("Foo(flag ? 1 : 2, kind: ChannelKind.FacebookPage);")` and the other two new negative rows return `false`; all pre-existing fixture rows still pass unchanged.
- [ ] `ChannelKindSwitchGuardTests.HostAndHandlers_DoNotBranchOnChannelKind`, `DomainAndApplication_DoNotBranchOnChannelKind_OutsideTheAllowList`, `ChannelKindProductionGuardTests.ProductionAssemblies_DoNotBranchOnChannelKind` and `PortalChannelKindGuardTests` pass with the allow-lists byte-for-byte unchanged (`FacebookPageAccountService`; `FacebookPageAccountService` + `PostgresChannelAccountStore`; `WorkspaceViewModel`).
- [ ] The architecture project exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially, never in parallel:
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Any change to `ZaloBackfillCoordinator`, its tests, or `OmnichannelPermissionsChangedOnlyStructureTests` (already correct on master).
- Changing allow-lists, adding comparison roots, comment/string stripping in the scanner, or detecting comparisons that name no `ChannelKind.` member (for example `a.Kind == b.Kind`).
- Any migration, wire contract, golden manifest or `WireProtocol.Version` change.
