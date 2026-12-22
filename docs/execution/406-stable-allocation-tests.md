# 406 — Allocation tests that do not fail by chance

> **Type:** test
> **Scope:** tests
> **Depends on:** none
> **Declared paths:**
> - `tests/app/Nx.UI.Tests/Text/VietnameseTextFolderTests.cs`
> - `tests/contracts/Nx.Contracts.Tests/WireBoundsTests.cs`
> - `tests/satellites/Nx.Satellites.Runtime.Tests/NotificationPayloadTests.cs`
> - `tests/satellites/Nx.Sidecar.Tests/{MessengerSignatureVerifierTests,MessengerWebhookBodyReaderTests}.cs`
> - `tests/server/Nx.Host.Tests/ConnectionRegistryMemberIndexTests.cs`

## Findings

- Verified: CI on `master` at `3ee4ae26` failed in `Test (light)`. `Fold_AsciiAlreadyFolded_ReturnsSameInstanceWithoutAllocating` expected 0 and measured 7920 bytes over 1000 rounds. No commit near it touches the code under test, and earlier and later runs pass.
- Verified: 7920 bytes over 1000 rounds of two calls is less than 8 bytes per round, below the smallest object. So it is a one-time allocation of the runtime on that thread, not an allocation of each call.
- Verified: the other declared files measure with `GC.GetAllocatedBytesForCurrentThread()` too. Some divide by the number of rounds, which hides a one-time allocation.
- Hypothesis: some of these tests compare a total with zero or a small limit and can fail the same way.

## Tasks

1. Make the failing test prove "no allocation per call" whatever the runtime allocates once. Taking the smallest of several measurements, or a limit below one object per call, both do that. A retry of the test or a larger limit that a real allocation per call could pass does not.
2. Check the other files for the same weakness and correct only those that have it. Where a test measures something no reader would miss, delete it and say why.

## Definition of done

- [ ] With one small allocation added to each call of the code under test, each changed test fails; the PR says which change was tried.
- [ ] Each changed test passes 50 runs in a row in this session.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

Run the test project of each changed file, with `-c Release`, and:

```pwsh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Production code, and tests that measure time.
