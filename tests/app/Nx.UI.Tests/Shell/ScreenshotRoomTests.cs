// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Shell;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Shell;

/// <summary>A screenshot taken by hotkey stays with the room in which the capture started.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "The shell owns the attached sessions and disposes them.")]
public sealed class ScreenshotRoomTests
{
    [Fact]
    public Task RoomChangedDuringTheCapture_LandsWhereItBegan() => RunAsync(async (shell, capture) =>
    {
        WorkspaceViewModel workspace = shell.ActiveWorkspace!;
        Guid first = workspace.Room.ActiveRoomId;
        Guid second = workspace.ConversationList.Conversations.First(c => c.RoomId != first).RoomId;
        Task capturing = shell.CaptureScreenCommand.ExecuteAsync(true);
        await workspace.SelectRoomAsync(second).ConfigureAwait(true);

        capture.Finish();
        await capturing.ConfigureAwait(true);

        Assert.Empty(workspace.MessageComposer.Attachments.PendingAttachments);
        Assert.True(shell.Toast.IsVisible);
        await workspace.SelectRoomAsync(first).ConfigureAwait(true);
        _ = Assert.Single(workspace.MessageComposer.Attachments.PendingAttachments);
    });

    [Fact]
    public Task ServerChangedDuringTheCapture_LandsInTheServerItBeganOn() => RunAsync(async (shell, capture) =>
    {
        WorkspaceViewModel first = shell.ActiveWorkspace!;
        Task capturing = shell.CaptureScreenCommand.ExecuteAsync(false);
        await shell.AttachSessionAsync(ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions)).ConfigureAwait(true);
        WorkspaceViewModel second = shell.ActiveWorkspace!;
        Assert.NotSame(first, second);

        capture.Finish();
        await capturing.ConfigureAwait(true);

        Assert.Empty(second.MessageComposer.Attachments.PendingAttachments);
        _ = Assert.Single(first.MessageComposer.Attachments.PendingAttachments);
    });

    [Fact]
    public Task WorkspaceClosedDuringTheCapture_AttachesNothingAndSaysNothing() => RunAsync(async (shell, capture) =>
    {
        WorkspaceViewModel closed = shell.ActiveWorkspace!;
        Task capturing = shell.CaptureScreenCommand.ExecuteAsync(true);
        await shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);

        capture.Finish();
        await capturing.ConfigureAwait(true);

        Assert.Empty(closed.MessageComposer.Attachments.PendingAttachments);
        Assert.False(shell.Toast.IsVisible);
    });

    private static async Task RunAsync(Func<AppShellViewModel, GatedCapture, Task> body)
    {
        FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 15, 0, TimeSpan.Zero));
        GatedCapture capture = new();
        AppShellViewModel shell = FakeWorkspaceShell.Create(
            new FakeSynchronousUIDispatcher(), time, startInWorkspace: false, screenCaptureService: capture);
        await using (shell.ConfigureAwait(true))
        {
            await shell.AttachSessionAsync(new FakeWorkspaceSession(time)).ConfigureAwait(true);
            await body(shell, capture).ConfigureAwait(true);
        }
    }

    private sealed class GatedCapture : IScreenCaptureService
    {
        private readonly TaskCompletionSource<ScreenCaptureOutcome> _outcome = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task<ScreenCaptureOutcome> CaptureAsync(bool includeAppWindow, CancellationToken ct = default) => _outcome.Task;

        public void Finish() => _outcome.SetResult(new ScreenCaptureOutcome(true, "nx-capture-test.png", 1024L));
    }
}
