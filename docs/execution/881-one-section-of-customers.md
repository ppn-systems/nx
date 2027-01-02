# 881 — The parts of the customers section are told of each moment in one place

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** 869 merged. 872, 873, 878 and 882 run at the same time in the app: 872 changes the lines of `WorkspaceViewModel` that read the choices of the customer views, 882 divides `CustomerListViewModel`.
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/**`: `WorkspaceViewModel` with its parts, a new file in `Customers/`, and `CustomerBookViewModel` only for its lock
> - `tests/app/Nx.UI.Tests/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/{avalonia-client,omnichannel}/**`

**Skills:** `avalonia-client`, `omnichannel`, `identity-and-privacy`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new part of the customers section has to be told of rights, reconnect, lock and sign-out in seven places, and one that is forgotten goes on showing customers.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. A CustomerArea that owns the customer parts and their lifecycle (CU7)

**What is wrong.** WorkspaceViewModel.cs is the most changed view model (24 commits; constructor about 400 lines). Each customer part must be told of permissions, reconnect, disconnect, withheld access, a gone conversation, lock and dispose in separate places: the PermissionsChanged lambda ~356-385, connection and session-event lambdas, DisposeAsync, and seven forwarding methods in WorkspaceViewModel.CustomerBook.cs. SetCustomerBookLocked reaches the list only through CustomerBookViewModel.SetLocked (line 234, _list.SetLocked), a hidden chain.

**Checked by a second reader.** True: the same moments are listed in several places of WorkspaceViewModel, the partial CustomerBook.cs and the constructor, and the lock reaches the list only through the book. 'Area' is the portal's word for a menu group (NavArea); the client says section (ActiveSection, IsCrmSection).

**Do.** CustomerSection in Workspace/Customers, built after CU5. It owns stage catalog, writes, Customers, CustomerBook, RecordDetails, CustomerDue and the lifecycle calls of CustomerCare, with PermissionsChanged, Reconnected, Disconnected, AccessChanged, ConversationGone, SetLocked and DisposeAsync. SetLocked calls the list directly and CustomerBookViewModel.SetLocked no longer passes it on. WorkspaceViewModel keeps pass-through properties. WorkspaceViewModel.CustomerBook.cs goes.

**Mind.** Construction and dispose order matter; customer parts also depend on navigation and rooms. Do after CU5.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- First write a test table of every moment (rights changed, connected again, connection lost, access withheld or given back, conversation gone, locked, unlocked, disposed) with what each part does then, keep it green through the change, and put it into the pull request.
- The order of construction and of disposal stays, and nothing is read earlier or more often than today.
- While the app is locked, or access is withheld, no part shows or keeps more of a customer than today (D17).
- The bindings of the views stay.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A test fails when a part of the section is added and not told of one of the moments
- [ ] `WorkspaceViewModel.CustomerBook.cs` is gone
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
