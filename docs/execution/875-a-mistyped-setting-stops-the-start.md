# 875 — A host setting that cannot be read stops the start and is named

> **Type:** fix
> **Scope:** `host`
> **Depends on:** 864 merged. 863, 874, 876 and 877 run at the same time; 863 and 876 add services in `server/Nx.Host/Composition`.
> **Declared paths:**
> - `server/Nx.Host/Configuration/**`, `server/Nx.Host/Startup.cs`, `server/Nx.Host/Composition/{PostgresHost,StorageComposition}.cs`, `PostgresRuntimeRoleGuard.cs`: only the comparison of the environment
> - `deploy/.env.example`, `deploy/deploy-lib.sh`, `docs/**` outside `docs/execution/`: only sentences that become wrong
> - `tests/server/Nx.Host.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/deploy-and-ci/**`

**Skills:** `deploy-and-ci`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. With `NX_AUTO_MIGRATE=no` the host migrates all the same, and nobody is told.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A mistyped host setting is refused in some cases and silently ignored in others (SE13)

**What is wrong.** server/Nx.Host/Configuration/HostOptions.cs: NX_WS_PORT, NX_MAX_CONNECTIONS, NX_AUTO_MIGRATE, NX_MIGRATE_ONLY and the auto-prepare values fall back to the default when they cannot be read, so NX_AUTO_MIGRATE=no still migrates. RetentionOptions:87, DataSubjectOptions:57, ThrottlingOptions:44, ParseStorageCeiling:199 and ParseAddOwner:216 throw and name the variable, each with its own ParseInt, ParseLong or ParseBool. satellites/Nx.Satellites.Runtime/EnvironmentReader.cs already does this once for satellites. About 20 variable names are literals that log texts repeat. The Development check is written in four places (PostgresRuntimeRoleGuard, HostOptions.cs:234, StorageComposition.cs:31, Startup.cs:86).

**Checked by a second reader.** True: NX_AUTO_MIGRATE=no still migrates. But silent fallback for the auto-prepare values is documented and tested, and compose passes unset variables as empty text, so blank must count as absent.

**Do.** Internal HostEnvironmentReader in Nx.Host/Configuration (ReadBool, ReadInt, ReadLong with limits; null, empty and white space are absent; an invalid value throws InvalidOperationException naming the variable, never the value). Use it in HostOptions for port, connections, both migrate switches and the two auto-prepare values, and in RetentionOptions, DataSubjectOptions, ThrottlingOptions, ParseStorageCeiling and ParseAddOwner. Change the comment and tests of ParsePostgresDataSourceOptions. HostOptions.IsDevelopment in place of the repeated comparisons. Names become const only where code repeats them. First check deploy/.env.example and docker-compose.yml for values that would now be refused.

**Mind.** This changes behaviour: a deployment that has an invalid value today will refuse to start. Check the values in deploy/ first and say it in the PR.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- `FriendRequests`, `ChannelPolls`, `FriendAnswers` and the admission of resumes have parsers of their own: move them to the reader only where absent, empty and wrong values give the same result as today, and name the others.
- What is accepted today and means something stays accepted: spaces around a number, a leading plus or zero for the port, `True` and `TRUE`. Only a value that was ignored until now is refused.
- `deploy-lib.sh` turns a wrong port into an empty one before the host sees it; that stays, and its message stays true.
- The message of an error names the variable and what is allowed, never the value.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] One table test goes over every variable of `HostOptions` with absent, empty, blank, good, too small, too large and mistyped values
- [ ] The pull request lists every variable whose wrong value was ignored before and stops the start now
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
