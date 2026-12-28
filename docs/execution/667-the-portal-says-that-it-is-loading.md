# 667 — The portal says that it is loading

- **Type:** fix (portal)
- **Scope:** members of the portal's screens that no page uses
- **Depends on:** PR #876 (merged). 666 and 668 to 670 run at the same time; each deletes its own lines of `DeadMemberAllowList.cs`.
- **Declared paths:** `wasm/`, `tests/wasm/`, `tests/architecture/Nx.Architecture.Tests/DeadMemberAllowList.cs`

## Findings

- `AvailabilityScreen.IsLoading`, `OrganizationSettingsScreen.IsLoading` and `ProxyDirectory.IsLoading` are set and no page reads them. Other pages draw the state with `ListState`. PR #876 deleted the same member of `CareReportScreen` and `SignInRulesScreen`; look at what their pages show while they load.
- `RoutingScreen.AvailableMembers` is the search result without the members already in the pool; the page lists every result.
- `QuickRepliesScreen.Placeholders`, `OrganizationUnitRow.RoomId`: no page uses them.
- `ServerTrust.WarnsAboutMissingKey`: the start-up log already warns (`Program.cs`), and without a configured key the user confirms the key on screen.

## Decided

1. On a slow connection each of the five pages shows that it is loading, in the way the other pages do, and never an empty or a default value as if it were the answer. A page that already does so by other means keeps it.
2. The routing page offers only members who are not in the pool, or shows that they are; choose what fits the page and use one list.
3. The placeholders a quick reply may hold are named where the reply is written, if the page does not do so already.
4. `WarnsAboutMissingKey` and every member still without a use are deleted, with the tests that only read them. The behaviour of key trust does not change.

## Definition of done

- A component test for each page: loading, loaded, failed.
- Pictures of the changed pages, light and dark, in a comment on the PR.
- The portal keeps its look.

## Constraints

- D12: nothing about a message, a contact or a conversation. No inline style or script (CSP). Texts in both resx files, short, without parentheses.

## Verification

`Nx.Web.Tests`, the portal's browser smoke test, `Nx.Architecture.Tests`.

## Out of scope

Working hours and escalation of routing: the owner decides on them.
