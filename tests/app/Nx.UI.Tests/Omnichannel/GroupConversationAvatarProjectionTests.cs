// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace;
using Nx.UI.ViewModels.Workspace.Conversations;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>A group conversation shows its contact avatar in the sidebar and header through the shared hydrator, like any other conversation.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class GroupConversationAvatarProjectionTests
{
    private static readonly Guid s_group = Guid.Parse("01930000-0000-7000-8000-00000000c101");
    private static readonly Guid s_contact = Guid.Parse("01930000-0000-7000-8000-00000000c102");
    private static readonly Guid s_avatar = Guid.Parse("01930000-0000-7000-8000-00000000e101");

    private readonly FakeTimeProvider _time = new(new DateTimeOffset(2026, 12, 21, 9, 0, 0, TimeSpan.Zero));
    private readonly LocalizationService _loc = new();
    private int _downloadCalls;

    private static async Task<byte[]> NextNonNullAsync(INotifyPropertyChanged source, string propertyName, Func<byte[]?> read)
    {
        TaskCompletionSource<byte[]> signal = new(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChanged(object? sender, PropertyChangedEventArgs e)
        {
            if (e.PropertyName == propertyName && read() is { } value)
            {
                _ = signal.TrySetResult(value);
            }
        }

        source.PropertyChanged += OnChanged;
        try
        {
            byte[]? current = read();
            return current ?? await signal.Task.WaitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(true);
        }
        finally
        {
            source.PropertyChanged -= OnChanged;
        }
    }

    [SingleThreadFact]
    public async Task GroupWithAvatar_SidebarItemAndHeader_ShareOneDownload()
    {
        WorkspaceViewModel vm = new(this.CreateSession(s_avatar), new SingleThreadUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            ConversationListItemViewModel item = vm.ConversationList.Conversations.Single(c => c.RoomId == s_group);

            byte[] listBytes = await NextNonNullAsync(item, nameof(item.AvatarBytes), () => item.AvatarBytes).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_group).ConfigureAwait(true);
            byte[] headerBytes = await NextNonNullAsync(vm, nameof(vm.Room.ActiveRoomAvatarBytes), () => vm.Room.ActiveRoomAvatarBytes).ConfigureAwait(true);

            Assert.Equal<byte>([7, 7, 7], listBytes);
            Assert.Equal<byte>([7, 7, 7], headerBytes);
            Assert.False(string.IsNullOrEmpty(item.AvatarInitials));
            Assert.Equal(1, Volatile.Read(ref _downloadCalls));
        }
    }

    [SingleThreadFact]
    public async Task GroupWithoutAvatar_KeepsTheInitialsBadge_AndDownloadsNothing()
    {
        WorkspaceViewModel vm = new(this.CreateSession(Guid.Empty), new SingleThreadUIDispatcher(), _loc, new InMemoryFilePickerService(), _time);
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            await vm.SwitchSectionCommand.ExecuteAsync(WorkspaceSection.Omnichannel).ConfigureAwait(true);
            await vm.SelectRoomAsync(s_group).ConfigureAwait(true);
            ConversationListItemViewModel item = vm.ConversationList.Conversations.Single(c => c.RoomId == s_group);

            Assert.Null(item.AvatarBytes);
            Assert.Null(vm.Room.ActiveRoomAvatarBytes);
            Assert.False(string.IsNullOrEmpty(item.AvatarInitials));
            Assert.Equal(0, Volatile.Read(ref _downloadCalls));
        }
    }

    private IWorkspaceSession CreateSession(Guid avatarObjectId)
    {
        ConversationRoomItem[] rooms =
        [
            new ConversationRoomItem
            {
                RoomId = s_group,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = Contracts.Omnichannel.ChannelKind.ZaloPersonal,
                Title = "Nhóm bán hàng",
                ChannelContactId = s_contact,
                IsGroup = true,
                GroupMemberCount = 5,
                LastSeq = 0,
                LastActivityAtUtc = _time.GetUtcNow(),
                AvatarObjectId = avatarObjectId,
            },
        ];

        IWorkspaceSession session = Substitute.For<IWorkspaceSession>();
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
            OrganizationSlug = "organization",
            MemberId = Guid.Parse("01930000-0000-7000-8000-00000000d101"),
            DisplayName = "Tôi",
        });
        _ = session.DownloadObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>())
            .Returns(call =>
            {
                _ = Interlocked.Increment(ref _downloadCalls);
                return Task.FromResult<byte[]?>([7, 7, 7]);
            });
        _ = session.IsObjectCachedLocally(Arg.Any<Guid>()).Returns(false);
        _ = session.TryReadCachedObjectBytesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<byte[]?>(null));
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));
        _ = session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(Contracts.Common.OpStatus.Ok, [])));
        _ = session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        return session;
    }
}
