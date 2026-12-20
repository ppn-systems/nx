# 276 — Hotfix: master test build broken by 270/273 merge skew

> **Type:** hotfix · **Depends on:** 270, 273 (both merged) · **Owner issue:** #364

## Context

Prompt 270 (PR #358) added `tests/server/Nx.Application.Tests/AttachmentForwardServiceTests.cs`, which constructs `StorageService` with the pre-273 signature. Prompt 273 (PR #361) added an `IRoomAccessStore roomAccessStore` parameter after `IRoomStore roomStore` (`server/Nx.Application/Storage/StorageService.cs:37-46`). Both merged green separately; master `0b346483` no longer compiles `Nx.Application.Tests` (CS7036 at `AttachmentForwardServiceTests.cs:289`), so every PR's `Test (app)` job fails.

## Tasks

1. Fix every compile error in `tests/server/Nx.Application.Tests` caused by the skew, by passing the room-access store that the test already owns (the in-memory chat store implements `IRoomAccessStore`) in the new constructor position. Change only test construction code; production code is not touched.
2. Build and run `tests/server/Nx.Application.Tests` (non-Docker tests locally) and `tests/architecture/Nx.Architecture.Tests`.
3. Close issue #364 with a comment linking the PR (end it with the Claude Code footer).

## Declared paths

- tests/server/Nx.Application.Tests/AttachmentForwardServiceTests.cs
- Any other file under tests/server/Nx.Application.Tests/ that fails to compile for the same reason (list each in the PR body).

## Constraints

- No production code change. Never skip, disable or weaken a test; assertions stay identical.
- Merge `origin/master` before the final push (never rebase).

## Definition of done

- `Nx.Application.Tests` compiles; CI is fully green on both OS jobs.
- Issue #364 closed.
