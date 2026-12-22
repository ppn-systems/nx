# 395 — Reuse message rows in the timeline

> **Type:** refactor, perf
> **Scope:** ui
> **Depends on:** none
> **Declared paths:**
> - `ui/Nx.UI.ViewModels/Workspace/Timeline/**`, `ui/Nx.UI.ViewModels/Collections/**`
> - `ui/Nx.UI.Components/Views/ConversationTimelineView.axaml`: only binding paths that must change
> - `tests/app/Nx.UI.Tests/Timeline/**` and other UI tests that construct the types changed here

## Findings

- Verified: `RebuildTimeline` projects every message again and calls `ReplaceAll`, which raises a Reset. It runs for a new message, a reaction, a star, a pin and loaded media, so the list throws away all rows each time.
- Verified: `MessageEntryViewModel` has about 70 constructor parameters with one production caller, and `TimelineEntryProjector.Project` about 35 with one caller.
- Verified: the avalonia-client skill says that an optimistic message is replaced in place.
- Hypothesis: `DeliveryGlyph` has no reader, and `IsContinuation` only tests.
- Hypothesis: `IsObjectCachedLocally` touches the disk on the UI thread for each attachment row of each rebuild.

## Tasks

1. Reuse a row whose message and row context (grouping, room flags, labels, seen state) are unchanged, and change the collection in place. A Reset is allowed only for a different room.
2. Replace the parameter lists by small immutable parts (header, quote, delivery, attachment), one shared label object and one interface for row actions that takes the row as argument.
3. Move the attachment card state and video opening into its own view model. Move forwarding, arrival counting and attachment actions out of `MessageTimelineViewModel`.
4. Remove dead members, including those only tests read. Read the local cache state once per attachment, not per rebuild.

## Constraints

- No visible change. Scroll position, the "new messages" counter, day separators, grouping and optimistic sends behave as before.
- Keep the virtualization settings and the template selector.

## Definition of done

- [ ] A test with 500 messages shows that one new message changes only the new row and the neighbour whose grouping changes, and that a reaction changes one row; the other row objects are the same instances.
- [ ] A test shows that a running video download keeps its state when a message arrives.
- [ ] No constructor in `Timeline/` has more than 10 parameters.
- [ ] Every `Verification` command exits `0` with `0 Warning(s), 0 Error(s)`.

## Verification

```pwsh
dotnet build ui/Nx.UI.Components/Nx.UI.Components.csproj -c Release
dotnet build app/Nx.Desktop/Nx.Desktop.csproj -c Release
dotnet test tests/app/Nx.UI.Tests/Nx.UI.Tests.csproj -c Release --verbosity minimal
dotnet test tests/architecture/Nx.Architecture.Tests/Nx.Architecture.Tests.csproj -c Release --verbosity minimal
```

## Out of scope

- The composer, and splitting the timeline view.
