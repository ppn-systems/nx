# 416 — One media re-hosting for all connectors

> **Type:** refactor
> **Scope:** satellites
> **Depends on:** none. Prompt 410 changes other files of the Zalo tests; merge `master` before the final push
> **Declared paths:**
> - `satellites/Nx.Satellites.Media/**`, `satellites/Nx.Satellites.Http/**`
> - `satellites/Nx.Connector.Zalo/{Media,Internal}/**`, `satellites/Nx.Connector.Messenger/{Media,Inbound,Internal}/**`, the two `Program.cs`: only the media part
> - `tests/satellites/**`: only media tests
> - `tests/architecture/Nx.Architecture.Tests/{LayerDependencyTests,ConnectorRuntimeStructureTests}.cs`: only the allowed references of `Nx.Satellites.Media`
> - `.agents/skills/omnichannel/**`: only what this makes wrong

## Findings

- Verified: `ZaloMediaRehoster` and `MessengerMediaRehoster` are the same pipeline written twice: guarded download, check of the sniffed family against what the platform claims, a new `StorageObjectId`, dimensions, `StorageDomainPolicy.NewCommittedOmniMedia`, put, insert, three log lines that exist in both `Logging.cs`. Every new platform (D15) would copy it a third time.
- Verified differences: Zalo has its own size caps (video apart), one download at a time per process, keeps the provider's file name after cleaning, and also stores avatars. Messenger takes the default file name, tells the caller whether a failure is transient, and takes its own semaphore in `MessengerInboundMediaProcessor`.
- Verified difference that looks like a defect: when the insert after the put fails with a `DbException`, Messenger reports a transient failure, while Zalo lets the exception out of `RehostAttachmentAsync`.
- Verified: `Nx.Satellites.Media` references no project today and `LayerDependencyTests` pins that. `Nx.Satellites.Http` references none either.
- Verified and left alone on purpose: the two supervisors share their loop through `ConnectorRunLoop` already; the rest of them differs.

## Tasks

1. One class downloads, checks and stores media for every connector, and tells the result in one type, including whether a failure is transient. A platform supplies only its own facts: which provider type is which family, its caps, its file name rule.
2. Find what a `DbException` during a Zalo re-hosting does to the customer's message, on both ways in (live and history). If the message can be lost or processed twice, correct it and test it; if not, say why in the PR.
3. Remove what is then unused: types, log methods, options, tests that only repeat what the shared tests prove.

## Constraints

- No class hierarchy with a base connector; a plain class with its inputs. No type of a platform in a shared project (D15).
- Event ids and texts of the log lines may move, but provider URLs, file names, user ids and bytes never reach a log.
- Limits, allowed hosts and the number of parallel downloads of each connector stay as they are.
- Choose the project so that the fewest references are added, and give the reason in the PR.

## Definition of done

- [ ] The connectors hold no download, sniff or store step of their own.
- [ ] Shared tests cover: wrong family, too large, failed download (transient and permanent), failed put, failed insert, a good file. Each connector has tests for its own facts only.
- [ ] Fewer production lines than before; the PR gives both numbers.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet publish satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release -r linux-x64
dotnet publish satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release -r linux-x64
dotnet test tests/satellites/Nx.Connector.Zalo.Tests/Nx.Connector.Zalo.Tests.csproj -c Release --verbosity minimal
dotnet test tests/satellites/Nx.Connector.Messenger.Tests/Nx.Connector.Messenger.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The outbound media path, the retry policy of Messenger, and cleaning up a blob whose insert failed.
