# 761 — On a phone, contacts live inside "Cá nhân"

> **Type:** feat
> **Scope:** `ui`
> **Depends on:** 759 (merged). 760 and 751 run beside this one and also add strings; 762, 764 and 765 share no other file with it
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/Workspace/MobileTabBarView.axaml`, `Views/MobileMeView.axaml`, `Views/Contacts/ContactsCompactHeaderView.axaml`, `Views/ConversationListView.axaml` (the plus menu only), `Views/AppShellView.Back.cs`, `Themes/NavigationButtonStyles.axaml`
> - `ui/Nx.UI.ViewModels/Workspace/`: `WorkspaceNavigationViewModel.cs`, `WorkspaceViewModel.cs`, `Sections/SectionSwitcher.cs`, `Contacts/ContactsViewModel.cs`, `Conversations/SidebarMessageSearchViewModel.cs`
> - `ui/Nx.UI.Core/Resources/`, `ui/Nx.UI.Core/Localization/`, `ui/Nx.UI.Showcase/`
> - `scripts/android-emulator-signin.py` (only if a step of it breaks)
> - `tests/app/`

## Context

The owner asked on 2026-12-31: on a phone, "Danh bạ" goes into "Cá nhân". Research built and tried this on headless views. The trial is on the branch `trial/smoothness` as `trial/navigation.patch` and `trial/navigation-test.patch` (`git show origin/trial/smoothness:trial/navigation.patch`). It applies to master. Use it as a start, not as the result: it was never reviewed.

## Findings (master 08b46034)

- Tab bar: `MobileTabBarView.axaml:21-200`, contacts at :62-98. `WorkspaceSection.Contacts` has two entries only: the rail button and this tab. No push, link or toast opens it, so a new friend request shows only as the badge.
- The CSKH tab is always shown. Without `omnichannel.conversation.read` its list is blank and says nothing. CRM already hides.
- Compact means the shell is narrower than 780, also a narrow desktop window. The wide layout has the rail.
- `AppShellView.Back.cs:123-129`: Back clears the contacts search, then goes to the chats.
- 759 set `MenuBehavior.ClosesOnChoice` on the plus menus. It hides the menu after the command. The trial's `OnPlusContactsClick` does the same a second time and must not come along.
- The colour of a tapped tab fades for 0.1 s and starts only after the page is built, so the old tab stays lit over the new page.
- A search left in the chat list runs again when contacts opens (`SidebarMessageSearchViewModel:130-136`).

## Tasks

1. Phone tabs: Tin nhắn, CSKH, CRM, Cá nhân. Contacts stays a section.
2. CSKH shows only with the right to read, taken from the permission itself (`OmnichannelPermissions.CanRead`), not from `Customers.IsAvailable`. Without the right there are two tabs. The rail stays as it is.
3. Me page: a row "Danh bạ" directly under the profile card with icon, hint, count and chevron. "Cá nhân" carries the same count and is lit on Me and on contacts.
4. Contacts page on a phone: a 44x44 back button and the placeholder "Tìm trong danh bạ". The tab bar stays. Tapping "Cá nhân" there returns to Me.
5. Back: contacts search, then where contacts was opened from, then the chats, then the app closes. The button and the system Back run one command. The wide layout is unchanged.
6. Plus menu of the chat list: a third entry "Danh bạ" with its count, under a line. Command only, no code-behind. Test where the focus lands when the section change hides the plus button.
7. A phone member who stands on CSKH and loses the right goes to the chats. The trial broke `WorkspaceRoomListReloadTests` with `Customers.IsAvailable`; try the permission. If it cannot be done without bending unrelated tests, leave it out and say so.
8. No colour transition on `Button.tab-nav`.
9. Contacts, like Me, does not run the search left in the chat list.
10. Read `scripts/android-emulator-signin.py` and check each step of it against the new bar and menu.

Unchanged: desktop look, 44 px targets, minimum text size 12 in what you add, accessible names. The condition is `IsCompactLayout`, never "is a phone".

## Tests changed on purpose

`CustomerSectionShellTests.TheFiveTabs_...` (four tabs now), `PhoneListsHeadlessTests.ThePlusMenu_...` (its rule "only what creates" ends), and the two `CustomerAccessTests.LosingTheRight_...` if task 7 stays. Bring the name and the route of `MobileZaloLayoutTests.MobileBottomTabBar_...` up to date. No other expectation changes.

## Definition of done

- A route test by real taps: Me, row, page button, tab, system Back; plus menu closes and Back returns to the chats.
- Badge and accessible names with 0, 3 and 120 pending. Two tabs without the right. Contacts opened wide, then narrowed. The tab lit in the first frame after a switch.
- Bar measured at 320, 360 and 390: equal widths, no cut text, with and without the right.
- Pictures (invented data) at 320 and 360, light and dark: bar, Me, contacts, plus menu.
- UI tests and `tests/architecture/Nx.Architecture.Tests` pass. If the whole UI run ends the test host (out of memory), run it in parts by filter and list every part. A draft pull request with green `CI gate`.
