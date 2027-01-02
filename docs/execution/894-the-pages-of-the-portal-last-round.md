# 894 — The pages of the portal, last round

> **Type:** fix
> **Scope:** `wasm`
> **Depends on:** 831 to 843, 889 and 890 merged. 893 runs at the same time and repairs the shared parts: `Pager`, `FieldError`, toasts, the number beside a title and under a list, tabs, last row of a card. Leave those to it.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/**`
> - `wasm/Nx.Web/Components/{Access,Crm,FileLibrary,Omnichannel,People,StaffRecords}/**`
> - `wasm/Nx.Web.ViewModels/Screens/**`: only what a point needs
> - `wasm/Nx.Web/wwwroot/css/`: access, channels, crm, files, overview, people, person, setup
> - `wasm/Nx.Web/Resources/Strings*.resx`, `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/**`
> - `tests/wasm/**`, `tests/architecture/Nx.Architecture.Tests/**`

**Skills:** `admin-portal`, `testing`, `csharp-conventions`, `identity-and-privacy`.

## Context

The pages of the portal were redesigned in prompts 831 to 843, each group by another session. The coordinator then looked at pictures of every page of the finished portal. This prompt repairs what belongs to one page.

## Work

One commit for each point or small group of points.

1. **Customers, board.** More space above the name than below the last line of a card; the dot of a stage sits lower than its name. On a phone the board opens on the first stage even when it is empty ("Mới 0"): open the first stage that holds someone, else the first. The choice stands as today once a person made it.
2. **Customers, list on a phone.** The stage is cut ("Bán hàng · Bá…"). The stage matters more than the pipeline: write the stage, and the pipeline only when there is room for both.
3. **A customer on a phone.** "…" wraps alone to a line under "Có đơn", "Không mua", "Sửa": keep the four on one line at 360 px. "Hiện giá trị" stands 1 px right of its label.
4. **Steps of a deal.** Under the table three texts stand beside each other and wrap ("Có đơn và Không mua luôn có sẵn. Đang dùng 3/8 bước.", the mark "Mặc định", "Ai dùng: … Quy trình mặc định luôn dùng cho mọi người…"). Say it in one tidy block above the table, with the name of the pipeline, its mark and who uses it, and the number of steps; "Thêm bước" stays near the steps. On a phone "Màu" and the colour stand far apart and "Sửa" takes a line of its own in each row: bring them into the row.
5. **Figures on a phone.** The chosen period is hidden behind "Lọc": show it there ("7 ngày"). The heads of the table of agents break into five lines: use rows, as the other lists do on a phone.
6. **People, list.** The mark "Chưa đăng nhập" stands above the time of a sign-in, which contradicts it. The mark's condition is that the person never signed in or has not changed the first password: say which of the two it is. "thiếu thông tin" begins small while every other mark begins with a capital. On a phone two marks stand one below the other although one line has room.
7. **People, acts on several.** On a phone "…" of the bar drops to a line of its own. The question before locking several says "Thực hiện": name the act and the number ("Khóa 6 tài khoản"), for the other acts alike.
8. **People, import.** The buttons of the list of passwords touch the table below. On a phone a row begins with "Dòng 2" above the name: the name comes first.
9. **The page of one person** reads the whole list of administrators to find one account; 837 brought a read of one account: use it, if it gives the page all that it shows.
10. **Who is on duty.** At 400 px the box sticks to the name ("☐Chủ Sở Hữu") and the grey head "Chọn cả trang" does not span the card. Wide, the sentence, the figure and the time are a loose stack with too large gaps.
11. **Sharing of new conversations.** The column "Nhận nhiều hơn người khác" is hard to read: "Tỷ lệ nhận" with the explanation as the help of the field. The heads of the two cards are 3 px off each other.
12. **Role editor.** Folded groups have more space below the heading than above it; the gaps above "Mở tất cả" and under the field of the name are loose.
13. **File library on a phone.** "Chọn tất cả" stands above the choice of the order and pushes it lower than "Lọc": one line.
14. **A chat room.** The number of members is drawn much larger than the other facts, the fifth fact wraps alone, and the gaps around "Thành viên" are loose.
15. **Storage at 360 px.** Two of the four tabs wrap to two lines: none does; they scroll sideways as elsewhere.
16. **Proxies.** No test of the page covers the errors of the form: the error stands under its field, the focus goes to the first, and a proxy that the server refuses says why.

## Constraints

- D12: no message text, no name of a file of a private channel or a 1-1 message, no name, phone number or search text in an address, a title, a log or the browser's store.
- What a member may not see or do today stays so. No packet, server, migration or contract change.
- Ids, `act-*` classes and keywords in addresses stay. No inline style, no new package, no font. Both languages; Vietnamese is the default and the words are short and plain.
- A spacing, size or colour is one of the tokens, never a number of its own. A shared part is repaired in the shared part, never beside it in one page.
- Wrong: redesigning a page. These are repairs of a design that stands.
- Wrong: repairing a thing at one width only. 360, 400, 768, 1280 and 1440 px, light and dark, English and a very long name are part of it.
- A point whose fault cannot be found any more is left out, and the pull request says so.
- No test is deleted or weakened. Instructions in `.agents/skills` or the README that become wrong are corrected in the same pull request.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The pull request goes through the numbered points one by one: what was wrong, what was done, or why it was left
- [ ] Every point about behaviour has a test that fails without the repair; every point about looks is held by the layout check of `smoke.mjs` where it can measure it, and by a picture before and after that the pull request describes
- [ ] `Nx.Web.Tests`, the architecture tests and `smoke.mjs` with its layout check pass on the final code
- [ ] No new member, class or text key is unused, and none that went is left

## Verification

One command at a time, `-c Release`: build and test `tests/wasm/Nx.Web.Tests`, `tests/architecture/Nx.Architecture.Tests`, then `node wasm/Nx.Web/e2e/smoke.mjs` with `dotnet` in `PATH`; take pictures with `NX_SMOKE_SHOTS=<folder>` and look at each page that changed.

## Out of scope

- The shared parts: 893.
