// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Components.Controls.Lists;
using Nx.UI.Components.Views.Timeline;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Timeline.Rows;

/// <summary>Blocks stand in for the messages of a conversation of which nothing is stored, and only then.</summary>
[Collection("Headless")]
public sealed class MessagePlaceholderHeadlessTests
{
    [Fact]
    public async Task NothingStored_ShowsBlocksAfterTheDelay_AndTheRowsReplaceThemAtTheBottom()
    {
        Server server = new();
        await server.ShownAsync(async (host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            Task opening = host.Workspace.SelectRoomAsync(Server.Room.RoomId);
            host.Pump();
            SkeletonRows skeleton = host.Find<SkeletonRows>("MessagesSkeleton");
            MessageListView list = host.Find<MessageListView>("Messages");

            Advance(time, 199, host);
            Assert.False(skeleton.IsVisible);
            Advance(time, 1, host);
            Assert.True(skeleton.IsVisible);
            Assert.Equal(0, list.Opacity);
            Assert.True(host.Find<TextBlock>("MessagesLoadingText").IsVisible);

            Advance(time, 50, host);
            answer.SetResult(Server.Messages(40));
            await opening.ConfigureAwait(true);
            host.Pump();

            // Rows win over the blocks' minimum time.
            Assert.False(skeleton.IsVisible);
            Assert.Equal(1, list.Opacity);
            ScrollViewer scroll = list.GetVisualDescendants().OfType<ScrollViewer>().First();
            Assert.True(scroll.Extent.Height > scroll.Viewport.Height);
            // At the end as the list counts it, and where it already stood while the blocks covered it.
            Assert.InRange(scroll.Extent.Height - scroll.Viewport.Height - scroll.Offset.Y, -1, 24);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task TheMembersStillAskedFor_DoNotHoldTheMessagesBack()
    {
        Server server = new();
        await server.ShownAsync(async (host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new();
            _ = server.Session.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(members.Task);
            Task opening = host.Workspace.SelectRoomAsync(Server.Room.RoomId);
            Advance(time, 210, host);

            answer.SetResult(Server.Messages(3));
            host.Pump();

            Assert.False(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
            MessageListView list = host.Find<MessageListView>("Messages");
            Assert.Equal(1, list.Opacity);
            Assert.True(list.IsHitTestVisible);
            Assert.Equal(3, list.GetVisualDescendants().OfType<ListBoxItem>().Count(static r => r.DataContext is MessageEntryViewModel && r.IsEffectivelyVisible));
            Assert.False(opening.IsCompleted);
            members.SetResult([]);
            await opening.ConfigureAwait(true);
        }).ConfigureAwait(true);
    }

    // A wide window opens a conversation from the disk by itself, and the server's load completes that opening.
    [Fact]
    public async Task TheMembersStillAskedFor_DoNotHoldBackTheConversationOpenedByItself()
    {
        Server server = new();
        server.Session.Stored(Server.Room);
        TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
        TaskCompletionSource<IReadOnlyList<ConversationMemberItem>> members = new();
        _ = server.Session.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(members.Task);
        FakeTimeProvider time = new();
        Task opening = Task.CompletedTask;
        await ConversationViewHost.RunAsync(
            () =>
            {
                WorkspaceViewModel workspace = server.Session.Create(time: time);
                opening = workspace.InitializeAsync();
                return Task.FromResult(workspace);
            },
            async host =>
            {
                Advance(time, 210, host);
                Assert.True(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);

                answer.SetResult(Server.Messages(3));
                host.Pump();

                Assert.False(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
                Assert.Equal(3, host.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());
                Assert.False(opening.IsCompleted);
                members.SetResult([]);
                await opening.ConfigureAwait(true);
            },
            width: 900).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnEmptyConversation_WaitsForTheBlocksToLeave()
    {
        Server server = new();
        await server.ShownAsync(async (host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            Task opening = host.Workspace.SelectRoomAsync(Server.Room.RoomId);
            Advance(time, 210, host);

            answer.SetResult([]);
            await opening.ConfigureAwait(true);
            Advance(time, 299, host);
            Assert.True(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
            Advance(time, 1, host);
            Assert.False(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task StoredMessages_AreNeverCovered()
    {
        Server server = new();
        _ = server.Session.Session.LoadCachedMessagesAsync(Server.Room.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Server.Messages(3)));
        await server.ShownAsync(async (host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            bool shown = false;
            host.Workspace.Room.MessagesLoading.PropertyChanged += (_, _) => shown = true;
            Task opening = host.Workspace.SelectRoomAsync(Server.Room.RoomId);

            Advance(time, 1000, host);
            Assert.False(shown);

            answer.SetResult(Server.Messages(3));
            await opening.ConfigureAwait(true);
            Assert.False(shown);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AReconnect_ShowsNoBlocks()
    {
        Server server = new();
        await server.ShownAsync(async (host, time) =>
        {
            await host.Workspace.SelectRoomAsync(Server.Room.RoomId).ConfigureAwait(true);
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            bool shown = false;
            host.Workspace.Room.MessagesLoading.PropertyChanged += (_, _) => shown = true;
            server.Session.Session.ClearReceivedCalls();

            server.Session.Connect(WorkspaceConnectionState.Reconnecting);
            server.Session.Connect(WorkspaceConnectionState.Connected);
            Advance(time, 1000, host);

            // The control: the reconnect did ask for the messages again.
            _ = server.Session.Session.Received().LoadMessagesAsync(Server.Room.RoomId, Arg.Any<CancellationToken>());
            Assert.False(shown);
            answer.SetResult([]);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AFailedLoad_TakesTheBlocksAwayAtOnce()
    {
        Server server = new();
        await server.ShownAsync(async (host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            Task opening = host.Workspace.SelectRoomAsync(Server.Room.RoomId);
            Advance(time, 210, host);
            Assert.True(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);

            _ = server.Session.Session.LastMessageLoadFailed(Server.Room.RoomId).Returns(true);
            answer.SetResult([]);
            await opening.ConfigureAwait(true);
            host.Pump();

            Assert.False(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
        }).ConfigureAwait(true);
    }

    [Fact]
    public async Task AnotherConversation_DoesNotInheritTheBlocks()
    {
        Server server = new();
        ConversationRoomItem other = EmptyListSession.Chat("kênh hai", 2);
        server.Session.Served(Server.Room, other);
        _ = server.Session.Session.LoadCachedMessagesAsync(other.RoomId, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(Server.Messages(2)));
        await server.ShownAsync((host, time) =>
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = server.HoldMessages();
            _ = host.Workspace.SelectRoomAsync(Server.Room.RoomId);
            Advance(time, 210, host);

            _ = host.Workspace.SelectRoomAsync(other.RoomId);
            host.Pump();

            Assert.False(host.Find<SkeletonRows>("MessagesSkeleton").IsVisible);
            answer.SetResult([]);
            return Task.CompletedTask;
        }).ConfigureAwait(true);
    }

    // Consecutive messages of one line stand as far apart as the blocks do.
    [Theory]
    [InlineData(false, 900)]
    [InlineData(true, 390)]
    public async Task TheBlocks_StandAsFarApartAsMessagesOfOneLine(bool compact, int width)
        => await ConversationViewHost.RunAsync(
            () => PhoneRoom.OpenAsync(Server.Messages(6, PhoneRoom.Room), compact),
            host =>
            {
                PhoneRoom.AddTheme(host.Window);
                host.Pump();
                ListBoxItem[] rows = [.. host.Find<MessageListView>("Messages").GetVisualDescendants().OfType<ListBoxItem>()
                    .Where(static r => r.DataContext is MessageEntryViewModel)
                    .OrderBy(static r => r.Bounds.Y)];
                Assert.Equal(6, rows.Length);
                double pitch = host.Find<SkeletonRows>("MessagesSkeleton").Pitch;
                // The first of a run also names its sender; the ones after it are a plain line each.
                Assert.InRange(Math.Abs(rows[^1].Bounds.Y - rows[^2].Bounds.Y - pitch), 0, 1);
                Assert.InRange(Math.Abs(rows[^1].Bounds.Height - pitch), 0, 1);
                return Task.CompletedTask;
            },
            width).ConfigureAwait(true);

    private static void Advance(FakeTimeProvider time, int milliseconds, ConversationViewHost host)
    {
        time.Advance(TimeSpan.FromMilliseconds(milliseconds));
        host.Pump();
    }

    private sealed class Server
    {
        public static ConversationRoomItem Room { get; } = EmptyListSession.Chat();

        public EmptyListSession Session { get; } = new();

        public Server() => this.Session.Served(Room);

        public static IReadOnlyList<ChatMessageItem> Messages(int count, Guid? room = null)
            => [.. Enumerable.Range(1, count).Select(i => new ChatMessageItem
            {
                MessageId = Guid.Parse($"01930000-0000-7000-8000-00000000f{i:D3}"),
                RoomId = room ?? Room.RoomId,
                RoomSeq = i,
                SenderId = Guid.Parse("01930000-0000-7000-8000-0000000000a3"),
                SenderName = "An",
                Body = "Chào cả nhà",
                CreatedAtUtc = new DateTimeOffset(2026, 12, 23, 8, 0, 0, TimeSpan.Zero),
            })];

        public TaskCompletionSource<IReadOnlyList<ChatMessageItem>> HoldMessages()
        {
            TaskCompletionSource<IReadOnlyList<ChatMessageItem>> answer = new();
            _ = this.Session.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(answer.Task);
            return answer;
        }

        // The phone layout, so that nothing opens a conversation by itself.
        public Task ShownAsync(Func<ConversationViewHost, FakeTimeProvider, Task> body)
        {
            FakeTimeProvider time = new();
            return ConversationViewHost.RunAsync(
                async () =>
                {
                    WorkspaceViewModel workspace = this.Session.Create(time: time);
                    workspace.SetCompactLayout(true);
                    await workspace.InitializeAsync().ConfigureAwait(true);
                    return workspace;
                },
                host => body(host, time),
                width: 390);
        }
    }
}
