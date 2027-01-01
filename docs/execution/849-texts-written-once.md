# 849 — The properties of the texts are written by the build

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. 845 to 848, 850 and 851 run at the same time. 844 edits `brands/Brand.targets` too: whoever merges second keeps both sides.
> **Declared paths:**
> - `ui/Nx.UI.Core/{Localization,Resources}/**`, `ui/Nx.UI.Core/Nx.UI.Core.csproj`, a new `.targets` file beside it or `brands/Brand.targets`
> - `tests/app/Nx.UI.Tests/**` for localization, `tests/architecture/Nx.Architecture.Tests/**`
> - `scripts/ci-select.py` only if the new file is not found as read by the project
> - `.agents/skills/avalonia-client/**`, `.agents/skills/prompt-author/**`

**Skills:** `avalonia-client`, `csharp-conventions`, `testing`, `deploy-and-ci`.

## Context

The owner asked on 2027-01-02 for a second round of refactoring: clear names, one place for one thing, a project that is easy to extend. Seven readers went through the repository at `27fb6de8a`, and a second reader checked every proposal in the code. A new text is typed in three files today; afterwards in the two language files.

## Work

Lines and numbers are those of `27fb6de8a`; find a member by its name. Where "What is wrong" and "Do" differ, "Do" holds. One commit for each part.

### 1. Generate LocalizationService.Strings.cs from the resx file (CB03)

**What is wrong.** ui/Nx.UI.Core/Localization/LocalizationService.Strings.cs: 2783 lines, 150 KB, 924 properties, of which 923 are exactly 'X => this.Get(nameof(this.X))' under a doc line that repeats the name. The one exception is AttachmentAddLimit (line 1767), which formats two limits. Every new text shown in axaml is typed in three files; git shows this file changed together with Strings.resx and Strings.en.resx 26 times. 505 of 1429 keys have no property and are reached by string: 490 Get/Format("...") calls, 75 of them for a key that does have a property. No key is missing today, but LocalizationResxTests cannot see a wrong literal. brands/Brand.targets already generates ClientBrand.g.cs for this same project in an MSBuild target without a package.

**Checked by a second reader.** True: 924 accessors, 923 of them mechanical, and the brand target shows the method without a package. Corrections: no class of key constants is needed, because nameof(LocalizationService.X) gives the key once every key has a property. GenerateDocumentationFile is on, so generated public members need doc lines or a CS1591 pragma. PropertyReadScanner treats LocalizationService specially by literal, so the 505 new properties of keys built at run time would be reported as unread.

**Do.** Only the first step. A target beside `Nx.UI.Core` reads the names in `Resources/Strings.resx` with what MSBuild brings (`XmlPeek`), before `CoreCompile` and before the generated editor config, and writes `LocalizationStrings.g.cs` into the intermediate folder: a partial class of `LocalizationService` with one property for each key, `#pragma warning disable CS1591`, inputs and outputs set, so that a build without a change writes nothing. `AttachmentAddLimit` stays by hand in `LocalizationService.cs` and is left out. Delete `LocalizationService.Strings.cs`. Keys made at run time get one rule in the dead-member guard. Add a test that every literal key given to `Get` or `Format` in `ui/` and `app/` exists in the resx. Correct the skills. Replacing the literals and renaming the 22 keys with `Modal` come later.

**Mind.** Compiled bindings in axaml need the properties before the XAML compile step, so the target must run before CoreCompile as the brand target does. Format keys must stay usable as plain text properties. Not built here. The 6 files exclude the key rename and the replacement of literals.

## Constraints

- Behaviour stays as it is, except where a part says that a fault is repaired. A repaired fault gets a test that fails without the repair.
- No packet, opcode, stored value, text a person reads, environment variable or applied migration changes unless a part says so.
- Wrong: a wrapper, alias or second name that keeps the old form alive beside the new one.
- Wrong: widening a part because more could be improved. Write further ideas in the pull request.
- A part whose evidence no longer holds is left out, and the pull request says why.
- No test is deleted or weakened unless a part says so. Instructions in `.agents/skills` that become wrong are corrected in the same pull request.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] Each part is done as written, or the pull request names what was left out and why
- [ ] A build in Visual Studio style (design time, `-p:DesignTimeBuild=true`) still makes the file, and a second build without a change does not write it again
- [ ] Desktop publishes as Native AOT and as win-x86 in CI, and the Android head builds
- [ ] The test projects of every changed project and the architecture tests pass on the final code; the pull request names what only CI can run
- [ ] No new member, type or file is unused, and no old name is left: `git grep` for each name that went finds nothing outside `docs/execution/`

## Verification

Build each changed project and run its test project with `-c Release`, one command at a time, then `tests/architecture/Nx.Architecture.Tests`. Without Docker add `--filter "Category!=Integration"` and say so.

## Out of scope

- The other parts of this round; they have prompts of their own. Everything under `wasm/` and `tests/wasm/` unless a part names a file there.
