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
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Omnichannel;
using Nx.UI.Core.Omnichannel.Abstractions;
using Nx.UI.Core.Platform;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Rooms.Abstractions;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.FakeWorkspace;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.Tests.Omnichannel;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations.NewChat;
using Nx.UI.ViewModels.Workspace.Timeline.Rows;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>What one area of the workspace screen does is visible on the area that shows it.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources; view models are disposed via await using.")]
public sealed class WorkspaceCrossAreaBehaviourTests
{
    private static readonly DateTimeOffset s_now = new(2026, 12, 18, 13, 15, 0, TimeSpan.Zero);

    [SingleThreadFact]
    public async Task DetailsVisibility_LoadsAndDropsTheGroupParticipants()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        SetRooms(session, Room(WorkspaceSection.Omnichannel, ConversationKind.ExternalCustomer) with { IsGroup = true });
        IGroupParticipantClient client = Substitute.For<IGroupParticipantClient>();
        _ = client.GetAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(
            new GroupParticipantList(OpStatus.Ok, 1, false, [new GroupParticipantItem("p1", "An", s_now)])));
        _ = session.GroupParticipantClient.Returns(client);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            _ = Assert.Single(vm.Room.GroupParticipants.Items);

            vm.Navigation.IsDetailsPaneOpen = false;
            Assert.Empty(vm.Room.GroupParticipants.Items);
            vm.Navigation.IsDetailsPaneOpen = true;
            _ = Assert.Single(vm.Room.GroupParticipants.Items);

            // A compact screen with the info page closed shows no details, although the desktop pane flag is set.
            vm.Navigation.IsCompactLayout = true;
            Assert.Empty(vm.Room.GroupParticipants.Items);
            vm.Navigation.IsMobileDetailsOpen = true;
            _ = Assert.Single(vm.Room.GroupParticipants.Items);
            vm.Navigation.IsMobileDetailsOpen = false;
            Assert.Empty(vm.Room.GroupParticipants.Items);
        }
    }

    [SingleThreadFact]
    public async Task SavingACustomerName_RenamesTheListRowBeforeTheServerAnswers()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        TaskCompletionSource<OpStatus> answer = new();
        _ = session.CustomerContacts.UpdateOmnichannelCustomerInfoAsync(Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(answer.Task);
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            vm.CustomerInfo.BeginEditCustomerInfoCommand.Execute(null);
            vm.CustomerInfo.EditCustomerNameInput = "Mai";
            Task save = vm.CustomerInfo.SaveCustomerInfoCommand.ExecuteAsync(null);

            Assert.Equal("Mai", Assert.Single(vm.ConversationList.Conversations).Title);

            answer.SetResult(OpStatus.Invalid);
            await save.ConfigureAwait(true);
            Assert.Equal("Lan", Assert.Single(vm.ConversationList.Conversations).Title);
        }
    }

    [SingleThreadFact]
    public async Task MarkAllRead_LeavesTheBadgeListenerWithZeroUnread()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem first = Room(WorkspaceSection.InternalChat, ConversationKind.Direct);
        ConversationRoomItem unread = first with { RoomId = Guid.CreateVersion7(), UnreadCount = 3, LastSeq = 3, LastActivityAtUtc = s_now.AddHours(-1) };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, unread]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([first, unread]));
        WorkspaceViewModel? vm = null;
        List<int> reported = [];
        vm = new WorkspaceViewModel(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), new FakeTimeProvider(s_now), () =>
        {
            if (vm is not null)
            {
                reported.Add(vm.ConversationList.InternalUnreadTotal);
            }
        });
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);

            Assert.Equal(3, vm.ConversationList.InternalUnreadTotal);
            reported.Clear();
            await vm.ConversationList.MarkAllConversationsReadCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.NotEmpty(reported);
            Assert.Equal(0, reported[^1]);
        }
    }

    [SingleThreadFact]
    public Task Sending_ScrollsTheTimelineToTheNewMessage()
        => RunWorkspaceAsync(async (vm, _) =>
        {
            int scrolls = 0;
            vm.MessageTimeline.ScrollToBottomRequested += () => scrolls++;
            vm.MessageTimeline.IsAtBottom = false;
            vm.MessageComposer.ComposerText = "Xin chao";

            await vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(scrolls > 0);
        });

    [SingleThreadFact]
    public Task LeavingARoom_RemovesItFromTheListAndOpensAnother()
        => RunWorkspaceAsync(async (vm, _) =>
        {
            Guid left = vm.ConversationList.Conversations.First(static c => c.Kind != ConversationKind.Direct).RoomId;
            await vm.SelectRoomAsync(left).ConfigureAwait(true);

            await vm.Room.RoomActions.LeaveCommand.ThenConfirmAsync(vm.Room.RoomActions.Confirmation).ConfigureAwait(true);

            Assert.DoesNotContain(vm.ConversationList.Conversations, c => c.RoomId == left);
            Assert.NotEqual(left, vm.Room.ActiveRoomId);
        });

    [SingleThreadFact]
    public async Task SendingAFriendRequest_ShowsItAsPendingInTheOpenDirectory()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        Guid colleague = Guid.NewGuid();
        DirectoryStub.Answers(session, [new ConversationMemberItem { MemberId = colleague, DisplayName = "Bình" }]);
        _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
        _ = session.Contacts.SendFriendRequestAsync(colleague, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<CancellationToken>()).Returns(call =>
        {
            _ = session.Contacts.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot
            {
                OutgoingRequests = [new FriendRequestItem { RequestId = Guid.NewGuid(), PeerMemberId = colleague, PeerDisplayName = "Bình" }],
            }));
            return Task.FromResult((OpStatus.Ok, Guid.NewGuid(), false));
        });
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            await vm.NewDirectChatDialog.OpenCommand.ExecuteAsync(null).ConfigureAwait(true);
            DirectoryMemberItemViewModel row = Assert.Single(vm.NewDirectChatDialog.Colleagues);
            Assert.True(row.CanAddFriend);

            await row.AddFriendCommand.ExecuteAsync(null).ConfigureAwait(true);

            Assert.True(Assert.Single(vm.NewDirectChatDialog.Colleagues).IsPendingOutgoing);
        }
    }

    [SingleThreadFact]
    public async Task AReadReceipt_MarksTheOwnMessageAsSeen()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        ConversationRoomItem room = Room(WorkspaceSection.InternalChat, ConversationKind.Direct);
        SetRooms(session, room);
        SetMessages(session, Message(room.RoomId, 1) with { IsMine = true, DeliveryState = MessageDeliveryState.Sent });
        Guid peer = Guid.NewGuid();
        IRoomPresenceSource presence = Substitute.For<IRoomPresenceSource>();
        _ = presence.LoadReadStatesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(
            new RoomReadReceiptSummary(true, false, new Dictionary<Guid, long> { [peer] = 0 }, [])));
        _ = session.Presence.Returns(presence);
        WorkspaceViewModel vm = await OpenInternalAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            DeliveryTickKind before = OwnMessage(vm).DeliveryTick;

            presence.ReadReceived += Raise.Event<Action<Guid, Guid, long>>(room.RoomId, peer, 1L);

            Assert.NotEqual(before, OwnMessage(vm).DeliveryTick);
        }
    }

    [SingleThreadFact]
    public async Task AChannelAvatarThatArrivesLate_AppearsOnTheWelcomeCard()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        Guid avatar = Guid.NewGuid();
        SetRooms(session, Room(WorkspaceSection.InternalChat, ConversationKind.PublicChannel) with { AvatarObjectId = avatar });
        SetMessages(session, Message(ChannelVmFixture.Room, 1));
        TaskCompletionSource<byte[]?> download = new(TaskCreationOptions.RunContinuationsAsynchronously);
        _ = session.Objects.DownloadObjectBytesAsync(avatar, Arg.Any<CancellationToken>()).Returns(download.Task);
        WorkspaceViewModel vm = await OpenInternalAsync(session, new LocalizationService()).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            GroupWelcomeEntryViewModel welcome = Assert.IsType<GroupWelcomeEntryViewModel>(vm.MessageTimeline.TimelineEntries[0]);
            Assert.Null(welcome.AvatarBytes);
            TaskCompletionSource shown = new(TaskCreationOptions.RunContinuationsAsynchronously);
            welcome.PropertyChanged += (_, _) => shown.TrySetResult();

            download.SetResult([1, 2, 3]);
            await shown.Task.WaitAsync(TimeSpan.FromSeconds(30)).ConfigureAwait(true);

            Assert.Equal([1, 2, 3], welcome.AvatarBytes);
        }
    }

    [SingleThreadFact]
    public async Task ChangingTheLanguage_UpdatesTheStrangerAndOverseeBanners()
    {
        IWorkspaceSession session = ChannelVmFixture.CreateSession(FakeWorkspaceData.AllPermissions);
        LocalizationService loc = new();
        WorkspaceViewModel vm = await ChannelVmFixture.OpenAsync(session, loc).ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            Dictionary<string, string> shown = new()
            {
                [nameof(vm.Room.Relationship.StrangerBannerText)] = vm.Room.Relationship.StrangerBannerText,
                [nameof(vm.Room.OverseeBannerText)] = vm.Room.OverseeBannerText,
            };
            Dictionary<string, string> vietnamese = new(shown);
            vm.Room.Relationship.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Room.Relationship.StrangerBannerText))
                {
                    shown[e.PropertyName] = vm.Room.Relationship.StrangerBannerText;
                }
            };
            vm.Room.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(vm.Room.OverseeBannerText))
                {
                    shown[e.PropertyName] = vm.Room.OverseeBannerText;
                }
            };

            loc.Locale = AppLocale.English;

            foreach ((string name, string text) in shown)
            {
                Assert.NotEqual(vietnamese[name], text);
            }
        }
    }

    private static ConversationRoomItem Room(WorkspaceSection section, ConversationKind kind)
        => new()
        {
            RoomId = ChannelVmFixture.Room,
            Section = section,
            Kind = kind,
            Title = "Lan",
            LastSeq = 1,
            LastActivityAtUtc = s_now,
        };

    private static ChatMessageItem Message(Guid roomId, long seq)
        => new()
        {
            MessageId = Guid.CreateVersion7(),
            RoomId = roomId,
            RoomSeq = seq,
            SenderId = Guid.NewGuid(),
            SenderName = "An",
            Body = "Xin chào",
            CreatedAtUtc = s_now,
        };

    private static void SetRooms(IWorkspaceSession session, ConversationRoomItem room)
    {
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
    }

    private static void SetMessages(IWorkspaceSession session, ChatMessageItem message)
    {
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([message]));
    }

    private static MessageEntryViewModel OwnMessage(WorkspaceViewModel vm)
        => vm.MessageTimeline.TimelineEntries.OfType<MessageEntryViewModel>().Single();

    private static async Task<WorkspaceViewModel> OpenInternalAsync(IWorkspaceSession session, LocalizationService loc)
    {
        WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), loc, new FakeFilePickerService(), new FakeTimeProvider(s_now));
        await vm.InitializeAsync().ConfigureAwait(true);
        await vm.SelectRoomAsync(ChannelVmFixture.Room).ConfigureAwait(true);
        return vm;
    }

    private static async Task RunWorkspaceAsync(Func<WorkspaceViewModel, FakeWorkspaceSession, Task> body)
    {
        FakeTimeProvider time = new(s_now);
        FakeWorkspaceSession session = new(time);
        await using (session.ConfigureAwait(true))
        {
            WorkspaceViewModel vm = new(session, new SingleThreadUIDispatcher(), new LocalizationService(), new FakeFilePickerService(), time);
            await using (vm.ConfigureAwait(true))
            {
                await vm.InitializeAsync().ConfigureAwait(true);
                await body(vm, session).ConfigureAwait(true);
            }
        }
    }
}
