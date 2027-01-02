# 844 — The code about releases gets a project of its own

> **Type:** refactor
> **Scope:** `client`
> **Depends on:** nothing. May run beside 832 and 834 to 843 (all `wasm/`); none of their paths is touched.
> **Declared paths:**
> - `ui/Nx.Releases/**` (new)
> - `ui/Nx.UI.Core/{Updates,Branding}/**`, `ui/Nx.UI.Core/Nx.UI.Core.csproj`, `brands/Brand.targets`
> - `installer/Nx.Install/**`, `installer/Nx.Install.slnx`
> - `Nx.sln`, `ui/Nx.UI.slnx`, `app/Nx.Desktop.slnx`, `app/Nx.Mobile.slnx`, `tests/Nx.Tests.slnx`
> - every `.cs`, `.axaml` and `.csproj` under `app/`, `ui/`, `tests/app/` and `tests/architecture/` that names a moved type, its namespace or its folder: only that name
> - `.github/workflows/ci.yml`, `.github/labels.yml`, `scripts/**`: only where a path of a moved file stands
> - `.agents/skills/**`, `docs/**` without `docs/execution/`: only where they name a moved path or the reference

**Skills:** `csharp-conventions`, `deploy-and-ci`, `testing`, `avalonia-client`.

## Context

The owner asked why the Windows installer references `Nx.UI.Core` and agreed to this change. The installer needs two things from it: how a release is read, compared, verified and downloaded, and the values of the brand. Neither has to do with the chat client, yet through `Nx.UI.Core` the installer builds against five contract projects too, and a change to chat code rebuilds it. The check of the signature must stay one piece of code for app and installer.

## Findings

Read at `27fb6de8a`.

- Verified: the installer uses `ClientBrand`, `ReleaseChannelManifest`, `ReleaseDecision`, `ReleaseManifestClient`, `ReleaseManifestVerifier`, `ReleaseVersion` and `VerifiedArtifactDownloader`, and nothing else of `Nx.UI.Core`. Those files use the base library and each other only.
- Verified: `AppUpdateSnapshot`, `ManifestUpdateService`, `NullAppUpdateService`, `PhoneAppUpdateService` and `Abstractions/IAppUpdateService` are the updater of the app; the installer does not use them.
- Verified: `brands/Brand.targets` writes `ClientBrandValues` (internal) when the project is `Nx.UI.Core`, in the namespace `Nx.UI.Core.Branding`. `BrandCatalogStructureTests` names the projects that import the brand.
- Verified: `CiChangeFlagTests` names two of the moved paths; they must go on starting the installer's job.
- Suspected: something else names `Nx.UI.Core` only for the brand or the version (`-p:Version`, `scripts/publish-windows.ps1`, the iOS and Android scripts). Look before moving.

## Tasks

1. New project `ui/Nx.Releases`, with no project and no package reference. Namespaces `Nx.Releases` for the six release types and `Nx.Releases.Branding` for `ClientBrand` and the written values. Every place of "Adding a project" in the skill `deploy-and-ci` gets it.
2. Move the seven files with `git mv`. The updater of the app stays in `Nx.UI.Core.Updates` and uses the new project.
3. `Nx.UI.Core` references `Nx.Releases`. `Nx.Install` references `Nx.Releases` and no longer `Nx.UI.Core`. `LayerDependencyTests` allows exactly that.
4. Brand, version and the check of the trademark values are written into the new project and nowhere else. A build of another brand still carries that brand in the app and in the installer.
5. Change detection: a change to `ui/Nx.Releases/**` starts what a change to the two old folders starts today, and a change to other files of `Nx.UI.Core` no longer starts the installer's job unless another rule asks for it. Say in the pull request what changed there.

## Constraints

- No behaviour changes: the same manifest, signature, comparison of versions and download. No text a person reads changes.
- Wrong: a type forwarder, an alias or a `global using` that keeps the old namespace alive.
- Wrong: making an internal type public only to get through. `ClientBrandValues` stays internal.
- No test is deleted or weakened; tests stay in `Nx.UI.Tests`.
- Stay strictly inside `Declared paths`; any required edit outside them is a blocker issue, not an ad-hoc change.

## Definition of done

- [ ] `git grep -n "Nx.UI.Core" -- installer` finds nothing
- [ ] `dotnet list installer/Nx.Install/Nx.Install.csproj reference` names `Nx.Releases` alone, and that project has no reference
- [ ] A build with the other brand of `brands/` carries its name in `ClientBrandValues` of `Nx.Releases`
- [ ] `Nx.UI.Tests`, the architecture tests and a full run of `ci.yml` by hand on the final head pass, the job `Windows installer` among them
- [ ] The pull request gives the size of the x64 and the x86 installer of that run and of the newest run on `master`

## Verification

```bash
dotnet build installer/Nx.Install/Nx.Install.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- Other renames and moves in the client and the installer.
