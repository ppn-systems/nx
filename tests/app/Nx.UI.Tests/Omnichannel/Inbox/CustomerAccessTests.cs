// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Chat.Messages;
using Nx.Contracts.Chat.Rooms;
using Nx.Contracts.Common;
using Nx.Contracts.Common.Wire;
using Nx.Contracts.Omnichannel.QuickReplies;
using Nx.Contracts.Identity.Sessions;
using Nx.Shell.Services.Connection;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Session;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Chat.Rooms;
using Nx.Socket.Connection;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Identity.Sessions;
using Nx.Socket.Omnichannel.Contacts;
using Nx.Socket.Omnichannel.Conversations;
using Nx.Socket.Omnichannel.Messages;
using Nx.Socket.Sessions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Storage.Abstractions;
using Nx.UI.Core.Text.MessageText;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Disk;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Workspace.Notifications;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Omnichannel.Inbox;

/// <summary>What losing and getting back the right to read customer conversations does, through the real session.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions and view models are disposed via await using.")]
public sealed class CustomerAccessTests
{
    private static readonly Guid s_internal = Guid.Parse("01930000-0000-7000-8000-00000000c001");
    private static readonly Guid s_customer = Guid.Parse("01930000-0000-7000-8000-00000000c002");
    private static readonly TimeSpan s_wait = TimeSpan.FromSeconds(30);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingTheRight_WithACustomerConversationOpen_RemovesItEverywhereAndOpensNothing(bool compact)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                Assert.Equal(s_customer, vm.Room.ActiveRoomId);
                Assert.NotEmpty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);

                Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
                // A phone has no tab for the inbox any more, so it shows the chats; the rail keeps its button.
                Assert.Equal(compact ? WorkspaceSection.InternalChat : WorkspaceSection.Omnichannel, vm.Navigation.ActiveSection);
                Assert.Equal(compact ? [s_internal] : [], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                Assert.Empty(vm.MessageTimeline.TimelineEntries);
                Assert.True(vm.RemovedRoomNotice.IsVisible);
                Assert.Equal([s_internal], (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
                Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task LosingTheRight_WithAnInternalRoomOpen_LeavesItAndItsDraftAlone(bool compact)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
                vm.MessageComposer.ComposerText = "đang viết";
                int entries = vm.MessageTimeline.TimelineEntries.Count;

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);

                Assert.Equal(s_internal, vm.Room.ActiveRoomId);
                Assert.Equal("đang viết", vm.MessageComposer.ComposerText);
                Assert.Equal(entries, vm.MessageTimeline.TimelineEntries.Count);
                Assert.False(vm.RemovedRoomNotice.IsVisible);
                Assert.Equal([s_internal], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                Assert.NotEmpty(await store.LoadMessagesAsync(s_internal, 50).ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task LosingTheRight_ClosesDialogsAndResultsThatNameACustomer()
    {
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                vm.MessageTimeline.ShareDialog.IsOpen = true;
                vm.MessageTimeline.MessageDetails.IsOpen = true;
                vm.CustomerInfo.OmnichannelMerge.IsOpen = true;
                vm.CustomerInfo.ChannelFriendRequestDialog.IsOpen = true;
                vm.ConversationList.MessageSearch.Results.Add(
                    new SidebarMessageHitViewModel(s_customer, Guid.NewGuid(), 1, "Khách", "Khách", default!, string.Empty, static (_, _, _) => { }));

                h.PushMemberPermissions();

                Assert.False(vm.MessageTimeline.ShareDialog.IsOpen);
                Assert.False(vm.MessageTimeline.MessageDetails.IsOpen);
                Assert.False(vm.CustomerInfo.OmnichannelMerge.IsOpen);
                Assert.False(vm.CustomerInfo.ChannelFriendRequestDialog.IsOpen);
                Assert.Empty(vm.ConversationList.MessageSearch.Results);
                Assert.Empty(vm.ConversationList.Conversations);
            }
        }
    }

    [Fact]
    public async Task LosingTheRight_WithNothingOpen_EmptiesTheCustomerList()
    {
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: true).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
                _ = Assert.Single(vm.ConversationList.Conversations);

                h.PushMemberPermissions();

                Assert.Equal(WorkspaceSection.InternalChat, vm.Navigation.ActiveSection);
                Assert.Equal([s_internal], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                Assert.False(vm.RemovedRoomNotice.IsVisible);
            }
        }
    }

    [Fact]
    public async Task FirstSetFromTheServerWithoutTheRight_Withholds_AlsoWhenItEqualsTheSetHeld()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            h.PushMemberPermissions();

            Assert.True(h.Session.IsCustomerAccessWithheld);
        }
    }

    [Theory]
    [InlineData("ratelimited")]
    [InlineData("throws")]
    [InlineData("forbidden")]
    public async Task ListSyncAfterTheLoss_GivesNoCustomerConversationBack(string answer)
    {
        LoggedWorkspaceStore store = new() { ThrowOnRemoveRoom = true };
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = await h.Session.LoadMessagesAsync(s_customer).ConfigureAwait(true);
            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            Assert.Empty(await h.Session.LoadCachedMessagesAsync(s_customer).ConfigureAwait(true));
            _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(_ => answer switch
                {
                    "ratelimited" => Task.FromResult(new SyncConversationsOutcome(OpStatus.RateLimited, [])),
                    "forbidden" => Task.FromResult(new SyncConversationsOutcome(OpStatus.Forbidden, [])),
                    _ => Task.FromException<SyncConversationsOutcome>(new InvalidOperationException("offline")),
                });

            IReadOnlyList<ConversationRoomItem> listed = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Equal([s_internal], listed.Select(static r => r.RoomId));
            Assert.Equal([s_internal], (await h.Session.LoadCachedRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
        }
    }

    [Fact]
    public async Task ListSyncThatAnswersOkAfterTheLoss_GivesNoCustomerConversationBack()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            TaskCompletionSource<SyncConversationsOutcome> late = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(late.Task);
            Task<IReadOnlyList<ConversationRoomItem>> loading = h.Session.LoadRoomsAsync();

            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            late.SetResult(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer)]));
            IReadOnlyList<ConversationRoomItem> listed = await loading.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Equal([s_internal], listed.Select(static r => r.RoomId));
            Assert.Equal([s_internal], (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
            Assert.False(h.Session.IsRoomKindKnown(s_customer));
        }
    }

    [Fact]
    public async Task ListAnsweredBeforeTheLossButAppliedAfterIt_ShowsAndStoresNoCustomerConversation()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            store.HoldReplacement = release.Task;
            WorkspaceViewModel vm = NewViewModel(h);
            await using (vm.ConfigureAwait(true))
            {
                Task loading = vm.InitializeAsync();
                await store.ReplacementReached.Task.WaitAsync(s_wait).ConfigureAwait(true);

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                release.SetResult();
                await loading.WaitAsync(s_wait).ConfigureAwait(true);

                Assert.Equal([s_internal], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Assert.Empty(vm.ConversationList.Conversations);
                Assert.Equal([s_internal], (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
            }
        }
    }

    [Fact]
    public async Task MessageLoadAndSendThatAnswerAfterTheLoss_StoreNothing()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            TaskCompletionSource<SyncConversationOutcome> load = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = h.Socket.ChannelMessages.SyncConversationAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(load.Task);
            TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
            Task<IReadOnlyList<ChatMessageItem>> loading = h.Session.LoadMessagesAsync(s_customer);
            Task<ChatMessageItem> sending = h.Session.SendMessageAsync(s_customer, Guid.NewGuid(), "chào", null, false, [], false, []);

            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            load.SetResult(new SyncConversationOutcome(OpStatus.Ok, false, 1, [ChannelSnapshots.Msg(s_customer, 1)]));
            send.SetResult(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 2, 1_700_000_000_000, false));

            Assert.Empty(await loading.WaitAsync(s_wait).ConfigureAwait(true));
            _ = await sending.WaitAsync(s_wait).ConfigureAwait(true);
            Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task LoadThatAnswersAfterTheLoss_OfAConversationTheStoreNeverHeld_StoresNothing()
    {
        LoggedWorkspaceStore store = new() { ThrowOnUpsertRoom = true };
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            h.PushConversation(ChannelSnapshots.Conv(s_customer));
            TaskCompletionSource<SyncConversationOutcome> load = new(TaskCreationOptions.RunContinuationsAsynchronously);
            _ = h.Socket.ChannelMessages.SyncConversationAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(load.Task);
            Task<IReadOnlyList<ChatMessageItem>> loading = h.Session.LoadMessagesAsync(s_customer);

            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            load.SetResult(new SyncConversationOutcome(OpStatus.Ok, false, 1, [ChannelSnapshots.Msg(s_customer, 1)]));
            _ = await loading.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task PushBeingStoredAtTheLoss_DoesNotStayInTheStore()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            TaskCompletionSource release = new(TaskCreationOptions.RunContinuationsAsynchronously);
            store.HoldPushWrite = release.Task;
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 1));

            h.PushMemberPermissions();

            // The removal waits for the write that is under way. Read before the release, asserted after it, so that a
            // failure does not leave the write held.
            bool removedEarly = h.Session.CustomerPurge.IsCompleted;
            release.SetResult();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            Assert.False(removedEarly);

            Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task PushesAfterTheLoss_CreateNoRoom()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            List<Guid> raised = [];
            h.Session.MessageReceived += m => raised.Add(m.RoomId);
            h.Session.CustomerConversations.OmnichannelConversationChanged += r => raised.Add(r.RoomId);

            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 9));
            h.PushConversation(ChannelSnapshots.Conv(s_customer, lastSeq: 9));

            Assert.Empty(raised);
            Assert.False(h.Session.IsRoomKindKnown(s_customer));
            Assert.Equal([s_internal], (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
        }
    }

    [Fact]
    public async Task RightGivenAgain_LoadsTheListOnce_AndAPushWithTheSameGrantsLoadsNothing()
    {
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                h.Socket.Conversations.ClearReceivedCalls();
                h.Socket.QuickReplies.ClearReceivedCalls();
                h.Socket.Tags.ClearReceivedCalls();
                _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>())
                    .Returns(new ListQuickRepliesOutcome(OpStatus.Ok, [new QuickReplySnapshot(Guid.NewGuid(), QuickReplyScope.Organization, Guid.Empty, "chao", "Chào", "Xin chào bạn", false, 1, 1_700_000_000_000, [])]));
                h.PushMemberPermissions();
                _ = await h.Socket.Conversations.DidNotReceive().SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

                h.PushMemberPermissions(OmnichannelPermissions.Read);
                h.PushMemberPermissions(OmnichannelPermissions.Read);
                await WaitUntilAsync(() => vm.ConversationList.Conversations.Count == 1).ConfigureAwait(true);
                await WaitUntilAsync(() => vm.MessageComposer.QuickReplyLibrary.QuickReplyEntries.Count == 1).ConfigureAwait(true);

                Assert.Equal([s_customer], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                _ = await h.Socket.Conversations.Received(1).SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
                _ = await h.Socket.QuickReplies.Received(1).ListQuickRepliesAsync(Arg.Any<CancellationToken>()).ConfigureAwait(true);
                _ = await h.Socket.Tags.Received().ListTagsAsync(true, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AccessLostAndGivenBackWithNothingNew_ARefusedReadMarkGoesOutAgain(bool keepOpen)
    {
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer, lastSeq: 1) with { UnreadCount = 1 }]));
        _ = h.Socket.Conversations.MarkConversationReadAsync(s_customer, 1, Arg.Any<CancellationToken>()).Returns(OpStatus.Forbidden);
        await using (h.ConfigureAwait(true))
        {
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(h.Session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                await WaitUntilAsync(() => MarkCalls(h) == 1).ConfigureAwait(true);
                if (!keepOpen)
                {
                    await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
                }

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                _ = h.Socket.Conversations.MarkConversationReadAsync(s_customer, 1, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
                time.Advance(TimeSpan.FromSeconds(6));
                h.PushMemberPermissions(OmnichannelPermissions.Read);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await WaitUntilAsync(() => vm.ConversationList.Conversations.Count == 1).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);

                await WaitUntilAsync(() => MarkCalls(h) == 2).ConfigureAwait(true);
            }
        }
    }

    private static int MarkCalls(SessionHarness h)
        => h.Socket.Conversations.ReceivedCalls().Count(static c => c.GetMethodInfo().Name == nameof(h.Socket.Conversations.MarkConversationReadAsync));

    public enum SendAnswer
    {
        Stored,
        Refused,
        RefusedAsLate,
        Limited,
        None,
    }

    [Theory]
    [InlineData(SendAnswer.Stored, false)]
    [InlineData(SendAnswer.Stored, true)]
    [InlineData(SendAnswer.Refused, false)]
    [InlineData(SendAnswer.Refused, true)]
    [InlineData(SendAnswer.RefusedAsLate, false)]
    [InlineData(SendAnswer.RefusedAsLate, true)]
    [InlineData(SendAnswer.Limited, false)]
    [InlineData(SendAnswer.Limited, true)]
    [InlineData(SendAnswer.None, false)]
    [InlineData(SendAnswer.None, true)]
    public async Task ReplyOnItsWayWhenTheRightIsLost_LeavesNoRowAndNoKeptCopy(SendAnswer answer, bool answeredOnceTheRightIsBack)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenCustomerAsync(h).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                vm.MessageComposer.ComposerText = "đang gửi";
                Task sending = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
                Assert.False(sending.IsCompleted);

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
                if (answeredOnceTheRightIsBack)
                {
                    await GiveBackAsync(h, vm).ConfigureAwait(true);
                }

                if (answer == SendAnswer.None)
                {
                    send.SetException(new TimeoutException());
                }
                else
                {
                    OpStatus status = answer == SendAnswer.Stored ? OpStatus.Ok : answer == SendAnswer.Limited ? OpStatus.RateLimited : OpStatus.Forbidden;
                    send.SetResult(new SendChannelMessageOutcome(status, Guid.NewGuid(), 2, 1_700_000_000_000, answer == SendAnswer.RefusedAsLate));
                }

                await sending.WaitAsync(s_wait).ConfigureAwait(true);
                Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
                if (!answeredOnceTheRightIsBack)
                {
                    await GiveBackAsync(h, vm).ConfigureAwait(true);
                }

                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "đang gửi");
                Assert.Empty(vm.MessageComposer.ComposerText);
                Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ReplyWaitingBehindAnotherWhenTheRightIsLost_IsNotSent(bool answeredOnceTheRightIsBack, bool sticker)
    {
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenCustomerAsync(h).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                vm.MessageComposer.ComposerText = "đi trước";
                Task first = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
                Task second = Task.CompletedTask;
                if (sticker)
                {
                    // A body that did not come from the text box takes the other way out of the composer.
                    vm.MessageComposer.StickerEmojiPicker.FilteredStickers[0].SelectCommand.Execute(null);
                }
                else
                {
                    vm.MessageComposer.ComposerText = "đang chờ";
                    second = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
                }

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                if (answeredOnceTheRightIsBack)
                {
                    await GiveBackAsync(h, vm).ConfigureAwait(true);
                }

                send.SetResult(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 2, 1_700_000_000_000, false));
                await Task.WhenAll(first, second).WaitAsync(s_wait).ConfigureAwait(true);

                _ = Assert.Single(h.Socket.ChannelMessages.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(h.Socket.ChannelMessages.SendChannelMessageAsync));
            }
        }
    }

    // The review's table: an internal room, "hai" waiting behind "một", the history cleared, then the answer.
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task HistoryClearedWhileMessagesAreUnderWay_BothAreSentAndShown(bool stored)
    {
        NotifyLevelWorkspaceHarness h = new(
            [NotifyLevelWorkspaceHarness.Room(s_internal, ConversationKind.PrivateChannel, NotifyLevel.All)]);
        TaskCompletionSource<bool> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> sent = [];
        _ = h.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(async call =>
        {
            string body = call.ArgAt<string>(2);
            sent.Add(body);
            long seq = sent.Count + 1;
            _ = await first.Task.ConfigureAwait(true);

            // "Forbidden": refused for good, so nothing is stored and nothing is kept for another attempt.
            return NotifyLevelWorkspaceHarness.Incoming(s_internal, stored ? seq : 0, mine: true) with
            {
                ClientMessageId = call.ArgAt<Guid>(1),
                Body = body,
                DeliveryState = stored ? MessageDeliveryState.Sent : MessageDeliveryState.Failed,
            };
        });
        _ = h.Session.RoomPreferences.ClearRoomHistoryAsync(s_internal, Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            h.Vm.MessageComposer.ComposerText = "một";
            Task sending = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            h.Vm.MessageComposer.ComposerText = "hai";
            Task waiting = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);

            await h.Vm.Room.RoomActions.ClearHistoryCommand.ThenConfirmAsync(h.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            first.SetResult(true);
            await Task.WhenAll(sending, waiting).WaitAsync(s_wait).ConfigureAwait(true);

            List<MessageEntryViewModel> rows = [.. h.Vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()];
            Assert.Equal(["một", "hai"], sent);
            Assert.Equal(["một", "hai"], rows.Select(static m => m.Message.Body));
            Assert.All(rows, m => Assert.Equal(stored ? MessageDeliveryState.Sent : MessageDeliveryState.Failed, m.Message.DeliveryState));
        }
    }

    [Fact]
    public async Task ConversationGoneWhileMessagesAreUnderWay_KeepsNothingAndSendsNoMore()
    {
        NotifyLevelWorkspaceHarness h = new(
            [NotifyLevelWorkspaceHarness.Room(s_customer, ConversationKind.PrivateChannel, NotifyLevel.All)]);
        TaskCompletionSource<ChatMessageItem> first = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(first.Task);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            h.Vm.MessageComposer.ComposerText = "tin trước";
            Task sending = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            h.Vm.MessageComposer.ComposerText = "tin sau";
            Task waiting = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);

            h.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(s_customer);
            h.Session.ClearReceivedCalls();
            first.SetResult(NotifyLevelWorkspaceHarness.Incoming(s_customer, 0, mine: true) with
            {
                ClientMessageId = Guid.Empty,
                DeliveryState = MessageDeliveryState.NotConfirmed,
            });
            await Task.WhenAll(sending, waiting).WaitAsync(s_wait).ConfigureAwait(true);

            await h.Session.DidNotReceiveWithAnyArgs().SaveKeptMessageAsync(default!, default).ConfigureAwait(true);
            _ = await h.Session.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default!, default, default!).ConfigureAwait(true);
        }
    }

    [Theory]
    [InlineData(OpStatus.Ok, false)]
    [InlineData(OpStatus.Ok, true)]
    [InlineData(OpStatus.RateLimited, false)]
    [InlineData(OpStatus.RateLimited, true)]
    public async Task ForwardUnderWayWhenTheRightIsLost_PutsNothingBack(OpStatus answer, bool answeredOnceTheRightIsBack)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Task forwarding = await ForwardAsync(vm, note: string.Empty, s_customer).ConfigureAwait(true);
                Assert.False(forwarding.IsCompleted);

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                if (answeredOnceTheRightIsBack)
                {
                    await GiveBackAsync(h, vm).ConfigureAwait(true);
                }

                send.SetResult(new SendChannelMessageOutcome(answer, Guid.NewGuid(), 2, 1_700_000_000_000, false));
                await forwarding.WaitAsync(s_wait).ConfigureAwait(true);
                if (!answeredOnceTheRightIsBack)
                {
                    await GiveBackAsync(h, vm).ConfigureAwait(true);
                }

                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                Assert.DoesNotContain(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>(), static m => m.Message.Body == "xin chào");
                Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
            }
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ForwardToTwoCustomersWhenTheRightIsLost_DoesNotSendToTheSecond(bool answeredOnceTheRightIsBack)
    {
        Guid second = Guid.Parse("01930000-0000-7000-8000-00000000c003");
        SessionHarness h = Harness(new LoggedWorkspaceStore());
        _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer), ChannelSnapshots.Conv(second)]));
        TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                Task forwarding = await ForwardAsync(vm, note: "kèm theo", s_customer, second).ConfigureAwait(true);

                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                if (answeredOnceTheRightIsBack)
                {
                    h.PushMemberPermissions(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
                    await WaitUntilAsync(() => vm.ConversationList.Conversations.Count == 1).ConfigureAwait(true);
                }

                send.SetResult(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 2, 1_700_000_000_000, false));
                await forwarding.WaitAsync(s_wait).ConfigureAwait(true);

                _ = Assert.Single(h.Socket.ChannelMessages.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(h.Socket.ChannelMessages.SendChannelMessageAsync));
                Assert.DoesNotContain(h.Socket.Messages.ReceivedCalls(), static c => c.GetMethodInfo().Name == nameof(h.Socket.Messages.SendMessageAsync));
            }
        }
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(false, true)]
    [InlineData(true, false)]
    [InlineData(true, true)]
    public async Task ForwardTargetTakenAwayBeforeItsTurn_IsSkippedAndTheOthersGoOn(bool removedByRoomPush, bool back)
    {
        Guid[] targets = [Guid.NewGuid(), Guid.NewGuid(), Guid.NewGuid()];
        List<ConversationRoomItem> rooms = [.. new[] { s_internal }.Concat(targets).Select(static id => NotifyLevelWorkspaceHarness.Room(id, ConversationKind.PrivateChannel, NotifyLevel.All))];
        IWorkspaceSession session = TestSessions.Substitute();
        NotifyLevelWorkspaceHarness h = new(rooms, session: session);
        _ = h.Session.LoadMessagesAsync(s_internal, Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([NotifyLevelWorkspaceHarness.Incoming(s_internal, 1)]));
        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<Guid> sent = [];
        _ = h.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(async call =>
        {
            sent.Add(call.ArgAt<Guid>(0));
            _ = await answer.Task.ConfigureAwait(true);
            return NotifyLevelWorkspaceHarness.Incoming(call.ArgAt<Guid>(0), 2, mine: true) with { ClientMessageId = call.ArgAt<Guid>(1) };
        });
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            await h.Vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
            // A room that is off the list counts as a customer, to whom a placeholder must not go: that must not stop the others.
            Task forwarding = await ForwardAsync(h.Vm, QuickReplyPlaceholders.ContactName, targets).ConfigureAwait(true);
            Guid taken = targets.First(id => id != sent[0]);

            if (removedByRoomPush)
            {
                h.Session.RoomPreferences.RoomRemoved += Raise.Event<Action<Guid, bool>>(taken, false);
            }
            else
            {
                h.Session.CustomerConversations.OmnichannelConversationGone += Raise.Event<Action<Guid>>(taken);
            }

            if (back)
            {
                // The list names it again before its turn comes.
                h.Session.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
                Assert.Contains(h.Vm.ConversationList.Conversations, c => c.RoomId == taken);
            }

            answer.SetResult(true);
            await forwarding.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Equal(targets.Where(id => id != taken).Order(), sent.Distinct().Order());
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task RemovalThatFailedOnce_IsTriedAgainAtTheNextSetWithoutTheRight(bool listFails)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            store.ThrowOnLoadRooms = listFails;
            store.ThrowOnRemoveRoom = !listFails;
            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
            store.ThrowOnLoadRooms = false;
            store.ThrowOnRemoveRoom = false;
            Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), static r => r.RoomId == s_customer);

            h.PushMemberPermissions();
            await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Equal([s_internal], (await store.LoadRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
        }
    }

    [Fact]
    public async Task RestoredSessionAnsweredWithoutTheRight_WithholdsWhatTheDeviceHeld()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = socket.DeviceSessions.AuthenticateSessionAsync("stored-token", Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new SessionAuthOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "rotated", Guid.CreateVersion7(), SessionHarness.Me, Guid.CreateVersion7(), "Tôi", []));
        SessionServer server = new("a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90", "chat.example.test:443", "wss://chat.example.test/ws/");
        InMemorySessionTokenVault vault = new();
        SessionVaultEntry entry = new(
            SessionVaultKey.Create(server.ServerPublicKeyHex, "organization", SessionHarness.Me), server.HostKey, server.WebSocketUrl, Guid.CreateVersion7(), "Tôi", "me@example.test", "stored-token", 1);
        await vault.WriteAsync(entry).ConfigureAwait(true);
        SessionLifecycle lifecycle = new(new SocketSessionTransport(socket), vault, server, new FakeTimeProvider(), () => 0.5);
        SocketWorkspaceSession session = new(SessionHarness.NewAccount(), socket, localStore: store, lifecycle: lifecycle);
        await using (session.ConfigureAwait(true))
        {
            Assert.False(session.IsCustomerAccessWithheld);
            TaskCompletionSource withheld = new(TaskCreationOptions.RunContinuationsAsynchronously);
            session.CustomerAccessChanged += _ => withheld.TrySetResult();

            lifecycle.Resume(entry);
            await withheld.Task.WaitAsync(s_wait).ConfigureAwait(true);
            await session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
        }
    }

    // The member's own leave takes the room out before any push comes back.
    [Fact]
    public async Task RoomTheMemberLeft_GetsNoneOfTheMessagesStillWaiting()
    {
        List<ConversationRoomItem> rooms = [NotifyLevelWorkspaceHarness.Room(s_internal, ConversationKind.PrivateChannel, NotifyLevel.All)];
        IWorkspaceSession session = TestSessions.Substitute();
        NotifyLevelWorkspaceHarness h = new(rooms, session: session);
        TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
        List<string> sent = [];
        _ = h.Session.SendMessageAsync(default, default, default!, default, default, default!, default, default!).ReturnsForAnyArgs(async call =>
        {
            sent.Add(call.ArgAt<string>(2));
            _ = await answer.Task.ConfigureAwait(true);
            return NotifyLevelWorkspaceHarness.Incoming(s_internal, 2, mine: true) with { ClientMessageId = call.ArgAt<Guid>(1) };
        });
        _ = h.Session.RoomPreferences.LeaveRoomAsync(s_internal, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        await using (h.Vm.ConfigureAwait(true))
        {
            await h.Vm.InitializeAsync().ConfigureAwait(true);
            h.Vm.MessageComposer.ComposerText = "một";
            Task sending = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);
            h.Vm.MessageComposer.ComposerText = "hai";
            Task waiting = h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);

            await h.Vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(h.Vm.Room.RoomActions.Confirmation).ConfigureAwait(true);
            Assert.Empty(h.Vm.ConversationList.Conversations);
            answer.SetResult(true);
            await Task.WhenAll(sending, waiting).WaitAsync(s_wait).ConfigureAwait(true);

            Assert.Equal(["một"], sent);
        }
    }

    // Forwards the one message of the open internal room; the task ends when every target has been dealt with.
    private static async Task<Task> ForwardAsync(WorkspaceViewModel vm, string note, params Guid[] targets)
    {
        if (vm.Room.ActiveRoomId != s_internal)
        {
            await vm.SelectRoomAsync(s_internal).ConfigureAwait(true);
        }

        Assert.Single(vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>()).ShareCommand.Execute(null);
        foreach (Guid target in targets)
        {
            vm.MessageTimeline.ShareDialog.FilteredTargets.Single(t => t.RoomId == target).IsSelected = true;
        }

        vm.MessageTimeline.ShareDialog.DescriptionText = note;
        return vm.MessageTimeline.ShareDialog.ConfirmShareCommand.ExecuteAsync(null);
    }

    [SingleThreadFact]
    public async Task DraftOfATakenAwayConversation_KeepsItsTextAndNeverTheQuoteAgain()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            // The screen hears of the loss only when the queue is run, so the room stays open behind the removal.
            QueuedUIDispatcher dispatcher = new();
            FakeTimeProvider time = new(new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero));
            WorkspaceViewModel vm = new(h.Session, dispatcher, new LocalizationService(), new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                async Task PassThePauseAsync()
                {
                    time.Advance(TimeSpan.FromSeconds(1));
                    await Task.Yield();
                    await Task.Yield();
                }

                async Task<RoomDraftState> StoredAsync() => (await store.LoadDraftsAsync().ConfigureAwait(true))[s_customer];

                await vm.InitializeAsync().ConfigureAwait(true);
                dispatcher.RunAll();
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                dispatcher.RunAll();
                vm.MessageComposer.ActiveQuoteReply = new QuoteReplyPreview(Guid.NewGuid(), "Khách", "lời khách");
                vm.MessageComposer.ComposerText = "nháp";
                await PassThePauseAsync().ConfigureAwait(true);
                Assert.NotNull((await StoredAsync().ConfigureAwait(true)).QuoteReply);

                vm.MessageComposer.ComposerText = "nháp nữa";
                h.PushMemberPermissions();
                await h.Session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);
                await PassThePauseAsync().ConfigureAwait(true);

                Assert.Equal(s_customer, vm.Room.ActiveRoomId);
                Assert.Equal("nháp nữa", (await StoredAsync().ConfigureAwait(true)).Text);
                Assert.Null((await StoredAsync().ConfigureAwait(true)).QuoteReply);

                vm.Navigation.IsInView = false;
                Assert.Null((await StoredAsync().ConfigureAwait(true)).QuoteReply);

                dispatcher.RunAll();
                await PassThePauseAsync().ConfigureAwait(true);

                Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
                Assert.Equal("nháp nữa", (await StoredAsync().ConfigureAwait(true)).Text);
                Assert.Null((await StoredAsync().ConfigureAwait(true)).QuoteReply);
            }
        }
    }

    private static async Task<WorkspaceViewModel> OpenCustomerAsync(SessionHarness h)
    {
        WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
        await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
        await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
        return vm;
    }

    private static async Task GiveBackAsync(SessionHarness h, WorkspaceViewModel vm)
    {
        h.PushMemberPermissions(OmnichannelPermissions.Read, OmnichannelPermissions.Handle);
        await WaitUntilAsync(() => vm.ConversationList.Conversations.Count == 1).ConfigureAwait(true);
    }

    [Fact]
    public async Task BeforeTheServerSaidAnything_CachedConversationsAreShownOffline()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        SessionHarness h = new([], store: store);
        await using (h.ConfigureAwait(true))
        {
            Assert.False(h.Session.IsCustomerAccessWithheld);
            Assert.Equal([s_customer], (await h.Session.LoadCachedRoomsAsync().ConfigureAwait(true)).Select(static r => r.RoomId));
        }
    }

    [Fact]
    public async Task SignInAnsweredWithoutTheRight_WithholdsWhatTheDeviceHeld()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        ISocketSession socket = Substitute.For<ISocketSession>();
        _ = socket.ConnectAndNegotiateAsync(Arg.Any<CancellationToken>()).Returns(new WireHelloOutcome(WireHelloStatus.Ok, 0));
        _ = socket.DeviceSessions.SignInWithPasswordAsync(Arg.Any<string>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(new SignInWithPasswordOutcome(
                OpStatus.Ok, IdentityAuthFailure.None, "token", Guid.CreateVersion7(), SessionHarness.Me, Guid.CreateVersion7(), "Tôi", [], false, string.Empty));
        SessionLifecycle lifecycle = new(
            new SocketSessionTransport(socket),
            new InMemorySessionTokenVault(),
            new SessionServer("a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90", "chat.example.test:443", "wss://chat.example.test/ws/"),
            new FakeTimeProvider(),
            () => 0.5);
        _ = await lifecycle.SignInAsync("organization", "me@example.test", "pw", "device").ConfigureAwait(true);

        SocketWorkspaceSession session = new(SessionHarness.NewAccount(), socket, localStore: store, lifecycle: lifecycle);
        await using (session.ConfigureAwait(true))
        {
            await session.CustomerPurge.WaitAsync(s_wait).ConfigureAwait(true);

            Assert.True(session.IsCustomerAccessWithheld);
            Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task Gate_TakesNothingInAndKeepsTheDraftWithoutTheQuote()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        CustomerStoreGate gate = new(store, "0123456789abcdef", TimeProvider.System);
        await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        QuoteReplyPreview quote = new(Guid.NewGuid(), "Khách", "lời khách");
        await store.SaveDraftAsync(s_customer, new RoomDraftState("nháp", quote, ComposerMode.PublicReply)).ConfigureAwait(true);
        KeptMessage kept = Kept(s_customer);
        await store.SaveKeptMessageAsync(kept).ConfigureAwait(true);

        gate.Withhold([s_customer]);

        Assert.Empty(await gate.LoadKeptMessagesAsync().ConfigureAwait(true));
        _ = await gate.PurgeAsync().ConfigureAwait(true);
        Assert.Equal("nháp", (await store.LoadDraftsAsync().ConfigureAwait(true))[s_customer].Text);
        Assert.Null((await store.LoadDraftsAsync().ConfigureAwait(true))[s_customer].QuoteReply);

        StoredMessage message = new(kept.Row, 1);
        await gate.UpsertMessagesAsync(s_customer, [message]).ConfigureAwait(true);
        _ = await gate.UpsertPushedMessageAsync(s_customer, message).ConfigureAwait(true);
        await gate.ApplyConversationSyncAsync(s_customer, [message], 1, false).ConfigureAwait(true);
        Assert.Empty(await store.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true));
        await store.UpsertMessagesAsync(s_customer, [message]).ConfigureAwait(true);
        Assert.Empty(await gate.LoadMessagesAsync(s_customer, 10).ConfigureAwait(true));
        await store.RemoveRoomAsync(s_customer).ConfigureAwait(true);
        await gate.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
        await gate.ReplaceRoomListAsync([CachedCustomer()]).ConfigureAwait(true);
        await gate.SaveKeptMessageAsync(kept).ConfigureAwait(true);
        await gate.SaveDraftAsync(s_customer, new RoomDraftState("nháp", quote, ComposerMode.PublicReply)).ConfigureAwait(true);

        Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
        Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
        Assert.Null((await store.LoadDraftsAsync().ConfigureAwait(true))[s_customer].QuoteReply);
    }

    [Fact]
    public async Task Gate_ListReplacementBegunBeforeTheLossAndWrittenAfterIt_StoresNoCustomerConversation()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        CustomerStoreGate gate = new(store, "0123456789abcdef", TimeProvider.System);
        using IRoomListReplacement replacement = gate.BeginRoomListReplacement();

        gate.Withhold([s_customer]);
        await replacement.ReplaceAsync([CachedCustomer()]).ConfigureAwait(true);

        Assert.Empty(await store.LoadRoomsAsync().ConfigureAwait(true));
    }

    [Fact]
    public async Task Gate_PurgeThatRunsAfterTheRightIsBack_RemovesNothing()
    {
        LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
        CustomerStoreGate gate = new(store, "0123456789abcdef", TimeProvider.System);
        await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        gate.Withhold([s_customer]);
        gate.Restore();

        _ = await gate.PurgeAsync().ConfigureAwait(true);

        _ = Assert.Single(await gate.LoadRoomsAsync().ConfigureAwait(true));
    }

    [Fact]
    public void ClosedChannelRoomStore_TakesNoRoomIn()
    {
        ChannelRoomStore rooms = new(MemoryStore.Open("0123456789abcdef"));
        rooms.Close();

        _ = rooms.Restore(CachedCustomer());
        _ = rooms.Push(s_customer, _ => CachedCustomer(), 0);

        Assert.False(rooms.Contains(s_customer));
        Assert.Empty(rooms.Replace([CachedCustomer()], [], rooms.RemovalMark));

        rooms.Open();
        _ = rooms.Restore(CachedCustomer());
        Assert.True(rooms.Contains(s_customer));
    }

    private static KeptMessage Kept(Guid roomId)
    {
        Guid id = Guid.NewGuid();
        return new KeptMessage(
            new OutgoingMessage(roomId, id, "chưa gửi"),
            new ChatMessageItem { MessageId = id, ClientMessageId = id, RoomId = roomId, Body = "chưa gửi", SenderName = "Tôi", SenderId = SessionHarness.Me, RoomSeq = 0 },
            1);
    }

    [Fact]
    public async Task ARemovedConversation_TheStoreTakesNothingBack_GivesNoKeptMessage_AndKeepsTheQuoteOfItsDraft()
    {
        LoggedWorkspaceStore inner = new();
        CustomerStoreGate gate = new(inner, inner.ScopeKey, TimeProvider.System) { IsTaken = static id => id == s_customer };
        QuoteReplyPreview quote = new(Guid.NewGuid(), "Khách", "trước");
        Guid client = Guid.NewGuid();
        ChatMessageItem row = new()
        {
            MessageId = client,
            ClientMessageId = client,
            RoomId = s_customer,
            RoomSeq = 0,
            SenderId = Guid.NewGuid(),
            SenderName = "Tôi",
            CreatedAtUtc = DateTimeOffset.UnixEpoch,
            Body = "chờ gửi",
            DeliveryState = MessageDeliveryState.NotConfirmed,
            IsKept = true,
        };
        await inner.SaveKeptMessageAsync(new KeptMessage(new OutgoingMessage(s_customer, client, "chờ gửi"), row, 1)).ConfigureAwait(true);

        await gate.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
        await gate.SaveDraftAsync(s_customer, new RoomDraftState("nháp", quote, ComposerMode.PublicReply)).ConfigureAwait(true);

        Assert.DoesNotContain(await inner.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
        Assert.Empty(await gate.LoadKeptMessagesAsync().ConfigureAwait(true));
        Assert.Equal(quote, (await inner.LoadDraftsAsync().ConfigureAwait(true))[s_customer].QuoteReply);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ConversationRemoved_WhileOpen_LeavesTheListTheStoreAndTheScreen_AndKeepsTheDraft(bool compact)
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                Assert.NotEmpty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
                vm.MessageComposer.ComposerText = "đang soạn";
                List<Guid> gone = [];
                h.Session.CustomerConversations.OmnichannelConversationGone += gone.Add;

                h.PushConversationRemoved(s_customer);
                h.PushConversationRemoved(s_customer);

                Assert.Equal([s_customer], gone);
                Assert.Equal(Guid.Empty, vm.Room.ActiveRoomId);
                Assert.Empty(vm.ConversationList.Conversations);
                Assert.Empty(vm.MessageTimeline.TimelineEntries);
                Assert.True(vm.RemovedRoomNotice.IsVisible);
                Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
                Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));

                h.PushConversation(ChannelSnapshots.Conv(s_customer));

                Assert.Equal([s_customer], vm.ConversationList.Conversations.Select(static c => c.RoomId));
                Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
                await vm.SelectRoomAsync(s_customer).ConfigureAwait(true);
                Assert.Equal("đang soạn", vm.MessageComposer.ComposerText);
            }
        }
    }

    [Fact]
    public async Task ConversationRemoved_WhileNotOpen_LeavesTheListAndTheStore_WithoutANotice()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenAsync(h, compact: false).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.InternalChat).ConfigureAwait(true);
                Assert.NotEqual(s_customer, vm.Room.ActiveRoomId);

                h.PushConversationRemoved(s_customer);

                Assert.False(vm.RemovedRoomNotice.IsVisible);
                await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
                Assert.Empty(vm.ConversationList.Conversations);
                Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
            }
        }
    }

    [Fact]
    public async Task ConversationRemoved_ForOneNotHeld_DoesNothing()
    {
        Guid unknown = Guid.Parse("01930000-0000-7000-8000-00000000c009");
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            // A row of the store that the session does not hold.
            await store.UpsertRoomAsync(CachedCustomer() with { RoomId = unknown }).ConfigureAwait(true);
            List<Guid> gone = [];
            h.Session.CustomerConversations.OmnichannelConversationGone += gone.Add;

            h.PushConversationRemoved(unknown);

            // Announced, because the filtered inbox may show it; the store is left alone.
            Assert.Equal([unknown], gone);
            Assert.Equal(0, store.RemoveRoomCalls);
        }
    }

    [Fact]
    public async Task ConversationRemoved_WhenTheStoreCannotRemoveIt_GivesTheCachedCopyBackToNobody()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            await store.UpsertRoomAsync(CachedCustomer()).ConfigureAwait(true);
            _ = await h.Session.LoadMessagesAsync(s_customer).ConfigureAwait(true);
            store.ThrowOnRemoveRoom = true;
            List<Guid> gone = [];
            h.Session.CustomerConversations.OmnichannelConversationGone += gone.Add;

            h.PushConversationRemoved(s_customer);

            Assert.Equal([s_customer], gone);
            Assert.DoesNotContain(await h.Session.LoadCachedRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
            Assert.Empty(await h.Session.LoadMessagesAsync(s_customer).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ARemovedConversation_ThatALaterListHoldsAgain_IsKeptOnTheDeviceAgain()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            h.PushConversationRemoved(s_customer);

            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);

            Assert.Contains(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
            Assert.NotEmpty(await h.Session.LoadMessagesAsync(s_customer).ConfigureAwait(true));
            Assert.NotEmpty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
        }
    }

    [Fact]
    public async Task ConversationRemoved_WhileItsMessagesLoad_PutsNothingBack()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        TaskCompletionSource<SyncConversationOutcome> load = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SyncConversationAsync(s_customer, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(load.Task);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            Task<IReadOnlyList<ChatMessageItem>> loading = h.Session.LoadMessagesAsync(s_customer);

            h.PushConversationRemoved(s_customer);
            h.PushChannelMessage(ChannelSnapshots.Msg(s_customer, 2));
            load.SetResult(new SyncConversationOutcome(OpStatus.Ok, false, 1, [ChannelSnapshots.Msg(s_customer, 1)]));

            Assert.Empty(await loading.WaitAsync(s_wait).ConfigureAwait(true));
            Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
        }
    }

    [Fact]
    public async Task ConversationRemoved_WhileASendIsUnderWay_PutsNothingBack()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        TaskCompletionSource<SendChannelMessageOutcome> send = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = h.Socket.ChannelMessages.SendChannelMessageAsync(default, default, default!, default, default!, default).ReturnsForAnyArgs(send.Task);
        await using (h.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = await OpenCustomerAsync(h).ConfigureAwait(true);
            await using (vm.ConfigureAwait(true))
            {
                vm.MessageComposer.ComposerText = "trả lời";
                Task sending = vm.MessageComposer.SendMessageCommand.ExecuteAsync(null);

                h.PushConversationRemoved(s_customer);
                send.SetResult(new SendChannelMessageOutcome(OpStatus.Ok, Guid.NewGuid(), 2, 1_700_000_000_000, false));
                await sending.WaitAsync(s_wait).ConfigureAwait(true);

                Assert.Empty(vm.MessageTimeline.TimelineEntries);
                Assert.Empty(vm.ConversationList.Conversations);
                Assert.Empty(await store.LoadMessagesAsync(s_customer, 50).ConfigureAwait(true));
                Assert.Empty(await store.LoadKeptMessagesAsync().ConfigureAwait(true));
            }
        }
    }

    [Fact]
    public async Task ConversationRemoved_WhileTheListIsAskedFor_StaysAwayUntilALaterListHoldsIt()
    {
        LoggedWorkspaceStore store = new();
        SessionHarness h = Harness(store);
        TaskCompletionSource<SyncConversationsOutcome> list = new(TaskCreationOptions.RunContinuationsAsynchronously);
        await using (h.ConfigureAwait(true))
        {
            _ = await h.Session.LoadRoomsAsync().ConfigureAwait(true);
            _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>()).Returns(list.Task);
            Task<IReadOnlyList<ConversationRoomItem>> loading = h.Session.LoadRoomsAsync();

            h.PushConversationRemoved(s_customer);
            list.SetResult(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer)]));

            Assert.DoesNotContain(await loading.WaitAsync(s_wait).ConfigureAwait(true), r => r.RoomId == s_customer);
            Assert.DoesNotContain(await store.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);

            // Given back while this device was not told: the next list asked for holds it.
            Assert.Contains(await h.Session.LoadRoomsAsync().ConfigureAwait(true), r => r.RoomId == s_customer);
        }
    }

    [Fact]
    public void ARemovedConversation_IsNotCarriedPastAFullListPage()
    {
        ChannelRoomStore rooms = new(MemoryStore.Open("0123456789abcdef"));
        _ = rooms.Take(s_customer);

        Assert.Empty(rooms.Replace([], [CachedCustomer()], rooms.RemovalMark));
    }

    private static ConversationRoomItem CachedCustomer()
        => new()
        {
            RoomId = s_customer,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            Title = "Khách",
        };

    private static SessionHarness Harness(LoggedWorkspaceStore store)
    {
        SessionHarness h = new([OmnichannelPermissions.Read, OmnichannelPermissions.Handle], store: store);
        _ = h.Socket.Rooms.SyncRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(new SyncRoomsOutcome(OpStatus.Ok, [new ChatRoomSummarySnapshot(s_internal, RoomKind.PrivateChannel, "Nội bộ", string.Empty, Guid.Empty, 1, 2, RoomMemberRole.Member, 1, 0, 0, 0)]));
        _ = h.Socket.Messages.SyncRoomAsync(s_internal, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<CancellationToken>())
            .Returns(new SyncRoomOutcome(OpStatus.Ok, false, [new ChatMessageSnapshot(Guid.NewGuid(), s_internal, 1, 1, SessionHarness.Other, Guid.NewGuid(), MessageKind.User, Guid.Empty, "xin chào", [], false, 1_700_000_000_000, 0, false)]));
        _ = h.Socket.Rooms.ListRoomMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<RoomMemberSnapshot>)[]));
        _ = h.Socket.Rooms.ListRoomBoardItemsAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns((OpStatus.Ok, (IReadOnlyList<RoomBoardItemSnapshot>)[]));
        _ = h.Socket.ChannelContacts.GetChannelContactAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(new GetChannelContactOutcome(OpStatus.NotFound, null));
        _ = h.Socket.Conversations.SyncConversationsAsync(Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationsOutcome(OpStatus.Ok, [ChannelSnapshots.Conv(s_customer)]));
        _ = h.Socket.ChannelMessages.SyncConversationAsync(s_customer, Arg.Any<long>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new SyncConversationOutcome(OpStatus.Ok, false, 1, [ChannelSnapshots.Msg(s_customer, 1)]));
        _ = h.Socket.Members.DirectoryPageAsync().Returns(NameDirectory.Page((OpStatus.Ok, [])));
        _ = h.Socket.QuickReplies.ListQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(new ListQuickRepliesOutcome(OpStatus.Ok, []));
        _ = h.Socket.Tags.ListTagsAsync(true, Arg.Any<CancellationToken>()).Returns(new ListTagsOutcome(OpStatus.Ok, []));
        _ = h.Socket.Contacts.SyncContactsAsync(Arg.Any<CancellationToken>()).Returns(new SyncContactsOutcome(OpStatus.Ok, true, [], [], [], []));
        return h;
    }

    private static WorkspaceViewModel NewViewModel(SessionHarness h)
        => new(h.Session, new FakeSynchronousUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(new DateTimeOffset(2026, 12, 18, 13, 0, 0, TimeSpan.Zero)));

    private static async Task<WorkspaceViewModel> OpenAsync(SessionHarness h, bool compact)
    {
        WorkspaceViewModel vm = NewViewModel(h);
        vm.SetCompactLayout(compact);
        await vm.InitializeAsync().ConfigureAwait(true);
        return vm;
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        using CancellationTokenSource limit = new(s_wait);
        while (!condition())
        {
            await Task.Delay(10, limit.Token).ConfigureAwait(true);
        }
    }
}
