# 895 — A wrong text key of the app fails the build

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** the generated properties of `LocalizationService` are on master, 891 and 892 merged. 896 runs at the same time and edits only the rows of messages in `ui/Nx.UI.Components/Views/Timeline/Rows`.
> **Declared paths:**
> - `ui/**` and `app/**`: lines that pass a text key as a literal, and uses of the renamed keys
> - `ui/Nx.UI.Core/Resources/Strings*.resx`: names of the keys only
> - `tests/app/**`, `tests/architecture/Nx.Architecture.Tests/**`
> - `.agents/skills/avalonia-client/**`, `.agents/skills/testing/**`

**Skills:** `avalonia-client`, `testing`, `csharp-conventions`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. The first step, properties generated from the resx file, is merged. About 475 places still pass the key as a string, and a typing error there shows the key on the screen instead of failing the build.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Generate LocalizationService.Strings.cs from the resx file (CB03)

**What is wrong.** ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs: 2783 lines, 150 KB, 924 properties, of which 923 are exactly 'X => this.Get(nameof(this.X))' under a doc line that repeats the name. The one exception is AttachmentAddLimit (line 1767), which formats two limits. Every new text shown in axaml is typed in three files; git shows this file changed together with Strings.resx and Strings.en.resx 26 times. 505 of 1429 keys have no property and are reached by string: 490 Get/Format("...") calls, 75 of them for a key that does have a property. No key is missing today, but LocalizationResxTests cannot see a wrong literal. brands/Brand.targets already generates ClientBrand.g.cs for this same project in an MSBuild target without a package.

**Checked by a second reader.** True: 924 accessors, 923 of them mechanical, and the brand target shows the method without a package. Corrections: no class of key constants is needed, because nameof(LocalizationService.X) gives the key once every key has a property. GenerateDocumentationFile is on, so generated public members need doc lines or a CS1591 pragma. PropertyReadScanner treats LocalizationService specially by literal, so the 505 new properties of keys built at run time would be reported as unread.

**Do.** Two commits. (1) Rename the 22 keys that still say `Modal` (`git grep Modal` in `Strings.resx`) to `Dialog`, in both languages and at every use; check first that the new name is free; the texts stay. Other names in code that say `Modal` for a dialog go too if they are names of our own. (2) Replace `Get("X")` and `Format("X", …)` by `Get(nameof(LocalizationService.X))`, or by the property where the value is just read, in `ui/` and `app/`. A key put together at run time, or kept in a table as a string, becomes `nameof` in the table where the whole key stands there; where it is truly composed it stays, and a test walks the values that can occur and finds each key in both files. Then a guard test in the architecture tests: no literal key is passed to `Get` or `Format` under `ui/` and `app/`, with the remedy in its message. Tests under `tests/` may keep literals: an expected text is clearer so.

**Mind.** Compiled bindings in axaml need the properties before the XAML compile step, so the target must run before CoreCompile as the brand target does. Format keys must stay usable as plain text properties. Not built here. The 6 files exclude the key rename and the replacement of literals.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- No text a person reads changes, in either language. Compare the values of both resx files before and after by script and say so in the pull request.
- `PropertyReadScanner` and the dead-member guard treat `LocalizationService` in a special way: a key that only `nameof` names must still count as used, and a key nobody uses must still be found.
- Do the replacement by script, then read the whole diff.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] `git grep` finds no `Modal` in keys and no literal key in `ui/` and `app/`
- [ ] The guard fails for a literal put in on purpose, and the pull request shows it
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
