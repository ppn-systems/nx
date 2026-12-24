# 596: the portal names data subjects and keeps unsaved work

**Type:** fix (admin portal)
**Scope:** the page of data requests for a role without member administration, and two pages that a portal update reloads while they hold unsaved input.
**Depends on:** nothing open. Prompt 597 changes the unit pages; do not touch them.
**Declared paths:**
- `wasm/Nx.Web.ViewModels/Screens/` (`DataRequestsScreen.cs`, `RoutingScreen.cs`, `StorageScreen.cs`)
- `wasm/Nx.Web/Pages/` (`DataRequests.razor`, `ChannelRouting.razor`, `Storage.razor`), `wasm/Nx.Web/Resources/`
- `tests/wasm/Nx.Web.Tests/`
- `docs/execution/596-the-portal-names-data-subjects.md`

## Findings

1. The built-in auditor role holds `compliance.export` and may open the data requests, but not the administrator's list of members, from which `DataRequestsScreen.LoadNamesAsync` takes the names. The refusal is dropped, and `DataRequests.razor:46` shows "Deleted user" for every name it does not have. The auditor cannot tell whose export they download, and may believe that those people were erased. The same words stand there while the names are still loading.
2. The refusal also leaves `_namesStale` set, so each refresh asks again.
3. The button for a customer's request opens a dialog that needs `omnichannel.conversation.read`, which the auditor lacks. It always opens with a permission error.
4. `update.js` reloads the page after a new deployment unless the page reports that it is busy. `ChannelRouting.razor` and `Storage.razor` report a running save only, not changed input. `Settings.razor` and `UnitMembers.razor` do it right.

## Decided

- When the list is refused, or does not hold a subject, the page asks for the profile of each member that is still unnamed, once per member and session, within the server's limit for profiles (read it in the code, and leave room for other pages). Not the member directory: it holds active members only.
- An answer without a name means erased: "Deleted user". Not loaded, refused or failed: a neutral text that the name is not available (vi and en). While loading, neither.
- The button for a customer's request is shown only to someone who may read customer conversations.
- Routing counts as changed when any field or the pool (members, weights, order) differs from what was loaded; storage uses the flag it has. Both report it like the settings page, and withdraw it after a save, a revert and on leaving.
- What the auditor role may do does not change.

## Definition of done

- [ ] With the list refused: a named, a disabled and an erased member each read right; a failed profile reads "not available"; a refresh asks nothing twice; more subjects than the limit allows are named over time without an error on the page.
- [ ] With the list allowed: no profile is asked for a member who is in it.
- [ ] The customer button follows the permission.
- [ ] `RoutingScreen` is unchanged after a load, changed after each kind of edit, and unchanged when the edit is taken back; the pages report it. Without a component test project, say how you checked the pages.
- [ ] Each rule fails a test when it is taken out; list the breaks you tried.

## Constraints

- `AGENTS.md` D10, D12, D17. Skills `admin-portal`, `identity-and-privacy`, `testing`. No server and no wire change.

## Verification

`tests/wasm/Nx.Web.Tests`, `tests/architecture/Nx.Architecture.Tests`, the portal build and its smoke test as the skill describes.

## Out of scope

- Whether the auditor may export at all (open with the owner).
