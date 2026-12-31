# 800 — The terms say that administrators can delete stored files

> **Type:** docs
> **Scope:** `identity`
> **Depends on:** none in code. Merges before 797.
> **Declared paths:** `installer/legal/**`, `wasm/Nx.Web.ViewModels/Session/**`, `wasm/Nx.Web/Layout/PrivacyNoticeForm.razor`, `wasm/Nx.Web/Resources/Strings*.resx`, `tests/**` for what pins them

## Context

The owner decided on 2026-12-31 that administrators get a library in the portal ("Thư viện tệp") of every file kept in the object storage, to see what is kept and to delete files to free storage. In a last decision the same day the owner chose that **files of private channels and of 1-1 messages are never opened there**: the library shows only who sent one, when, its kind and its size, and can delete it. This text replaces the earlier versions of this prompt. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it opens the files of public channels and of conversations with customers, profile pictures and logos, and sees of a file of a private channel or of a 1-1 message only its sender, time, kind and size, never its name and never the file; with a second right deletes files of messages, those included; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31)

So nobody gets to see private content they could not see before, and the notice that members accept stays true as it is: it already says that authorised administrators can see account details, messages and files. The owner does not want it changed. **The version of the notice stays 1 and nobody is asked again.**

## Findings

- `installer/legal/terms-and-privacy.en.txt` clause 4.5 and its Vietnamese text say who may read what and do not say that an administrator can delete a stored file.
- The portal has no version of its own for the notice and records whatever number the server names (`AdminSession.cs:623,659`): with a page still in the browser's cache a member could read one text and be recorded for another. This matters at the next change of the notice.

## Decided

1. Clause 4.5, both languages, gets one sentence: authorised administrators may delete stored files to free storage, and of files in private rooms and 1-1 messages they see only the sender, time, kind and size and cannot open them. Every promise already in the clause stays word for word.
2. The portal has a version of its text and, when the server's differs, asks for a reload instead of recording an answer. Done on the branch already; keep it.
3. Take back everything else on the branch: version 2, the new paragraph in app, portal and privacy page, and the padding of issue #1059, with a new commit, not by rewriting history.

## Constraints

- D10, D17. Nothing is called lawful or reviewed by counsel.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The diff against master holds only items 1 and 2 and their tests; `PrivacyNoticePolicy` is unchanged and a member of version 1 is not asked again.
- [ ] A test shows that a portal page with another version records nothing.

## Verification

Build and test the projects under `tests/` that cover these files, one after another, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The library itself; a review by counsel, which stays with the owner.
