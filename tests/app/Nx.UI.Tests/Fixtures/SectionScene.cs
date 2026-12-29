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
using Nx.Contracts.Omnichannel;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Fixtures;

/// <summary>
/// A workspace with conversations in both sections over a substitute session that answers at once, for the tests of
/// moving between them. The rows of each section are ordered by their number: number 0 is first in its list.
/// </summary>
[SuppressMessage("Reliability", "CA2000:Dispose objects before losing scope", Justification = "NSubstitute doubles hold no unmanaged resources.")]
internal sealed class SectionScene : IAsyncDisposable
{
    public static readonly DateTimeOffset Now = new(2026, 12, 18, 12, 0, 0, TimeSpan.Zero);

    private readonly Dictionary<Guid, IReadOnlyList<ChatMessageItem>> _pages = [];
    private readonly int _messages;

    public SectionScene(int internalRooms, int customerRooms, int messages, IUIDispatcher dispatcher, byte[]? picture = null, bool named = false, Action<ArrivedMessage>? arrived = null, IInboxClient? inbox = null)
    {
        _messages = messages;
        for (int i = 0; i < internalRooms; i++)
        {
            this.Rooms.Add(Internal(i, picture is null ? Guid.Empty : Guid.CreateVersion7()));
        }

        for (int i = 0; i < customerRooms; i++)
        {
            this.Rooms.Add(Customer(i, picture is null ? Guid.Empty : Guid.CreateVersion7()));
        }

        IWorkspaceSession session = named
            ? Named()
            : Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, ICustomerAccessWorkspaceSession>();
        this.Session = session;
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
            EffectivePermissions = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { OmnichannelPermissions.Read, OmnichannelPermissions.Handle }.ToHashSet(StringComparer.OrdinalIgnoreCase),
        });
        _ = session.InboxClient.Returns(inbox);
        _ = ((ISessionConnectionWorkspaceSession)session).ConnectionState.Returns(WorkspaceConnectionState.Connected);
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(new HashSet<string> { OmnichannelPermissions.Read, OmnichannelPermissions.Handle }));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationRoomItem>>([.. this.Rooms]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<IReadOnlyList<ConversationRoomItem>>([.. this.Rooms]));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(this.PageOf(call.Arg<Guid>())));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(call => Task.FromResult(this.PageOf(call.Arg<Guid>())));
        _ = session.SyncedChanges(Arg.Any<Guid>()).Returns([]);
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadChannelAccountNoticesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChannelAccountNoticeItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        _ = session.MarkReadAsync(Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        _ = session.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(picture is not null);
        _ = session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(_ => Task.FromResult<byte[]?>(picture));

        this.Workspace = new WorkspaceViewModel(session, dispatcher, new LocalizationService(), new InMemoryFilePickerService(), this.Time, onIncomingNotificationCandidate: arrived);
    }

    /// <summary>What the server holds; a test changes it before it pushes or reloads.</summary>
    public List<ConversationRoomItem> Rooms { get; } = [];

    public IWorkspaceSession Session { get; }

    public WorkspaceViewModel Workspace { get; }

    /// <summary>The workspace's clock.</summary>
    public FakeTimeProvider Time { get; } = new(Now);

    public static Guid InternalId(int number) => Guid.Parse($"01930000-0000-7000-8000-0000000{number + 10000:D5}");

    public static Guid CustomerId(int number) => Guid.Parse($"01930000-0000-7000-8000-0000000{number + 20000:D5}");

    // A session that also looks names up; it changes nothing it is given.
    private static IWorkspaceSession Named()
    {
        IWorkspaceSession session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, IMemberNameWorkspaceSession>();
        IMemberNameWorkspaceSession names = (IMemberNameWorkspaceSession)session;
        _ = names.WithMemberName(Arg.Any<ChatMessageItem>()).Returns(call => call.Arg<ChatMessageItem>());
        _ = names.WithMemberName(Arg.Any<ConversationRoomItem>()).Returns(call => call.Arg<ConversationRoomItem>());
        _ = names.WithMemberName(Arg.Any<ConversationMemberItem>()).Returns(call => call.Arg<ConversationMemberItem>());
        return session;
    }

    public ValueTask DisposeAsync() => this.Workspace.DisposeAsync();

    private static ConversationRoomItem Internal(int number, Guid avatar)
        => new()
        {
            RoomId = InternalId(number),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = $"nội bộ {number}",
            AvatarObjectId = avatar,
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = Now.AddMinutes(-number),
        };

    private static ConversationRoomItem Customer(int number, Guid avatar)
        => new()
        {
            RoomId = CustomerId(number),
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.Direct,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = $"khách {number}",
            AvatarObjectId = avatar,
            LastSeq = 1,
            LastReadSeq = 1,
            LastActivityAtUtc = Now.AddMinutes(-number),
        };

    /// <summary>Changes a message of a room's page; call it before the room is read.</summary>
    public void Change(Guid roomId, int index, Func<ChatMessageItem, ChatMessageItem> change)
    {
        ChatMessageItem[] page = [.. this.PageOf(roomId)];
        page[index] = change(page[index]);
        _pages[roomId] = page;
    }

    public IReadOnlyList<ChatMessageItem> PageOf(Guid roomId)
    {
        if (!_pages.TryGetValue(roomId, out IReadOnlyList<ChatMessageItem>? page))
        {
            _pages[roomId] = page = [.. Enumerable.Range(1, _messages).Select(seq => new ChatMessageItem
            {
                MessageId = Guid.CreateVersion7(),
                RoomId = roomId,
                RoomSeq = seq,
                ModSeq = seq,
                SenderId = Guid.Parse("01930000-0000-7000-8000-000000000003"),
                SenderName = "Đồng nghiệp",
                Body = $"tin nhắn {seq}",
                CreatedAtUtc = Now.AddMinutes(seq - _messages - 1),
            })];
        }

        return page;
    }
}
