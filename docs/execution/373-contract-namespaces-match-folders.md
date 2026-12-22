# 373 — Common, Identity and Chat contracts: namespaces match folders

> **Type:** refactor
> **Scope:** `contracts/Nx.Contracts.{Common,Identity,Chat}` and the `using` lines of their consumers
> **Depends on:** none (runs in parallel with 362)
> **Declared paths:**
> - `contracts/Nx.Contracts.Common/**`, `contracts/Nx.Contracts.Identity/**`, `contracts/Nx.Contracts.Chat/**`
> - `contracts/Nx.Contracts.Omnichannel/**`, `contracts/Nx.Contracts.Storage/**`: only `using` lines
> - `server/**`, `satellites/**`, `client/**`, `ui/**`, `app/**`, `wasm/**`: only `using`, `@using` and `xmlns` lines, and namespace-qualified names of affected types
> - `tests/**`
> - `.agents/skills/**`: only names of affected types

## Context

Identity and Chat already have one folder per feature, with `C2S/` and `S2C/` inside. Their namespaces do not show it: every type of a module is in one of three module-wide namespaces, and a module `.editorconfig` turns the folder rule off. The owner wants the standard layout everywhere: the namespace is the folder.

`Nx.Contracts.Omnichannel` follows in prompt 372, because its files also move. `Nx.Contracts.Storage` already matches.

## Findings

- Verified: `IDE0130` is `none` in the `.editorconfig` of Common, Identity and Chat.
- Verified: files are already in `<Feature>/`, `<Feature>/C2S/` and `<Feature>/S2C/`; Common has `Server/` and `Wire/{C2S,S2C}/`.
- Verified: `wire-manifest.v1.txt`, `wire-dto-manifest.v1.txt` and `c2s-bounds.v1.txt` contain full type names, so they change. Opcodes, member order and types must not.
- Verified: `ContractReflection`, `ClientGuardCoverageTests`, `ContractUsageStructureTests`, `WireNamingConventionTests` and `WireHandlerParityTests` select packets by the text `.C2S` or `.S2C` in the namespace. The new names keep that text at the end.
- Verified: `RoomNotifyLevelModalView.axaml` maps `clr-namespace:Nx.Contracts.Chat`.

## Tasks

1. Set each namespace in the three modules to its folder, for example `Nx.Contracts.Chat.Messages.C2S`. Types at a module root keep the module namespace. Move no file unless it is plainly in the wrong feature; list such moves in the PR. Rename no type, member or opcode.
2. Delete the three `.editorconfig` files, so that `IDE0130` applies.
3. Update the consumers with a script. Add only the `using` lines a file needs, remove the ones it no longer needs, keep the existing sort order. No global usings; an alias only for a real name conflict, listed in the PR.
4. Regenerate the three manifests. Prove in the PR that they differ only in namespaces: strip the namespaces from the old and the new file, sort both, and show that the difference is empty.
5. Add `ContractTypes_NamespaceMatchesFolder_WithDirectionLast` for the three modules: every packet namespace ends in `.C2S` or `.S2C`, and no packet is directly in `<Module>.C2S` or `<Module>.S2C`.

## Constraints

- `nalix-core`, `chat-domain`, `csharp-aot`, `testing`, `do-not-do`. `WireProtocol.Version` stays `1`.
- No behaviour change: outside contracts and tests, the diff holds only `using`, `@using`, `xmlns` and qualified-name lines.
- No compatibility types and no type forwarding.
- A namespace that equals a type name used beside it can break name lookup. Qualify the use; do not rename the contract type.
- Prompt 362 changes access-token linking files at the same time. When it merges, merge `master` into the branch and run the script again on the conflicting files.
- Tests that only pin source text or a file path are deleted, not updated. List each deleted test with a reason in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The three modules have no `.editorconfig`.
- [ ] The manifest proof of task 4 is empty.
- [ ] The number of packets found by `ContractReflection` is the same before and after; the PR gives both numbers.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build server/Nx.Host/Nx.Host.csproj -c Release
dotnet build satellites/Nx.Sidecar/Nx.Sidecar.csproj -c Release
dotnet build satellites/Nx.FCM/Nx.FCM.csproj -c Release
dotnet build satellites/Nx.Connector.Zalo/Nx.Connector.Zalo.csproj -c Release
dotnet build satellites/Nx.Connector.Messenger/Nx.Connector.Messenger.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Every other test project must build in Release; CI runs them.

## Out of scope

- `Nx.Contracts.Omnichannel` types, and any change to a packet's fields, bounds or opcode.
