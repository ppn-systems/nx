# 468 — Forwarding sends what the message is now

> **Type:** fix
> **Scope:** ui
> **Depends on:** PR #615 (on `master`)
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageForwarder.cs`, `ui/Nx.UI.ViewModels/Workspace/Timeline/ShareMessageModalViewModel.cs`
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/MessageTimelineViewModel.cs` only for wiring
> - `ui/Nx.UI.Components/Views/**` only for the share dialog, if it has to show a notice
> - `ui/Nx.UI.Core/Localization/**`, `ui/Nx.UI.Core/Resources/**`, `tests/app/**`

## Findings

Read in the code, not run. Reproduce the first case with a failing test before you change anything; if it does not fail, stop and report that.

- `MessageForwarder.Open` hands the dialog a `ChatMessageItem`, and `ForwardAsync` sends that copy when the member confirms. The dialog can stay open for minutes.
- If the message is recalled, deleted for me, or ends its disappearing time meanwhile, its text still goes out. For a customer conversation, and for a source outside internal chat, it is sent as a plain text message, so no server rule about the source stops it.
- If the message is edited meanwhile, the old text goes out.
- The sharing block is asked again on confirm but not between two targets, though each target is a separate await.

## Tasks

1. On confirm, and again before each target, read the message as the client holds it now. Recalled, removed, expired, or its room is gone for this member: nothing more is sent and the member is told. Edited: the current text is sent.
2. A message the client no longer holds, only because the room's rows were dropped from the cache, is not a removed one. Decide it with what the client knows for certain and say in the PR what happens; when it cannot be told apart, do not send.
3. The dialog's preview must not keep showing the text of a message that was recalled or removed while it was open. The smallest step is to close the dialog with a notice; the note the member typed goes with it, so the notice says why.
4. If some targets were already served when it stops, the notice does not claim that nothing was sent.
5. Look at every other place in these files that keeps a message copy across an await, and list in the PR what you found.

## Constraints

- No text, name or file name of the message in logs.
- Texts in `Strings.resx` (Vietnamese) and `Strings.en.resx`; reuse an existing text where one says it.
- Messages held unsent on this device after an earlier target failed keep working as now.

## Definition of done

- [ ] Tests, each red without the change: recalled, deleted for me, expired and edited while the dialog is open; recalled between the first and the second target; sharing blocked between two targets.
- [ ] One of these tests has a customer conversation as the target.
- [ ] A test that a message whose room was only dropped from the cache behaves as task 2 says.

## Verification

```bash
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release -p:EnableSourceLink=false -p:EnableSourceControlManagerQueries=false
```

## Out of scope

- Recalling copies that were already forwarded.
- Server rules for forwarding.
