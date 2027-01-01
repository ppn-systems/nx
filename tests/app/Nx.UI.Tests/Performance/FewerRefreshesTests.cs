// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform.Abstractions;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Scenes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace.Timeline;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Performance;

/// <summary>The open room and the chat list are not built again for what changes nothing on screen.</summary>
[System.Diagnostics.CodeAnalysis.SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class FewerRefreshesTests
{
    private static readonly Guid s_open = SectionScene.InternalId(0);
    private static readonly Guid s_other = SectionScene.InternalId(1);
    private static readonly byte[] s_picture = [4, 2];
    private static readonly TimeSpan s_wait = TimeSpan.FromMilliseconds(100);

    [Fact]
    public async Task PicturesThatArriveOneByOne_ShowTheFirstAtOnce_AndTheRestTogether()
    {
        Pictures pictures = await Pictures.OpenAsync(20).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);
        int builds = 0;
        pictures.Timeline.RowsBuilt += () => builds++;

        await pictures.ArriveAsync().ConfigureAwait(true);
        Assert.Equal(1, builds);
        Assert.Equal(1, pictures.Shown);

        for (int i = 1; i < 20; i++)
        {
            await pictures.ArriveAsync().ConfigureAwait(true);
        }

        pictures.Elapse(s_wait);

        Assert.Equal(2, builds);
        Assert.Equal(20, pictures.Shown);
    }

    [Fact]
    public async Task TheWaitDoesNotStartAgain_AndGoesOnWhileMorePicturesArrive()
    {
        Pictures pictures = await Pictures.OpenAsync(4).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);

        await pictures.ArriveAsync().ConfigureAwait(true);
        pictures.Elapse(TimeSpan.FromMilliseconds(60));
        await pictures.ArriveAsync().ConfigureAwait(true);
        pictures.Elapse(TimeSpan.FromMilliseconds(30));
        await pictures.ArriveAsync().ConfigureAwait(true);
        Assert.Equal(1, pictures.Shown);

        pictures.Elapse(TimeSpan.FromMilliseconds(10));
        Assert.Equal(3, pictures.Shown);

        await pictures.ArriveAsync().ConfigureAwait(true);
        Assert.Equal(3, pictures.Shown);
        pictures.Elapse(s_wait);
        Assert.Equal(4, pictures.Shown);
    }

    [Fact]
    public async Task SenderPicturesThatArriveOneByOne_BuildTheRowsTwice()
    {
        Pictures pictures = await Pictures.OpenAsync(10, ofSenders: true).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);
        int builds = 0;
        pictures.Timeline.RowsBuilt += () => builds++;

        await pictures.ArriveAsync().ConfigureAwait(true);
        Assert.Equal(1, builds);
        Assert.Equal(1, pictures.SendersShown);

        for (int i = 1; i < 10; i++)
        {
            await pictures.ArriveAsync().ConfigureAwait(true);
        }

        pictures.Elapse(s_wait);

        Assert.Equal(2, builds);
        Assert.Equal(10, pictures.SendersShown);
    }

    // Guard: a waiting picture must not mark the rows stale, or what is pushed would wait with it.
    [Fact]
    public async Task AMessagePushedWhilePicturesWait_ShowsInItsOwnPass_AndNothingIsBuiltAfterwards()
    {
        Pictures pictures = await Pictures.OpenAsync(3).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);
        int builds = 0;
        pictures.Timeline.RowsBuilt += () => builds++;
        ChatMessageItem pushed = pictures.Scene.PageOf(s_open)[0] with
        {
            MessageId = Guid.CreateVersion7(),
            RoomSeq = 4,
            ModSeq = 4,
            Attachment = null,
            Body = "tin đến",
        };

        pictures.Scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(pushed);
        pictures.Ui.RunAll();

        Assert.Equal(1, builds);
        Assert.Contains(pictures.Rows, r => r.MessageId == pushed.MessageId);
        Assert.Equal(2, pictures.Shown);
        pictures.Elapse(s_wait);
        Assert.Equal(1, builds);
    }

    // Guard.
    [Fact]
    public async Task APictureTheMemberTapped_ShowsInItsOwnPass_WithThoseThatWaited()
    {
        Pictures pictures = await Pictures.OpenAsync(3, notOnDevice: 1).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);
        Assert.Equal(1, pictures.Shown);
        int builds = 0;
        pictures.Timeline.RowsBuilt += () => builds++;
        Guid notOnDevice = pictures.Scene.PageOf(s_open)[2].MessageId;
        MessageEntryViewModel asking = pictures.Rows.Single(r => r.MessageId == notOnDevice);
        Assert.True(asking.ShowAttachmentLoadButton);

        await asking.PrimaryAttachmentCardActionCommand.ExecuteAsync(null).ConfigureAwait(true);
        pictures.Ui.RunAll();

        Assert.Equal(1, builds);
        Assert.Equal(3, pictures.Shown);
        pictures.Elapse(s_wait);
        Assert.Equal(1, builds);
    }

    // Guard.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PicturesThatWait_BuildNothing_AfterTheRoomWasLeftOrTheWorkspaceClosed(bool closes)
    {
        Pictures pictures = await Pictures.OpenAsync(3).ConfigureAwait(true);
        await using ConfiguredAsyncDisposable scope = pictures.ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);
        await pictures.ArriveAsync().ConfigureAwait(true);

        if (closes)
        {
            await pictures.Scene.DisposeAsync().ConfigureAwait(true);
        }
        else
        {
            await pictures.Scene.Workspace.SelectRoomAsync(s_other).ConfigureAwait(true);
        }

        pictures.Ui.RunAll();
        int builds = 0;
        pictures.Timeline.RowsBuilt += () => builds++;
        pictures.Elapse(s_wait);

        Assert.Equal(0, builds);
    }

    [Fact]
    public async Task OpeningAStoredRoomTheServerAddsNothingTo_BuildsItsRowsOnce()
    {
        SectionScene scene = new(2, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Reread(scene, static m => m);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        int builds = 0;
        scene.Workspace.MessageTimeline.RowsBuilt += () => builds++;

        await scene.Workspace.SelectRoomAsync(s_other).ConfigureAwait(true);

        Assert.Equal(1, builds);
        Assert.Equal(5, scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Count());
    }

    // Guard: the comparison looks into the lists and not past them.
    [Theory]
    [InlineData("text")]
    [InlineData("reaction")]
    [InlineData("mention")]
    [InlineData("sender")]
    public async Task WhatTheSecondReadChanged_StillShows(string change)
    {
        SectionScene scene = new(2, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        Guid mentioned = Guid.CreateVersion7();
        Reread(scene, m => m.RoomId != s_other ? m : change switch
        {
            "text" => m with { Body = "đã đổi" },
            "reaction" => m with { Reactions = [new ReactionSummaryItem("👍", 1, false)] },
            "mention" => m with { MentionedMemberIds = [mentioned] },
            _ => m with { SenderName = "Tên mới" },
        });
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);

        await scene.Workspace.SelectRoomAsync(s_other).ConfigureAwait(true);

        MessageEntryViewModel row = scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().First();
        switch (change)
        {
            case "text":
                Assert.Equal("đã đổi", row.Message.Body);
                break;
            case "reaction":
                Assert.Equal("👍", Assert.Single(row.Message.Reactions).Emoji);
                break;
            case "mention":
                Assert.Equal(mentioned, Assert.Single(row.Message.MentionedMemberIds));
                break;
            default:
                Assert.Equal("Tên mới", row.Message.SenderName);
                break;
        }
    }

    [SingleThreadTheory]
    [InlineData("reaction")]
    [InlineData("edit")]
    [InlineData("fileRemoved")]
    [InlineData("recall")]
    public async Task APictureReadFromDisk_IsNotReadAgain_AndGoesOnlyWithItsMessageOrFile(string change)
    {
        SectionScene scene = new(2, 0, 3, new SingleThreadUIDispatcher(), picture: s_picture);
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatAttachmentPreview file = PictureScene.Picture();
        scene.Change(s_other, 1, m => m with { Attachment = file });
        int reads = 0;
        _ = scene.Session.TryReadCachedObjectBytesAsync(file.ObjectId, Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = Interlocked.Increment(ref reads);
            return Task.FromResult<byte[]?>([4, 2]);
        });
        Reread(scene, static m => m);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        await scene.Workspace.SelectRoomAsync(s_other).ConfigureAwait(true);
        Guid id = scene.PageOf(s_other)[1].MessageId;
        MessageEntryViewModel Row() => scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single(r => r.MessageId == id);
        await PictureScene.UntilAsync(() => Row().AttachmentImageBytes is not null).ConfigureAwait(true);

        List<bool> held = [];
        scene.Workspace.MessageTimeline.RowsBuilt += () => held.Add(Row().AttachmentImageBytes is not null);
        ChatMessageItem changed = scene.PageOf(s_other)[1] with { ModSeq = 20 };
        changed = change switch
        {
            "reaction" => changed with { Reactions = [new ReactionSummaryItem("👍", 1, false)] },
            "edit" => changed with { Body = "đã sửa", IsEdited = true },
            "fileRemoved" => changed with { Attachment = null, RemovedFile = RemovedFileKind.Picture },
            _ => changed with { Attachment = null, IsRecalled = true, Body = string.Empty },
        };
        bool stays = change is "reaction" or "edit";
        if (change == "edit")
        {
            scene.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(changed);
        }

        // The reconnect reads the room again, with the change in it.
        scene.Change(s_other, 1, _ => changed);
        int builds = held.Count;
        Reconnect(scene);
        await PictureScene.UntilAsync(() => held.Count > builds).ConfigureAwait(true);

        Assert.All(held, h => Assert.Equal(stays, h));
        Assert.Equal(1, Volatile.Read(ref reads));
        switch (change)
        {
            case "reaction":
                Assert.Equal("👍", Assert.Single(Row().Message.Reactions).Emoji);
                break;
            case "edit":
                Assert.Equal("đã sửa", Row().Message.Body);
                break;
            default:
                Assert.Null(Row().AttachmentImageBytes);
                Assert.Null(Row().Message.Attachment);
                break;
        }
    }

    [Fact]
    public async Task AReconnectWithNothingNew_RefreshesTheListThreeTimes_AndBuildsTheRowsOnce()
    {
        SectionScene scene = new(300, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        scene.Rooms[0] = scene.Rooms[0] with { LastSeq = 5, LastReadSeq = 5 };
        ChatAttachmentPreview file = PictureScene.Picture();
        scene.Change(s_open, 2, m => m with { Attachment = file });
        _ = scene.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        MessageEntryViewModel Row() => scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().ElementAt(2);
        await PictureScene.UntilAsync(() => Row().Card is { IsPictureFailed: true }).ConfigureAwait(true);
        int refreshes = 0;
        int builds = 0;
        scene.Workspace.ConversationList.Refreshed += () => refreshes++;
        scene.Workspace.MessageTimeline.RowsBuilt += () => builds++;

        Reconnect(scene);

        Assert.InRange(refreshes, 1, 3);
        Assert.Equal(1, builds);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AStart_RefreshesTheListOncePerThingThatArrived(bool stored)
    {
        SectionScene scene = new(300, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        if (!stored)
        {
            _ = scene.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        }

        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> rooms = new();
        _ = scene.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(rooms.Task);
        int refreshes = 0;
        int beforeTheRoom = -1;
        scene.Workspace.ConversationList.Refreshed += () => refreshes++;
        scene.Workspace.MessageTimeline.RowsBuilt += () => beforeTheRoom = beforeTheRoom < 0 ? refreshes : beforeTheRoom;

        Task load = scene.Workspace.InitializeAsync();
        if (stored)
        {
            Assert.Equal(1, beforeTheRoom);
        }

        int storedPart = refreshes;
        rooms.SetResult([.. scene.Rooms]);
        await load.ConfigureAwait(true);

        Assert.InRange(refreshes - storedPart, 1, 3);
    }

    // Guard.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task WhileTheReloadIsHeld_AFailedPictureIsAskedForAgain_AndAPollCanBeAnswered(bool withPoll)
    {
        SectionScene scene = new(2, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        ChatAttachmentPreview file = PictureScene.Picture();
        scene.Change(s_open, 2, m => m with { Attachment = file });
        if (withPoll)
        {
            scene.Change(s_open, 4, static m => m with { Poll = new PollItem { Options = ["Phở", "Cơm"], Counts = [0, 0], Version = 1 } });
        }

        int downloads = 0;
        _ = scene.Session.DownloadObjectBytesAsync(file.ObjectId, Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = Interlocked.Increment(ref downloads);
            return Task.FromResult<byte[]?>(null);
        });
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        MessageEntryViewModel Row(int at) => scene.Workspace.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().ElementAt(at);
        await PictureScene.UntilAsync(() => Row(2).Card is { IsPictureFailed: true }).ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> rooms = new();
        _ = scene.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(rooms.Task);
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)scene.Session;
        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Reconnecting);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
        if (withPoll)
        {
            Assert.False(Row(4).Poll!.Options[0].ShowEmptyMark);
        }

        _ = connection.ConnectionState.Returns(WorkspaceConnectionState.Connected);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);

        await PictureScene.UntilAsync(() => Volatile.Read(ref downloads) == 2).ConfigureAwait(true);
        if (withPoll)
        {
            Assert.True(Row(4).Poll!.Options[0].ShowEmptyMark);
        }
    }

    // Guard: the labels do not wait for the contacts, and a failed contacts read does not keep them out.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AtAReconnect_LabelsShow_WhileTheContactsReadIsHeldOrFails(bool fails)
    {
        SectionScene scene = new(2, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        TaskCompletionSource<ContactsSnapshot> contacts = new();
        _ = scene.Session.LoadContactsAsync(Arg.Any<CancellationToken>())
            .Returns(fails ? Task.FromException<ContactsSnapshot>(new TimeoutException()) : contacts.Task);
        _ = scene.Session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([Label()]));

        Reconnect(scene);

        Assert.True(scene.Workspace.ConversationList.Conversations.Single(static r => r.RoomId == s_open).HasPrimaryLabel);
        contacts.SetResult(new ContactsSnapshot());
    }

    // Guard: every other caller of the labels still gets its refresh from them.
    [Fact]
    public async Task ALabelPush_RefreshesTheList()
    {
        SectionScene scene = new(2, 0, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);

        IReadOnlyList<ConversationLabelItem> pushed = [Label()];
        scene.Session.LabelsChanged += Raise.Event<Action<IReadOnlyList<ConversationLabelItem>>>(pushed);

        Assert.True(scene.Workspace.ConversationList.Conversations.Single(static r => r.RoomId == s_open).HasPrimaryLabel);
    }

    // Guard: nothing else draws the list after those labels.
    [Fact]
    public async Task TheReturnOfTheRightToCustomerConversations_RefreshesTheListForTheirLabels()
    {
        SectionScene scene = new(1, 2, 5, new FakeSynchronousUIDispatcher());
        await using ConfiguredAsyncDisposable scope = scene.ConfigureAwait(true);
        await scene.Workspace.InitializeAsync().ConfigureAwait(true);
        TaskCompletionSource<IReadOnlyList<ConversationLabelItem>> labels = new();
        _ = scene.Session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(labels.Task);
        ((ICustomerAccessWorkspaceSession)scene.Session).CustomerAccessChanged += Raise.Event<Action<bool>>(false);
        int refreshes = 0;
        scene.Workspace.ConversationList.Refreshed += () => refreshes++;

        labels.SetResult([Label()]);

        Assert.Equal(1, refreshes);
    }

    private static ConversationLabelItem Label()
        => new() { LabelId = Guid.CreateVersion7(), Name = "VIP", ColorIndex = 1, RoomIds = [s_open] };

    // As from a store: every read is new objects with new lists, also empty ones.
    private static void Reread(SectionScene scene, Func<ChatMessageItem, ChatMessageItem> second)
    {
        _ = scene.Session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. scene.PageOf(call.Arg<Guid>()).Select(Copy)]));
        _ = scene.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. scene.PageOf(call.Arg<Guid>()).Select(m => second(Copy(m)))]));
    }

    private static ChatMessageItem Copy(ChatMessageItem message)
        => message with
        {
            MentionedMemberIds = NewList(message.MentionedMemberIds),
            Reactions = NewList(message.Reactions),
        };

    private static List<T> NewList<T>(IReadOnlyList<T> items)
    {
        List<T> list = new(items.Count);
        list.AddRange(items);
        return list;
    }

    private static void Reconnect(SectionScene scene)
    {
        ISessionConnectionWorkspaceSession connection = (ISessionConnectionWorkspaceSession)scene.Session;
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Reconnecting);
        connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
    }

    /// <summary>An open room whose pictures arrive when the test says, one in each pass of the dispatcher.</summary>
    private sealed class Pictures : IAsyncDisposable
    {
        private readonly ConcurrentQueue<TaskCompletionSource<byte[]?>> _reads = new();

        public CountingDispatcher Ui { get; } = new();

        public SectionScene Scene { get; private set; } = null!;

        public MessageTimelineViewModel Timeline => this.Scene.Workspace.MessageTimeline;

        public IEnumerable<MessageEntryViewModel> Rows => this.Timeline.TimelineEntries.OfType<MessageEntryViewModel>();

        public int Shown => this.Rows.Count(static r => r.AttachmentImageBytes is not null);

        public int SendersShown => this.Rows.Count(static r => r.AvatarBytes is not null);

        public static async Task<Pictures> OpenAsync(int count, bool ofSenders = false, int notOnDevice = 0)
        {
            Pictures pictures = new();
            SectionScene scene = new(2, 0, count, pictures.Ui, picture: s_picture);
            pictures.Scene = scene;
            // No room has a picture: nothing but the reads of a test posts from the pool.
            scene.Rooms[0] = scene.Rooms[0] with { AvatarObjectId = Guid.Empty, LastSeq = count, LastReadSeq = count };
            scene.Rooms[1] = scene.Rooms[1] with { AvatarObjectId = Guid.Empty };
            HashSet<Guid> waiting = [];
            HashSet<Guid> missing = [];
            List<ConversationMemberItem> members = [];
            for (int i = 0; i < count; i++)
            {
                Guid objectId = Guid.CreateVersion7();
                if (ofSenders)
                {
                    Guid member = Guid.CreateVersion7();
                    members.Add(new ConversationMemberItem { MemberId = member, DisplayName = $"Người {i}", AvatarObjectId = objectId });
                    scene.Change(s_open, i, m => m with { SenderId = member });
                }
                else
                {
                    ChatAttachmentPreview file = PictureScene.Picture() with { ObjectId = objectId };
                    scene.Change(s_open, i, m => m with { Attachment = file });
                }

                _ = (i >= count - notOnDevice ? missing : waiting).Add(objectId);
            }

            _ = scene.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
            _ = scene.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>(members));
            _ = scene.Session.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(call => !missing.Contains(call.Arg<Guid>()));
            _ = scene.Session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call =>
            {
                if (!waiting.Contains(call.Arg<Guid>()))
                {
                    return Task.FromResult<byte[]?>(missing.Contains(call.Arg<Guid>()) ? null : s_picture);
                }

                TaskCompletionSource<byte[]?> read = new(TaskCreationOptions.RunContinuationsAsynchronously);
                pictures._reads.Enqueue(read);
                return read.Task;
            });
            _ = scene.Session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(s_picture));
            scene.Workspace.ApplyPreferences(new UserPreferences { AutoPreloadMediaOnSync = notOnDevice == 0 });

            await scene.Workspace.InitializeAsync().ConfigureAwait(true);
            pictures.Ui.RunAll();
            return pictures;
        }

        /// <summary>One read ends, and the pass that brings it runs.</summary>
        public async Task ArriveAsync()
        {
            TaskCompletionSource<byte[]?>? read = null;
            await PictureScene.UntilAsync(() => _reads.TryDequeue(out read)).ConfigureAwait(true);
            read!.SetResult([4, 2]);
            await PictureScene.UntilAsync(() => this.Ui.Waiting > 0).ConfigureAwait(true);
            this.Ui.RunAll();
        }

        public void Elapse(TimeSpan time)
        {
            this.Scene.Time.Advance(time);
            this.Ui.RunAll();
        }

        public ValueTask DisposeAsync() => this.Scene.DisposeAsync();
    }

    private sealed class CountingDispatcher : IUIDispatcher
    {
        private readonly ConcurrentQueue<Action> _queue = new();

        public int Waiting => _queue.Count;

        public void Post(Action action) => _queue.Enqueue(action);

        public void RunAll()
        {
            while (_queue.TryDequeue(out Action? action))
            {
                action();
            }
        }
    }
}
