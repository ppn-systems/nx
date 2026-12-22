# 400 — Delete duplicate contract tests and remove sleeps

> **Type:** test
> **Scope:** tests
> **Depends on:** none
> **Declared paths:**
> - `tests/contracts/Nx.Contracts.Tests/**`, except the golden manifests
> - `tests/server/Nx.Host.Tests/**`: only waiting code
> - `tests/server/Nx.Application.Tests/**`: only waiting code and the deletions of task 2
> - `tests/satellites/**`: only waiting code, not the Zalo runtime and outbound tests (392, 393)

## Context

The owner wants useless tests deleted, not adapted.

## Findings

- Verified: `ProtocolContractGuardTests` has 1068 lines. The golden manifests pin every opcode, type and field, and `PacketRoundTripTests` sends every packet through the codec.
- Hypothesis: single `*_OpCode_Is…` tests, single `*_RoundTrips` tests, repeated checks of the wire version and repeated checks of unique opcodes add nothing to these.
- Hypothesis: `InMemoryInboxQueryStoreMergeChainTests` tests only a fake; `InboxContactMergeChainIntegrationTests` tests the rule.
- Hypothesis: host tests of presence, oversee, organization settings, omnichannel and reactions sleep 200 to 500 ms to show that nothing arrives. That is slow and proves little.

## Tasks

1. Delete contract tests whose rule another named test already checks. Keep bounds, validation, default values, enum numbers, opcode bands and uniqueness.
2. Delete tests that only check a fake, a constant, a name or source text, on the same condition.
3. Replace each sleep before a "nothing arrives" check by a fence: cause a later event that must arrive on the same connection, then check what came before it. Replace polling on the wall clock by a signal or a fake clock.

## Constraints

- Never delete the only guard of tenancy, permission, privacy, idempotency or wire rules.
- No production code. A bug found here is reported, not fixed.

## Definition of done

- [ ] The PR has a table: deleted test, reason, surviving test.
- [ ] For three deleted groups the PR shows that breaking the rule in the code makes the surviving test fail.
- [ ] No `Task.Delay` with a fixed time before an assertion is left in the declared paths, or the PR names the reason for each.
- [ ] The PR gives the run time of both server test projects before and after.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet test tests/contracts/Nx.Contracts.Tests/Nx.Contracts.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Application.Tests/Nx.Application.Tests.csproj -c Release --verbosity minimal
dotnet test tests/server/Nx.Host.Tests/Nx.Host.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Moving test files into folders and splitting the in-memory stores; both come later, alone.
