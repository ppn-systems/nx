# 800 — The notice members accept says that files can be seen and deleted

> **Type:** feat
> **Scope:** `identity`
> **Depends on:** none in code. Parallel: 794 and 797 edit the portal's strings, 796 the app's; keep to your own lines.
> **Declared paths:**
> - `server/Nx.Domain/Identity/PrivacyNoticePolicy.cs`, `server/Nx.Application/Identity/PrivacyNoticeService.cs`
> - `ui/Nx.UI.Core/Models/PrivacyNoticeContent.cs`, `ui/Nx.UI.Core/Resources/*.resx`, `ui/Nx.UI.ViewModels/Shell/PrivacyNoticeGateViewModel.cs`
> - `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/Layout/PrivacyNoticeForm.razor`, `wasm/Nx.Web.ViewModels/Session/**`, `wasm/Nx.Web/wwwroot/privacy/index.html`
> - `installer/legal/**`, `tests/**` for what pins these texts and versions

## Context

The owner decided on 2026-12-31 that administrators get a library in the portal ("Thư viện tệp"): first pictures, then, later the same day, **every file kept in the object storage**, with who, when and where, and deleting them to free storage. He was asked about 1-1 messages and chose to include them. This text replaces the first version of this prompt, which spoke of pictures only. D12 in `AGENTS.md` is amended by 795 to:

> never shows the text of a message or a conversation, with one exception to showing its content: the file library, where whoever the owner grants it sees every file the organization keeps in its storage (pictures, videos and documents of channels, of 1-1 messages and of conversations with customers, profile pictures and logos), with who, when and where, and with a second right deletes those of messages; never the text beside a file; every list, every link given out and every deletion is audited (amended 2026-12-31)

Members must know before the library works, so this merges before 797.

## Findings

Read at `d07f8a00`.

- The notice is version 1 (`PrivacyNoticePolicy.cs:10`, `PrivacyNoticeContent.cs:13`). Its text says only that authorised administrators can see "account details, messages, files".
- The app refuses to record an answer for a version whose text it does not have and asks for an update (`PrivacyNoticeGateViewModel.cs:234-239`). The portal has no version of its own and records whatever number the server names (`AdminSession.cs:623,659`): with a page still in the browser's cache a member reads text 1 and is recorded for 2, and the app then never shows text 2.
- `installer/legal/terms-and-privacy.en.txt` clause 4.5, and its Vietnamese text, promise that administrators cannot read private rooms by default and that oversight never covers 1-1 messages.

## Decided

1. Version **2**. The paragraph gains, in its own sentences: "Người được chủ tổ chức cấp quyền có thể xem, tải về và xóa ảnh, video và tệp trong nhóm, trong tin nhắn riêng 1-1 và trong hội thoại với khách, kể cả những gì đã gửi trước đây. Mỗi lần xem hoặc xóa đều được ghi vào nhật ký." English accordingly. Easy to find, not hidden in the long paragraph.
2. The same fact in the privacy page and in clause 4.5, which names both ways: oversight (channels only) and the file library. Nothing else in the legal texts changes, and nothing is called lawful or reviewed by counsel.
3. The portal has a version of its text and, when the server's differs, asks for a reload or update instead of recording an answer.

## Constraints

- D10, D17. Who already accepted version 1 is asked once more. No text is recorded as accepted that was not shown.
- Say in the PR: an app older than this release cannot get past the notice until it is updated, so Host, app and portal go out together.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Tests: a member of version 1 is asked again and then not; the portal with another version records nothing; app, portal and server agree on the number (one test that fails when only one is raised).
- [ ] Pictures of the notice in app (desktop, phone) and portal, both languages, nothing cut off.

## Verification

Build and test the projects under `tests/` that cover these files, one after another, `Nx.UI.Tests` in parts, then:

```bash
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

## Out of scope

- The library itself; a review by counsel, which stays with the owner.
