// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn.Abstractions;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Performance;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>Every way a measurement ends leaves no timer, handler or frame request of it behind.</summary>
[Collection("Headless")]
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class PerformanceStopHeadlessTests
{
    [Fact]
    public Task BeforeTheFirstStart_NothingIsHeld()
    {
        TimerCountingTime time = new();
        return PerformanceScene.RunAsync(
            scene =>
            {
                scene.Scroll(scene.ScrollerOf<ListBox>("TimelineListBox"));

                Assert.Null(scene.Shell.Performance.Measurement);
                Assert.Equal(0, time.Running);
                Assert.Empty(scene.Shell.Performance.Report);
                return Task.CompletedTask;
            },
            clock: time);
    }

    [Theory]
    [InlineData("time", true)]
    [InlineData("button", true)]
    [InlineData("behind", true)]
    [InlineData("account", false)]
    [InlineData("signout", false)]
    public Task AfterEachWayOfStopping_NothingReachesTheMeasurement(string way, bool numbersStay)
    {
        TimerCountingTime time = new();
        return PerformanceScene.RunAsync(
            async scene =>
            {
                ScrollViewer scroller = scene.ScrollerOf<ListBox>("TimelineListBox");
                Guid[] rooms = [.. scene.Vm.ConversationList.Conversations.Select(c => c.RoomId)];
                scene.Start();
                WorkspaceViewModel workspace = scene.Vm;
                PerformanceMeasurement measurement = scene.Shell.Performance.Measurement!;
                scene.Scroll(scroller);
                Assert.Equal(1, time.Running);
                long heard = measurement.Reached;
                ScrollAList(scene);
                Assert.Equal(heard + 1, measurement.Reached);

                switch (way)
                {
                    case "time":
                        time.Advance(PerformanceViewModel.Longest);
                        break;
                    case "button":
                        scene.Shell.Performance.StopCommand.Execute(null);
                        break;
                    case "behind":
                        scene.Shell.SetAppInFront(false);
                        scene.Shell.SetAppInFront(true);
                        break;
                    case "account":
                        await scene.Shell.AttachSessionAsync(new PerformanceRooms("fedcba9876543210").Session).ConfigureAwait(true);
                        break;
                    default:
                        await scene.Shell.SignOutActiveScopeCommand.ExecuteAsync(null).ConfigureAwait(true);
                        break;
                }

                AssertLetGo(scene, time, measurement, workspace);
                Assert.Equal(numbersStay, scene.Shell.Performance.HasReport);
                if (numbersStay)
                {
                    long reached = measurement.Reached;
                    scene.Scroll(scroller);
                    await scene.Vm.SelectRoomAsync(rooms[1]).ConfigureAwait(true);
                    scene.Vm.Navigation.IsMobileConversationOpen = false;
                    scene.Settle();
                    Assert.Equal(reached, measurement.Reached);
                }
            },
            clock: time);
    }

    [Fact]
    public Task AClosedAccount_EndsTheMeasurement_AndDropsTheNumbers()
    {
        TimerCountingTime time = new();
        TimeSpan sinceBoot = TimeSpan.Zero;
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ILocalDataWorkspaceSession>();
        SessionStub.SignIn(session);
        _ = ((ILocalDataWorkspaceSession)session).IsLocalDataOpen.Returns(true);
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        IServerConnectionGateway gateway = Substitute.For<IServerConnectionGateway, ISessionRestoreGateway>();
        return PerformanceScene.RunAsync(
            scene =>
            {
                scene.Start();
                WorkspaceViewModel workspace = scene.Vm;
                PerformanceMeasurement measurement = scene.Shell.Performance.Measurement!;

                sinceBoot = Nx.UI.ViewModels.Shell.AppShellViewModel.OfflineCloseAfter;
                scene.Frame(1_000);

                Assert.Null(scene.Shell.ActiveWorkspace);
                AssertLetGo(scene, time, measurement, workspace);
                Assert.False(scene.Shell.Performance.HasReport);
                return Task.CompletedTask;
            },
            session: session,
            clock: time,
            gateway: gateway,
            sinceBoot: () => sinceBoot);
    }

    // The frame that was asked for before the end still comes; no other follows. A scroll and a change of the
    // workspace reach nothing, also after a sign-out or a closed account, when no list is left to scroll.
    private static void AssertLetGo(PerformanceScene scene, TimerCountingTime time, PerformanceMeasurement measurement, WorkspaceViewModel workspace)
    {
        Assert.Null(scene.Shell.Performance.Measurement);
        Assert.False(scene.Shell.Performance.IsMeasuring);
        Assert.Equal(0, time.Running);
        long reached = measurement.Reached;
        scene.Frame();
        scene.Frame();
        ScrollAList(scene);
        workspace.Navigation.IsMobileConversationOpen = !workspace.Navigation.IsMobileConversationOpen;

        Assert.Equal(reached, measurement.Reached);
    }

    // Says that a list of messages moved, from a stand-in put under the app's view.
    private static void ScrollAList(PerformanceScene scene)
    {
        Panel under = scene.View.GetVisualDescendants().OfType<Panel>().First();
        Border list = new() { Name = "TimelineListBox" };
        under.Children.Add(list);
        list.RaiseEvent(new ScrollChangedEventArgs(default, new Vector(0, 6), default));
        _ = under.Children.Remove(list);
    }

    /// <summary>Counts the measurement's own timer, known by its length.</summary>
    private sealed class TimerCountingTime : FakeTimeProvider
    {
        public TimerCountingTime()
            : base(new DateTimeOffset(2026, 12, 26, 9, 0, 0, TimeSpan.Zero))
        {
        }

        public int Running { get; private set; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            ITimer timer = base.CreateTimer(callback, state, dueTime, period);
            if (dueTime != PerformanceViewModel.Longest || period != Timeout.InfiniteTimeSpan)
            {
                return timer;
            }

            this.Running++;
            return new Counted(timer, () => this.Running--);
        }

        private sealed class Counted(ITimer timer, Action disposed) : ITimer
        {
            private bool _disposed;

            public bool Change(TimeSpan dueTime, TimeSpan period) => timer.Change(dueTime, period);

            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    disposed();
                }

                timer.Dispose();
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
