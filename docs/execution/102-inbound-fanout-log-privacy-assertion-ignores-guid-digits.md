# 102 — Make the "no phone in the log" assertions deterministic: assert the fixture values and stop counting digits inside GUIDs

> **Type:** fix (tests only)
> **Scope:** `tests/server`: the inbound fan-out log-privacy assertions in `Nx.Host.Tests` and `Nx.Application.Tests`, plus one string-only shared helper in `Nx.Server.TestDoubles`. No production, contract, wire, migration, package or project-reference change.
> **Depends on:** none. Reads `origin/master` at `f9fe159`.
> **Branch:** `fix/102-inbound-fanout-log-privacy-assertion-ignores-guid-digits`
> **Migration:** none
> **Declared paths:**
> - `tests/server/Nx.Server.TestDoubles/LogPrivacy.cs` (new)
> - `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`
> - `tests/server/Nx.Host.Tests/LogPrivacyTests.cs` (new)
> - `tests/server/Nx.Application.Tests/InboundMessageFanOutTests.cs`
> - `docs/execution/102-inbound-fanout-log-privacy-assertion-ignores-guid-digits.md`
>
> Production files may be edited temporarily only for the sabotage proof in "Definition of done" and must be reverted before the commit (`git diff --stat origin/master -- server satellites contracts app ui` must be empty).

## Context

`InboundEventProcessorTests.Process_FanOutFailures_LogWarningsWithoutMessageTextNamesOrPhones` is flaky: it asserts `Assert.DoesNotMatch(\d{9,}, entry.Message)` on a log line that contains two random UUIDv7 values (organization id and conversation id). The last group of a UUIDv7 is 12 random hex characters, so a run of 9 or more decimal digits appears in it by chance a few percent of the time, and the test fails with no phone in the log. Four independent executor sessions hit this. The intent is "no phone number, customer name or message text is logged" (`do-not-do`: no contact PII in logs; `testing`: log privacy is tested and tests are deterministic). The fix keeps that intent and removes the dependence on random ids. Production logging is correct and must not change.

## Findings

Read from `origin/master` at `f9fe159`.

- Verified: the flaky test is a theory with three stages `route`, `publish`, `contact` — `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs:308-312`. It asserts exactly one warning (`:327-328`), `DoesNotContain(SecretText)` (`:329`), `DoesNotContain("Khách Hàng")` (`:330`) and the flaky `Assert.DoesNotMatch(new Regex(@"\d{9,}", ...), entry.Message)` on the unmodified message (`:331`), then checks no store argument contains `SecretText` (`:332-334`).
- Verified: the log line is `"Omnichannel inbound fan-out failed OrganizationId={OrganizationId}, ConversationId={ConversationId}, Stage={Stage}."`, with both ids typed `Guid` (formatted lowercase `D`, 8-4-4-4-12), EventId `2241` — `server/Nx.Application/Omnichannel/Inbound/InboundFanOutLogging.cs:12-18`; called with `organizationId.Value`, `result.ConversationId` — `server/Nx.Application/Omnichannel/Inbound/InboundMessageFanOut.cs:80`. The ids in the test are random per instance: `_org = OrganizationId.NewVersion7()` (`InboundEventProcessorTests.cs:33`) and `_conversationId = Guid.CreateVersion7()` (`:44`). This matches the CI excerpt `…b-5bd9-75f2-b46c-21a942998787`: the last group `21a942998787` contains `942998787`, nine consecutive digits after the letter `a`.
- Verified: fixtures of this test. Secret text `"secret customer text"` (`:34`, put in the payload body `:418`, message body `:388`, preview `:394`), contact name `"Khách Hàng"` (`:378`, `:394`, `:418`). There is NO phone fixture at all: `ContactProfile.Phone` (`server/Nx.Domain/Omnichannel/Inbox/ContactProfile.cs`, property `Phone`, doc says it "must never be logged") is left at its default empty string at `:378`, and `ZaloInboundPayload` carries no phone. So today the "phones" half of the test name is only asserted by the digit-run regex; a logged phone would be caught only by accident of that regex. The new test must put a real synthetic phone into the arranged data (`do-not-do`: synthetic fixtures only).
- Verified: only decimal digits inside a GUID's last group can form a 9+ run. Hyphens break digit runs, group 1 is 8 characters, groups 2-4 are 4. In UUIDv7 the last group is 12 random hex characters (.NET `Guid.CreateVersion7` randomises everything after the 48-bit timestamp, version and variant bits).
- Verified: other hits of the same pattern across `tests/**` (searched `\d{`, `[0-9]{`, `IsDigit`, `DoesNotMatch`, `Regex` in the whole tests tree; the only digit-run hits are these two):
  1. `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs:331` — flaky, unfiltered `entry.Message`.
  2. `tests/server/Nx.Application.Tests/InboundMessageFanOutTests.cs:154` — same regex, but the message is first stripped of `this._org.Value.ToString()` and `this._conversationId.ToString()` (`:154`), so it is not flaky today. It is the same design weakness (it strips known ids instead of any GUID, asserts no phone fixture: `ContactName` is asserted at `:153` but there is no phone fixture either, `:219`, `:232`) and is migrated to the shared helper so the two copies cannot diverge.
  Other `DoesNotMatch`/regex hits are unrelated (`OmnichannelInboundWorkerStructureTests.cs:115` type-name check, `ChannelManagerAssetsTests.cs:48` and `CspGuardTests.cs:45` HTML/CSS checks, `ChatSendPathIntegrationTests.cs:697` an id-shape check that wants a GUID, `BaselineSchemaMigrationTests.cs:252` SQL text). No other test inspects log text for digit runs.
- Verified: no shared place for a log assertion exists. The Host tests have `Nx.Host.Tests.Realtime.RecordingLogger` (`tests/server/Nx.Host.Tests/Realtime/RecordingLogger.cs:15`, `internal`) and `RealtimeHelpers`; `Nx.Application.Tests` has three private copy-pasted `CapturingLogger` classes (`InboundMessageFanOutTests.cs:243`, `TagConversationPublishTests.cs:359`, `ConversationSummaryPublishingTests.cs:166`). Both test projects already reference `tests/server/Nx.Server.TestDoubles` (`Nx.Host.Tests.csproj`, `Nx.Application.Tests.csproj`), whose namespace is `Nx.Server.TestDoubles` and which has no `xunit` reference (`Nx.Server.TestDoubles.csproj` lists only `Nalix.Codec`, `Nalix.Environment` and project references). Therefore the shared helper must be a pure string function (no `Xunit.Assert` inside it) and no csproj changes are allowed or needed.
- Verified (estimate, derived by reasoning, not measured): per GUID, P(at least 9 consecutive decimal digits among 12 uniform hex characters) = P(first 9 are digits) + 3 x P(prior char is a letter) x P(next 9 digits) = p^9 x (1 + 3 x 0.375) with p = 10/16 = 0.625, so about 0.0146 x 2.125 = **3.1 %** per GUID. The all-12-digits case (0.625^12 = 0.35 %) is only a small part of it; the dominant case is a 9-, 10- or 11-digit run. The log line has two GUIDs, so about 6.1 % per execution of one theory case, and with three theory cases about **17 % of full runs of this theory fail**. That is consistent with four sessions hitting it. Only the last group can hold a 9-digit run: hyphens break runs, so groups cannot combine.
- Suspected: none that matter. (The 32-hex "N" form is not logged today, but the helper strips it too so a future change of the id format does not reintroduce the flake.)

## Tasks

1. **New `tests/server/Nx.Server.TestDoubles/LogPrivacy.cs`** (`public static class LogPrivacy`, namespace `Nx.Server.TestDoubles`, two-line PPN Systems Apache-2.0 header, English XML docs on every public member, explicit types and no `var`, `Regex` with an explicit `TimeSpan.FromSeconds(1)` match timeout, `CultureInfo.InvariantCulture` where formatting applies; no Xunit, no new package or project reference):
   - `public static string StripIdentifiers(string text)`: `ArgumentNullException.ThrowIfNull`; replace every canonical GUID (case-insensitive, not adjacent to another hex character: lookarounds `(?<![0-9a-fA-F])[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}(?![0-9a-fA-F])`) and every 32-hex `N` form (`(?<![0-9a-fA-F])[0-9a-fA-F]{32}(?![0-9a-fA-F])`) with the placeholder `"<id>"`. Replace with a placeholder, never with `string.Empty`, otherwise two digit runs around a removed id would join into a false positive.
   - `public static bool ContainsDigitRun(string text, int minimumLength)`: `true` when `StripIdentifiers(text)` contains `minimumLength` or more consecutive ASCII decimal digits; `ArgumentOutOfRangeException.ThrowIfLessThan(minimumLength, 1)`.
   - `public static string DigitsOnly(string text)`: only `0-9` characters of the input (used to also check the normalised form of a phone fixture).
2. **New `tests/server/Nx.Host.Tests/LogPrivacyTests.cs`** (`public sealed class LogPrivacyTests`, namespace `Nx.Host.Tests`, deterministic, no sleeps, no random ids) — the regression tests that fail without the fix:
   - `ContainsDigitRun_AllDigitGuid_IsFalse`: the text `"OrganizationId=00000000-0000-7000-8000-123456789012, ConversationId=00000000-0000-7000-8000-000000000000, Stage=route."` with `minimumLength: 9` returns `false`. (Pins the exact flake: the last group is 12 decimal digits.)
   - `ContainsDigitRun_NineDigitRunInsideTheLastGroupOfARandomLookingGuid_IsFalse`: text containing `b5bd9-75f2-b46c-21a942998787` embedded in a full canonical GUID `0197aaaa-5bd9-75f2-b46c-21a942998787` returns `false` (the CI excerpt shape).
   - `ContainsDigitRun_UpperCaseAndNFormGuid_IsFalse`: `"00000000-0000-7000-8000-123456789012".ToUpperInvariant()` and the 32-digit `"00000000000070008000123456789012"` each return `false`.
   - `ContainsDigitRun_PhoneNextToAGuid_IsTrue`: `"Stage=route 0900000123 OrganizationId=00000000-0000-7000-8000-123456789012"` returns `true` (a phone outside a GUID is still detected), and `"call +84 900 000 123"` is `false` for `minimumLength: 9` only because of the spaces, so also assert `ContainsDigitRun(LogPrivacy.DigitsOnly("call +84 900 000 123"), 9)` is `true` (documents why the fixture is also checked in digits-only form).
   - `ContainsDigitRun_DigitsAroundARemovedGuid_DoNotJoin`: `"1234 00000000-0000-7000-8000-123456789012 5678"` with `minimumLength: 8` returns `false` (the placeholder keeps runs apart).
   - `StripIdentifiers_NullText_Throws`: `Assert.Throws<ArgumentNullException>`.
3. **Edit `tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`** (keep the theory name, stages and the `Assert.Single` / `LogLevel.Warning` / store-argument assertions untouched; no test removed, skipped or weakened):
   - Add `private const string ContactName = "Khách Hàng";` and `private const string ContactPhone = "+84 900 000 123";` (synthetic number, `do-not-do`: no real phone numbers). Use `ContactName` where the literal `"Khách Hàng"` occurs in `ArrangeCreated` (`:378`, `:394`) and in the assertion (`:330`); leave the literal inside `Payload`/`RecallPayload` (`:418`, `:423`) as is or switch it to the constant, but do not change any other behaviour.
   - In `ArrangeCreated`, set `Phone = ContactPhone` on the `ContactProfile` (`:378`) and on nothing else, so the phone really flows through the data the failing `contact` stage publishes.
   - Replace the generic assertion at `:331` with: `Assert.DoesNotContain(ContactPhone, entry.Message, StringComparison.Ordinal);`, `Assert.DoesNotContain("900 000 123", entry.Message, StringComparison.Ordinal);` and `Assert.DoesNotContain("900000123", LogPrivacy.StripIdentifiers(entry.Message).Replace(" ", string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);` (do not compare `DigitsOnly` of the whole message: unrelated numbers would join), and keep a generic guard `Assert.False(LogPrivacy.ContainsDigitRun(entry.Message, 9), ...)` with a failure message that includes the stripped text. The three fixture-specific checks are the meaningful ones; the generic one only guards against some other phone.
   - Add `using Nx.Server.TestDoubles;` if absent; remove `using System.Text.RegularExpressions;` only if no other `Regex` use remains in the file (check with `git grep -n Regex tests/server/Nx.Host.Tests/InboundEventProcessorTests.cs`; warnings are errors, an unused using is an error under the repo analyzers).
4. **Edit `tests/server/Nx.Application.Tests/InboundMessageFanOutTests.cs`** (`PublishCommitted_FailureLog_CarriesOrganizationConversationStageAndNoText`, `:134-155`): keep every other assertion (EventId `2241`, same exception, organization id, conversation id and `Stage=` present) unchanged; add `private const string ContactPhone = "+84 900 000 123";`, set `Phone = ContactPhone` in the `ContactProfile` built at `:219`, add `Assert.DoesNotContain(ContactPhone, entry.Message, StringComparison.Ordinal)` and `Assert.DoesNotContain("900 000 123", ...)`, and replace line `:154` with `Assert.False(LogPrivacy.ContainsDigitRun(entry.Message, 9), ...)` (no more manual `.Replace(org).Replace(conversation)`). Remove `System.Text.RegularExpressions` using only if unused.
5. Do not touch `RecordingLogger`, the three `CapturingLogger` copies, or any production file.

## Constraints

- Tests only. Production logging stays as is; the plausible wrong fix is to change the log format, hide ids, or relax the digit count (for example `\d{12,}`): the first changes production, the others only lower the flake rate and leave the test equally blind to a logged phone. Another wrong fix is deleting the digit assertion or dropping the `contact` stage: forbidden (`testing`: tests are the only proof of log privacy; `review-gates`).
- No test may be skipped, deleted, renamed or have an assertion removed; the new assertions must be at least as strict for phones, names and text as the old ones and strictly stronger for the fixture phone.
- Deterministic (`testing` non-negotiables): no sleeps or `Task.Delay`, no wall clock, no retry-until-green, no fixed ports. Do not "fix" the flake by seeding or fixing the random ids; the assertion must be correct for any id.
- Conventions (`csharp-aot` Style table, `testing` Projects & naming): two-line Apache-2.0 header, no `var`, `this.` on instance members (not on fields), `_camelCase` fields, `const` PascalCase, braces always, `Method_State_Expectation` names without `Async` suffix, `Xunit.Assert` only, `sealed` classes, XML docs on public members of `Nx.Server.TestDoubles`, LF endings, no BOM. `TreatWarningsAsErrors` is on: no `#pragma`, no `NoWarn`.
- Do not add a project reference, a package reference or a new test project. `Nx.Server.TestDoubles` must stay free of `xunit`.
- Docker-gated integration tests (Testcontainers) run only on Ubuntu CI; the tests in this prompt need no Docker. If a Docker-gated test fails locally for lack of Docker, say so in the PR body and do not treat it as caused by this change.
- Stay inside `Declared paths`; any other required edit is a `blocked` issue.

## Definition of done

- [ ] `LogPrivacyTests` (six facts above) pass, including `ContainsDigitRun_AllDigitGuid_IsFalse` with the literal `00000000-0000-7000-8000-123456789012`.
- [ ] `InboundEventProcessorTests.Process_FanOutFailures_LogWarningsWithoutMessageTextNamesOrPhones` passes for `route`, `publish` and `contact`, and the arranged `ContactProfile.Phone` equals `"+84 900 000 123"` (so a logged phone is a real possibility, not a theoretical one).
- [ ] Flake proof: run that theory 50 times (`--no-build` loop, command below) with 0 failures. (At the old ~17 % per run the chance of 50 clean runs would be under 0.01 %.)
- [ ] **Sabotage proof**, stated in the PR body with the failing assertion text for each: with a temporary local edit of `server/Nx.Application/Omnichannel/Inbound/InboundFanOutLogging.cs` appending the literal `+84 900 000 123` to the message template, the Host theory fails for all three stages on the `ContactPhone` assertion and `PublishCommitted_FailureLog_CarriesOrganizationConversationStageAndNoText` fails for all three of its stages; repeating with the literal `Khách Hàng` and then with `secret customer text` also fails the existing name/text assertions; repeating with an unrelated 10-digit literal `0123456789` fails the generic `ContainsDigitRun` assertion. After each run revert (`git checkout -- server/`) and show an empty `git diff --stat origin/master -- server satellites contracts app ui`.
- [ ] The PR body states that the sabotage runs were done and reverted, lists the flake estimate (3.1 % per GUID, about 17 % per full theory run) and lists both migrated assertion sites with `file:line`.
- [ ] `git diff --stat origin/master` shows only the five declared paths; no `.csproj` changed.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build tests/server/Nx.Server.TestDoubles/Nx.Server.TestDoubles.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet build tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --filter "FullyQualifiedName~LogPrivacyTests|FullyQualifiedName~InboundEventProcessorTests" --verbosity minimal
dotnet build tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --filter "FullyQualifiedName~InboundMessageFanOutTests" --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false --verbosity minimal
# Flake proof (sequential, no rebuild):
#   1..50 | ForEach-Object { dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --no-build --filter "FullyQualifiedName~Process_FanOutFailures_LogWarningsWithoutMessageTextNamesOrPhones" --verbosity minimal }
```

## Out of scope

- Any production change (log templates, ids, `InboundMessageFanOut`, `InboundEventProcessor`), the wire contract, migrations, packages, project references.
- Replacing the three private `CapturingLogger` copies or `RecordingLogger` with one shared logger double; adding Xunit to `Nx.Server.TestDoubles`; a new test project.
- Other log-privacy tests (push payload builders, satellites) that do not use digit-run regexes; none were found in `tests/**`.
- Making `OrganizationId.NewVersion7()` / `Guid.CreateVersion7()` deterministic in tests.

## Owner questions (defaults apply unless the owner decides otherwise)

1. **Should the helper live in `Nx.Server.TestDoubles` (shared by Host and Application tests) or stay inside `Nx.Host.Tests`?** Default: `Nx.Server.TestDoubles`, string-only, no new reference, so both copies of the assertion share one definition. If rejected, put `LogPrivacy` in `tests/server/Nx.Host.Tests/Realtime/` as `internal` and leave the Application test as is (it is not flaky today).
2. **Is a 9-digit minimum right for the generic guard?** Default: keep 9 (the existing value), because Vietnamese national numbers have 9 significant digits.
