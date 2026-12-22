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
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Workspace;

/// <summary>A room list asked for before something arrived does not take it back; what only the server knows still wins.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class WorkspaceRoomListReloadTests
{
    private static readonly Guid s_first = Guid.Parse("01930000-0000-7000-8000-00000000e001");
    private static readonly Guid s_second = Guid.Parse("01930000-0000-7000-8000-00000000e002");
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000e003");
    private static readonly DateTimeOffset s_now = new(2026, 12, 22, 9, 0, 0, TimeSpan.Zero);

    private readonly FakeTimeProvider _time = new(s_now);
    private readonly Dictionary<Guid, List<ChatMessageItem>> _messages = new()
    {
        [s_first] = [Message(s_first, 1), Message(s_first, 2)],
        [s_second] = [Message(s_second, 1)],
    };

    private List<ConversationRoomItem> _rooms = [First(), Second()];
    private TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>? _held;
    private readonly IWorkspaceSession _session;

    public WorkspaceRoomListReloadTests() => _session = this.CreateSession();

    [Fact]
    public async Task ANewMessageDuringTheLoad_KeepsItsBadgePreviewAndPlace()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2));
            this.EndReload(First(), Second());

            ConversationListItemViewModel room = Shown(vm, s_second);
            Assert.Equal((1, 0, "m2"), (room.UnreadCount, room.MentionCount, room.PreviewText));
            Assert.Equal(s_second, vm.ConversationList.Conversations[0].RoomId);
        }
    }

    [Fact]
    public async Task AMentionDuringTheLoad_KeepsItsBadge()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_second, 2) with { MentionsMe = true });
            this.EndReload(First(), Second());

            Assert.Equal((1, 1), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [Fact]
    public async Task AMessageReadAtOnceInTheOpenRoom_StaysRead()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.Push(Message(s_first, 3));
            this.EndReload(First(), Second());

            ConversationListItemViewModel room = Shown(vm, s_first);
            Assert.Equal((0, "m3"), (room.UnreadCount, room.PreviewText));
        }
    }

    [Theory]
    [InlineData(3L, 0, 0)]
    [InlineData(2L, 1, 0)]
    public async Task AReadOnAnotherDeviceDuringTheLoad_IsNotUndone(long readSeq, int unread, int mentions)
    {
        ConversationRoomItem unreadRoom = Second() with { LastSeq = 3, LastReadSeq = 1, UnreadCount = 2, MentionCount = 1 };
        _rooms = [First(), unreadRoom];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.RoomReadStateUpdated += Raise.Event<Action<Guid, long, int>>(s_second, readSeq, mentions);
            this.EndReload(First(), unreadRoom);

            Assert.Equal((unread, mentions), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [Fact]
    public async Task AMuteAndAPinDuringTheLoad_AreKept()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.RoomPreferencesChanged += Raise.Event<Action<IReadOnlyList<ConversationRoomItem>>>(
                new List<ConversationRoomItem> { Second() with { IsPinned = true, IsMuted = true, MutedUntilUtc = DateTimeOffset.MaxValue } });
            this.EndReload(First(), Second());

            Assert.True(Shown(vm, s_second).IsPinned);
            Assert.True(Shown(vm, s_second).IsMuted);
        }
    }

    [Fact]
    public async Task ACustomerPushDuringTheLoad_IsKept()
    {
        ConversationRoomItem customer = Second() with { Section = WorkspaceSection.Omnichannel, LastSeq = 1 };
        _rooms = [First(), customer];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            _session.OmnichannelConversationChanged += Raise.Event<Action<ConversationRoomItem>>(customer with
            {
                Title = "Khách mới",
                LastSeq = 2,
                UnreadCount = 2,
                LastMessagePreview = "xin chào",
                LastActivityAtUtc = s_now.AddMinutes(1),
            });
            this.EndReload(First(), customer);
            // On a phone, changing section shows the list and reads nothing.
            vm.SetCompactLayout(true);
            vm.BackToConversationListCommand.Execute(null);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);

            ConversationListItemViewModel room = Shown(vm, s_second);
            Assert.Equal(("Khách mới", 2, "xin chào"), (room.Title, room.UnreadCount, room.PreviewText));
        }
    }

    [Fact]
    public async Task MessagesMissedOffline_AndOneArrivingDuringTheLoad_AreCountedOnceEach()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            // The list was computed up to sequence 6; 6 is pushed as well, 7 came after the list.
            this.Push(Message(s_second, 6));
            this.Push(Message(s_second, 7) with { MentionsMe = true });
            this.EndReload(First(), Second() with { LastSeq = 6, UnreadCount = 5, MentionCount = 1 });

            Assert.Equal((6, 2), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).MentionCount));
        }
    }

    [Fact]
    public async Task AMessageAlreadyInTheList_AndPushedAfterTheLoad_IsCountedOnce()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(First(), Second() with { LastSeq = 2, UnreadCount = 1 });
            this.Push(Message(s_second, 2));

            Assert.Equal(1, Shown(vm, s_second).UnreadCount);
        }
    }

    [Fact]
    public async Task TheNewestMessageOfARoomFirstListed_AndPushedAfterTheLoad_IsCountedOnce()
    {
        _rooms = [First()];
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(First(), Second() with { LastSeq = 2, UnreadCount = 1 });
            this.Push(Message(s_second, 2));

            Assert.Equal(1, Shown(vm, s_second).UnreadCount);
        }
    }

    [Fact]
    public async Task WhatOnlyTheServerKnows_StillWins()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.BeginReload();
            this.EndReload(Second() with { LastSeq = 4, UnreadCount = 3, IsMuted = true, Title = "tên mới" });

            ConversationListItemViewModel room = Assert.Single(vm.ConversationList.Conversations);
            Assert.Equal((s_second, 3, true, "tên mới"), (room.RoomId, room.UnreadCount, room.IsMuted, room.Title));
        }
    }

    [Fact]
    public async Task AListOlderThanWhatIsKnown_TakesNoBadgeBack()
    {
        WorkspaceViewModel vm = await this.StartAsync().ConfigureAwait(true);
        await using (vm.ConfigureAwait(true))
        {
            this.Push(Message(s_second, 2));

            // The server cannot be asked, so the list stored at an earlier load comes back.
            this.BeginReload();
            this.EndReload(First(), Second());

            Assert.Equal((1, "m2"), (Shown(vm, s_second).UnreadCount, Shown(vm, s_second).PreviewText));
        }
    }

    private static ConversationListItemViewModel Shown(WorkspaceViewModel vm, Guid roomId)
        => Assert.Single(vm.ConversationList.Conversations, c => c.RoomId == roomId);

    private void Push(ChatMessageItem message) => _session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(message);

    private void BeginReload()
    {
        _held = new TaskCompletionSource<IReadOnlyList<ConversationRoomItem>>();
        ((ISessionConnectionWorkspaceSession)_session).ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(WorkspaceConnectionState.Connected);
    }

    // The server stamps every internal room of one list with the time it was mapped.
    private void EndReload(params ConversationRoomItem[] rooms)
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> held = _held!;
        _held = null;
        held.SetResult([.. rooms.Select(r => r with { LastActivityAtUtc = s_now })]);
    }

    private WorkspaceViewModel Create()
        => new(_session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), _time);

    private async Task<WorkspaceViewModel> StartAsync()
    {
        WorkspaceViewModel vm = this.Create();
        await vm.InitializeAsync().ConfigureAwait(true);
        Assert.Equal(s_first, vm.Room.ActiveRoomId);
        return vm;
    }

    private static ConversationRoomItem First() => Room(s_first, "kênh một", s_now.AddMinutes(-1)) with { LastSeq = 2, LastReadSeq = 2 };

    private static ConversationRoomItem Second() => Room(s_second, "kênh hai", s_now.AddMinutes(-2)) with { LastReadSeq = 1 };

    private static ConversationRoomItem Room(Guid id, string title, DateTimeOffset activity)
        => new()
        {
            RoomId = id,
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            LastSeq = 1,
            LastActivityAtUtc = activity,
        };

    private static ChatMessageItem Message(Guid roomId, long seq)
        => new()
        {
            MessageId = new Guid((int)seq, 0, 0, roomId.ToByteArray()[8..]),
            RoomId = roomId,
            RoomSeq = seq,
            ModSeq = seq,
            SenderId = s_peer,
            SenderName = "Đồng nghiệp",
            Body = $"m{seq}",
            CreatedAtUtc = s_now.AddMinutes(-10 + seq),
        };

    private IWorkspaceSession CreateSession()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = "0123456789abcdef",
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = Guid.Parse("01930000-0000-7000-8000-000000000001"),
            OrganizationName = "Organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-000000000002"),
            DisplayName = "Tôi",
        });
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => _held?.Task ?? Task.FromResult<IReadOnlyList<ConversationRoomItem>>(_rooms));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call => Task.FromResult<IReadOnlyList<ChatMessageItem>>([.. _messages[call.Arg<Guid>()]]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        return session;
    }
}
