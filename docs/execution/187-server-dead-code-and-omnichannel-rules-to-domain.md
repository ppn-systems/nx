# 187 — Delete verified-dead server members, move the pure quick-reply and tag-name rules into `Nx.Domain`, drop unused package references

> **Coordinator decisions (binding):**
> - Keep `Nalix.Network` in `Nx.Handlers` (AGENTS.md locks Nalix server packages there). Remove `Nalix.Framework` from Handlers and `Nalix.Codec` from Host only if every solution and the Native AOT publish still build.
> - Keep the test-only observation seams kept by prompt 113.
> - Never rebase: wherever this prompt says "rebase", merge origin/master instead.
> - 187 and 188 run in parallel with each other and with 182, 191, 192; stay out of their files. Never raise a budget (new budgets are fine); never write the abbreviation "Org"; no `Nx` type prefix.


> **Type:** refactor
> **Scope:** `server/Nx.Domain`, `server/Nx.Application` (omnichannel quick replies and tags, retention), `server/Nx.Abstractions` (retention), `server/Nx.Infrastructure` (`SqlEnumValues`), `server/Nx.Handlers` and `server/Nx.Host` (`.csproj` only), plus the tests that name the moved or deleted members
> **Depends on:** none. Merge-order notes: prompt 182 (`TagSessionService`, `ChannelContactMergeService`), prompt 183 (outbound pipeline) and prompt 185 (`SystemRoleCatalog`) are running; this prompt shares no file with them except one line in `TagService.cs` (Task 3) and the `QuickReplyService.cs` call sites (Task 3), both listed below. If either file changed on `origin/master` since this prompt was written, rebase and re-apply the single-line substitutions; do not rewrite their other content.
> **Branch:** `refactor/187-server-dead-code-and-omnichannel-rules-to-domain`
> **Migration:** none
> **Contracts:** none (no wire, opcode, `WireProtocol.Version` or golden-manifest change)
> **Declared paths:**
> - `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs` (delete the file)
> - `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRules.cs` (new)
> - `server/Nx.Domain/Omnichannel/Tags/TagRules.cs` (new)
> - `server/Nx.Application/Omnichannel/QuickReplies/QuickReplyService.cs` (call-site substitutions only, lines 150 and 290-294)
> - `server/Nx.Application/Omnichannel/Tags/TagService.cs` (one call-site substitution, line 96)
> - `server/Nx.Domain/Identity/OrganizationUnitRules.cs` (delete `IsOrganizationUnitSource` and the now-unused `ManagedSourcePrefix`)
> - `server/Nx.Infrastructure/Persistence/SqlEnumValues.cs` (delete four unused constants)
> - `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs` (move `IRetentionPolicyProvider` out)
> - `server/Nx.Abstractions/Persistence/Retention/IRetentionPolicyProvider.cs` (new, interface only)
> - `server/Nx.Application/Retention/IRetentionPolicyProvider.cs` (`git mv` to `GlobalRetentionPolicyProvider.cs`, content unchanged)
> - `server/Nx.Handlers/Nx.Handlers.csproj`, `server/Nx.Host/Nx.Host.csproj` (package references, build-gated)
> - `tests/server/Nx.Application.Tests/QuickReplyTemplateRendererTests.cs` (`git mv` to `QuickReplyRulesTests.cs`, drop two tests, retarget the rest)
> - `tests/server/Nx.Application.Tests/C2SBoundsDomainTieTests.cs` (lines 77, 78, 110, 111 and the `using` list only)
> - `docs/execution/187-server-dead-code-and-omnichannel-rules-to-domain.md`
>
> Not declared, do not edit: `ChatDomainPolicy.cs`, `RoomAuthorizer.cs`, `SystemRoleCatalog.cs`, `EffectivePermissionSet.cs`, `OmnichannelSql.cs`, `OutboundMessageService.cs`, `MessageActionService.cs`, `INotificationOutboxStore` and its implementations (prompts 182, 183, 185 own or sit next to them; their dead members are in "Deferred" below, not in this PR), `contracts/**`, `Directory.Packages.props`, `Directory.Build.props`, `Nx.sln`, and every test file not named above.

## Context

The owner asked for a DDD / SOLID / SRP review of `server/` with dead code deleted and surplus packages dropped. Investigation ran against `origin/master` @ `8fc28717`. The tree is already clean of dead types (prompt 113 removed the earlier ones), so this prompt only covers what a symbol-count scan plus manual reads still found: two production-dead public helpers, one dead domain predicate, four unused SQL enum constants, two package references the code never names, and one real layering smell: pure, store-free validation rules for quick replies and tag names live in `Nx.Application` (and the tag-name limits hide inside the quick-reply class), while every other bounded context keeps such rules in `Nx.Domain` (`ChatDomainPolicy`, `StorageDomainPolicy`, `IdentityValidationPolicy`, `OrganizationUnitRules`). `AGENTS.md` keeps `Nalix.*` packages in `Nx.Handlers` and `Nx.Host`; it does not require every one of them to be referenced.

## Findings

- Verified (Task 1): `QuickReplyTemplateRenderer.Render` and `QuickReplyTemplateRenderer.FirstName` have zero production callers. `git grep -nE "QuickReplyTemplateRenderer\.(Render|FirstName)" origin/master -- server satellites` returns nothing; the only callers are `tests/server/Nx.Application.Tests/QuickReplyTemplateRendererTests.cs:12-47`. The server stores raw quick-reply bodies and never expands variables. The four variable constants stay, because `TryValidate` and `IsKnown` use them.
- Verified (Task 2): `OrganizationUnitRules.IsOrganizationUnitSource` (`server/Nx.Domain/Identity/OrganizationUnitRules.cs:80`) is declared once and called nowhere in `server tests satellites`. `ManagedSourcePrefix` (`:17`) is read only by that method (`grep -n ManagedSourcePrefix` shows lines 17 and 81).
- Verified (Task 2): `SqlEnumValues.AuditActionPasswordSignInSucceeded` (`:34`), `DataSubjectRequestStatusBlocked` (`:95`), `DataSubjectRequestKindMemberErasure` (`:98`) and `DataSubjectRequestKindContactErasure` (`:99`) occur exactly once in the whole repository (their declaration). `git grep -nw` over `server tests satellites` confirms; the only other hit is prose in `docs/execution/158-...md`.
- Verified (Task 3): the pure rules sit in the wrong layer. `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs` has no store, logger or clock dependency (`using System; using System.Text;` only). Callers: `QuickReplyService.cs:150,290,292,293,294`, `TagService.cs:96` (tag name limits `TagNameMinLength`/`TagNameMaxLength` read from the quick-reply class), and the tests `C2SBoundsDomainTieTests.cs:77,78,110,111`.
- Verified (Task 4): `IRetentionPolicyProvider` is declared at the bottom of `server/Nx.Abstractions/Persistence/Retention/IRetentionStore.cs:80-86`, so one file holds two ports, and `server/Nx.Application/Retention/IRetentionPolicyProvider.cs` holds the class `GlobalRetentionPolicyProvider` (file name does not match the type).
- Verified (Task 5): no `using Nalix.Network...` or `using Nalix.Framework...` or `Nalix.Network.`/`Nalix.Framework.` qualified name exists anywhere in `server/Nx.Handlers` (`grep -rn "Nalix\.Network\|Nalix\.Framework" server/Nx.Handlers --include=*.cs` is empty), yet `server/Nx.Handlers/Nx.Handlers.csproj` lists `Nalix.Network` and `Nalix.Framework`. `server/Nx.Host` has no `Nalix.Codec` reference in any `.cs` file (`grep -rn "Nalix\.Codec" server/Nx.Host --include=*.cs` is empty) but lists `<PackageReference Include="Nalix.Codec" />`.
- Suspected, confirmed only by the build (Task 5): `Nalix.Runtime` flows `Nalix.Network` and `Nalix.Framework` transitively, so removing the direct references compiles. If a removal breaks the build, restore exactly that one reference and record it in the PR description; that is an acceptable outcome.

### Deferred (found, not in this PR)

| Item | Where | Why deferred |
|:--|:--|:--|
| `ChatDomainPolicy.IsWithinAuthorRecallWindow` (no caller anywhere) | `server/Nx.Domain/Chat/ChatDomainPolicy.cs:73` | File sits in the chat area prompt 182 edits. Delete after 182 merges. |
| `RoomAuthorizer.IsOverseeable` (only caller is the in-memory test double) | `server/Nx.Domain/Chat/RoomAuthorizer.cs:346` | Oversee code, prompt 182. The real rule lives in SQL; delete the predicate and the double's call together later. |
| `INotificationOutboxStore` + `PostgresNotificationOutboxStore` + `ChatSql.ListNotificationOutbox` (no production reference; the outbox is written by SQL in the send path and read by the FCM satellite through `IPushDeliveryStore`) | `server/Nx.Abstractions/Persistence/INotificationOutboxStore.cs`, `server/Nx.Infrastructure/Persistence/Chat/PostgresNotificationOutboxStore.cs` | Five test files read it as an observation seam, one of them (`MentionSendPathTests`) is prompt 182 territory. |

## Tasks

1. **Delete the two dead helpers.** In `QuickReplyTemplateRenderer.cs` (before it moves in Task 3) there is nothing to edit; instead carry only the live members into the new file. Do not carry `Render`, `FirstName`, or `using System.Text;`. In the test file drop `Render_ReplacesEveryVariable`, `FirstName_UsesLastWord` and `Render_LeavesUnbalancedAndUnknownBracesVerbatim`. Keep `TryValidate_ReportsUnknownVariable`, the `IsValidShortcut` theory and tests, and `StrayOpener_DoesNotHideLaterValidVariable`.
2. **Delete the dead domain predicate and SQL constants.**
   - `OrganizationUnitRules.cs`: delete `IsOrganizationUnitSource` (lines 79-81 including its XML summary) and `private const string ManagedSourcePrefix` (line 17). The three `ManagedSource*` constants and `ManagedSourceFor`/`KindFromManagedSource` stay.
   - `SqlEnumValues.cs`: delete the four constants named in Findings. Do not delete `StorageObjectStatus*` or the other `DataSubjectRequestStatus*`/`Kind*` constants (all referenced).
3. **Move the pure rules into the Domain.**
   - Create `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRules.cs`, `namespace Nx.Domain.Omnichannel.QuickReplies;`, `public static class QuickReplyRules`, with the 2-line header. Members, copied verbatim from the old class (including XML docs): constants `ContactName`, `ContactFirstName`, `AgentName`, `AccountName`, `ShortcutMinLength`, `ShortcutMaxLength`, `BodyMaxLength`, `MaxAttachments`; methods `TryValidate(string, out string?)`, `FoldShortcut(string?)`, `IsValidShortcut(string?)`, private `IsKnown`. Update the class summary to "Pure validation rules for quick-reply templates and shortcuts."
   - Create `server/Nx.Domain/Omnichannel/Tags/TagRules.cs`, `namespace Nx.Domain.Omnichannel.Tags;`, `public static class TagRules` with `public const int NameMinLength = 1;`, `public const int NameMaxLength = 40;` and `public static bool IsValidName(string trimmedName) => trimmedName.Length is >= NameMinLength and <= NameMaxLength;`.
   - Delete `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs` (`git rm`).
   - `QuickReplyService.cs`: add `using Nx.Domain.Omnichannel.QuickReplies;` if absent and replace `QuickReplyTemplateRenderer.` with `QuickReplyRules.` at lines 150, 290, 292, 293, 294 (substitution only).
   - `TagService.cs:96`: replace the condition with `if (!TagRules.IsValidName(trimmed))` and add `using Nx.Domain.Omnichannel.Tags;` if absent. Behaviour is identical (length 1..40 inclusive).
   - `C2SBoundsDomainTieTests.cs`: lines 77-78 use `QuickReplyRules.BodyMaxLength` / `QuickReplyRules.MaxAttachments`; line 110 uses `TagRules.NameMaxLength`; line 111 uses `QuickReplyRules.ShortcutMaxLength`; adjust `using` directives (remove `Nx.Application.Omnichannel` only if nothing else in the file needs it).
   - `git mv tests/server/Nx.Application.Tests/QuickReplyTemplateRendererTests.cs tests/server/Nx.Application.Tests/QuickReplyRulesTests.cs`, rename the class to `QuickReplyRulesTests`, retarget calls to `QuickReplyRules`, and add one test `TagRules_IsValidName_AcceptsBoundariesAndRejectsOutside` asserting `IsValidName("a")` and a 40-character name are true, `""` and a 41-character name are false.
4. **Give the retention provider port and implementation their own files.** Cut `IRetentionPolicyProvider` (with its XML summary and the `using`s it needs) from `IRetentionStore.cs` into `server/Nx.Abstractions/Persistence/Retention/IRetentionPolicyProvider.cs` (same namespace `Nx.Abstractions.Persistence.Retention`). `git mv server/Nx.Application/Retention/IRetentionPolicyProvider.cs server/Nx.Application/Retention/GlobalRetentionPolicyProvider.cs`, content unchanged.
5. **Drop surplus package references (build-gated).** Remove `<PackageReference Include="Nalix.Network" />` and `<PackageReference Include="Nalix.Framework" />` from `server/Nx.Handlers/Nx.Handlers.csproj`, and `<PackageReference Include="Nalix.Codec" />` from `server/Nx.Host/Nx.Host.csproj`. Build each project (Verification). For any removal that breaks a build, put that one line back and say so in the PR body. Do not touch `Directory.Packages.props` (the version entries stay; other projects use them).

## Constraints

- `do-not-do`, `csharp-aot`: 2-line PPN Systems Apache-2.0 header on every new file, explicit types (no `var`), `this.` on instance members, no `Nx`/`Nalix` type prefixes, never abbreviate "Organization", no reflection, no `System.Security.Cryptography` in `server/`.
- `Nx.Domain` stays dependency-free except `Nalix.Abstractions` and the `contracts/` enums (`LayerDependencyTests`); the new types use only `System`.
- Moving rules must not change behaviour: the constants keep their values (`ShortcutMaxLength` 32, `BodyMaxLength` 4000, `MaxAttachments` 5, tag name 1..40); `C2SBoundsDomainTieTests` is the guard that wire bounds still equal them.
- The plausible wrong fix: keeping a thin `QuickReplyTemplateRenderer` forwarding class "for compatibility". The product is in dev; delete it.
- Do not delete `ConnectionAuthThrottle.TrackedAccountCount`, `RoomTimelineDispatch.ActiveRoomCount`, `ResumeAdmissionGate.Admitted/Denied/PeakInFlight` (deliberate, test-pinned seams, see prompt 113 "Kept").
- Stay strictly inside `Declared paths`; any other required edit is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -nE "QuickReplyTemplateRenderer|IsOrganizationUnitSource|ManagedSourcePrefix|AuditActionPasswordSignInSucceeded|DataSubjectRequestStatusBlocked|DataSubjectRequestKindMemberErasure|DataSubjectRequestKindContactErasure" -- server tests satellites` returns zero hits.
- [ ] `server/Nx.Domain/Omnichannel/QuickReplies/QuickReplyRules.cs` and `server/Nx.Domain/Omnichannel/Tags/TagRules.cs` exist; `server/Nx.Application/Omnichannel/QuickReplyTemplateRenderer.cs` does not.
- [ ] `QuickReplyRulesTests` passes, including `TagRules_IsValidName_AcceptsBoundariesAndRejectsOutside`; `C2SBoundsDomainTieTests` passes unchanged in meaning (the four rows still assert the same numbers).
- [ ] `IRetentionStore.cs` declares only `IRetentionStore`; `IRetentionPolicyProvider` is in its own file; the Application file is named `GlobalRetentionPolicyProvider.cs`.
- [ ] `Nx.Handlers.csproj` no longer lists `Nalix.Network` or `Nalix.Framework`, and `Nx.Host.csproj` no longer lists `Nalix.Codec`, unless a build proved one is required (then the PR body names it and why).
- [ ] No existing architecture budget changes (this prompt touches none, and none may be raised); `LayerDependencyTests` and `NamingTests` pass unmodified.
- [ ] All `Verification` commands exit `0` with `0 Warning(s), 0 Error(s)` / all tests passed.

## Verification

```pwsh
# Run sequentially, never in parallel, never against Nx.sln:
dotnet build server/Nx.Domain/Nx.Domain.csproj -c Release
dotnet build server/Nx.Abstractions/Nx.Abstractions.csproj -c Release
dotnet build server/Nx.Application/Nx.Application.csproj -c Release
dotnet build server/Nx.Infrastructure/Nx.Infrastructure.csproj -c Release
dotnet build server/Nx.Handlers/Nx.Handlers.csproj -c Release
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
git grep -nE "QuickReplyTemplateRenderer|IsOrganizationUnitSource|ManagedSourcePrefix" -- server tests satellites
```

(Integration tests that need Docker/Testcontainers may be skipped locally; CI runs them.)

## Out of scope

- Any change to packets, opcodes, `contracts/**` or the wire manifest.
- The "Deferred" table items, and the test-only port members already kept by prompt 113.
- Moving the other public limit constants (`TagService.MaxActiveTags`, `InboxService.MaxMergeSources`, `RetentionPurgeService.*`, ...) out of Application services; they are referenced by wire-bound tests and by files that prompts 182/183 edit.
- `OutboundMessageService.MaxBodyLength` (4000) duplicating `QuickReplyRules.BodyMaxLength`: prompt 183 owns that file.
