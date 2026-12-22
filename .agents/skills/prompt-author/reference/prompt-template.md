# Prompt template

Copy the block into `docs/execution/<N>-<slug>.md` and fill every placeholder. Add a section when the work needs one (for example a target layout). Leave `Verification` out only when the prompt changes no code.

````markdown
# <N> — <imperative title>

> **Type:** feat | fix | refactor | perf | test | docs | ci | chore
> **Scope:** <area, e.g. `server/chat`, `ui/timeline`, `satellites/sidecar`>
> **Depends on:** <prompt numbers that must be merged first, or `none`; name prompts that run in parallel on nearby files>
> **Declared paths:**
> - `<path or glob this prompt may create or edit, one per line>`

## Context

<Why this is needed, in a few sentences. Name the owner decisions it touches by number.>

## Findings

- Verified: <fact you checked in the current tree, naming the type, method or file>
- Suspected: <hypothesis and the check that confirms or refutes it, or `none`>

## Tasks

1. <Outcome to reach, and where. Prescribe a design only where it matters.>
2. <The tests that must exist, and what each must prove.>

## Constraints

- <Owner decision or skill rule that bounds the solution.>
- <The plausible wrong result, and why it is wrong.>
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] <Observable behaviour with the exact status, field or state.>
- [ ] <Test `<Class>.<Method>` passes, and fails when the change is reverted.>
- [ ] <Every Verification command ends with 0 warnings and 0 errors.>

## Verification

```bash
dotnet build <path/to/project.csproj> -c Release
dotnet test <path/to/tests.csproj> -c Release --no-build --verbosity minimal
```

## Out of scope

- <What must not change, even if it is adjacent.>
````
