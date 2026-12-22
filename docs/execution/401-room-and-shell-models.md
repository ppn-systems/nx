# 401 — Split the active room and app shell view models

> **Type:** refactor
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Rooms/**`, `ui/Nx.UI.ViewModels/Shell/**`
> - `ui/Nx.UI.Components/Views/**/*.axaml`: only binding paths of moved members; not the files of 399 unless nothing else is possible
> - `app/Nx.Shell/ShellApplication.cs`: only the construction of the shell view model
> - `tests/app/Nx.UI.Tests/**`: tests of the types changed here

## Findings

- Verified: `ActiveRoomViewModel` has 796 lines and 14 constructor parameters; `AppShellViewModel` has 748 lines and 17.
- Hypothesis: in `ActiveRoomViewModel` the relationship with the other person (friend request, stranger banner) and the quick room labels are separate from the rest, which belongs together.
- Hypothesis: in `AppShellViewModel` creating the workspace, the life cycle of the session scope and the routing of toasts are separate.
- Hypothesis: `CycleThemeCommand` is used only by tests.

## Tasks

1. Move the relationship and the quick labels into their own view models.
2. Move workspace creation, the session scope life cycle and toast routing into their own types.
3. Remove members that only tests use. Do not split what belongs together to reach a line count.

## Constraints

- No visible change. Every event subscription has one owner that ends it.
- `WorkspaceViewModel` was split recently: change only calls to moved members.

## Definition of done

- [ ] Tests show that sign-out, account switch and losing the session dispose the old scope once and leave no subscription.
- [ ] The new types have tests of their own; tests of moved behaviour move with it and are not doubled.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The composer, the timeline and the settings.
