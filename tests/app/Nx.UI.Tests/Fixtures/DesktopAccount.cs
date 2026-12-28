// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Models;

namespace Nx.UI.Tests.Fixtures;

/// <summary>One signed-in account of one organization, over a substitute session.</summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class DesktopAccount
{
    public DesktopAccount(string scopeKey, Guid organizationId, bool holdsLocalData = false)
    {
        this.OrganizationId = organizationId;
        this.Session = holdsLocalData
            ? Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, ILocalDataWorkspaceSession>()
            : Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession>();
        if (this.Session is ILocalDataWorkspaceSession data)
        {
            // Closed until asked to open, as a session of the real gateway is.
            bool isOpen = false;
            _ = data.IsLocalDataOpen.Returns(_ => isOpen);
            _ = data.HasAuthenticatedConnection.Returns(_ => this.IsAuthenticated);
            _ = data.OpenLocalDataAsync(Arg.Any<CancellationToken>()).Returns(_ =>
            {
                isOpen = true;
                return Task.FromResult(true);
            });
        }

        _ = ((ISessionConnectionWorkspaceSession)this.Session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = this.Session.Account.Returns(new ServerAccountDescriptor
        {
            ScopeKey = scopeKey,
            Server = new PinnedServerEndpoint
            {
                HostKey = "chat.example.test:443",
                WebSocketUrl = "wss://chat.example.test/ws/",
                ServerPublicKeyHex = "a1b2c3d4e5f60718293a4b5c6d7e8f90a1b2c3d4e5f60718293a4b5c6d7e8f90",
            },
            OrganizationId = organizationId,
            OrganizationName = "Organization",
            OrganizationSlug = "organization",
            MemberId = Guid.CreateVersion7(),
            DisplayName = "Tôi",
        });
        _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Snapshot());
        _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => this.Snapshot());
        _ = this.Session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = this.Session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = this.Session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = this.Session.LoadDraftsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = this.Session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = this.Session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = this.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = this.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = this.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = this.Session.ListAnnouncementsAsync(Arg.Any<CancellationToken>())
            .Returns(Task.FromResult<(OpStatus, IReadOnlyList<AnnouncementItem>)>((OpStatus.Ok, [])));
    }

    public Guid OrganizationId { get; }

    public bool IsAuthenticated { get; set; } = true;

    public IWorkspaceSession Session { get; }

    public List<ConversationRoomItem> Rooms { get; } = [];

    public ConversationRoomItem AddRoom(string title, bool customer = false, bool muted = false, ConversationKind? kind = null, int disappearingSeconds = 0)
    {
        ConversationRoomItem room = new()
        {
            RoomId = Guid.CreateVersion7(),
            Section = customer ? WorkspaceSection.Omnichannel : WorkspaceSection.InternalChat,
            Kind = kind ?? (customer ? ConversationKind.ExternalCustomer : ConversationKind.Direct),
            Title = title,
            IsMuted = muted,
            DisappearingSeconds = disappearingSeconds,
            LastSeq = 5,
            LastReadSeq = 5,
        };
        this.Rooms.Add(room);
        return room;
    }

    /// <summary>A message of somebody else arrives in <paramref name="room"/>.</summary>
    public void Receive(ConversationRoomItem room, DateTimeOffset at, long seq = 6, bool isDueReminder = false, string body = "nội dung kín", Guid? messageId = null)
        => this.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
        {
            MessageId = messageId ?? Guid.CreateVersion7(),
            RoomId = room.RoomId,
            RoomSeq = seq,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Người Gửi Kín",
            Body = body,
            IsFromCustomer = room.Section == WorkspaceSection.Omnichannel,
            IsSystem = isDueReminder,
            IsDueReminder = isDueReminder,
            CreatedAtUtc = at,
        });

    /// <summary>The sender takes a message back.</summary>
    public void Recall(ConversationRoomItem room, Guid messageId, DateTimeOffset at)
        => this.Session.MessageReceived += Raise.Event<Action<ChatMessageItem>>(new ChatMessageItem
        {
            MessageId = messageId,
            RoomId = room.RoomId,
            RoomSeq = -1,
            SenderId = Guid.CreateVersion7(),
            SenderName = "Người Gửi Kín",
            Body = string.Empty,
            IsRecalled = true,
            CreatedAtUtc = at,
        });

    private Task<IReadOnlyList<ConversationRoomItem>> Snapshot()
        => Task.FromResult<IReadOnlyList<ConversationRoomItem>>([.. this.Rooms]);
}
