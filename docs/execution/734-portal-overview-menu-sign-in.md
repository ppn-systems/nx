# 734 — Make the overview, the menu and the sign-in page plain

> **Type:** feat
> **Scope:** `wasm`, overview, menu words and order, sign-in pages, unknown address
> **Depends on:** 733, merged (58ca79b6). 718 runs beside this and touches the same `Strings*.resx`, `smoke.mjs`, README and skill: whoever merges second merges `origin/master` and keeps both. 716 waits for this.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/Overview.razor`, `wasm/Nx.Web/Pages/Login.razor`, `wasm/Nx.Web/App.razor`, `wasm/Nx.Web/Layout/`
> - `wasm/Nx.Web/Components/OverviewFigure.razor`, `OverviewStatus.razor`, `AuthPage.razor`, `LegalLinks.razor` there
> - Titles only, to match the menu: `wasm/Nx.Web/Pages/`
> - `wasm/Nx.Web.ViewModels/Screens/`: `NavArea.cs`, `NavItem.cs`, `OverviewScreen.cs`, `OverviewBlock.cs`, `OverviewFigures.cs`, `CareReportScreen.cs`, `CarePeriodChoice.cs`; where `OverviewScreen` is registered
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/wwwroot/css/`: the overview, frame and sign-in rules
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

The owner wants the portal redone so that it looks good, and has said before that it uses too many technical words and shows things nobody needs. After 733 the frame is new. This prompt redoes what a shop's administrator meets first: signing in, the menu, the overview.

## Findings

Read at 0f5667c1, before 733 was merged (58ca79b6): look every line up again, the frame's markup, the sheets and the smoke test have changed. 733's pictures of all pages are on the branch `pictures/733-portal-look`. `VM` is `wasm/Nx.Web.ViewModels/Screens/`.

- The overview has seven sections: verdict, channels, storage, members, requests, sign-ins, activity (`Pages/Overview.razor`), and says the same trouble twice, in the verdict and in its card. Nothing polls (`VM/OverviewScreen.cs:23`). The verdict is built at :172-197 and :217-238 from relogin, connections down, overdue and failed requests, lockouts and storage, so those loads stay needed.
- Open requests that are not overdue are shown only at `Overview.razor:120`.
- The four numbers a shop wants (waiting, unassigned, open, longest wait) exist only on the figures page (`Pages/Statistics.razor:76-84`), through `GetCareReportAsync` (`VM/CareReportScreen.cs:147`). Its day bounds are the private `Bounds()` (about :293).
- **Trap:** "unassigned" there counts open direct conversations (`server/Nx.Infrastructure/Persistence/Omnichannel/CareReportSql.cs:15-23`). The customer book filters contacts without anybody in charge (`CustomerBookSql.cs:83`). The two numbers differ.
- Page order comes from `VM/NavItem.cs`, not from the array of the area (`VM/NavArea.cs:16-24,36`). `NavAreaTests.cs:20` pins it.
- Several titles are not the menu's word: "Số liệu" opens "Thống kê chăm sóc khách hàng" (`Nav_Statistics`, `Stats_Title`). "CRM", "Giám sát", "Quy trình" and "Nhóm tổ chức" are not a shop's words. "Nhóm tổ chức" and "Phòng ban" (`Staff_Department`) may mean the same to the owner; that question is open.
- Sign-in: server and change stand before the fields (`Layout/LoginForm.razor:33-61`). The key screen has labels in capitals only and names a server setting, `Server:PublicKeyHex` (`Layout/ServerTrustForm.razor:105-114`). The mismatch screen is at :124-139.
- The shell shows `#relogin-notice` on every page (`Layout/MainLayout.razor:110-116`). An unknown address renders an empty frame (`App.razor`, NotFound).
- Smoke pins: "Mọi thứ đang ổn", and in `#overview-members` "Hoạt động 1" and "Thiết bị đang đăng nhập" (`e2e/smoke.mjs:3403-3407`); `#overview-members a.stat__link` (:659); `#overview-activity .activity li` (:3396); `#overview-storage` (:3892); the notice on `/channels` and `/members` (:3528-3555); the language and theme choices above the title at 1440, 900 and 360 (:3324-3335); `Tags` to `QuickReplies` by link (:2000,2045). `OverviewScreenTests.cs:40` builds the screen.

- 733 left the shared pieces described in `wasm/Nx.Web/README.md`; the markup of the frame stands in the wide order (brand, rail, strip, account) so that Tab works in every browser. The figure tiles of the overview have a rule in `overview.css`.

## Decided

1. **Menu**, Vietnamese | English, pages in this order:

   | Area | Pages |
   |:--|:--|
   | Tổng quan \| Overview | |
   | Khách hàng \| Customers | Khách hàng, Việc cần làm, Số liệu \| Figures, Bước bán hàng \| Sales steps |
   | Nhân sự \| People | Nhân viên, Vai trò, Nhóm nhân viên \| Staff groups |
   | Kênh \| Channels | Tài khoản kênh \| Channel accounts, Trực nhận khách, Thẻ khách hàng, Trả lời nhanh, Proxy |
   | Tổ chức \| Company | Cài đặt \| Settings, Thông báo, Nhóm chat, Dung lượng |
   | Nhật ký \| Log | Nhật ký hoạt động, Dữ liệu cá nhân \| Personal data |

   Entries without an English word keep the present one. If "Khách hàng" does not fit on one line at 360px, the area is "Khách". The English area says "Company" because "Organization" does not fit and is never shortened. `NavArea` takes pages in the order of its own array. Rights stay as they are.
2. **A page's title is its word in the menu.** Below 900px, where the strip already names the page, the title is hidden from sight but stays in the document and keeps taking focus.
3. **Overview, in this order:**
   - **What needs you.** Each trouble is one line, the whole line a link. With none, a green line says only what was checked: "Kênh và hệ thống đang ổn" | "Channels and system are fine". Whenever requests are open and not overdue, a quiet line "2 yêu cầu dữ liệu cá nhân đang chờ" with its link, not amber.
   - **"Khách hàng lúc này"**, for `report.read`: the four numbers, the time they were read ("lúc 09:41") and a small reload button. Somebody waiting is in `--warning`. The heading leads to Số liệu. **"Chưa giao cho ai" has no link**, for the reason in the findings. The block loads and fails on its own: it is not part of the verdict, `Attention`, `IsChecking`, `CanRetryVerdict` or the right to open the page. It uses the same day bounds as the figures page, shared and not copied. It never polls.
   - **"Kênh và nhân viên"**, one card: one sentence, "5 kênh và 12 nhân viên đang hoạt động", then only what is unusual and not already said above. The link to those who have not signed in yet stays.
   - **Last actions**, three, and a link to the log. It loads last.
   - The cards for storage, requests and sign-ins go. Their data still feeds the first block.
4. **First day** (no channel account): "Bắt đầu" with up to two steps, each only for whoever may do it: "Kết nối tài khoản kênh đầu tiên" and "Thêm nhân viên". A step that is done goes away.
5. `#relogin-notice` is not shown on the overview, which says the same.
6. **Sign-in, wide:** on the left the headline "Quản trị tổ chức của bạn", never broken inside "tổ chức", and "Khách hàng, nhân viên và kênh nhắn tin, ở cùng một nơi."; on the right the form. Below the button: "Quên mật khẩu? Nhờ một quản trị viên khác đặt lại." At the very bottom the server's name and "Đổi máy chủ".
7. **Sign-in, below 900px:** a coloured strip at most 96px high with logo and name, then the form at once; language and theme below the button.
8. **First connection to a server:** title "Kiểm tra máy chủ lần đầu", one sentence on whom to ask for the code, the code in mono, one button to go on. No setting name, no capitals. **The mismatch screen stays a hard stop**, with no button that accepts the new key.
9. **Unknown address:** inside the frame, "Không có trang này" and a button to the overview.

## Tasks

1. `NavArea`, words in both languages, titles, tests.
2. `OverviewScreen` and the page. Keep `#overview-members`, `#overview-activity` and the ids 716 will read; its line belongs in the first block.
3. The sign-in pages and the unknown address.
4. Change exactly the smoke lines of the findings that a decision contradicts, and add: the green and a troubled overview, the customer block failing alone, a reader without `report.read`, the first day, an unknown address.
5. Tests: the order of the menu; titles equal menu words; a failing care report changes neither the verdict nor its retry; no request for it without the right; both first steps by right.
6. README and the skill where they name areas, pages or the overview.

## Constraints

- D2, D10, D12, D17: no contact, message or phone number on the overview; nothing new stored in the browser.
- Do not link "Chưa giao cho ai" to the customer book.
- The green line must not claim more than was checked.
- No line above "Khách hàng lúc này" may wait for it.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 5 fail when their rule is reverted; the smoke steps of task 4 pass.
- [ ] At 1366x768 the overview shows the first two blocks without scrolling, with one trouble present.
- [ ] At 390x844 the e-mail, the password and the button of the sign-in page are visible without scrolling, and the language can be changed.
- [ ] At 360px every area name is readable and not cut, in both languages.
- [ ] Screenshots before and after of each changed page (overview well, in trouble and on the first day; sign-in; first key; mismatch; unknown address) at 1366x768 and 390x844, light and dark, invented data only. The executor looked at each and lists what it corrected.

## Verification

```bash
dotnet build wasm/Nx.Web/Nx.Web.csproj -c Release
dotnet build tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release
dotnet test tests/wasm/Nx.Web.Tests/Nx.Web.Tests.csproj -c Release --no-build --verbosity minimal
dotnet build tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --no-build --verbosity minimal
```

Then the smoke run as README describes it; it ends with `SMOKE PASSED`.

## Out of scope

- A way back for an administrator who is alone and forgot the password: none was found, and it is a question for the owner.
- Hiding a kind of group such as "Lớp". Any server change.
