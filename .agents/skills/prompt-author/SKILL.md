---
name: prompt-author
description: >-
  Use when asked to write, draft, or "viết"/"soạn" a numbered execution prompt
  for an Nx feature, bug, contract, server, satellite, or Avalonia UI task
  instead of implementing it immediately — investigate first, pick the next free
  number in docs/execution/, declare the allowed paths, write a falsifiable
  Definition of Done, and never execute the prompt you authored.
---

# Author an execution prompt

Execution prompts are often run unattended by a smaller model (`prompt-orchestrate` dispatches Sonnet executors). Write every prompt so a careful junior engineer can finish without asking a single question: exact file paths, exact C# types/methods/opcodes, exact `.csproj` verification commands, and zero "as appropriate".

## Steps

1. **Investigate before writing.** Read the code, skills (`.agents/skills/`), and ADRs involved. Cite every verified fact as `path:line` and keep **verified** facts strictly separate from **suspected** ones. Check `git log --oneline origin/master -- <paths>` and `docs/execution/` (if present) for earlier prompts touching the same area.
2. **Scope one concern, one slice.** Cross-cutting shared files get their own dedicated prompt (or explicit `Depends on` sequencing):
   - Wire contracts & golden manifest: `contracts/Nx.Contracts.*`, `tests/contracts/Nx.Contracts.Tests/wire-manifest.v1.txt`
   - PostgreSQL migrations: `server/Nx.Infrastructure/Migrations/Scripts/*.sql`; the baseline is `0001_baseline.sql`, the next free script is `0002_*.sql`
   - Host composition roots: `server/Nx.Host/Startup.cs`, `server/Nx.Host/Program.cs`, `app/Nx.Shell/ShellApplication.cs`, `wasm/Nx.Web/Program.cs`
   - Shared localization resources: `ui/Nx.UI.Core/Resources/Strings*.resx`, `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`, `wasm/Nx.Web/Resources/Strings*.resx`
   - Build/package configuration: `Directory.Build.props`, `Directory.Packages.props`, `.editorconfig`, `Nx.sln`, `**/*.slnx`
3. **Pick number `N`:** Run `git fetch origin master`. Compute `N` = highest `<N>` in `git ls-tree --name-only origin/master docs/execution/` (or `0` if `docs/execution/` does not exist yet on `origin/master`) + 1, and ensure `N` is strictly greater than any number on open remote prompt branches (`git ls-remote origin "refs/heads/*/[0-9]*-*"`). Re-check immediately before committing.
4. **Write** `docs/execution/<N>-<slug>.md` using [`reference/prompt-template.md`](reference/prompt-template.md). Fill every section; delete none.
5. **Self-check:**
   - Every Definition of Done item names the exact observable value it checks (e.g., "`SendMessage` (`0x2010`) targeting a room in organization A returns `MutationResult` with `OpStatus.NotFound` when sent by an authenticated session bound to organization B"), never vague claims like "X works" or "no regressions".
   - `Declared paths` covers every file the tasks and tests will create or edit, and nothing more.
   - `Constraints` names the relevant Nx skills (`do-not-do`, `csharp-aot`, `nalix-core`, `chat-domain`, `omnichannel`, `avalonia-client`, `identity-and-deployment`, `testing`, `review-gates`) and calls out the most plausible wrong fix.
   - `Verification` commands target specific `.csproj` files sequentially (never `Nx.sln`, never parallel `dotnet` builds) and can fail on warnings (`-c Release`).
   - Never write a task or Definition of Done item that pins, caps or lowers a file line count (no "budget" or "measured size" wording, no rule about raising or lowering a size); enforce the design with a structural assertion instead (forbidden references, dependency direction, required types, interface segregation, no new partials).
6. **Commit** on branch `<type>/<N>-<slug>` cut from freshly fetched `origin/master`: `docs(execution): prompt <N> — <subject> [exec/<N>]`, and push the branch.
7. **Never execute the prompt you wrote.** Report the prompt file path, a two-sentence summary, and what was explicitly left out of scope.
