# 826 — The instruction check reports nothing again

**Skills:** `agent-instructions`, `identity-and-privacy`.
**Depends on:** nothing. 824 (names in the client) may run at the same time and edits `.agents/` only for a renamed name.

## Why

`python3 .agents/check_instructions.py` exits 1 on `master` with 13 findings (issue 1088). A check that always fails hides the next real one, and every prompt has to explain it away.

## Findings (at `6c611061`)

Two are true:
- `.agents/skills/identity-and-privacy/SKILL.md:50` names `RoleAuthorizationPolicy.IsStaffRole`, which is gone. `Permissions.IsOwnerOnlyNode` now covers the staff record nodes and the file library nodes; find who reads it.
- `.agents/skills/avalonia-client/SKILL.md:28` writes the class `ClientTheme` as a path, `app/Nx.Shell/Theme/ClientTheme`.

Eleven are the checker's:
- `docs/pdp-compliance.md:93-96`, `152`, `193` name files inside the member's export (`board-items.json` and the like). They exist as strings in `server/Nx.Application/Identity/DataSubjects/DataSubjectExportBuilder.cs`.
- `.agents/skills/deploy-and-ci/SKILL.md:31` names constants of `scripts/test-in-parts.py` (`WHOLE_ON_WINDOWS`, `PARTS`, `THREADS`), and the checker does not know names defined in Python files.

## Decided

1. Correct the two instructions to what the code does; no rule changes its meaning.
2. The checker learns two things: names assigned or defined at the top level of a `.py` file under `scripts/`, and a file name that stands as a whole quoted string in a source file. No list of exceptions grows.
3. Keep both narrow: a name that appears only in a comment or in another document is still a finding.
4. If the checker runs in CI or in a guard test today, leave that as it is; do not add a job.

## Tasks

1. The two corrections.
2. The checker. Prove it: for each of the two new rules, write a wrong name into a skill and a document, show the finding, and take it back (output in the pull request).

## Declared paths

`.agents/check_instructions.py`, `.agents/skills/identity-and-privacy/SKILL.md`, `.agents/skills/avalonia-client/SKILL.md`. Not `docs/pdp-compliance.md`, not `deploy-and-ci`.

## Definition of done

- [ ] `python3 .agents/check_instructions.py` exits 0 with 0 findings, and checks at least as many paths and identifiers as before
- [ ] An invented file name in `docs/pdp-compliance.md` and an invented constant in a skill are still reported
- [ ] The architecture tests pass (`NamingTests` at least)
- [ ] The pull request says "Closes" for issue 1088 if it is open
