// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Nx.Shell.Platform;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Fixtures;

/// <summary>Background work that posts while the headless session sets up a dispatch takes nothing from it.</summary>
[Collection("Headless")]
public sealed class HeadlessDispatcherGapTests
{
    [Theory]
    [InlineData("fixture")]
    [InlineData("app")]
    public async Task APostFromAnotherThread_InTheSetupOfTheNextDispatch_LeavesItAbleToStart(string dispatcher)
    {
        IUIDispatcher ui = await SharedHeadlessSession.Instance.Dispatch(
            () => dispatcher == "app" ? new UIDispatcher() : PhoneRoom.UIThreadDispatcher(),
            CancellationToken.None).ConfigureAwait(true);

        // A thread of its own, waited for where it is started: the order is forced, with no guess about time.
        bool posted = false;
        HeadlessTestApp.DuringNextSetup = () =>
        {
            Thread background = new(() =>
            {
                ui.Post(static () => { });
                posted = true;
            });
            background.Start();
            background.Join();
        };

        _ = await SharedHeadlessSession.Instance.Dispatch(static () => true, CancellationToken.None).ConfigureAwait(true);

        Assert.True(posted);
    }

    [Fact]
    public async Task AnOpenedPhoneRoom_HasItsPicturesInItsRows()
        => _ = await SharedHeadlessSession.Instance.Dispatch(
            async () =>
            {
                TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
                Task<WorkspaceViewModel> open = PhoneRoom.OpenAsync(PhoneRoom.Messages("picture"), download: download.Task);
                Assert.False(open.IsCompleted);

                download.SetResult([4, 2]);
                WorkspaceViewModel vm = await open.ConfigureAwait(true);

                await using (vm.ConfigureAwait(true))
                {
                    MessageEntryViewModel[] rows = [.. vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
                    Assert.Equal(2, rows.Length);
                    Assert.All(rows, static row => Assert.Equal([4, 2], row.Message.Attachment!.ImageBytes));
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);

    // Off the UI thread there is no dispatcher to take; taking one there is the fault this room once had.
    [Fact]
    public void APhoneRoom_IsNotOpenedOffTheUiThread()
        => _ = Assert.Throws<InvalidOperationException>(PhoneRoom.UIThreadDispatcher);
}
