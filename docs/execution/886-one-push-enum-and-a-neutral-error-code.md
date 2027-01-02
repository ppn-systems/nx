# 886 — Push providers have one enum, and a shared error code names no platform

> **Type:** refactor
> **Scope:** `contracts`
> **Depends on:** 884 merged. 885 runs at the same time in `ui/`, `app/Nx.Shell/` and `socket/`; the portal prompts 837-842 edit `wasm/` and change none of these types.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Push/**`, `server/Nx.Domain/Push/**`, `server/Nx.Domain/Omnichannel/Messaging/OutboundFailureCodes.cs`
> - every file under `server/`, `satellites/`, `socket/`, `ui/`, `app/`, `wasm/` and `tests/` that names one of the renamed types or spells the old code, for that name alone
> - the golden files of the contracts that hold the type names
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{wire-and-handlers,omnichannel}/**`

**Skills:** `wire-and-handlers`, `omnichannel`, `postgres-and-tenancy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. D1 wants the contract enums used directly on the server, and D15 wants no platform named in what all platforms share.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. PushProvider and PushPlatform in Nx.Domain are copies of contract enums, which D1 rules out (SA08)

**What is wrong.** server/Nx.Domain/Push/PushProvider.cs (Fcm 1, Apns 2, Wns 3) equals contracts/Nx.Contracts.Identity/Push/PushDeviceProvider.cs, and PushPlatform equals PushDevicePlatform, member for member. The only bridge is a blind double cast in server/Nx.Handlers/Push/PushDeviceHandlers.cs 90-91: (PushProvider)(short)packet.Provider. D1 says contract enums are used directly in server/ without duplicate wrapper enums. A script that compared all enums of the repository found no other server enum that is an exact copy of a contract enum.

**Checked by a second reader.** Confirmed member for member; it goes against the wording of D1. 41 files.

**Do.** Contract enums PushProvider and PushPlatform in Nx.Contracts.Identity.Push (byte stays); delete the two files in Nx.Domain/Push and both casts in PushDeviceHandlers. Cast to short at every Npgsql parameter and read with (PushProvider)reader.GetInt16. app/Nx.Android and app/Nx.iOS name the type too and cannot be built in a cloud session, so CI must prove them. Golden manifest: type names only.

**Mind.** The contract enums are byte and the domain enums are short: check the Npgsql parameters, which need an explicit (short) cast. The golden manifests change in the type name only.

### 2. Codes shared by all platforms carry the name Zalo (D15) (EX09)

**What is wrong.** server/Nx.Domain/Omnichannel/Messaging/OutboundFailureCodes.cs:115 ProviderApiError = "zalo_api_error" is also written for Messenger failures (MessengerGraphErrorMap.cs:32,54); 14 files name the constant or value. Contract enum members QrLoginFailure.ZaloUnreachable and ZaloRefused (8 files) are used by the general relay OmnichannelEventRelay.cs:166-167 and the portal's QrLoginFlow.cs:570-575, while the stored reasons for them are already provider_unreachable and provider_refused.

**Checked by a second reader.** The enum part is SA03. The failure code is a second true case: Messenger errors are stored as zalo_api_error. OutboundFailureReasons maps it to Other, and an unknown old code shows as Other as well, so old rows do no harm.

**Do.** Only OutboundFailureCodes.ProviderApiError = "provider_api_error" and the ten test files that spell the old value (use the constant there). No migration: nobody is in production, and an old row still shows as Other. Extend the code guard so that no value of OutboundFailureCodes contains a platform name. The enum through SA03.

**Mind.** Low; old rows with the old code must still map to a reason, otherwise they show as Other.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Each enum change is a commit of its own, and the error code another.
- The mobile heads cannot be built in a cloud session: start ci.yml by hand and wait for its Android and iOS jobs; say in the pull request which of them ran.
- No byte on the wire and no number in the database changes. `WireProtocol.Version` follows the rule of the `wire-and-handlers` skill for a change of names alone.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when `server/` or `satellites/` declares an enum whose members and numbers equal those of a contract enum; an exception is named with its reason
- [ ] A test fails when a value of `OutboundFailureCodes` contains the name of a platform
- [ ] A test writes and reads a push device of every provider and platform through PostgreSQL, or the pull request names the one that already does
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
