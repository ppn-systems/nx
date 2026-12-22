# 374 — Architecture tests: keep the rules, delete the source-text snapshots

> **Type:** test
> **Scope:** `tests/architecture`
> **Depends on:** none (runs in parallel with 372; expect small conflicts in `using` lines)
> **Declared paths:**
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `tests/contracts/Nx.Contracts.Tests/**`, `tests/server/**`, `tests/satellites/**`, `tests/client/**`, `tests/app/**`, `tests/wasm/**`: only new behaviour tests that task 2 requires
> - `.agents/skills/testing/**`, `.agents/skills/review-gates/**`: only references to deleted tests

## Context

Owner decision: tests that are junk are judged and deleted, not kept alive. Prompt 364 did the first sweep and left part of the architecture project alone. Many of its files still read production source as text and match strings or regular expressions for one past change: method names, the order of calls, a SQL fragment, a file path. They break on harmless refactors and do not fail on the bug they name.

## Findings

- Verified: about 70 files in the project read source text; roughly 466 test methods exist in total.
- Verified: names such as `Zalo*StructureTests`, `*HotPathStructureTests`, `*RoundTripStructureTests`, `*ReplyStructureTests` and `*ClientStructureTests` each belong to one finished prompt.
- Suspected: some of them are the only guard of a security or privacy rule. Check each before deleting.

## Tasks

1. Classify every test method in the project:
   - **Keep: rule.** It protects a standing rule of `AGENTS.md` for all present and future code, and scans a whole project or layer: layer dependencies, forbidden APIs, no `ChannelKind` branching, `organization_id` in queries, no message text or tokens in logs and push payloads, no secrets in the client, allowed Sidecar endpoints, package and platform rules.
   - **Keep: deployment.** It checks real configuration that nothing else runs: compose files, Dockerfiles, environment parity, workflows. Drop the ones that only repeat a literal.
   - **Delete: snapshot.** It pins how one feature was written: names, call order, SQL text, markup text, a path, the text of a document, or that a removed thing stays removed.
   - **Delete: duplicate.** A behaviour, contract or manifest test already covers it.
2. Before deleting a test that names a permission, tenant isolation, privacy, encryption, deduplication or data-loss rule, find the behaviour test that fails when the rule is broken. If there is none, write one at the right level, or keep the test. State which in the PR.
3. Delete scanners, helpers and constants that nothing uses afterwards. A kept rule test states its rule in its name.
4. Do not update a snapshot test to make it pass, and do not turn a snapshot into a wider one.

## Constraints

- `testing`, `do-not-do`, `review-gates`. No production code changes.
- Plausible wrong results: deleting by file name without reading; keeping a snapshot because its name mentions security although a behaviour test exists; replacing text matching by reflection over the same private details.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The PR has one table row per touched file: kept, deleted, reason, and for task 2 the name of the behaviour test that covers the rule.
- [ ] No remaining test reads a single named production file as text, except deployment configuration and the exceptions justified in the table.
- [ ] The PR gives the number of test methods and lines before and after.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

Also run each test project that got a new test.

## Out of scope

- Other test projects, except for the new tests of task 2, and any production refactor.
