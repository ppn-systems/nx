# 874 — The mappers of the wire stand by feature in one folder

> **Type:** refactor
> **Scope:** `handlers`
> **Depends on:** 864 merged. 863, 875, 876 and 877 run at the same time: 863 edits `StaffRecordWireMapper` and the handlers of staff records, 876 splits `DealService` and edits `OmnichannelDealHandlers`.
> **Declared paths:**
> - `server/Nx.Handlers/**`: the mappers; elsewhere a `using` and the name of the class
> - `server/**`: only a `using` or the name of a moved class
> - `tests/server/**`, `tests/contracts/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/**`: paths and names

**Skills:** `wire-and-handlers`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. One class maps ten features, so every change of the inbox edits the same file.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. OmnichannelWireMapper maps ten features in one class (SE09)

**What is wrong.** server/Nx.Handlers/Internal/OmnichannelWireMapper.cs: 722 lines, 55 methods, 19 commits, among the most changed server files. It maps accounts, conversations, messages, customers, deals, routing, tags, quick replies, follow-ups and proxies. Two ToRequest methods (434-476) pass 15 to 17 positional arguments. Staff records, staff files, the library and storage already have their own mapper. 22 server files and 8 test files name the class. The folder Internal mixes mappers, logging and reply helpers.

**Checked by a second reader.** True: 55 methods over ten features, and two requests built by 15 to 17 positions. The split is right. Renaming ChatWireMapper's methods to ToWire is taste and touches more files.

**Do.** Folder and namespace server/Nx.Handlers/Mapping for all *WireMapper classes. Split OmnichannelWireMapper into ChannelAccountWireMapper (accounts, proxies), ConversationWireMapper (conversations, messages, polls, invites), CustomerWireMapper (contacts, customers, book, import, export), DealWireMapper, RoutingWireMapper and InboxCatalogWireMapper (tags, quick replies, follow-ups). Named arguments in the two ToRequest methods. Leave method names.

**Mind.** Low; the compiler finds every caller. It conflicts with open omnichannel work, so time it.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Every field of every packet is mapped as before. The pull request holds a list, made by a script, of each method before and after with its new class and the same body.
- `Nx.Handlers/Internal` keeps logging, replies and fault descriptions.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] The two customer requests name every argument, and a test fills each field of the packet with its own value and finds it in its own place of the request
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
