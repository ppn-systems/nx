# 385 — Run CI on pull requests with a long file list

> **Type:** fix
> **Scope:** ci
> **Depends on:** none
> **Declared paths:**
> - `.github/workflows/ci.yml`

## Context

The required check `CI gate` can be green although no build and no test ran.

## Findings

- Verified: on PR 506 (2,628 files, all but two of them code) `Detect changes` printed `code=false aot=false android=false`, every heavy job was skipped and `CI gate` passed.
- Verified: the classifier runs `if echo "$files" | grep -Eq …` under `set -o pipefail`. `grep -q` exits at the first match; when the list is longer than the 64 KB pipe buffer, `echo` dies of SIGPIPE, the pipeline returns non-zero and the flag stays `false`. Reproduced three times out of three with the 156 KB list; `grep -Eq … <<<"$files"` gives `true` on the same list.
- Verified: the largest file list merged so far was about 47 KB and master's own push runs, which skip the classifier, are green, so no earlier merge is affected.

## Tasks

1. Feed the list to the three `grep` calls without a pipe (here-string), and say why in one comment line.
2. Make the classifier fail closed: when a `grep` ends with an error (exit code above 1), run everything instead of leaving the flag `false`.

## Constraints

- The three patterns, the job names, the outputs and the gate stay as they are.

## Definition of done

- [ ] With the classifier's own shell text, a list of 3,000 `.cs` paths under `server/` gives `code=true aot=true`, a list of 3,000 `docs/` paths gives all `false`, and short lists give the same flags as before. The PR body shows the commands and their output.
- [ ] No `| grep -q` on the file list remains in `ci.yml`.
- [ ] CI on the PR runs all jobs and is green.

## Verification

```bash
python3 -c "import yaml; yaml.safe_load(open('.github/workflows/ci.yml'))"
```

```pwsh
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other workflows, and which paths count as code.
