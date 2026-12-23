// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using Avalonia.VisualTree;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.UI.Components.Views;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline;
using Xunit;

namespace Nx.UI.Tests.Timeline;

/// <summary>Headless checks of the older-history strip at the top of the conversation timeline.</summary>
[Collection("Headless")]
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class ConversationHistoryStripHeadlessTests
{
    [Fact]
    public async Task Strip_IsVisibleInAZaloGroup_AndClickCallsTheClientOnce()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        IConversationHistoryClient client = h.Session.ConversationHistoryClient!;
        _ = client.LoadOlderAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Messages, [], Task.FromResult(ConversationHistoryFetchOutcome.Loaded))));

        await RunAsync(h.Vm, c =>
        {
            Assert.True(c.Strip.IsEffectivelyVisible);
            Assert.True(c.Button.IsEffectivelyVisible);
            Assert.Equal(h.Vm.L.HistoryLoadOlder, ((TextBlock)c.Button.Content!).Text);

            c.Click();
            c.Pump();

            _ = client.Received(1).LoadOlderAsync(h.Vm.Room.ActiveRoomId, 1, ConversationHistoryViewModel.PageLimit, Arg.Any<CancellationToken>());
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task Strip_IsAbsent_ForADirectZaloRoom_AndForAFacebookRoom()
    {
        ChannelRecallMenuTimelineTests.Harness direct = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: false).ConfigureAwait(true);
        ChannelRecallMenuTimelineTests.Harness facebook = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.FacebookPage, group: false).ConfigureAwait(true);

        foreach (ChannelRecallMenuTimelineTests.Harness h in new[] { direct, facebook })
        {
            _ = h.Session.ConversationHistoryClient!.LoadOlderAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Unavailable, [], Task.FromResult(ConversationHistoryFetchOutcome.Failed))));
        }

        await RunAsync(direct.Vm, static c => Assert.False(c.Strip.IsEffectivelyVisible)).ConfigureAwait(true);
        await RunAsync(facebook.Vm, static c => Assert.False(c.Strip.IsEffectivelyVisible)).ConfigureAwait(true);
    }

    [Fact]
    public async Task LoadingState_HidesTheButton_AndShowsTheLoadingText()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        IConversationHistoryClient client = h.Session.ConversationHistoryClient!;
        TaskCompletionSource<ConversationHistoryFetchOutcome> finished = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = client.LoadOlderAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(new ConversationHistoryPage(OpStatus.Ok, ConversationHistoryLoadState.Fetching, [], finished.Task)));

        await RunAsync(h.Vm, c =>
        {
            c.Click();
            c.Pump();

            Assert.Equal(ConversationHistoryStripState.Loading, h.Vm.MessageTimeline.History.State);
            Assert.False(c.Button.IsEffectivelyVisible);
            Assert.True(c.Status.IsEffectivelyVisible);
            Assert.Equal(h.Vm.L.HistoryLoading, c.Status.Text);
            finished.SetResult(ConversationHistoryFetchOutcome.Exhausted);
            c.Pump();
        }).ConfigureAwait(true);
    }

    private static async Task RunAsync(WorkspaceViewModel vm, Action<Context> body)
    {
        HeadlessUnitTestSession headless = SharedHeadlessSession.Instance;
        _ = await headless.Dispatch(
            async () =>
            {
                await using (vm.ConfigureAwait(true))
                {
                    ConversationTimelineView view = new() { DataContext = vm };
                    Window window = HeadlessWindows.Track(new Window { Width = 900, Height = 900, Content = view });
                    window.Show();
                    try
                    {
                        Context context = new(view);
                        context.Pump();
                        body(context);
                    }
                    finally
                    {
                        window.Close();
                    }
                }

                return true;
            },
            CancellationToken.None).ConfigureAwait(true);
    }

    private sealed class Context
    {
        public Context(ConversationTimelineView view)
        {
            this.Strip = view.GetVisualDescendants().OfType<Border>().First(static b => b.Name == "HistoryStrip");
            this.Button = view.GetVisualDescendants().OfType<Button>().First(static b => b.Name == "HistoryLoadOlderButton");
            this.Status = view.GetVisualDescendants().OfType<TextBlock>().First(static t => t.Name == "HistoryStatusText");
        }

        public Border Strip { get; }

        public Button Button { get; }

        public TextBlock Status { get; }

        public void Click()
        {
            Assert.True(this.Button.Command!.CanExecute(null));
            this.Button.Command.Execute(null);
            this.Pump();
        }

        public void Pump()
        {
            for (int i = 0; i < 6; i++)
            {
                Dispatcher.UIThread.RunJobs();
                AvaloniaHeadlessPlatform.ForceRenderTimerTick(1);
            }
        }
    }
}
