# 903 — One place for the names of permissions

> **Type:** refactor
> **Scope:** `contracts`
> **Depends on:** 898 and 899 merged. 901, 902 and 904 run at the same time in the screens of the portal and in the tests of the server.
> **Declared paths:**
> - `contracts/Nx.Contracts.Identity/Roles/**`
> - `server/Nx.Domain/Identity/Roles/Permissions.cs`, and server code that holds a node as a literal
> - `wasm/Nx.Web.ViewModels/Session/AdminPermissions.cs`, `wasm/Nx.Web.ViewModels/Screens/Access/PermissionCatalog.cs`
> - `ui/Nx.UI.Core/Omnichannel/OmnichannelPermissions.cs`, and the files of `ui/` and `app/Nx.Shell/` that hold a node as a literal
> - `tests/architecture/Nx.Architecture.Tests/**`, `tests/contracts/**`, `tests/wasm/**`, `tests/server/**`, `tests/app/**`: what the change needs
> - part 2: `socket/Nx.Socket/Chat/**`, `server/Nx.Infrastructure/Persistence/Chat/**`, `server/Nx.Handlers/Chat/ChatFriendHandlers.cs`, and elsewhere only the `using` lines that name a moved namespace
> - `.agents/skills/{identity-and-privacy,csharp-conventions,admin-portal}/**`

**Skills:** `identity-and-privacy`, `wire-and-handlers`, `admin-portal`, `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A misspelt name of a permission in the portal or the app hides a screen and nothing says so.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Permission nodes are written again in the portal and the client, and those copies are not checked against the server (EX02)

**What is wrong.** Source: server/Nx.Domain/Identity/Roles/Permissions.cs (45 constants, then listed again by hand in s_allNodes, about lines 163-212). Copies: wasm/Nx.Web.ViewModels/Session/AdminPermissions.cs (26 constants, other short names), wasm/Nx.Web.ViewModels/Screens/Access/PermissionCatalog.cs (literals; this one is compared with the server by a test), ui/Nx.UI.Core/Omnichannel/OmnichannelPermissions.cs (6), and loose literals in ui/Nx.UI.ViewModels: BrowseGroupsDialogViewModel.cs:27, CreateGroupDialogViewModel.cs:25, CustomerCare/CustomerExportViewModel.cs:24, Workspace/OverseeViewModel.cs:26, Workspace/Rooms/ActiveRoomViewModel.cs:323, and app/Nx.Shell/Services/Session/SocketWorkspaceSession.Organization.cs:17. I found no test comparing AdminPermissions or the client literals with the server; a typo hides a screen without any error. Also OmnichannelPermissionSet (79 files) holds every node of the member, chat and compliance included, so its name misleads.

**Checked by a second reader.** True that AdminPermissions and five client literals are tied to nothing. Not true that no client literal is tested: FriendRequestSend is, in ChannelFriendRequestClientStructureTests. The name PermissionNodes is taken by the portal component Components/Access/PermissionNodes.razor, so it would clash in Razor files. Moving every use would touch about 99 server and 121 test files.

**Do.** A static class `PermissionNames` with one `const string` per node in `contracts/Nx.Contracts.Identity/Roles`. `Permissions` in `Nx.Domain` (which keeps the rules for wildcards, explicit and owner-only nodes), `AdminPermissions` and `OmnichannelPermissions` keep their members and take the values from it, so no call site changes. `PermissionCatalog` and every loose literal of `ui/`, `app/`, `wasm/` and `server/` use it directly. A guard: no string literal equal to a node, or a longer text that begins with one of the areas and looks like a node, stands in production code outside `PermissionNames`. Do not rename `OmnichannelPermissionSet`.

**Mind.** Mechanical but wide: 116 files name AdminPermissions and 79 OmnichannelPermissionSet. Collides with portal prompts in motion, so keep AdminPermissions as aliases to the new constants until those merge; then the first step is about 15 files.

### 2. What prompt 898 left over

**What is wrong.** Prompt 898 gave the friends of chat their own name. Left are the folders and namespaces `Nx.Socket.Chat.Contacts` (`FriendSocketClient`, `IFriendSocketClient`) and `Nx.Infrastructure.Persistence.Chat.Contacts` (the SQL of friends and of conversation labels), the group name `Nx.Chat.Contacts` on `ChatFriendHandlers`, and `ContractNeutralityGuardTests`, which knows three platform words by heart.

**Do.** Friends go to `Friends` and labels to `Labels` in both places, as the contracts name them. The group name of the handler follows its class, unless code reads, logs or stores it: then it stays and the pull request says where. The guard takes its words from the members of `ChannelKind` (each word of a member that names a platform), so that a new platform is covered without an edit there.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- No value changes: a test holds the full list of nodes as literal text, so that a slip in `PermissionNames` is seen; stored roles depend on it.
- `PermissionUseGuardTests` of prompt 899 keeps working for each node. While there, repair its two gaps: a `nameof` of a node does not count as a use, and `//` inside a text does not hide the rest of the line.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] Each guard was seen to fail once: a literal put back, a value changed, a node left without a use
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Whatever the declared paths do not name.
