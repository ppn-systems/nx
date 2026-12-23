# 516 — The admin portal looks and speaks like one product

> **Type:** fix
> **Scope:** admin portal
> **Depends on:** 502 (PR #668) merged
> **Declared paths:**
> - `wasm/**`
> - `tests/wasm/**`
> - `.agents/skills/identity-and-privacy/SKILL.md`, `.agents/skills/admin-portal/SKILL.md` (only what task 7 names or a rule that becomes wrong)

Read the `admin-portal`, `csharp-conventions`, `identity-and-privacy` and `testing` skills and `wasm/Nx.Web/README.md` first.

## Findings

Ten prompts (502 to 509, 511, 512) added or changed portal pages within a day, each by another session. Nobody has looked at the whole since. Known leftovers:

1. `Pages/Member.razor` and `Pages/Audit.razor` head the column of the person who acted with `Members_Name`; it should say who did it (`Audit_Actor`, if that key exists, else a new one).
2. "End all sessions" on the member page is steered from the Razor page (`EndAllAsync`, `_endingOwn`, `_confirmEndAll`) and has no test. The page's busy flag (`Updates.SetBusyAsync("member", …)`) must be cleared when the page is left while it runs.
3. System roles are stored with English display names (`SystemRoleCatalog`: Owner, Administrator, Supervisor, Compliance Auditor, Omnichannel Agent, Member, Read Only, Guest) and shown as they are in the Vietnamese portal, in about ten places.
4. `.toast-region` sits at the bottom right above dialogs (`z-index: 60`) and covers their buttons.
5. `Pages/QuickReplies.razor` still says that the app does not fill in placeholders (`QuickReplies_Placeholders_NotFilled`). Since PR #669 it does.
6. The smoke check "the saved routing settings come back from the server" failed once and passed on a rerun. The step waits for any `.toast--success` and then reloads. A toast left from an earlier step would let it reload before the save is answered. This is a guess: prove or refute it.
7. `components.css` defines `.figure` twice (PRs #661 to #667 each brought one, about lines 318 and 337); the later rule wins, so the figure of one page is drawn at the size meant for another. The overview had to rename its own class to `.stat` for this reason. The smoke script did not notice any of it.

## Tasks

1. Fix findings 1 to 5 and 7. For 7, one size per purpose with its own class, and a check in `PortalStyleTests` that refuses a second rule for the same selector outside a media query. For 3, a system role (`IsSystem`) is shown under a localized name by its slug, in one helper that every place uses; a custom role keeps the name its administrator typed; an unknown system slug falls back to the stored name. The stored data does not change. For 2, the flow moves to `MemberPageScreen` with tests.
2. Find the cause of finding 6. If the script is at fault, make the step wait for its own save; if the page is at fault, fix the page. Look for the same pattern in the other steps. No longer timeouts and no retries as a cure.
3. Walk through every page as an owner, and as a member with only some rights, with realistic data and with none. Compare: page header and primary action, filters, table and row actions, empty / loading / error / partial states, dialogs (order of buttons, focus on open and after close, Escape), confirmation of destructive actions, success and error messages, dates and numbers, names of the same thing. Write the differences down first, then make them equal; where two ways exist, keep the better one and delete the other.
4. Read every Vietnamese text once in its place. Correct what a school administrator would not understand, what is translated word by word, and different words for one thing. English follows.
5. Phone width: nothing scrolls sideways, targets are at least 44 px, the menu reaches every page.
6. Remove CSS classes, resource keys and components that nothing uses.
7. The `identity-and-privacy` skill lists what adding a permission node touches: add the portal's `PermissionCatalog`.

## Constraints

- D12 holds: organization administration only, no HTTP endpoint, nothing new stored in the browser. No server, contract or socket change and no new feature. What needs one is named in the PR.
- The look is the existing design system (n12d). No redesign, no inline style or script.
- Prompt 517 changes how people are searched in `AuditLogScreen`, `ChannelManagerPicker`, `MembersScreen` and `MemberReading` and may run at the same time. Do not touch the reading of members there.
- Prompt 514 adds audit texts. Keep edits to audit text keys small, and merge `master` when asked.
- Logic belongs in `wasm/Nx.Web.ViewModels` with tests; a Razor page only binds. Do not split large files here.

## Definition of done

- [ ] Tests for the role names (each system slug in both languages, custom role, unknown slug), for ending all sessions (own and another member, partial failure, leaving the page), and for every behaviour changed in task 3
- [ ] A test fails when a system slug of `SystemRoleCatalog` has no portal name, if the test projects can see both; otherwise the PR says why not
- [ ] The cause of finding 6 is stated in the PR with the evidence
- [ ] The smoke script passes three times in a row and prints `SMOKE PASSED`; if it cannot run here, the PR says so
- [ ] The PR lists the differences found in task 3 with what was done about each, and what was left out and why
- [ ] Links to screenshots of every page, light and dark, 1280 and 400 px, looked at by you
- [ ] Every command below exits `0`

## Verification

Build and test `tests/wasm/Nx.Web.Tests` and `tests/architecture/Nx.Architecture.Tests`, build `wasm/Nx.Web`, and run `node wasm/Nx.Web/e2e/smoke.mjs`, as the `admin-portal` skill describes.

## Out of scope

- Member search over 200 people (517), role write conflicts (515), the rights of the built-in auditor role (an open owner question), a duty schedule.
