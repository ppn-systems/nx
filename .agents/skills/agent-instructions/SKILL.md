---
name: agent-instructions
description: >-
  How to change AGENTS.md and the skills under .agents/skills without making
  them stale, duplicated or unloadable: what belongs in them and what does
  not, where each kind of rule lives, the format rules, and the checks to run.
  Use when editing AGENTS.md, CLAUDE.md or any file under .agents/, when a
  change makes an instruction wrong, and when deciding whether a pull request
  needs to touch the instructions at all.
---

# Maintaining the agent instructions

## What these files are for

They hold what an agent cannot get from the code near its task: owner decisions, rules no test enforces, the files that must change together, how to work in this environment. They are not documentation of the code.

Most past edits to these files only mirrored code: names, field lists, table definitions, status paragraphs. Each one was a chance to go stale, and agents follow stale instructions. So:

- **Do not restate code.** No packet or field lists, table definitions, opcode values, project inventories, environment variable catalogues or "implemented in prompt N" notes. Name the file, type or test that holds the truth and say what to do with it.
- **A feature PR normally does not touch these files.** It does when it changes a rule, a procedure or a "files that change together" list, adds a trap worth one line, or renames something a file names.
- **An instruction that turned out wrong is fixed in the same PR** that found it.

## Where things live

| Kind | Place |
|:--|:--|
| Owner decision | `AGENTS.md`, numbered. Only the owner changes one. A long decision has its short form there and its full text at the top of one skill. |
| Build, test and environment facts every session needs | `AGENTS.md` |
| Rules and coupled files of one area | that area's skill |
| Procedure for a role (author, execute, review, orchestrate) | that role's skill |
| Detail that only some tasks in an area need | a `reference/` file, linked from the skill with a sentence saying when to read it |
| Background for people (legal, operations) | `docs/` |

One home per rule. Elsewhere, point to it by decision number or skill name; do not repeat it.

## Writing

- State the rule, then the reason in a clause when it is not obvious. A reason lets the reader handle the case the rule did not foresee.
- Plain sentences. No capitals for emphasis; reserve "never" for rules without exceptions, and say what to do instead.
- If a test enforces the rule, name the test. If nothing enforces it, say so: those are the lines that matter most.
- Name things that exist: paths, types and commands are checked (below). Prefer a folder or a type over a line number.
- Mark what you could not verify, especially behaviour of Nalix and `Zalo.Net`, whose source is not in this repository.
- No model identifier except the worker-model rule in `prompt-orchestrate`; no personal data, no secrets, no text copied from other repositories.
- The word Organization is never shortened; `NamingTests` scans these files too, and a three-letter top-level domain in a link trips the same test, so write links without one.

## Format

- `AGENTS.md` stays at the repository root under that name: tests locate the root by it. `CLAUDE.md` only imports it. Keep `AGENTS.md` short; it is paid for in every session.
- A skill is `.agents/skills/<name>/SKILL.md` with YAML front matter: `name` equal to the folder name (lowercase letters, digits, hyphens) and a `description` under 1024 characters that says what the skill covers and when to use it, in words a task would contain. The description is all an agent sees when it decides whether to load the skill.
- Keep a skill to what one task needs; put the most important rules first. References are one level deep.
- `.claude/skills` is a link to `.agents/skills`, so tools that look in either place find the same files. Do not add a second copy.
- Every skill has a row in the table at the end of `AGENTS.md`. That table, not the description, is what reliably makes an agent load a skill.

## Checks before you push

1. Every path, type and command the files name exists:

   ```bash
   python3 .agents/check_instructions.py
   ```

2. The naming guard, because CI does not run for a change that touches only these files:

   ```bash
   dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
   dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal --filter "FullyQualifiedName~NamingTests"
   ```

3. For a larger rewrite, give a fresh session a realistic task with the old and the new text and compare what it does. An instruction is worth its place only if behaviour changes.
