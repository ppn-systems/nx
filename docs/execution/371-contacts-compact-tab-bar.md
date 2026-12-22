# 371 — Contacts: a compact tab bar that fits without scrolling

> **Type:** fix
> **Scope:** `ui`: Contacts screen (compact layout)
> **Depends on:** none (runs in parallel with 360, 362 and 370)
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/ContactsView.axaml`, `ui/Nx.UI.Components/Views/ContactsView.axaml.cs`
> - `ui/Nx.UI.ViewModels/Workspace/ContactsViewModel.cs`
> - `ui/Nx.UI.Core/Resources/Strings.resx`, `ui/Nx.UI.Core/Resources/Strings.en.resx`
> - `ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs`
> - `tests/app/Nx.UI.Tests/**`

## Context

In the compact layout the four Contacts tabs are long pills in a horizontal `ScrollViewer`. They do not fit, so a scroll bar is drawn over the labels, the fourth tab is out of sight, and on hover the bar covers the text. The owner asked for a redesign (2026-12-22).

Chosen design: a tab bar of four equal columns with short labels and an underline under the active tab. All tabs are visible at 360 px and one tap away, so nothing scrolls.

| Tab | vi-VN | en-US | Badge |
|:--|:--|:--|:--|
| `FriendsList` | Bạn bè | Friends | – |
| `JoinedGroups` | Nhóm | Groups | – |
| `FriendRequests` | Lời mời | Requests | incoming friend requests |
| `GroupInvitations` | Mời nhóm | Invites | group invitations |

## Findings

- Verified: `ContactsView.axaml` holds the pills `MobileContactsPill{Friends,Groups,Requests,Invites}` inside `<ScrollViewer HorizontalScrollBarVisibility="Auto">`. Each repeats the same inline styles.
- Verified: the labels are the desktop navigation texts `ContactsNav*`, such as "Danh sách nhóm đã tham gia". The desktop side navigation and `ActiveTabTitle` need these long texts.
- Verified: the compact header search box is always bound to `Contacts.Friends.FriendsSearchQuery`, on every tab. The groups content has its own box bound to `Contacts.Groups.GroupsSearchQuery`.
- Suspected: on the compact Groups tab two search boxes are therefore visible, and the upper one does nothing there. Confirm in a rendered frame.

## Tasks

1. Replace the `ScrollViewer` and the pills with a four-column tab bar:
   - equal column widths, height at least 44 px so that the touch target is large enough, the whole cell clickable;
   - active tab: `Nx.TextPrimary` text and a 2 px `Nx.Accent` underline at the bottom edge; inactive: `Nx.TextSecondary`, no pill border;
   - labels on one line, trimmed with an ellipsis if they ever do not fit; the badge sits beside the label and is never cut off; counts above 99 show `99+`;
   - one shared style for the four tabs, not four copies.
2. Add the four short labels to both resx files and `LocalizationService.Strings.cs`. The long text stays as tooltip and `AutomationProperties.Name`, with the pending count in the accessible name when there is one.
3. Compact search: the header box filters the active tab. It is bound to the friends query on Friends and to the groups query on Groups, and is hidden on the two invitation tabs, where the two action buttons keep their place on the right. In the compact layout the groups content must not show a second search box.
4. Rename the controls to `MobileContactsTab*` and adapt the tests that use the old names.
5. Tests, headless:
   - `CompactContacts_At360_AllFourTabsAreFullyVisible_WithoutHorizontalScroll`, in vi-VN and en-US, with a two-digit badge on both invitation tabs
   - `CompactContacts_SelectingATab_MovesTheActiveState`
   - `CompactContacts_GroupsTab_HeaderSearchFiltersGroups`
   - `CompactContacts_InvitationTabs_HideSearch`

## Constraints

- `avalonia-client`, `testing`, `do-not-do`: compiled bindings, theme resources instead of literal colours, both languages complete, light and dark themes readable.
- The desktop (wide) layout must not change.
- Plausible wrong fixes: only hiding the scroll bar (the fourth tab is then undiscoverable); shortening the shared `ContactsNav*` texts (changes the desktop navigation); fixed pixel widths.
- Tests that only pin source text are deleted, not updated. List each deleted test with a reason in the PR.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] No `ScrollViewer` with a horizontal scroll bar remains in `ContactsView.axaml`.
- [ ] The tests named in task 5 pass.
- [ ] The PR shows, or describes from rendered headless frames at 360 and 540 px in the dark and light themes, the four tabs with badges.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The wide layout, the content of the four lists, and the bottom navigation bar.
