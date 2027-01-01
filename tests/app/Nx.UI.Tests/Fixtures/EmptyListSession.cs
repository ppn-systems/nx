// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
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
using Nx.UI.Core.Rooms;
using Nx.UI.Core.SignIn;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures.Fakes;
using Nx.UI.Tests.Fixtures.Threading;
using Nx.UI.ViewModels.Workspace;

namespace Nx.UI.Tests.Fixtures;

/// <summary>A session with nothing stored and a server that has nothing, unless a test says otherwise.</summary>
internal sealed class EmptyListSession
{
    private static readonly DateTimeOffset s_at = new(2026, 12, 18, 9, 0, 0, TimeSpan.Zero);

    public EmptyListSession(params string[] permissions)
    {
        this.Session = Substitute.For<IWorkspaceSession, ISessionConnectionWorkspaceSession, ICustomerAccessWorkspaceSession>();
        _ = this.Session.Account.Returns(new ServerAccountDescriptor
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
            EffectivePermissions = new HashSet<string>(permissions, StringComparer.OrdinalIgnoreCase),
        });
        this.State = WorkspaceConnectionState.Connected;
        _ = this.Connection.ConnectionState.Returns(_ => this.State);
        this.Stored([]);
        this.Served([]);
        _ = this.Session.LoadCachedLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadDraftsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, RoomDraftState>>(new Dictionary<Guid, RoomDraftState>()));
        _ = this.Session.LoadSavedAttachmentPathsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()));
        _ = this.Session.LoadCachedMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = this.Session.LoadCachedMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = this.Session.LoadMessagesAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = this.Session.LoadMembersAsync(Arg.Any<Guid>(), Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationMemberItem>>([]));
        _ = this.Session.LoadQuickRepliesAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new LoadQuickRepliesResult(OpStatus.Ok, [])));
        _ = this.Session.LoadLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadOmnichannelLabelsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationLabelItem>>([]));
        _ = this.Session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(new ContactsSnapshot()));
    }

    public IWorkspaceSession Session { get; }

    /// <summary>A clock that a test moves, for one that gives it to the workspace.</summary>
    public FakeTimeProvider Time { get; } = new();

    public ISessionConnectionWorkspaceSession Connection => (ISessionConnectionWorkspaceSession)this.Session;

    public WorkspaceConnectionState State { get; private set; }

    public void Stored(params ConversationRoomItem[] rooms)
        => _ = this.Session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));

    public void Served(params ConversationRoomItem[] rooms)
        => _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>(rooms));

    /// <summary>The server's answer waits until the returned source is completed.</summary>
    public TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> Holds()
    {
        TaskCompletionSource<IReadOnlyList<ConversationRoomItem>> answer = new();
        _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(answer.Task);
        return answer;
    }

    public void Fails()
        => _ = this.Session.LoadRoomsAsync(Arg.Any<CancellationToken>())
            .Returns(_ => Task.FromException<IReadOnlyList<ConversationRoomItem>>(new InvalidOperationException("no answer")));

    public void Connect(WorkspaceConnectionState state)
    {
        this.State = state;
        this.Connection.ConnectionStateChanged += Raise.Event<Action<WorkspaceConnectionState>>(state);
    }

    public void Rights(params string[] nodes)
    {
        _ = this.Session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create(nodes));
        this.Session.OmnichannelPermissionsChanged += Raise.Event<Action<OmnichannelPermissionSet>>(OmnichannelPermissionSet.Create(nodes));
    }

    public WorkspaceViewModel Create(LocalizationService? localization = null, TimeProvider? time = null)
        => new(this.Session, new FakeSynchronousUIDispatcher(), localization ?? new LocalizationService(), new FakeFilePickerService(), time ?? this.Time);

    public static ConversationRoomItem Chat(string title = "kênh một", int id = 1)
        => new()
        {
            RoomId = Guid.Parse($"01930000-0000-7000-8000-00000000e{id:D3}"),
            Section = WorkspaceSection.InternalChat,
            Kind = ConversationKind.PublicChannel,
            Title = title,
            LastActivityAtUtc = s_at,
        };

    public static ConversationRoomItem Customer(int id = 100)
        => Chat("Khách", id) with { Section = WorkspaceSection.Omnichannel, Kind = ConversationKind.ExternalCustomer };
}
