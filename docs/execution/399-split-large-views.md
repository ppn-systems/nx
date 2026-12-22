# 399 — Split the settings, contacts and workspace views

> **Type:** refactor
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.Components/Views/{SettingsModalView,ContactsView,WorkspaceView}.axaml` and their code-behind
> - `ui/Nx.UI.Components/Views/{Settings,Contacts,Workspace}/**` (new), `ui/Nx.UI.Components/Themes/**`: only shared button styles
> - `tests/app/Nx.UI.Tests/**`: only tests that name a moved control or file

## Findings

- Verified: the three files have 1447, 1163 and 1271 lines. Settings has nine sections, each shown by its own flag; contacts has a sidebar and four tabs; workspace has a navigation rail, a mobile bar and several dialogs.
- Hypothesis: the same local button styles are repeated for every navigation button in settings and in the workspace rail.
- Hypothesis: `WorkspaceView.axaml.cs` finds the search inputs of the contacts and conversation views and two rail buttons by name. A control in a child view is in another name scope, so the shortcut would do nothing without an error.
- Hypothesis: `ComposerLimitsTests` reads AXAML files by name, and `PhotoViewerAndScreenSnipTests` accepts resource keys only from `Themes/`.

## Tasks

1. One view per settings section, contacts tab, workspace dialog, the rail and the mobile bar. The three parent views keep only layout.
2. Move code-behind with the controls it serves. A parent calls a method of the child view instead of finding its inner controls.
3. Replace repeated local styles by one shared style where the result is the same.
4. Tests that check AXAML text: change them to check the control, or delete them when another test covers the rule.

## Constraints

- No visible or behavioural change: focus, shortcuts, tab order, automation names, mobile layout. Keep `x:DataType` and compiled bindings.
- Do not make hidden sections load later; do not change lists that are not virtualized.
- Keep the parent class names and places.

## Definition of done

- [ ] None of the three parent files has more than 400 lines and no new view more than 400.
- [ ] A headless test shows that the search shortcut focuses the right input in chats and in contacts.
- [ ] Headless tests open every settings section and every contacts tab without a binding error.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The timeline, details and conversation list views.
