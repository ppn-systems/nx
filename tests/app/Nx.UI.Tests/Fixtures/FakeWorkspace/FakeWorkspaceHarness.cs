// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;

namespace Nx.UI.Tests.Fixtures.FakeWorkspace;

/// <summary>An initialized workspace over the fake session, and what the wiring tests do with its rooms.</summary>
internal static class FakeWorkspaceHarness
{
    public static async Task RunAsync(DateTimeOffset now, Func<WorkspaceViewModel, FakeWorkspaceSession, LocalizationService, Task> body)
    {
        FakeTimeProvider time = new(now);
        LocalizationService loc = new();
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new FakeSynchronousUIDispatcher(), loc, new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await body(vm, session, loc).ConfigureAwait(true);
            }
        }
    }

    public static ConversationListItemViewModel[] Groups(WorkspaceViewModel vm)
        => [.. vm.ConversationList.Conversations.Where(static c => c.Kind != ConversationKind.Direct)];

    public static async Task CreateOwnedGroupAsync(WorkspaceViewModel vm)
    {
        await vm.CreateGroupDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
        vm.CreateGroupDialog.Candidates[0].IsSelected = true;
        vm.CreateGroupDialog.Name = "Nhóm kiểm thử";
        await vm.CreateGroupDialog.ConfirmCommand.ExecuteAsync(null).ConfigureAwait(true);
    }
}
