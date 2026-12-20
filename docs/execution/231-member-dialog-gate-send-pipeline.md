# 231 — Fold the six member-dialog request pipelines into one `MemberDialogGate.SendAsync`

> **Type:** refactor
> **Scope:** `wasm/view-models` (members page dialogs) with an architecture guard
> **Depends on:** none
> **Declared paths:**
> - `wasm/Nx.Web.ViewModels/Screens/MemberDialogGate.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberDialogOutcome.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberEditDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberEraseDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberExportDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberLockDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberPasswordResetDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberProvisionDialog.cs`
> - `wasm/Nx.Web.ViewModels/Screens/MemberRoleAssignmentDialog.cs`
> - `tests/wasm/Nx.Web.Tests/MemberDialogGateTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/PortalViewModelStructureTests.cs`

## Context

The members page (`wasm/Nx.Web.ViewModels/Screens/MembersScreen.cs`) owns one view model per dialog, all sharing one `MemberDialogGate` busy flag (`MembersScreen.cs:43-50`). Each of the six request-sending dialogs re-implements the same pipeline by hand: `gate.TryBegin()` -> clear `ErrorKey` -> `try { await client.X(...) }` -> `status != OpStatus.Ok` -> `ScreenErrors.ForStatus` (with at most one `Conflict` override) -> `catch (Exception ex) when (ScreenErrors.IsTransport(ex))` -> `ScreenErrors.Network` -> `finally { gate.End(); }`. That is about 25 duplicated lines per dialog (six copies); a seventh dialog or a fix to the pipeline (for example forgetting `End()` on a new early return, which already differs in `MemberPasswordResetDialog`) must be repeated six times. This is a Single-Responsibility / DRY cleanup: the gate already owns "who may send"; it should also own "send once, map the outcome". Behaviour stays identical; the portal stays admin-only and nothing new is stored in the browser (passwords stay cleared by the dialogs exactly where they are today).

## Findings

- Verified: the shared gate has only `IsBusy`, `TryBegin()`, `End()`; no send helper — `wasm/Nx.Web.ViewModels/Screens/MemberDialogGate.cs:14-43`.
- Verified: identical `TryBegin ... catch (Exception ex) when (ScreenErrors.IsTransport(ex)) { ErrorKey = ScreenErrors.Network } finally { End }` blocks in `MemberEditDialog.cs:64-95`, `MemberEraseDialog.cs:60-92`, `MemberExportDialog.cs:47-77`, `MemberLockDialog.cs:57-87`, `MemberPasswordResetDialog.cs:60-99`, `MemberProvisionDialog.cs:56-92`, `MemberRoleAssignmentDialog.cs:61-91`.
- Verified: the only per-dialog differences are (a) the client call, (b) an optional `Conflict` key: Edit `"MemberAdmin_Error_EmailInUse"` (`MemberEditDialog.cs:84`), Lock `"MemberAdmin_Error_LastOwner"` (`MemberLockDialog.cs:68`), Erase `"Dsr_Erase_Blocked_LegalHold"` (`MemberEraseDialog.cs:78`); others use plain `ScreenErrors.ForStatus`, (c) post-success work (replace row, close, reload), (d) Erase clears its draft in `finally` (`MemberEraseDialog.cs:88-89`), Reset clears passwords before the call (`MemberPasswordResetDialog.cs:75-76`) and checks mismatch after `TryBegin` but releases the gate itself (`MemberPasswordResetDialog.cs:64-71`), Provision calls `_reload` after the gate is released (`MemberProvisionDialog.cs:94`).
- Verified: `ScreenErrors.IsTransport` is used in 20 files under `wasm/Nx.Web.ViewModels/Screens` (grep `ScreenErrors.IsTransport`); this prompt touches only the member-dialog family, not the other screens.
- Verified: existing guard `PortalViewModelStructureTests` lists the member dialog files (`PortalViewModelStructureTests.cs:30-38`) and enumerates `Member*Dialog.cs` (`:158-164`); existing behaviour tests cover the members page (`tests/wasm/Nx.Web.Tests/MembersScreenTests.cs`, `MembersAdminScreenTests.cs`, `MemberExportDialogTests.cs`, `EraseMemberDraftTests.cs`).
- Suspected: other screens (Roles, OrganizationUnits, Routing, ...) repeat a similar pipeline but with different busy models. Not verified; out of scope.

## Tasks

1. Create `wasm/Nx.Web.ViewModels/Screens/MemberDialogOutcome.cs`: `public readonly record struct MemberDialogOutcome(bool Sent, string? ErrorKey)` with `public bool Succeeded => this.Sent && this.ErrorKey is null;` (2-line PPN header, XML docs, explicit types).
2. In `MemberDialogGate.cs` add `public async Task<MemberDialogOutcome> SendAsync(Func<IIdentitySocketClient, Task<OpStatus>> call, string? conflictKey = null, CancellationToken ct = default)` that: calls `TryBegin()` (returns `new MemberDialogOutcome(false, null)` when it returns null); `try` awaits `call(client)` with `ConfigureAwait(false)`; non-`Ok` status yields `ErrorKey = status == OpStatus.Conflict && conflictKey is not null ? conflictKey : ScreenErrors.ForStatus(status)`; `catch (Exception ex) when (ScreenErrors.IsTransport(ex))` yields `ScreenErrors.Network`; `finally { this.End(); }`. Also add `public bool IsAvailable` (`_client() is not null && !this.IsBusy`) for the reset-dialog pre-check.
3. Rewrite the `SubmitAsync`/`ConfirmAsync` bodies of the six dialogs to call `gate.SendAsync(...)`, set `this.ErrorKey = outcome.ErrorKey`, and run only their own post-success step. Tuple-returning calls adapt with `async c => (await c.CreateDataSubjectRequestAsync(...).ConfigureAwait(false)).Item1` style lambdas (use the deconstructed status; no behaviour change). Preserve exactly: Erase clears `this.Draft` in `finally` after the call; Reset clears `Password`/`PasswordRepeat` before the request and keeps "mismatch only when `gate.IsAvailable`" ordering (return false without error when unavailable, set `MemberAdmin_Error_Mismatch` without sending when mismatched); Provision clears `Draft.InitialPassword` before the call and calls `_reload` only after a successful send, outside the gate. Remove now-unused `using`s (IDE0005 is an error).
4. Add `tests/wasm/Nx.Web.Tests/MemberDialogGateTests.cs` (reuse existing fakes in `tests/wasm/Nx.Web.Tests`, e.g. the identity socket fake used by `MembersScreenTests`; look there before writing a new one). Tests: `SendAsync_Ok_ReturnsSucceededAndReleasesGate`; `SendAsync_Conflict_UsesConflictKeyWhenGiven_ElseGenericKey` (expect `"Error_Conflict"` without a key); `SendAsync_TransportException_ReturnsNetworkKeyAndReleasesGate` (client throws `IOException`; assert `ScreenErrors.Network` and `gate.IsBusy == false`); `SendAsync_Cancellation_Propagates_AndReleasesGate` (client throws `OperationCanceledException`; assert it propagates and `IsBusy == false`); `SendAsync_WhileBusy_DoesNotCallClient` (second call during an in-flight first returns `Sent == false`, client call count stays 1); `SendAsync_NoClient_ReturnsNotSent`.
5. In `PortalViewModelStructureTests.cs` add `MemberDialogs_ShareTheGatePipeline`: for every `Member*Dialog.cs` under `wasm/Nx.Web.ViewModels/Screens`, assert the source contains `SendAsync(` and contains none of `TryBegin(`, `IsTransport(`, `.End()`; and assert `MemberDialogGate.cs` contains exactly one `IsTransport(` and one `ScreenErrors.Network`. Also add `Screens/MemberDialogOutcome.cs` to `s_portalFiles`. This fails if a dialog re-grows its own try/catch/finally.
6. Run the existing members/dialog tests unchanged; they must still pass without edits (they are the behaviour lock for steps 3).

## Constraints

- `csharp-aot`, `testing`, `do-not-do`, `review-gates`: 2-line PPN header, explicit types (no `var`), `this.` on instance members, no `Nx`/`Core`/`Admin` type prefixes, no `Org` abbreviation, no reflection.
- Do not weaken, skip, or edit existing assertions in `MembersScreenTests`, `MembersAdminScreenTests`, `MemberExportDialogTests`, `EraseMemberDraftTests`; if one fails the refactor changed behaviour — fix the refactor.
- Wrong fix: moving the gate release out of `finally` or catching `OperationCanceledException` as a network error (`ScreenErrors.IsTransport` deliberately excludes it); also wrong: introducing a generic base class for dialogs (state differs per dialog) or touching the other screens.
- No browser storage, logging or `IJSRuntime` in the view models (`SessionCollaborators_UseNoBrowserStorageOrLogging` pattern); passwords/confirmation text stay cleared as today.
- No per-file line-count pins (owner decision); the guard is structural only.
- No wire/contract/localization/migration changes; no new partial files. Stay strictly inside `Declared paths`; any other required edit is a blocker issue.

## Definition of done

- [ ] `MemberDialogGate.SendAsync` is the only place under `wasm/Nx.Web.ViewModels/Screens/Member*` that references `ScreenErrors.IsTransport` and the `Network` key (guard test `MemberDialogs_ShareTheGatePipeline` passes).
- [ ] A client throwing `IOException` yields `ErrorKey == "Error_Network"` and `gate.IsBusy == false`; `OperationCanceledException` propagates and also frees the gate (`MemberDialogGateTests`).
- [ ] `Conflict` maps to `"MemberAdmin_Error_EmailInUse"` (edit), `"MemberAdmin_Error_LastOwner"` (lock), `"Dsr_Erase_Blocked_LegalHold"` (erase), and `"Error_Conflict"` elsewhere, verified by the unchanged existing members tests.
- [ ] A second `SendAsync` while one is in flight does not call the client (call count 1).
- [ ] Each of the six dialog files no longer contains `try`/`catch`/`finally` request plumbing, `TryBegin(` or `.End()`.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never in parallel:
dotnet build wasm/Nx.Web.ViewModels/Nx.Web.ViewModels.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The same pipeline in the other 13 screens (Roles, OrganizationUnits, Routing, ChannelAccounts, DataRequests, Sessions, ...); a follow-up can reuse `SendAsync`'s shape once proven.
- `client/Nx.Socket` / `client/Nx.Client.Sessions` changes, localization resources, wire contracts, `Program.cs`, razor components.
- Any line-count rule, any browser-storage change, any new packet.
