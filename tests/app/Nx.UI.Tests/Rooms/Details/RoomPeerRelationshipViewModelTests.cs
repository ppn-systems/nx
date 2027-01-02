// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Workspace.Abstractions;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Rooms.Details;
using Xunit;

namespace Nx.UI.Tests.Rooms.Details;

[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles hold no unmanaged resources.")]
public sealed class RoomPeerRelationshipViewModelTests
{
    private static readonly Guid s_peer = Guid.Parse("01930000-0000-7000-8000-00000000a101");
    private static readonly Guid s_request = Guid.Parse("01930000-0000-7000-8000-00000000a102");

    private readonly IWorkspaceSession _session = TestSessions.Substitute();
    private ContactRelationshipKind _relationship = ContactRelationshipKind.None;
    private ConversationKind _kind = ConversationKind.Direct;
    private int _refreshes;

    [Fact]
    public void Refresh_ShowsTheBanner_OnlyForAnUnconnectedPeerOfAnInternalDirectChat()
    {
        RoomPeerRelationshipViewModel relationship = this.Create();

        relationship.Refresh();
        Assert.True(relationship.ShowStrangerBanner);
        Assert.True(relationship.IsActivePeerUnconnected);

        _kind = ConversationKind.PublicChannel;
        relationship.Refresh();
        Assert.False(relationship.ShowStrangerBanner);
        Assert.Equal(ContactRelationshipKind.Friend, relationship.ActivePeerRelationship);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnsweringARequest_SendsTheAnswer_AndReloadsContacts(bool accept)
    {
        _relationship = ContactRelationshipKind.PendingIncoming;
        _ = _session.Contacts.RespondFriendRequestAsync(s_request, accept, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Ok));
        RoomPeerRelationshipViewModel relationship = this.Create();
        relationship.Refresh();

        await (accept ? relationship.AcceptStrangerRequestCommand : relationship.RejectStrangerRequestCommand).ExecuteAsync(null).ConfigureAwait(true);

        _ = _session.Contacts.Received(1).RespondFriendRequestAsync(s_request, accept, Arg.Any<CancellationToken>());
        Assert.Equal(1, _refreshes);
    }

    [Fact]
    public async Task CancelingARefusedRequest_KeepsTheContacts()
    {
        _relationship = ContactRelationshipKind.PendingOutgoing;
        _ = _session.Contacts.CancelFriendRequestAsync(s_request, Arg.Any<CancellationToken>()).Returns(Task.FromResult(OpStatus.Forbidden));
        RoomPeerRelationshipViewModel relationship = this.Create();
        relationship.Refresh();

        await relationship.CancelStrangerRequestCommand.ExecuteAsync(null).ConfigureAwait(true);

        _ = _session.Contacts.Received(1).CancelFriendRequestAsync(s_request, Arg.Any<CancellationToken>());
        Assert.Equal(0, _refreshes);
    }

    [Fact]
    public void RefusedMessageNotice_LastsUntilTheNextRefresh()
    {
        LocalizationService loc = new();
        RoomPeerRelationshipViewModel relationship = this.Create(loc);
        relationship.Refresh();

        relationship.MarkMessageBlocked();
        Assert.Equal(loc.StrangerMessageBlockedNotice, relationship.StrangerBannerText);

        relationship.Refresh();
        Assert.Equal(loc.StrangerBannerNotInContacts, relationship.StrangerBannerText);
    }

    private RoomPeerRelationshipViewModel Create(LocalizationService? loc = null)
        => new(
            _session,
            loc ?? new LocalizationService(),
            () => new ConversationRoomItem
            {
                RoomId = Guid.Parse("01930000-0000-7000-8000-00000000a100"),
                Section = WorkspaceSection.InternalChat,
                Kind = _kind,
                PeerMemberId = s_peer,
                Title = "Lan",
            },
            () => _kind == ConversationKind.Direct,
            _ => (_relationship, s_request),
            _ =>
            {
                _refreshes++;
                return Task.CompletedTask;
            });
}
