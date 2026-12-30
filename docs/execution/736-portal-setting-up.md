# 736 — Make setting up a shop simple

> **Type:** feat
> **Scope:** `wasm`, channels, settings and the pages around them
> **Depends on:** 733 (58ca79b6) and 734 (a00450d4), merged. 718 (staff record details) is still running. May run beside 716, 717, 735 and 737; all share the text files, README and smoke, so merge `origin/master` when told.
> **Declared paths:**
> - `wasm/Nx.Web/Pages/`: `Channels.razor`, `ChannelRouting.razor`, `Proxies.razor`, `Availability.razor`, `QuickReplies.razor`, `Settings.razor`, `Storage.razor`, `Rooms.razor`, `Announcements.razor`, `Units.razor`, `UnitMembers.razor`
> - `wasm/Nx.Web/Components/`: `AccessTokenDialog.razor`, `AccountProxyDialog.razor`, `ChannelManagerDialog.razor`, `GroupSenderRequestDialog.razor`, `ProxyPicker.razor`, `QrLoginDialog.razor`, `StorageHolderTable.razor`
> - `wasm/Nx.Web.ViewModels/Screens/`: `ChannelAccountsScreen.cs`, `ChannelPresentationTable.cs`, `AccessToken*.cs`, `RoutingScreen.cs`, `OrganizationSettingsScreen.cs`, `OrganizationLogoScreen.cs`, `SignInRulesScreen.cs`, `Storage*.cs`, `Announcement*.cs`, `QuickRepl*.cs`, `Rooms*.cs`, `OrganizationUnit*.cs`, `Proxy*.cs`, `EgressProxiesScreen.cs`, `AvailabilityScreen.cs`
> - For decision 10 only: `wasm/Nx.Web.ViewModels/Screens/OverviewScreen.cs`, `wasm/Nx.Web/Pages/Overview.razor`
> - `wasm/Nx.Web/wwwroot/css/`: the setup sheet
> - `wasm/Nx.Web/Resources/Strings.resx`, `wasm/Nx.Web/Resources/Strings.en.resx`
> - `wasm/Nx.Web/e2e/smoke.mjs`, `wasm/Nx.Web/README.md`, `.agents/skills/admin-portal/SKILL.md`
> - `tests/wasm/Nx.Web.Tests/`

## Context

These pages are opened seldom, by somebody who does not remember them. The owner finds the words too technical and sees things nobody needs. Show what matters for the choice made, and say it in the shop's words. Use the pieces of 733 as README describes them.

## Findings

Read at 0f5667c1, before 733 (58ca79b6) and 734 (a00450d4) were merged: look every line up again; markup, sheets, titles and the smoke test have changed. Pictures of all pages after 733 are on the branch `pictures/733-portal-look`. 734 fixed the names and order of the menu and made each page's title its word in the menu, which below 900px is hidden from sight: keep that.

- `Pages/Channels.razor:18-21` puts one solid button per platform beside each other, `#channels-add-<Kind>`; smoke uses these ids.
- `Pages/ChannelRouting.razor:48-182` always shows every setting. The server uses them by mode:

  | Setting | Manual | SelfClaim | RoundRobin | LoadBalanced |
  |:--|:-:|:-:|:-:|:-:|
  | Who sees the conversations | yes | yes | yes | yes |
  | First to reply gets it | | yes | | |
  | Online only, most unanswered, back to the same person | | | yes | yes |
  | People who take part | | see below | yes | yes |
  | Weight, shuffle, apply now | | | yes | |

  Proof, under `server/`: `Nx.Application/Omnichannel/Routing/RoutingEngine.cs:94-98,122-130,157-161,211,262-274`; `Nx.Application/Omnichannel/Messaging/OutboundMessageService.cs:125`; `Nx.Infrastructure/Persistence/Omnichannel/PostgresAutoAssignStore.cs:143-161`; `AutoAssignPicker.PickLeastLoaded`, which reads only when each person last got one. `ConversationSql.cs:38` also reads mode and first replier for who may see a conversation. **Not checked:** what the list of people does in SelfClaim.
- `Pages/Settings.razor` has a form for the name (:17-28), the logo (:30-68), a switch (:71-85) and a form for sign-in rules (:88-133) that asks before it saves (:142-146). Each has its own save. Nothing asks when the page is left with a change. Smoke uses `#settings-name-save` (`e2e/smoke.mjs:3787-3804`) and `#sr-save` with `#sr-confirm` (:3850-3872).
- `Pages/QuickReplies.razor` puts the short code first and shows raw placeholders and an order number (:30,82-118). `Pages/Announcements.razor:96-100` demands an end as date and time.
- `Pages/Storage.razor:33-107` shows a total, a limit, four tables and long help. Smoke reads `#storage-total`, `#storage-warning`, `#storage-limit-*` and `#storage-rooms`.
- `PortalPageInputTests.cs:120-135` changes the routing mode and then a weight, and checks when the page counts as changed.

## Decided

1. **Channels:** one button "Kết nối tài khoản" with a menu of platforms from `ChannelPresentationTable`; ids `#channels-add-<Kind>` stay on its entries. With one platform the button connects directly. A row's visible button is only what is urgent (sign in again, new access code); the rest is in "…".
2. **Facebook:** three numbered steps. "Mã truy cập Trang" | "Page access code" replaces the word token. No link to an outside page.
3. **How customers are shared out:** the mode comes first, as choices with one sentence each: "Tự giao tay", "Ai nhận trước thì giữ", "Lần lượt từng người" | "One after another", "Người đang ít việc nhất". Below stands only what the mode uses, by the table above. Rare ones are under "Tùy chỉnh thêm". Weight is "Nhận nhiều hơn" | "Gets more". Changing the mode keeps what was typed for another; values not shown are saved as they were.
4. **Settings:** one page with "Tên và logo", "Tin nhắn nội bộ" and "Đăng nhập", and one `#settings-save` in a `.save-bar` that appears after the first change and names what is unsaved, with "Bỏ thay đổi".
   - The question about sign-in rules comes first. Then only what changed is sent, the name first.
   - If one part fails, the bar stays and names that part and its reason; it never says that everything was saved.
   - The switch and the logo act at once, with a toast.
   - Leaving with a change asks, but only while the member is signed in and still has the right to the page. After a lost session or right nothing holds them there.
5. **Quick replies:** text first, then title, then "Gõ tắt" | "Short code", filled from the title without marks and free to change until the member edits it. Placeholders are buttons that insert at the cursor. The preview uses invented example names. The order number leaves the list; in the form it stands under "Tùy chỉnh thêm".
6. **Storage:** one sentence and a bar; the limit under "Đặt giới hạn"; one table with a choice of kinds, months, people or rooms. The ids smoke reads stay on what they name.
7. **Announcements:** the end is "1 ngày", "3 ngày", "1 tuần" or an own date; the page shows the date that results.
8. **Rooms, staff groups, duty, proxies:** the table, filter bar and empty state of 733; one visible action per row; one sentence of introduction at most.
9. A failed save says "Chưa lưu được. {reason}".
10. **Overview with no channel account:** the green line does not speak of channels. It names the system alone where that was checked; where nothing else was checked, there is no green line. "Bắt đầu" stays as 734 made it.

## Tasks

1. Find out in `server/` what the list of people does in SelfClaim. Show it there only if it has an effect, and put the proof in the PR.
2. Change the pages as decided, in both languages.
3. Tests: which settings each mode shows; hidden values are sent unchanged; settings saved in part keep the bar and name the part; no question after a lost session or right; the short code stops following the title once edited; the end of an announcement for each choice; one and two platforms on the channels button; the overview's line with no channel account, with and without another checked source.
4. Smoke: connecting an account through the menu, each mode of sharing out, one save for name and rules with its question, a page left with and without a change, storage by its ids.
5. README and the skill where they describe these pages.

## Constraints

- D12, D15, D16, D17. Only `ChannelPresentationTable` names a platform in the portal; no page branches on one. No secret, access code or proxy password is shown again or kept in the browser.
- Do not merge the requests of the settings page into one on the server; they stay separate, with their own rights and answers.
- A hidden setting must not be reset by saving.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] The tests of task 3 fail when their rule is reverted; the smoke steps of task 4 pass.
- [ ] No text on these pages names a server variable or shows a raw placeholder, in either language, except the placeholder inside the reply being written.
- [ ] The save bar covers neither a field in focus nor the bottom bar at 390px.
- [ ] Every present setting is still reachable; the PR lists where each went.
- [ ] Screenshots before and after of each page, each sharing mode and the connect dialogs at 1366x768 and 390x844, light and dark, invented data only. The executor looked at each and lists what it corrected.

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

- Any change to how customers are shared out on the server. Customer tags: 735. A link to Meta's help, and hiding the kind "Lớp": questions for the owner.
