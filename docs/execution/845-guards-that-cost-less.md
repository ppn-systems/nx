# 845 — Guards that find more and cost less

> **Type:** test
> **Scope:** `tests`
> **Depends on:** nothing. 846 to 851 run at the same time.
> **Declared paths:**
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `tests/server/Nx.Host.Tests/Protocol/**`, `tests/server/Nx.Application.Tests/Persistence/Migrations/**`, `tests/contracts/**`
> - `server/Nx.Handlers/**`: the new attribute and its use, nothing else
> - `server/Nx.Application/Omnichannel/**/*Logging.cs`, `server/Nx.Host/**/*Logging.cs`: event ids and the two comments
> - `.agents/skills/**`
> - members that turn out to be dead in part 1: only the deletion, after the blocker issue names them

**Skills:** `testing`, `csharp-conventions`, `wire-and-handlers`, `postgres-and-tenancy`, `agent-instructions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. This one comes first: these lists are edited by nearly every other change.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. The dead-member allow list: rules for patterns, and keys that survive a move (PT12)

**What is wrong.** tests/architecture/Nx.Architecture.Tests/DeadCode/DeadMemberAllowList.cs (205 lines) has about 130 property and 18 enum entries keyed by the full type name as text. Folder moves alone changed 33, 24, 20, 8 and 7 lines of it (d19ce4bcd, 3834cd330, 1c778d5a5, dd39516c2, 661e80d30). Groups of entries repeat one reason: `IsOk` of socket outcomes (12 or more; socket/Nx.Socket declares that same property 44 times), 'Stored state of the row' (about 20), audit columns (about 9). Several reasons say 'used by a later prompt' or name a prompt and may be out of date.

**Checked by a second reader.** True: folder moves edit the list, and IsOk fills 13 of 163 entries. Two details: type names are not unique in the repository (SignInWithPasswordOutcome in server and in socket, both with HomeNodeWebSocketUrl), and entries that name prompt 833 are right until the redesign is done. No short key collides inside the list today.

**Do.** Key by Type.Member; when several checked types match that key, the guard fails and asks for the full name, which stays allowed. Rule entries: IsOk on a type of Nx.Socket.* that ends in Outcome or Page; CreatedAt and UpdatedAt on *Record in Nx.Domain. Re-check the entries 'a later prompt', 'after 703' and 'Not deleted by prompt 660'; leave those of prompt 833. Do it first, before every move and rename of this round.

**Mind.** A rule that is too wide hides dead code. Keep each rule tied to a type suffix as well as a member name. Do this before the namespace moves.

### 2. No test requires encryption and a timeout on a packet handler (SE17)

**What is wrong.** tests/server/Nx.Host.Tests/Protocol/WireHandlerParityTests.cs checks PacketPermission (203), RequirePermission (208) and PacketRateLimit (233), but never reads PacketEncryption or PacketTimeout. All 233 handlers carry them today. The wire-and-handlers skill, line 59, says a missing one is silent.

**Checked by a second reader.** WireHandlerParityTests never reads PacketEncryption or PacketTimeout. All 233 handlers carry both, every encryption is (true), so no allowlist is needed. Best ratio of gain to cost in the list.

**Do.** Two facts in WireHandlerParityTests: each handler method has PacketEncryptionAttribute with the value true, and PacketTimeoutAttribute. No allowlist. Correct line 59 of the wire-and-handlers skill (rate limit is enforced already, too).

**Mind.** None at run time; it is a test only.

### 3. Six log event ids are used for two different events each (SE05)

**What is wrong.** 2201-2204: server/Nx.Application/Internal/Logging.cs:82-106 (storage sweep, retention) and server/Nx.Application/Omnichannel/OmnichannelLogging.cs:18-33. 2210: OmnichannelLogging.cs:53 and Omnichannel/Tags/TagLogging.cs:16. 2211: server/Nx.Host/Composition/OmnichannelComposition.cs:86 and TagLogging.cs:21. The guard in LayerDependencyTests (lines 571-636) reads only `[LoggerMessage] EventId =`, not `new EventId(n`. The csharp-conventions skill, line 67, says no test checks these ids. OmnichannelLogging.cs:12 and OmnichannelHostLogging.cs:12 explain their existence by an old prompt's declared paths.

**Checked by a second reader.** I counted all ids over server/ and satellites/: exactly these six stand twice. The guard reads only the attribute form. Better than SC-14, because it respects that guard.

**Do.** Renumber the Define side of each pair (OmnichannelLogging 2201-2204; TagLogging 2210 and 2211), so that the ids pinned by the existing guard stay. Extend the test in LayerDependencyTests to also collect new EventId(n in server/ and satellites/ and to fail on any repeat across both forms. Correct line 67 of the csharp-conventions skill and the two comments about declared paths.

**Mind.** Very low. Alerts on these numbers, if any exist, need the new ones.

### 4. Each migration is also typed into three tests, and each bounded packet field into a count (EX06)

**What is wrong.** The same list of 68 script names stands in tests/server/Nx.Application.Tests/Persistence/Migrations/BaselineSchemaMigrationTests.cs (EmbeddedMigrations_ExactlyTheKnownSet_ArePresent) and SqlMigrationRunnerHistoryIntegrationTests.cs (Migrate_EmptyDatabase_RecordsEveryKnownMigrationInOrder); 17 commits touched each. OrganizationRenameMigrationIntegrationTests.cs holds a policy count of 73 with a history of migrations in a comment; 11 commits. C2SBoundsTests.ExpectedBoundedFieldCount = 165 (line 22) repeats the number of lines of its golden file; 18 commits. Two of the three migration tests need Docker, so a cloud session learns about a missed edit only in CI.

**Checked by a second reader.** The repeated lists are real, but 'numbers 0001..N without gap' would fail at once: 0010, 0013, 0014 and 0015 do not exist. The known-set list also protects against an applied script being removed or renamed, which the repository forbids.

**Do.** Keep one list of script names, in BaselineSchemaMigrationTests. SqlMigrationRunnerHistoryIntegrationTests compares schema_migrations with the embedded resource names in order. OrganizationRenameMigrationIntegrationTests compares the policy count with the number of tables that have organization_id and forced row security, read from the database, not 73. Delete ExpectedBoundedFieldCount and its assertion. Add a check for unique numbers and NNNN_lower_case.sql names. Correct the postgres-and-tenancy skill.

**Mind.** A deleted last script would no longer fail the known-set test; the schema snapshot still shows its effect, unless the script only changed data. Accept or keep a check on git history.

### 5. The permission of about 44 handlers is stated only in a test's prose (EX10)

**What is wrong.** tests/server/Nx.Host.Tests/Protocol/WireHandlerParityTests.cs, s_handlersWithoutRbacNode: about 60 entries, 44 of them of the form 'Typed Forbidden reply; XService requires <node>'. Of 233 handler methods, 173 carry [RequirePermission]. The file changed 18 times. The node in the text is not checked: a service that stops requiring it, or requires another, leaves the test green, and a reader of the handler sees no rule.

**Checked by a second reader.** True: 44 entries hold the rule as prose that nothing checks, in a file every new packet may have to edit.

**Do.** [PermissionCheckedByService(Permissions.X)] in Nx.Handlers/Security, ignored by the middleware, with a summary that says so. Put it on the 44 handlers and remove their entries; the parity test accepts either attribute and refuses both together. Accept the optional second test for a start only where a service can be called with in-memory stores. Without that test the attribute is documentation at the right place, no proof; say so in the pull request.

**Mind.** Low; no behaviour changes. The attribute's name must make clear that it does not check by itself.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] For each new or changed guard the pull request shows one change that makes it fail, taken back afterwards
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
