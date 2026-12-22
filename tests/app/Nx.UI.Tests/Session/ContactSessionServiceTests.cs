// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Chat.Contacts;
using Nx.Contracts.Common;
using Nx.Shell.Services;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Xunit;

namespace Nx.UI.Tests.Session;

/// <summary>Direct tests of <see cref="ContactSessionService"/>.</summary>
public sealed class ContactSessionServiceTests
{
    private static readonly Guid s_id = Guid.Parse("01930000-0000-7000-8000-00000000f777");

    [Theory]
    [InlineData("SendFriendRequest")]
    [InlineData("RespondFriendRequest")]
    [InlineData("CancelFriendRequest")]
    [InlineData("RemoveFriend")]
    [InlineData("RespondRoomInvitation")]
    public async Task ContactsChanged_RaisedOnceAfterSuccess_NotOnFailure(string call)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        ContactSessionService service = new(socket.Contacts);
        int raised = 0;
        service.ContactsChanged += () => raised++;

        Arrange(socket, OpStatus.Forbidden);
        await Invoke(service, call).ConfigureAwait(true);
        Assert.Equal(0, raised);

        Arrange(socket, OpStatus.Ok);
        await Invoke(service, call).ConfigureAwait(true);
        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task ContactsChanged_NeverRaisedByInvitationSendOrPrivacy()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        ContactSessionService service = new(socket.Contacts);
        int raised = 0;
        service.ContactsChanged += () => raised++;
        _ = socket.Contacts.SendRoomInvitationAsync(s_id, s_id, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = socket.Contacts.SetStrangerMessagingPrivacyAsync(false, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

        _ = await service.SendRoomInvitationAsync(s_id, s_id).ConfigureAwait(true);
        _ = await service.SetStrangerMessagingPrivacyAsync(false).ConfigureAwait(true);

        Assert.Equal(0, raised);
    }

    [Fact]
    public void OnPush_RaisesContactsChanged()
    {
        ContactSessionService service = new(Substitute.For<ISocketSession>().Contacts);
        int raised = 0;
        service.ContactsChanged += () => raised++;

        service.OnPush(new ContactsChangedPush(ContactsChangeKind.SnapshotChanged, Guid.Empty));

        Assert.Equal(1, raised);
    }

    [Fact]
    public async Task FailureStatus_DoesNotRaise()
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        ContactSessionService service = new(socket.Contacts);
        int raised = 0;
        service.ContactsChanged += () => raised++;
        _ = socket.Contacts.RemoveFriendAsync(s_id, Arg.Any<CancellationToken>()).Returns(OpStatus.Fault);

        OpStatus status = await service.RemoveFriendAsync(s_id).ConfigureAwait(true);

        Assert.Equal(OpStatus.Fault, status);
        Assert.Equal(0, raised);
    }

    private static void Arrange(ISocketSession socket, OpStatus status)
    {
        _ = socket.Contacts.SendFriendRequestAsync(s_id, "hi", "src", Arg.Any<CancellationToken>())
            .Returns(new SendFriendRequestOutcome(status, s_id, false));
        _ = socket.Contacts.RespondFriendRequestAsync(s_id, true, Arg.Any<CancellationToken>()).Returns(status);
        _ = socket.Contacts.CancelFriendRequestAsync(s_id, Arg.Any<CancellationToken>()).Returns(status);
        _ = socket.Contacts.RemoveFriendAsync(s_id, Arg.Any<CancellationToken>()).Returns(status);
        _ = socket.Contacts.RespondRoomInvitationAsync(s_id, true, Arg.Any<CancellationToken>()).Returns(status);
    }

    private static Task Invoke(ContactSessionService service, string call)
        => call switch
        {
            "SendFriendRequest" => service.SendFriendRequestAsync(s_id, "hi", "src"),
            "RespondFriendRequest" => service.RespondFriendRequestAsync(s_id, true),
            "CancelFriendRequest" => service.CancelFriendRequestAsync(s_id),
            "RemoveFriend" => service.RemoveFriendAsync(s_id),
            "RespondRoomInvitation" => service.RespondRoomInvitationAsync(s_id, true),
            _ => throw new ArgumentOutOfRangeException(nameof(call), call, "Unknown call."),
        };
}
