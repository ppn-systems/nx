# Prompt template

Copy everything inside the outer block into `docs/execution/<N>-<slug>.md` and replace every `<…>`.

---

````markdown
# <N> — <imperative title>

> **Type:** feat | fix | refactor | perf | test | docs | ci | chore
> **Scope:** <layer/slice, e.g. `server/chat`, `ui/timeline`, `app/socket`, `satellites/sidecar`, or `shared: <area>`>
> **Depends on:** <prompt numbers that must be merged first, or `none`>
> **Declared paths:**
> - `<path or glob this prompt may create or edit, one per line>`

## Context

<Why this is needed, in 3–6 sentences. Reference locked architecture rules in `AGENTS.md` or ADR decisions if applicable.>

## Findings

- Verified: <fact verified in current tree> — `<path:line>`
- Suspected: <hypothesis and exact check to confirm or refute it, or `none`>

## Tasks

1. <Concrete step: exact file path, C# type/interface, method signature, packet/opcode, SQL query, or AXAML view.>
2. <Concrete step + required unit/integration/UI test class and method names.>

## Constraints

- <Applicable Nx rule + owning skill, e.g. "Scope every SQL query by `organization_id` with forced RLS and add a cross-organization isolation test (`identity-and-deployment`, `testing`, `do-not-do`).">
- <C# 14 / Native AOT discipline: 2-line PPN Systems Apache-2.0 header, explicit types (`no var`), `this.` on instance members (not `_fields`), no `Nx`/`Nalix`/`Avalonia` type prefixes, no `System.Security.Cryptography` in `server/` (`csharp-aot`).>
- <The plausible wrong fix and why it is wrong.>
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] <Observable behavior with the exact status/opcode/field/UI state verified.>
- [ ] <Test `<TestClass>.<Method_State_Expectation>` passes.>
- [ ] <All `Verification` build and test commands exit `0` with `0 Warning(s), 0 Error(s)`.>

## Verification

```pwsh
# Run sequentially — never run dotnet build/test in parallel, and target .csproj directly:
dotnet build <path/to/project.csproj> -c Release
dotnet test <path/to/test-project.csproj> -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- <What must not be changed or added, even if adjacent.>
````
