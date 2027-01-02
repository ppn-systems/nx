// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Identity.Members;
using Nx.Contracts.Storage;
using Nx.Socket.Chat.Contacts;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Identity.Members;
using Nx.Socket.Storage;
using Nx.UI.Core.Contacts;
using Nx.UI.Core.Messages;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Contacts;

/// <summary>Facade behaviour of the contact, profile and room-management concerns.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; sessions are disposed via await using.")]
public sealed class ContactAndManagementBehaviourTests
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
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            int raised = 0;
            h.Session.Contacts.ContactsChanged += () => raised++;

            Arrange(h, OpStatus.Forbidden);
            await Invoke(h, call).ConfigureAwait(true);
            Assert.Equal(0, raised);

            Arrange(h, OpStatus.Ok);
            await Invoke(h, call).ConfigureAwait(true);
            Assert.Equal(1, raised);
        }
    }

    [Fact]
    public async Task ContactsChanged_NeverRaisedByInvitationSendOrPrivacy()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            int raised = 0;
            h.Session.Contacts.ContactsChanged += () => raised++;
            _ = h.Socket.Contacts.SendRoomInvitationAsync(s_id, s_id, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = h.Socket.Contacts.SetStrangerMessagingPrivacyAsync(true, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            Assert.Equal(OpStatus.Ok, await h.Session.Contacts.SendRoomInvitationAsync(s_id, s_id).ConfigureAwait(true));
            Assert.Equal(OpStatus.Ok, await h.Session.Contacts.SetStrangerMessagingPrivacyAsync(true).ConfigureAwait(true));

            Assert.Equal(0, raised);
        }
    }

    [Fact]
    public async Task ContactsPush_RaisesContactsChanged()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            int raised = 0;
            h.Session.Contacts.ContactsChanged += () => raised++;

            h.PushContacts();

            Assert.Equal(1, raised);
        }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task StaleRoomList_AfterAClear_ReachesAListenerOfContactsChangedOnce(bool forEveryone)
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            int raised = 0;
            int removed = 0;
            void Listen() => raised++;
            void Removed() => removed++;
            h.Session.Contacts.ContactsChanged += Listen;
            h.Session.Contacts.ContactsChanged += Removed;
            h.Session.Contacts.ContactsChanged -= Removed;
            _ = h.Socket.Rooms.ClearRoomHistoryAsync(SessionHarness.Room, 2, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            _ = h.Socket.Rooms.ClearRoomHistoryForEveryoneAsync(SessionHarness.Room, 2, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);

            OpStatus status = forEveryone
                ? await h.Session.RoomPreferences.ClearRoomHistoryForEveryoneAsync(SessionHarness.Room, 2).ConfigureAwait(true)
                : await h.Session.RoomPreferences.ClearRoomHistoryAsync(SessionHarness.Room, 2).ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.Equal((1, 0), (raised, removed));
        }
    }

    [Fact]
    public async Task GetMemberProfile_TeachesTheSessionTheName()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            ChatMessageItem message = new() { MessageId = Guid.CreateVersion7(), RoomId = SessionHarness.Room, RoomSeq = 1, SenderId = SessionHarness.Other, SenderName = string.Empty };
            _ = h.Socket.Members.GetMemberProfileAsync(SessionHarness.Other, Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, Snapshot("Tên đã đọc") with { MemberId = SessionHarness.Other }));
            Assert.NotEqual("Tên đã đọc", h.Session.WithMemberName(message).SenderName);

            _ = await h.Session.Profile.GetMemberProfileAsync(SessionHarness.Other).ConfigureAwait(true);

            Assert.Equal("Tên đã đọc", h.Session.WithMemberName(message).SenderName);
        }
    }

    [Fact]
    public async Task UpdateOwnProfile_Success_ReplacesAccountDisplayName()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Members.UpdateOwnProfileAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MemberGender>(), Arg.Any<byte>(), Arg.Any<byte>(),
                    Arg.Any<short>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, Snapshot("Tên mới")));

            (OpStatus status, MemberProfileModel? profile) = await h.Session
                .Profile.UpdateOwnProfileAsync("Tên mới", "", MemberGender.Unspecified, 1, 1, 2000, "", Guid.Empty, Guid.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, status);
            Assert.NotNull(profile);
            Assert.Equal("Tên mới", h.Session.Account.DisplayName);
        }
    }

    [Fact]
    public async Task UpdateOwnProfile_Failure_LeavesAccountUnchanged()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Members.UpdateOwnProfileAsync(
                    Arg.Any<string>(), Arg.Any<string>(), Arg.Any<MemberGender>(), Arg.Any<byte>(), Arg.Any<byte>(),
                    Arg.Any<short>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Forbidden, null));

            (OpStatus status, MemberProfileModel? profile) = await h.Session
                .Profile.UpdateOwnProfileAsync("Khác", "", MemberGender.Unspecified, 1, 1, 2000, "", Guid.Empty, Guid.Empty)
                .ConfigureAwait(true);

            Assert.Equal(OpStatus.Forbidden, status);
            Assert.Null(profile);
            Assert.Equal("Tôi", h.Session.Account.DisplayName);
        }
    }

    [Fact]
    public async Task GetMemberProfile_NullTarget_SendsEmptyGuid()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Members.GetMemberProfileAsync(Guid.Empty, Arg.Any<CancellationToken>())
                .Returns((OpStatus.NotFound, null));

            (OpStatus status, MemberProfileModel? profile) = await h.Session.Profile.GetMemberProfileAsync().ConfigureAwait(true);

            Assert.Equal(OpStatus.NotFound, status);
            Assert.Null(profile);
            _ = await h.Socket.Members.Received(1).GetMemberProfileAsync(Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SearchRoomMessages_NullFilters_SendLimit50AndZeroBounds()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Messages.SearchRoomMessagesAsync(
                    Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<long>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<long>(), Arg.Any<Guid>(), Arg.Any<CancellationToken>())
                .Returns((OpStatus.Ok, (IReadOnlyList<ChatMessageSnapshot>)[]));

            MessageSearchPage found = await h.Session.Search.SearchRoomMessagesAsync(SessionHarness.Room, "xin").ConfigureAwait(true);

            Assert.Equal(OpStatus.Ok, found.Status);
            Assert.Empty(found.Messages);
            _ = await h.Socket.Messages.Received(1).SearchRoomMessagesAsync(
                SessionHarness.Room, "xin", Guid.Empty, 0L, 0L, 30, 0L, Guid.Empty, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendAttachmentMessage_UploadFails_IsAFailedRowThatCanBeSentAgain()
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Storage.RequestObjectUploadTicketAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Fault, Guid.Empty, string.Empty, string.Empty));

            ChatMessageItem sent = await h.Session.Attachments.SendAttachmentMessageAsync(
                SessionHarness.Room, Guid.CreateVersion7(), File("note.txt", "text/plain"), "cap", null, [], false).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.True(sent.IsRefusalTransient);

            _ = await h.Socket.Messages.DidNotReceive().SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Fact]
    public async Task SendAttachmentMessage_Success_SendsAttachmentObjectId()
    {
        Guid objectId = Guid.CreateVersion7();
        using HttpClient http = new(new FakeSidecarHandler());
        SessionHarness h = new([], http);
        await using (h.ConfigureAwait(true))
        {
            _ = h.Socket.Storage.RequestObjectUploadTicketAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket"));
            _ = h.Socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
            Guid clientId = Guid.CreateVersion7();
            _ = h.Socket.Messages.SendMessageAsync(
                    SessionHarness.Room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                    Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 7, 1_700_000_000_000));

            ChatMessageItem sent = await h.Session
                .Attachments.SendAttachmentMessageAsync(SessionHarness.Room, clientId, File("note.txt", "text/plain"), "  cap  ", null, [], false)
                .ConfigureAwait(true);

            Assert.Equal("cap", sent.Body);
            Assert.Equal(objectId, sent.Attachment!.ObjectId);
            Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
            _ = await h.Socket.Messages.Received(1).SendMessageAsync(
                SessionHarness.Room, clientId, "cap", null, null, false, objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    [Theory]
    [MemberData(nameof(PassThroughCases))]
    public async Task RoomManagement_PassThroughs_CallTheSocketOnceWithTheSameArguments(string name)
    {
        SessionHarness h = new([]);
        await using (h.ConfigureAwait(true))
        {
            Task<OpStatus> expected = Task.FromResult(OpStatus.Conflict);

            Task<OpStatus> actual = RoomManagementPassThroughCases.InvokeAndVerify(name, h.Session, h.Socket, expected);

            Assert.Equal(OpStatus.Conflict, await actual.ConfigureAwait(true));
        }
    }

    public static TheoryData<string> PassThroughCases() => RoomManagementPassThroughCases.All();

    internal static MemberProfileSnapshot Snapshot(string name)
        => new(s_id, name, "a@b.test", "", "", MemberGender.Unspecified, 1, 1, 2000, Guid.Empty, Guid.Empty);

    internal static PickedMediaFile File(string name, string contentType)
        => new() { FileName = name, ContentType = contentType, Data = [1, 2, 3] };

    private static void Arrange(SessionHarness h, OpStatus status)
    {
        _ = h.Socket.Contacts.SendFriendRequestAsync(s_id, "hi", "src", Arg.Any<CancellationToken>())
            .Returns(new SendFriendRequestOutcome(status, s_id, false));
        _ = h.Socket.Contacts.RespondFriendRequestAsync(s_id, true, Arg.Any<CancellationToken>()).Returns(status);
        _ = h.Socket.Contacts.CancelFriendRequestAsync(s_id, Arg.Any<CancellationToken>()).Returns(status);
        _ = h.Socket.Contacts.RemoveFriendAsync(s_id, Arg.Any<CancellationToken>()).Returns(status);
        _ = h.Socket.Contacts.RespondRoomInvitationAsync(s_id, true, Arg.Any<CancellationToken>()).Returns(status);
    }

    private static Task Invoke(SessionHarness h, string call)
        => call switch
        {
            "SendFriendRequest" => h.Session.Contacts.SendFriendRequestAsync(s_id, "hi", "src"),
            "RespondFriendRequest" => h.Session.Contacts.RespondFriendRequestAsync(s_id, true),
            "CancelFriendRequest" => h.Session.Contacts.CancelFriendRequestAsync(s_id),
            "RemoveFriend" => h.Session.Contacts.RemoveFriendAsync(s_id),
            "RespondRoomInvitation" => h.Session.Contacts.RespondRoomInvitationAsync(s_id, true),
            _ => throw new ArgumentOutOfRangeException(nameof(call), call, "Unknown call."),
        };
}
