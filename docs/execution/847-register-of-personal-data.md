# 847 — A table with personal data cannot be forgotten

> **Type:** test
> **Scope:** `privacy`
> **Depends on:** nothing. 845, 846 and 848 to 851 run at the same time.
> **Declared paths:**
> - `tests/server/Nx.Application.Tests/Identity/DataSubjects/**` and a new register beside it
> - `docs/pdp-compliance.md` or the document that holds this list today
> - `.agents/skills/identity-and-privacy/**`, `.agents/skills/postgres-and-tenancy/**`

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `testing`, `agent-instructions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. Owner decision D17 asks that export and erasure cover personal data. Nothing fails today when a new table is left out.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A new table with personal data: nothing fails when erasure, export or retention is forgotten (EX03)

**What is wrong.** The skill .agents/skills/identity-and-privacy/SKILL.md says it itself: 'No test fails if you forget.' It was forgotten before: prompt 575 added board items, friend requests, labels and reactions to the member export afterwards; 171, 317 and 689 were follow-ups of the same kind. DataSubjectSql.* changed in 11 commits. I compared the 77 tables of tests/server/Nx.Application.Tests/Snapshots/schema-catalog.txt with the DataSubject and Retention SQL: among the tables that refer to a member or contact but are not named there, and for which I found no written reason, are message_hidden, omni_contact_merge_log, omni_conversation_read, omni_deal_step, omni_deal_pipeline_member, omni_routing_agent and organization_unit_member. omni_channel_friend_request is named for erasure but not for export. This is a text comparison: cascades or generic statements may cover some of them, so these are open questions, not proven leaks.

**Checked by a second reader.** Checked: none of the seven tables is named in the erasure, export or retention SQL or in docs/*.md, and omni_channel_friend_request only in the erasure. Nothing fails today when a new table is forgotten (D17).

**Do.** Add tests/server/Nx.Application.Tests/DataSubjects/PersonalDataCoverageTests.cs. It reads schema-catalog.txt (no Docker) and requires one register row for each table that has a member, contact or provider-user column or free text: erase, export, retention, each with either the name of the SQL statement or a written reason. The test checks that a named statement mentions the table. The failure message names DataSubjectSql.Erasure/Export, RetentionSql and docs/pdp-compliance.md. Fill in the register once; real gaps become their own fixes. As proposed. The test finds candidate tables in schema-catalog.txt by column (member_id, *_by, *_member_id, contact_id, provider user or phone columns, free text) and demands a register row with erase, export and retention, each either a constant that exists and names the table, or a written reason. Gaps without an owner's answer stand in the register as 'open' with an issue number, not with an invented reason. Real gaps are separate fixes.

**Mind.** Low for the code. Filling the register needs a decision per table, and may uncover gaps that need an owner's answer.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- This prompt repairs no gap. Each real gap (personal data that no export, erasure or retention reaches, also not by a cascade) is listed in one issue without the label `blocked`, with table, columns and what a person would miss, and stands in the register as open with the number of that issue. Write the issue in general words: the repository is public.
- A reason in the register is checked in the SQL or in the foreign keys, never guessed.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Removing one row of the register, and adding a table with `member_id` to a copy of the catalog, each make the test fail with a message that says what to do
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
