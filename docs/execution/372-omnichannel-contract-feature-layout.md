# 372 — Omnichannel contracts: one folder per feature, and namespaces that match folders

> **Type:** refactor
> **Scope:** `contracts/Nx.Contracts.Omnichannel` and the `using` lines of its consumers
> **Depends on:** 362 (merged); runs in parallel with 373
> **Declared paths:**
> - `contracts/Nx.Contracts.Omnichannel/**`
> - `server/**`, `satellites/**`, `client/**`, `ui/**`, `app/**`, `wasm/**`: only `using`, `@using` and `xmlns` lines, and namespace-qualified names of moved types
> - `tests/**`
> - `.agents/skills/**`, `docs/deploy/**`: only paths and names of moved types

## Context

The owner wants contract modules that are small, predictable folders. The Identity and Chat modules already group files by feature with `C2S/` and `S2C/` inside each feature. The Omnichannel module, the largest one, still keeps nearly all of its packets in two flat folders. Every platform added later makes them longer.

This prompt does the Omnichannel module completely. Prompt 373 applies the same rules to the other modules.

## Findings

- Verified: 38 packets are in the flat `C2S/` and 27 in the flat `S2C/`; enums and wire records are already in feature folders.
- Verified: a module-level `.editorconfig` turns `IDE0130` off, because all types share the namespaces `Nx.Contracts.Omnichannel`, `.C2S` and `.S2C` whatever their folder.
- Verified: `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt` and `c2s-bounds.v1.txt` contain full type names, so they change. Opcodes, member order and types must not.
- Verified: these places select types by namespace text and must keep selecting the same types:
  - `ContractReflection` and `ClientGuardCoverageTests` use `Contains(".C2S")`;
  - `ContractUsageStructureTests`, `WireNamingConventionTests` and `WireHandlerParityTests` use `EndsWith(".C2S")` or `EndsWith(".S2C")`;
  - `OmnichannelContractHygieneTests` lists the three old namespaces exactly, so after the move it would check almost nothing and still pass.
- Verified: `ConversationMarkerReadStructureTests` reads a contract file by path.

## Target layout

| Folder | Content |
|:--|:--|
| module root | `OmnichannelOpCode`, `ChannelKind` |
| `Accounts/` | account state, wire record, list, disconnect, reconnect, manager, status event |
| `Linking/` | QR login and access-token linking (`ConnectAccessTokenAccount`): packets, replies, events, status enums |
| `Capabilities/` | capability types, `ExternalAccountIdFormat`, `ChannelAttachmentRule`; the internal platform rows stay in `Capabilities/Platforms/` |
| `Conversations/` | conversation list and sync, read, assignees, markers, history loading, group participants |
| `Messages/` | send, recall, react, internal note, message and mention records, delivery state, direction |
| `Contacts/` | contact record, get, update, merge |
| `FriendRequests/` | find by phone, friend request packets and enums |
| `Tags/` | tag record, all tag packets including the bulk and per-conversation ones |
| `QuickReplies/` | quick reply record, scope, packets |
| `Routing/` | routing settings and agent availability |

Inside a feature: packets sent by the client in `C2S/`, packets sent by the server in `S2C/`, shared enums and wire records at the feature root. No other nesting except `Capabilities/Platforms/`. A feature without packets has no empty folders.

## Tasks

1. Move the files with `git mv` into the layout above and set each namespace to its folder, for example `Nx.Contracts.Omnichannel.Messages.C2S`. Do not rename types, members or opcodes.
2. Delete the module's `.editorconfig`, so that `IDE0130` applies.
3. Update the consumers. Add only the `using` lines a file needs, remove the ones it no longer needs, and keep the existing sort order. Do not add global usings or aliases to avoid the work; an alias is allowed only for a real name conflict, listed in the PR.
4. Regenerate the three manifests. Prove in the PR that they differ only in namespaces: strip the namespaces from the old and the new file, sort both, and show that the difference is empty.
5. `OmnichannelContractHygieneTests`: check every exported type of the assembly instead of a list of namespaces.
6. Add `OmnichannelContracts_NamespaceMatchesFeatureLayout`: packets are only in `<Feature>.C2S` or `<Feature>.S2C`, and only the opcode registry and `ChannelKind` are in the module root namespace.
7. Update the skill files and documents that name the old paths.

## Constraints

- `nalix-core`, `omnichannel`, `csharp-aot`, `testing`, `do-not-do`. `WireProtocol.Version` stays `1`.
- No behaviour change: outside contracts and tests, the diff holds only `using`, `@using`, `xmlns` and qualified-name lines.
- Prompt 373 changes the `using` lines of the Common, Identity and Chat contracts at the same time. Whichever merges second merges `master` and runs its script again on the conflicting files.
- No compatibility types and no type forwarding.
- A namespace that is the same as a type name used beside it can break name lookup. Resolve it by qualifying, not by renaming the contract type.
- Tests that only pin source text or a file path are deleted, not updated. List each deleted test with a reason in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No `.cs` file remains in `contracts/Nx.Contracts.Omnichannel/C2S` or `/S2C`, and the module has no `.editorconfig`.
- [ ] The manifest proof of task 4 is empty.
- [ ] The number of packets found by `ContractReflection` for this module is the same before and after; the PR gives both numbers.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/client/Nx.Socket.Tests/Nx.Socket.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The Common, Identity, Chat and Storage modules, and any change to a packet's fields, bounds or opcode.
