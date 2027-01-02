# 860 — Outbound files prepared in one place, the push process on the shared runtime, capabilities by name

> **Type:** refactor
> **Scope:** `omnichannel`
> **Depends on:** 848 merged. 852, 854, 855, 857, 858 and 859 run at the same time; 859 works in the rest of the connectors and in the shared runtime.
> **Declared paths:**
> - `satellites/Nx.Satellites.Media/**`, `satellites/Nx.FCM/**`
> - `satellites/Nx.Connector.Zalo/Outbound/**`, `satellites/Nx.Connector.Messenger/Outbound/**`, the media options of both and the lines of `Program.cs` that build them
> - `contracts/Nx.Contracts.Omnichannel/Capabilities/**`
> - every test and source file that builds a `ChannelCapabilities`: only that expression
> - `deploy/docker/fcm.Dockerfile`, `docs/deploy/secrets-and-variables.md`, `deploy/.env.example`
> - `tests/satellites/**`, `tests/contracts/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/omnichannel/**`

**Skills:** `omnichannel`, `deploy-and-ci`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Two connectors prepare the same file in two ways that have drifted, and only one of them asks the capability table (D15).

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Preparing an outbound file (find, limit, fetch, sniff) is written once per connector and the two copies have drifted (SA01)

**What is wrong.** satellites/Nx.Connector.Zalo/Outbound/ZaloMessageSender.cs 159-255 and satellites/Nx.Connector.Messenger/Outbound/MessengerMessageSender.cs 345-401 do the same steps. Messenger reads the allowed type and size from ChannelCapabilitiesTable.For(Kind).FindAttachment (line 366). Zalo ignores the table: it accepts every 'image/*' or PDF (174-176), takes the size from NX_ZALO_MEDIA_MAX_BYTES or ZaloMediaOptions.OutboundDocumentMaxBytes (188), and lists the image types a third time at 248. The drift: (1) the same failed bucket read is stored as transport_error by Zalo (242) and as media_unavailable by Messenger (386); (2) when an operator lowers NX_ZALO_MEDIA_MAX_BYTES, the table still says 25 MiB, so a file within the table's limit fails later in the connector, although docs/deploy/secrets-and-variables.md describes that variable as a limit for downloads; (3) Messenger holds the process-wide memory gate while a file is in memory (162-175), Zalo sends hold none (its only gate is the download gate in ZaloMediaRehoster.cs 33).

**Checked by a second reader.** True: the same steps twice, and only Messenger reads the capability table, whose Zalo row has the same five types at 25 MiB. Two corrections: some Zalo-only refusals stand between the metadata check and the fetch, so the loader needs two steps; and 'exact declared type' (Messenger) is stricter than 'any image' (Zalo). The project rule allows the class: Nx.Satellites.Media gets Nx.Domain and the contracts through Nx.Abstractions, without a new reference.

**Do.** OutboundAttachmentLoader in Nx.Satellites.Media with ResolveAsync (row, configured store, table rule, size) and FetchAsync (bytes, sniff, file name). Each returns a result or (failure code, retryable); it records nothing. The Zalo sender keeps the PDF caption and quote rules between the two calls. A failed read is media_unavailable in both. The declared type must equal the sniffed one; if Zalo images are known to come with another declared image type, compare by kind and say so. NX_ZALO_MEDIA_MAX_BYTES limits downloads only, and OutboundDocumentMaxBytes goes. Keep the Messenger memory gate around both calls. Everything stays before the send fence.

**Mind.** Behaviour changes on purpose: the Zalo size limit comes from the table, and one failure code changes (both codes map to DeliveryFailureReason.Other). The check must still happen before the send fence. Keep the contract tests of both senders. Whether Zalo sends should also take a memory gate is a separate decision.

### 2. Nx.FCM rewrites four pieces that Nx.Satellites.Runtime already has (SA07)

**What is wrong.** satellites/Nx.FCM/Program.cs: stop signals by hand, including PosixSignalRegistration at 57 (the runtime has StopSignals); the role check at 79-88 with 'return 78' as a bare number (the runtime has PrivilegedRoleGate.Admits and RefusedExitCode); PrivilegedRoleRefused and PrivilegedRoleAllowedInDevelopment again in Internal/Logging.cs 53-56. Delivery/PushWorker.cs: DrainTime 15 s and RecordLimit 5 s (57-60) are ShutdownTiming.DrainTime and WriteLimit, and RecordAsync (203-207) is StopBoundedWrite. Both places say they must match stop_grace_period in docker-compose.yml.

**Checked by a second reader.** Confirmed in Program.cs, including the bare 78. LayerDependencyTests and DockerBuildContextStructureTests accept it once the row and the COPY lines are there. No event id of RuntimeLog collides with Nx.FCM's.

**Do.** Nx.FCM references Nx.Satellites.Runtime. Use StopSignals, PrivilegedRoleGate, ShutdownTiming and StopBoundedWrite, and delete the copies and the two log events. Add Nx.Satellites.Runtime to the Nx.FCM row in LayerDependencyTests.cs 49, and add the two COPY lines to deploy/docker/fcm.Dockerfile. As proposed. Runtime brings no new package and no other project. Add both COPY lines to fcm.Dockerfile (project file before restore, folder before publish) and the row in LayerDependencyTests.

**Mind.** Low. The runtime brings the same references Nx.FCM already has (Nx.Domain, Nx.Abstractions) and no new package. The event ids of two log lines change.

### 3. A new channel capability is written at four places in one class, with rows of unnamed booleans in tests (SA13)

**What is wrong.** contracts/Nx.Contracts.Omnichannel/Capabilities/ChannelCapabilities.cs: the constructor (line 40) has 19 parameters, 10 of them booleans. Each capability needs a param doc, a parameter, an assignment and a property with almost the same doc, and then the row. It has 5 commits since October, including 4d9f4fbff, 08b460345 and 08de64570, which each added one or more capabilities this way. Seven places outside the table build one; most pass 'false, false, false, false' by position (for example OutboundMessageRulesTests.cs 65), where two swapped values compile. ChannelCapabilitiesTable also lists each platform twice, in s_all (15) and in the switch of For.

**Checked by a second reader.** Confirmed: 19 parameters, positional booleans in tests, each platform listed twice. Recent capabilities each added to this constructor.

**Do.** Init properties, 'required' for Kind and Linking; range checks and the duplicate check of Attachments in init accessors with the same exception types. ChannelCapabilitiesTable.For searches s_all and returns Unsupported(kind) otherwise. Defaults mean 'not supported'. A test pins the full row of each platform. Say what MaxTextChars = null means, because 'no cap' is not the safe side there.

**Mind.** Low. Tests that expect an exception from the constructor keep their meaning. A forgotten member now silently means 'not supported', which is the safe side; add a test that lists each platform's full row. ChannelKindProductionGuardTests must still accept the table.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- No message is sent twice and none is lost: every check stays before the send fence. No file name, address or content enters a log.
- Push payloads do not change.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One test table runs both senders through: type not allowed, too large, read failed, declared and real type differ; each with its failure code and whether it is tried again
- [ ] The full capability row of each platform is pinned and equal to the one before the change
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
