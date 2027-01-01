# 853 — The three personal-data exports write through one archive

> **Type:** refactor
> **Scope:** `privacy`
> **Depends on:** nothing. 844 to 851 run at the same time; 847 adds a register of tables in tests. A later prompt adds the sections that are missing, and builds on this one.
> **Declared paths:**
> - `server/Nx.Application/Identity/DataSubjects/**`
> - `tests/server/Nx.Application.Tests/Identity/DataSubjects/**`
> - `server/Nx.Host/Composition/**`, `server/Nx.Host/**`: only the name of a renamed type
> - `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/identity-and-privacy/**`

**Skills:** `identity-and-privacy`, `postgres-and-tenancy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. An export that leaves a section out without a word is a legal fault, so the manifest has to come from what was written.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Member data export: one new section needs edits in six places, and a forgotten one is silent (SC-03)

**What is wrong.** server/Nx.Application/Identity/DataSubjects/DataSubjectExportBuilder.cs:68-293 is one method. Each of 17 list sections repeats read, WriteEntryAsync and, in some but not all, CheckSize; then the count is listed again by hand in the manifest (lines 249-270), and a private WriteXxx follows below. A section also needs a method on IDataSubjectExportReader and a row type in DataSubjectExportRows.cs. Attachments, audit, acknowledgements, sessions, quick replies and pipelines have no size check of their own, later ones do. In the last 52 server commits (files under 80 per commit) this file changed in 7, among the most. ContactExportWriter.cs:268-329 already has the better form (WriteListAsync, WritePagedAsync and a collected 'sections' list), but ContactExportWriter.cs:331-366, GroupSenderExportWriter.cs:285-298 and this class each keep their own copies of WriteEntryAsync, CheckSize, Iso and the nullable helpers.

**Checked by a second reader.** True: each section is read, written and then counted again in a hand-made manifest; about six lack a size check after them; ContactExportWriter already has the better form with a sections list. A forgotten section is silent, and this is the legal export.

**Do.** Add an internal sealed class ExportArchive (zip, destination, maxBytes) with WriteObjectAsync, WriteListAsync<T>(file, section, rows, write, note), WritePagedAsync and WriteManifestAsync; it checks the size after every entry and records name, count, files and note. All three writers use it. Rename so that the three are equal: MemberExportWriter (the member part of DataSubjectExportBuilder), ContactExportWriter, GroupSenderExportWriter; DataSubjectExportBuilder keeps only the choice by request kind. As proposed: internal ExportArchive in Nx.Application/Identity/DataSubjects, used by all three writers, checking the size after every entry and recording the manifest row. The member export needs file name and section name as two arguments (audit-events.json against auditEvents, privacy-acknowledgements.json against privacyAcknowledgements), and the optional note (AnonymousVotesNote). ExportArchive also owns the message files of fixed length. Before the change add a test without Docker that pins the entry names and the manifest sections in order.

**Mind.** File and section names and their order are what people receive: keep each name as it is (attachments.json but section auditEvents for audit-events.json). Integration tests of the exports cover it.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- The entries of the archive, their order, names and content stay as they are, byte for byte where the time does not enter. No section is added or removed here.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The test that pins entry names and manifest sections was written and green before the change, and is unchanged after it
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
