# 795 — Write down the owner's decision on the file library

> **Type:** docs
> **Scope:** `agents`
> **Depends on:** none. 794 edits the admin-portal skill's part on look; keep your edits in your own lines. 796 to 800 build the feature.
> **Declared paths:** `AGENTS.md`, `.agents/skills/admin-portal/SKILL.md`, `.agents/skills/identity-and-privacy/SKILL.md`, `.agents/skills/chat-rules/SKILL.md`, `.agents/skills/omnichannel/SKILL.md`, `docs/pdp-compliance.md`, `docs/deploy/admin-portal.md`

## Context

The owner decided on 2026-12-31 that administrators get a library in the portal ("Thư viện tệp"): first pictures, then, later the same day, **every file kept in the object storage**, with who, when and where, and deleting them to free storage. He was asked about 1-1 messages and chose to include them. This text replaces the first version of this prompt, which spoke of pictures only. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it sees every file the organization keeps in its storage (pictures, videos and documents of channels, of 1-1 messages and of conversations with customers, profile pictures and logos), with who, when and where, and with a second right deletes those of messages; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31)

## Findings

Read at `d07f8a00`.

- D12 says the portal "never shows a message or a conversation's content, and shows a contact only in the CRM" and that it moves "no other file, never one of a conversation or a customer". Copies stand in `admin-portal/SKILL.md:17,21,23,27`.
- `identity-and-privacy/SKILL.md:43`: reading outside one's membership needs `compliance.oversee.read`, "covers channels only (never DMs), goes only through `RoomOverseeService`". Line 74: a presigned URL only after a membership or ACL check; the files of staff records are the named exception.
- `docs/pdp-compliance.md` lists the purposes and what is not done yet.

## Decided

1. In D12, put the sentence quoted above in place of "never shows a message or a conversation's content", keep the rest, and let a contact be shown "only in the CRM and as the place or sender of a file in the file library". Its last sentence says that the portal also loads, but never uploads, the files of the file library.
2. D13, after "edit and recall": "removal of a message's file by an administrator, which keeps the text of the message (amended 2026-12-31)". D14: "whoever holds the right of the file library may see and delete the files of conversations with customers; the platform keeps its own copy (amended 2026-12-31)". No other decision changes.
3. Rules for the skills, each once and where it belongs:
   - The rights are `compliance.file.read` and `compliance.file.delete`: explicit only, held by the Owner role, given to others only by a standing owner. Oversee itself still covers channels only.
   - The list, the links and the deletion go only through the library's own operations. Each writes its audit row, ids and numbers only, before anything leaves the server. There are no small copies, so every link is a link to the original and is recorded as such.
   - The server, not the browser, limits how many files one member may be given in an hour.
   - The text beside a file is never sent to the library. A file of a staff record and an export of personal data appear there by size and kind only; they are opened and deleted only by their own operations and rights. A history cleared for all, a recalled and an expired message are not in it.
   - A message can lose its file and keep its text; it cannot be edited afterwards.
4. `docs/pdp-compliance.md`: the purpose (freeing storage, checking what is kept in the organization's name), who has access, what is recorded, how long, export and erasure, that files of an erased member stay under a placeholder, and that legal review of viewing files of 1-1 messages, of customers and of minors is **open** and belongs to the owner. Claim nothing as lawful.
5. `docs/deploy/admin-portal.md`: the one storage address also serves these files; no new setting.

## Constraints

- Change owner decisions only as written here. The files stay short: replace, do not append a second version of a rule.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No sentence in the declared files contradicts the amended D12; the PR lists each place found with a search for `conversation`, `DM`, `oversee` and `never shows`.
- [ ] `NamingTests` and the instruction checks of the skill `agent-instructions` pass with no new finding.

## Verification

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- Any code; the privacy notice members accept (800).
