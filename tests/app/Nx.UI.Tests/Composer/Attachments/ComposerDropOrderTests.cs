// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>The tray while the files of a drop are still being read.</summary>
public sealed class ComposerDropOrderTests
{
    [Fact]
    public Task ARoomSwitchedDuringTheRead_GetsTheFiles_NotTheOneNowOpen()
        => RunAsync(async workspace =>
        {
            Guid first = workspace.Room.ActiveRoomId;
            Guid second = workspace.ConversationList.Conversations.First(c => c.RoomId != first).RoomId;
            TaskCompletionSource<IReadOnlyList<PickedMediaFile>> read = new();

            Task<bool> adding = workspace.MessageComposer.Attachments.TryAttachAsync(() => read.Task);
            await workspace.SelectRoomAsync(second).ConfigureAwait(true);
            read.SetResult(Files("a.pdf"));
            Assert.True(await adding.ConfigureAwait(true));

            Assert.Empty(Attached(workspace));
            await workspace.SelectRoomAsync(first).ConfigureAwait(true);
            Assert.Equal(["a.pdf"], Attached(workspace));
        });

    [Fact]
    public Task ASecondDrop_DoesNotOvertakeTheFirst()
        => RunAsync(async workspace =>
        {
            TaskCompletionSource<IReadOnlyList<PickedMediaFile>> slow = new(TaskCreationOptions.RunContinuationsAsynchronously);

            Task<bool> first = workspace.MessageComposer.Attachments.TryAttachAsync(() => slow.Task);
            Task<bool> second = workspace.MessageComposer.Attachments.TryAttachAsync(() => Task.FromResult(Files("sau.pdf")));
            Assert.False(second.IsCompleted);
            Assert.Empty(Attached(workspace));

            slow.SetResult(Files("trước.pdf"));
            _ = await Task.WhenAll(first, second).ConfigureAwait(true);

            Assert.Equal(["trước.pdf", "sau.pdf"], Attached(workspace));
        });

    [Fact]
    public Task WithNoComposer_NothingIsRead()
        => RunAsync(async workspace =>
        {
            workspace.Room.IsOverseeReadOnly = true;
            bool read = false;

            Assert.False(await workspace.MessageComposer.Attachments.TryAttachAsync(() =>
            {
                read = true;
                return Task.FromResult(Files("a.pdf"));
            }).ConfigureAwait(true));

            Assert.False(read);
            Assert.Empty(Attached(workspace));
        });

    private static IReadOnlyList<PickedMediaFile> Files(string name)
        => [new PickedMediaFile { FileName = name, ContentType = "application/pdf", Data = [1] }];

    private static string[] Attached(WorkspaceViewModel workspace)
        => [.. workspace.MessageComposer.Attachments.PendingAttachments.Select(static a => a.FileName)];

    [System.Diagnostics.CodeAnalysis.SuppressMessage(
        "Reliability",
        "CA2000:Dispose objects before losing scope",
        Justification = "Ownership of the session transfers to the WorkspaceViewModel.")]
    private static async Task RunAsync(Func<WorkspaceViewModel, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 12, 0, 0, TimeSpan.Zero));
        WorkspaceViewModel workspace = new(
            new FakeWorkspaceSession(time),
            new FakeSynchronousUIDispatcher(),
            new LocalizationService(),
            new FakeFilePickerService(),
            time);
        await using (workspace.ConfigureAwait(true))
        {
            await workspace.InitializeAsync().ConfigureAwait(true);
            await body(workspace).ConfigureAwait(true);
        }
    }
}
