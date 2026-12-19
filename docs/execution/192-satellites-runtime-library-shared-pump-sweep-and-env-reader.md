# 192 — Add Nx.Satellites.Runtime: one per-account pass pump, one periodic sweep and one environment reader instead of three/two/four copies

> **Coordinator decisions (binding):**
> 1. Approve the new zero-dependency library `satellites/Nx.Satellites.Runtime` (registration in sln/slnx/Dockerfiles/ci.yml/LayerDependencyTests is allowed; it is not a budget raise). Nx.FCM adoption only if the shape truly matches.
> - Leave Sidecar's S3 client config and the rehosters' StorageObjectRecord creation as they are.
> - Prompt 183 is merged on master; merge origin/master first. 191 and 192 run in parallel; stay out of each other's files and out of 182 (chat reactions/mentions) and 185 (system roles).
> - Never raise a budget; never weaken signature checks or secret handling; never write the abbreviation "Org".


> **Type:** refactor
> **Scope:** `satellites/Nx.Satellites.Runtime` (new zero-dependency library), `satellites/Nx.Satellites.Media/S3BlobStoreSettings.cs`, `satellites/Nx.Connector.{Zalo,Messenger}` (dispatchers, supervisors, options, `Program.cs`), build registration (`Nx.sln`, `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`, two Dockerfiles, `ci.yml`, `LayerDependencyTests`), `AGENTS.md` layout lines. Behaviour-preserving: same environment variable names, defaults, limits and error texts; same pump/sweep semantics.
> **Depends on:** none. Runs in parallel with 191 (disjoint paths). Must not run concurrently with 183 *only if* 183 touched `Program.cs`/Supervisors — it declares neither (it edits the two `*OutboundSender.cs`, their tests and the outbound pipeline); this prompt does not edit the senders.
> **Branch:** `refactor/192-satellites-runtime-library-shared-pump-sweep-and-env-reader`
> **Declared paths:**
> - `satellites/Nx.Satellites.Runtime/Nx.Satellites.Runtime.csproj` (new)
> - `satellites/Nx.Satellites.Runtime/AccountPassPump.cs` (new)
> - `satellites/Nx.Satellites.Runtime/PeriodicSweep.cs` (new)
> - `satellites/Nx.Satellites.Runtime/EnvironmentReader.cs` (new)
> - `satellites/Nx.Satellites.Media/S3BlobStoreSettings.cs`
> - `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundDispatcher.cs` (deleted)
> - `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundDispatcher.cs` (deleted)
> - `satellites/Nx.Connector.Messenger/Inbound/MessengerInboundMediaProcessor.cs` (only the `MessengerMediaDispatcher` class at the end of the file and `IMessengerMediaSignal` wiring)
> - `satellites/Nx.Connector.Zalo/Runtime/ZaloConnectorSupervisor.cs`
> - `satellites/Nx.Connector.Messenger/Runtime/MessengerConnectorSupervisor.cs`
> - `satellites/Nx.Connector.Zalo/Configuration/ZaloConnectorOptions.cs`
> - `satellites/Nx.Connector.Zalo/Media/ZaloMediaOptions.cs`
> - `satellites/Nx.Connector.Messenger/Configuration/MessengerConnectorOptions.cs`
> - `satellites/Nx.Connector.Messenger/Media/MessengerMediaOptions.cs`
> - `satellites/Nx.Connector.Zalo/Program.cs`
> - `satellites/Nx.Connector.Messenger/Program.cs`
> - `satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj`
> - `satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj`
> - `tests/satellites/Nx.Satellites.Runtime.Tests/**` (new project)
> - `tests/satellites/Nx.Satellites.Media.Tests/S3BlobStoreSettingsTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerOutboundDispatcherTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerConnectorSupervisorTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerConnectorOptionsTests.cs`
> - `tests/satellites/Nx.Connector.Messenger.Tests/MessengerMediaOptionsTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorOptionsTests.cs`
> - `tests/satellites/Nx.Connector.Zalo.Tests/ZaloConnectorSupervisorTests.cs`
> - `tests/architecture/Nx.Architecture.Tests/LayerDependencyTests.cs` (only the `s_allowedSatelliteReferences` rows and one new `SatelliteRuntimeLibrary_ReferencesNoProjectsOrPackages` test; no budget changes)
> - `Nx.sln`, `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`
> - `deploy/docker/connector-zalo.Dockerfile`, `deploy/docker/connector-messenger.Dockerfile`
> - `.github/workflows/ci.yml` (add the new test project and fix the shard `expected` count only)
> - `AGENTS.md` (the `satellites/`, `tests/` lines under "Repository Layout" only)
> - `docs/execution/192-satellites-runtime-library-shared-pump-sweep-and-env-reader.md`
>
> Not declared, do not edit: `satellites/Nx.Connector.*/Outbound/*Sender.cs` and their tests (183), `satellites/Nx.Connector.*/Media/*Rehoster.cs`, `MediaSniffer.cs`, `MediaFileName.cs` (191), `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, any `Internal/Logging.cs` (reuse existing log methods), `contracts/**`, golden manifest, migrations, `server/**`, `wasm/**`, `deploy/docker-compose*.yml`, `deploy/.env.example`, `Nx.Sidecar`, `Nx.FCM`.

## Context

Both connectors and the media pass contain verbatim copies of the same infrastructure, and each connector reimplements environment parsing. The existing zero-dependency satellite libraries (`Nx.Satellites.Http`, `Nx.Satellites.Media`) are the pattern: connectors may reference them, they reference nothing (`LayerDependencyTests.cs:46-50,239-251`). This prompt adds one more such library for process-runtime plumbing so each connector keeps only its own policy. Shared files `Nx.sln`, the slnx files and `LayerDependencyTests` get their own prompt by repository rule, which is why this is separate from 191.

## Findings

- Verified: three copies of the per-account background pump (`Signal`, `WhenIdleAsync`, `PumpAsync`, nested `Pump` with `Gate/Dirty/Running/Retired/Task`): `satellites/Nx.Connector.Zalo/Outbound/ZaloOutboundDispatcher.cs`, `satellites/Nx.Connector.Messenger/Outbound/MessengerOutboundDispatcher.cs` (a `diff` after renaming differs only by one `using` and the unqualified `KeyValuePair`), and `MessengerMediaDispatcher` in `satellites/Nx.Connector.Messenger/Inbound/MessengerInboundMediaProcessor.cs:213-317` (differs only in the invoked processor and log method: `OutboundPumpFailed(Guid,string)` Zalo `Internal/Logging.cs:108`, Messenger `Logging.cs:37`; `MediaPassFailed(Guid,string)` Messenger `Logging.cs:73`).
- Verified: two copies of `PeriodicSweepAsync` (`using PeriodicTimer timer = new(_sweepInterval, _time); while (await timer.WaitForNextTickAsync(ct)) { try { await this.SweepAsync(ct); } catch (Exception ex) when (ex is not OperationCanceledException) { _logger.SweepFailed(ex); } }`): `ZaloConnectorSupervisor.cs:142-156` and `MessengerConnectorSupervisor.cs:160-174`.
- Verified: environment readers duplicated: `Require` (`ZaloConnectorOptions.cs:79`, `MessengerMediaOptions.cs:87`), `ReadInt` (`ZaloConnectorOptions.cs:84`, `MessengerConnectorOptions.cs:106`), `ReadRange` (`MessengerMediaOptions.cs:92`), the host-suffix splitter (`ZaloMediaOptions.cs:60-69`, `MessengerMediaOptions.cs:60-69`, identical apart from the variable name) and the S3 block (`NX_S3_ENDPOINT`/`REGION`/`ACCESS_KEY`/`SECRET_KEY`/`FORCE_PATH_STYLE`/`SSE`, default region `us-east-1`, default path style `true`) in `ZaloMediaOptions.cs:80-90` and `MessengerMediaOptions.cs:70-81`. Both are mapped into `S3BlobStoreSettings` (`satellites/Nx.Satellites.Media/S3BlobStoreSettings.cs`) by an identical `ToS3Settings()`.
- Verified: connector-specific exceptions are asserted by tests (`ZaloConfigurationException` in `ZaloConnectorOptionsTests.cs:44,53,73`; `MessengerConfigurationException` in `MessengerConnectorOptionsTests.cs:21,46,55,67,104` and `MessengerMediaOptionsTests.cs:58`) and caught in both `Program.cs` files (`Zalo/Program.cs:41`, `Messenger/Program.cs:42,99`). They stay; the shared reader throws through an injected `Func<string, Exception>`.
- Verified: `deploy/docker/connector-zalo.Dockerfile:14-15` and `connector-messenger.Dockerfile:14-15` list each referenced satellite library `.csproj` in the restore layer; a new reference without a `COPY` line fails the image build. `ci.yml` has shard `expected:` test-project counts (`satellites` shard `expected: 5`, `ci.yml:~83`) and separate `dotnet test` lines for `Nx.Satellites.Http.Tests`/`Nx.Satellites.Media.Tests` (`ci.yml:180-181`).
- Verified: `AGENTS.md:34,37` list `satellites/Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM}` and the tests as `satellites/Nx.{Sidecar,Connector.Zalo,FCM}.Tests`, but `Nx.Satellites.Http`, `Nx.Satellites.Media`, `Nx.Connector.Messenger.Tests`, `Nx.Satellites.Http.Tests`, `Nx.Satellites.Media.Tests` and `tests/deploy/*.test.sh` exist: stale layout.
- Suspected: `Nx.FCM` `PushWorker` has its own sweep loop (`PushSweepFailed`, `Logging.cs:27`); `grep -n "PeriodicTimer" satellites/Nx.FCM -r` decides whether it can use `PeriodicSweep` too. Adopt only if the loop is the same shape; otherwise leave it and say so in the PR body.
- Not changed (owner decision needed, see report): sharing `AmazonS3Config` creation between `Nx.Sidecar/Storage/AwsS3ObjectUrlPresigner.cs:56-63` and `S3MediaBlobStore.cs:28-38` would add `Nx.Satellites.Media` to `Nx.Sidecar`'s allowed references; left as is.

## Tasks

1. Create `satellites/Nx.Satellites.Runtime/Nx.Satellites.Runtime.csproj` modelled on `Nx.Satellites.Http.csproj` (`IsPackable=false`, `InternalsVisibleTo Include="Nx.Satellites.Runtime.Tests"`, no project or package references). Register it in `Nx.sln` (new project GUID), `satellites/Nx.Satellites.slnx`, `tests/Nx.Tests.slnx`, with the test project beside `Nx.Satellites.Http.Tests`.
2. `AccountPassPump.cs`: `public sealed class AccountPassPump<TScope>` with ctor `(Func<TScope, Guid, CancellationToken, Task> pass, Action<Guid, Exception> onFault)`, `public void Signal(TScope scope, Guid accountId, CancellationToken shutdown)`, `public Task WhenIdleAsync()`. Move the algorithm unchanged: one `ConcurrentDictionary<Guid, Pump>`, per-pump `lock`, `Dirty`/`Running`/`Retired`, retry loop in `Signal` when the pump retired, `OperationCanceledException` swallowed only when `shutdown.IsCancellationRequested`, any other exception goes to `onFault` and the loop continues. Keep the `[SuppressMessage("Design","CA1031...")]` justification text.
3. `PeriodicSweep.cs`: `public static async Task RunAsync(TimeSpan interval, TimeProvider time, Func<CancellationToken, Task> sweep, Action<Exception> onFailure, CancellationToken ct)` with the exact loop from Findings.
4. `EnvironmentReader.cs`: `public sealed class EnvironmentReader` holding `(Func<string, string?> lookup, Func<string, Exception> fail)`; methods `Require(name)` (message `Required environment variable {name} is not set.`), `ReadInt(name, fallback, minimum)` (message `Environment variable {name} must be an integer >= {minimum}.`), `ReadRange(name, fallback, minimum, maximum)` (message `Environment variable {name} must be an integer between {minimum} and {maximum}.`), `ReadHostSuffixes(name, defaults)` (split on `,` `;` space, `RemoveEmptyEntries | TrimEntries`, empty -> `fail("{name} must list at least one host suffix.")`). Use `NumberStyles.None` and `CultureInfo.InvariantCulture` as today. Exact message texts are pinned by the existing options tests; keep them.
5. `S3BlobStoreSettings.cs`: add `public static S3BlobStoreSettings? Load(Func<string, string?> lookup, Func<string, Exception> fail)` returning `null` when `NX_S3_BUCKET` is unset and reading the six variables listed in Findings with the same defaults; `ToString()` stays type-name-only. `Nx.Satellites.Media` cannot reference `Nx.Satellites.Runtime` (library-to-library references are forbidden), so this method re-implements `Require` inline (one 3-line private helper) — do not add a project reference. Delete both connectors' `ToS3Settings()` and S3 field copies: `ZaloMediaOptions` and `MessengerMediaOptions` hold an `S3BlobStoreSettings S3` property instead of `Bucket/Endpoint/Region/AccessKey/SecretKey/ForcePathStyle/ServerSideEncryption`; update `Program.cs` (`new S3MediaBlobStore(options.Media.S3)`) and the tests that read those properties.
6. Connectors: replace `ZaloOutboundDispatcher`/`MessengerOutboundDispatcher` with `AccountPassPump<OrganizationId>` created in the supervisor (`(org, id, ct) => sender.ProcessAccountAsync(org, id, ct)`, fault callback `logger.OutboundPumpFailed(id, ex.GetType().Name)`); replace `MessengerMediaDispatcher` the same way (callback `logger.MediaPassFailed(id, ex.GetType().Name)`); keep the `IMessengerMediaSignal` seam and the supervisor members the existing tests use (`Dispatcher` property in `ZaloConnectorSupervisor.cs:77` may become the pump). Use `PeriodicSweep.RunAsync` in both supervisors. Use `EnvironmentReader` in the four options classes; each connector keeps its own `*ConfigurationException` and passes `message => new XConfigurationException(message)`. Delete the duplicated private `Require`/`ReadInt`/`ReadRange`/`ToS3Settings`.
7. Project references: add `Nx.Satellites.Runtime` to both connector `.csproj` files; add `COPY satellites/Nx.Satellites.Runtime/Nx.Satellites.Runtime.csproj satellites/Nx.Satellites.Runtime/` after the `Media` line in both Dockerfiles; in `LayerDependencyTests.cs` add `"Nx.Satellites.Runtime"` to the Zalo and Messenger rows, add the row `["Nx.Satellites.Runtime"] = []` and a test `SatelliteRuntimeLibrary_ReferencesNoProjectsOrPackages` mirroring `SatelliteHttpLibrary_ReferencesNoProjectsOrPackages` (`LayerDependencyTests.cs:236-243`).
8. Tests: new `tests/satellites/Nx.Satellites.Runtime.Tests` (xUnit, mirror `Nx.Satellites.Http.Tests.csproj`): `AccountPassPumpTests.Signal_Burst_RunsOnePassAtATimeAndOneFollowUp`, `.Signal_PassThrows_CallsOnFaultAndKeepsPumping`, `.Signal_ShutdownCancelled_DoesNotCallOnFault`, `.WhenIdleAsync_CompletesAfterLastPass`, `PeriodicSweepTests.RunAsync_SweepThrows_ReportsAndContinues` (use `FakeTimeProvider` from `Microsoft.Extensions.TimeProvider.Testing`), `.RunAsync_Cancelled_Throws`, `EnvironmentReaderTests` (one row per message above). Move/adapt `MessengerOutboundDispatcherTests` to the pump. Add a `S3BlobStoreSettingsTests.Load_*` set (unset bucket -> null; missing access key -> `fail` message `Required environment variable NX_S3_ACCESS_KEY is not set.`; defaults `us-east-1`, path style true). Add the new test project to `ci.yml` (and bump the shard `expected` count accordingly).
9. `AGENTS.md`: update the `satellites/` and `tests/` lines of "Repository Layout" to list `Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM,Satellites.Http,Satellites.Media,Satellites.Runtime}`, the real satellite test projects (`Nx.{Sidecar,Connector.Zalo,Connector.Messenger,FCM,Satellites.Http,Satellites.Media,Satellites.Runtime}.Tests`) and `tests/deploy` shell tests. Change nothing else in the file.

## Constraints

- `csharp-aot`, `do-not-do`, `testing`, `omnichannel`: Native AOT, no reflection, no `System.Linq.Expressions`, no `var`, `this.` on instance members, 2-line PPN Systems header, never `Nx` type prefix, never abbreviate Organization.
- Wrong fix 1: making `Nx.Satellites.Media` reference `Nx.Satellites.Runtime` or putting the pump into `Nx.Satellites.Media`/`Http` — the layer test requires libraries to be leaf projects. Wrong fix 2: a single shared `ConfigurationException` replacing the two connector types — tests, `Program.cs` catch blocks and console messages depend on them; use the injected factory. Wrong fix 3: changing defaults, limits (`NX_ZALO_MEDIA_MAX_BYTES <= 52428800`, `NX_MESSENGER_MEDIA_*` ranges 1-25 MiB / 1-60 s / 1-4), variable names or error messages — deploy files and operators depend on them. Wrong fix 4: raising an architecture budget or file-size limit to fit the change.
- Secrets: `S3BlobStoreSettings.ToString()`, `ZaloMediaOptions.ToString()`/`MessengerMediaOptions.ToString()` must still not print credentials; no new log line may include a variable value.
- Do not change `deploy/.env.example` or compose files: no variable is added or removed.
- Stay strictly inside `Declared paths`; any other needed edit is a blocker issue.

## Definition of done

- [ ] `AccountPassPump<TScope>`: 50 `Signal` calls for one account while a pass is blocked produce exactly 2 pass invocations (test `Signal_Burst_RunsOnePassAtATimeAndOneFollowUp`); a pass that throws `InvalidOperationException` invokes `onFault` once with that account id and a later signal still runs a pass.
- [ ] `git grep -nE "class (Zalo|Messenger)OutboundDispatcher|class MessengerMediaDispatcher|private async Task PeriodicSweepAsync|ToS3Settings" -- satellites tests` prints 0 lines.
- [ ] `git grep -nE "static (string|int|long) (Require|ReadInt|ReadRange)\(" -- satellites` prints only `EnvironmentReader.cs` and the one private helper in `S3BlobStoreSettings.cs`.
- [ ] Existing options tests pass with their exact messages (`ZaloConnectorOptionsTests`, `MessengerConnectorOptionsTests`, `MessengerMediaOptionsTests`); `S3BlobStoreSettings.Load` with `NX_S3_BUCKET` unset returns `null`.
- [ ] `LayerDependencyTests.SatelliteRuntimeLibrary_ReferencesNoProjectsOrPackages` passes and `Nx.Satellites.Runtime` has `ProjectReferences == []` and `PackageReferences == []`.
- [ ] `docker build -f deploy/docker/connector-zalo.Dockerfile .` restore layer includes the new `COPY` line (check `git grep -n "Nx.Satellites.Runtime" deploy/docker` prints 2 lines); `dotnet publish -c Release -r linux-x64 -p:PublishAot=true` of both connectors emits no IL2xxx/IL3xxx warning.
- [ ] `AGENTS.md` layout lines match `ls satellites tests/satellites`.
- [ ] All Verification commands exit `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build satellites/Nx.Satellites.Runtime/Nx.Satellites.Runtime.csproj -c Release
dotnet build satellites/Nx.Satellites.Media/Nx.Satellites.Media.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet test tests/satellites/Nx.Satellites.Runtime.Tests/Nx.Satellites.Runtime.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Satellites.Media.Tests/Nx.Satellites.Media.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64 -p:PublishAot=true -o $env:TEMP/nx-192-zalo
dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64 -p:PublishAot=true -o $env:TEMP/nx-192-messenger
```

## Out of scope

- Moving `StoreAsync`/`StorageObjectRecord` creation or the type/file-name helpers (191), the outbound senders and attachment delivery (183), `Nx.Sidecar` S3 client sharing, `Nx.FCM` retry/worker changes beyond an optional `PeriodicSweep` adoption, test-fixture consolidation (`FakeMedia`, `ScriptedHandler`, `TestData`), wasm and deploy-file changes, any packet, contract, migration or `WireProtocol.Version` change.
