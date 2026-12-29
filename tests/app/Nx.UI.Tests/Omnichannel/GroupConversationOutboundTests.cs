// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Time.Testing;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Omnichannel;
using Nx.Socket.Storage;
using Nx.UI.Core.Abstractions;
using Nx.UI.Core.Localization;
using Nx.UI.Core.Models;
using Nx.UI.Showcase.Fakes;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Composer;
using Nx.UI.Tests.Fixtures;
using Nx.UI.Tests.Timeline;
using Nx.UI.ViewModels.Workspace;
using Xunit;

namespace Nx.UI.Tests.Omnichannel;

/// <summary>Outbound actions in a group conversation follow the channel groups capability, end to end through the real services.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; the transfer service is disposed by the test.")]
[SuppressMessage("Reliability", "CA2012:Use ValueTasks correctly", Justification = "NSubstitute arranges Task-returning calls.")]
public sealed class GroupConversationOutboundTests
{
    private static readonly Guid s_room = Guid.Parse("01930000-0000-7000-8000-00000000e201");
    private static readonly Guid s_message = Guid.Parse("01930000-0000-7000-8000-00000000e401");
    private static readonly DateTimeOffset s_now = new(2026, 12, 19, 13, 30, 0, TimeSpan.Zero);

    [Fact]
    public async Task Recall_InZaloGroup_IsOfferedForOwnMessageInsideTheWindow_NotOutsideIt()
    {
        RecallCapability recall = ChannelCapabilitiesTable.For(ChannelKind.ZaloPersonal).Recall!;
        ChatMessageItem inside = ChannelRecallMenuTimelineTests.Own() with { CreatedAtUtc = s_now - recall.Window + TimeSpan.FromMinutes(1) };
        ChatMessageItem outside = ChannelRecallMenuTimelineTests.Own() with { CreatedAtUtc = s_now - recall.Window - TimeSpan.FromMinutes(1) };

        ChannelRecallMenuTimelineTests.Harness a = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(inside, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (a.Vm.ConfigureAwait(true))
        {
            Assert.True(a.Entry().CanRecallMessage);
        }

        ChannelRecallMenuTimelineTests.Harness b = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(outside, ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (b.Vm.ConfigureAwait(true))
        {
            Assert.False(b.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task Recall_InZaloGroup_IsRefusedForAnotherMembersMessage()
    {
        ChatMessageItem other = ChannelRecallMenuTimelineTests.Own() with { IsMine = false, SenderId = Guid.Parse("01930000-0000-7000-8000-00000000f511") };
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(other, ChannelKind.ZaloPersonal, group: true, assign: false).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            Assert.False(h.Entry().CanRecallMessage);
        }
    }

    [Fact]
    public async Task ReactionService_InZaloGroup_SendsTheToggle_AndInFacebookGroup_DoesNot()
    {
        (ChannelReactionSessionService zalo, IChannelMessageSocketClient zaloSocket) = await ReactionServiceAsync(ChannelKind.ZaloPersonal).ConfigureAwait(true);
        _ = zaloSocket.ReactMessageAsync(s_room, s_message, Reaction.Heart, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        IReadOnlyList<ReactionSummaryItem> picked = (await zalo.ToggleAsync(s_room, s_message, "\u2764\uFE0F", CancellationToken.None).ConfigureAwait(true)).Reactions;
        _ = Assert.Single(picked);
        _ = await zaloSocket.Received(1).ReactMessageAsync(s_room, s_message, Reaction.Heart, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        (ChannelReactionSessionService facebook, IChannelMessageSocketClient facebookSocket) = await ReactionServiceAsync(ChannelKind.FacebookPage).ConfigureAwait(true);
        IReadOnlyList<ReactionSummaryItem> refused = (await facebook.ToggleAsync(s_room, s_message, "\u2764\uFE0F", CancellationToken.None).ConfigureAwait(true)).Reactions;
        Assert.Empty(refused);
        _ = await facebookSocket.DidNotReceiveWithAnyArgs().ReactMessageAsync(default, default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task RecallService_InZaloGroup_SendsThePacket_AndInFacebookGroup_IsInvalid()
    {
        (ChannelRecallSessionService zalo, IChannelMessageSocketClient zaloSocket) = RecallService(ChannelKind.ZaloPersonal);
        _ = zaloSocket.RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        ChannelRecallResult ok = await zalo.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Ok, ok.Status);
        _ = await zaloSocket.Received(1).RecallChannelMessageAsync(s_room, s_message, Arg.Any<CancellationToken>()).ConfigureAwait(true);

        (ChannelRecallSessionService facebook, IChannelMessageSocketClient facebookSocket) = RecallService(ChannelKind.FacebookPage);
        ChannelRecallResult refused = await facebook.RecallAsync(s_room, s_message, CancellationToken.None).ConfigureAwait(true);
        Assert.Equal(OpStatus.Invalid, refused.Status);
        _ = await facebookSocket.DidNotReceiveWithAnyArgs().RecallChannelMessageAsync(default, default, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task AttachmentSend_InZaloGroup_ReachesUpload_AndInFacebookGroup_IsRefusedBeforeUpload()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        PickedMediaFile file = new() { FileName = "a.png", ContentType = "image/png", Data = new byte[10] };

        using HttpClient httpZalo = new(new FakeSidecarHandler());
        (AttachmentSessionService zalo, ISocketSession zaloSocket) = AttachmentService(ChannelKind.ZaloPersonal, httpZalo);
        _ = zaloSocket.Storage.RequestObjectUploadAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket", 0));
        _ = zaloSocket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        _ = zaloSocket.ChannelMessages.SendChannelMessageAsync(s_room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 9, 1_700_000_000_000));

        ChatMessageItem sent = await zalo.SendAsync(s_room, clientId, file, string.Empty, null, [], false, default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await zaloSocket.ChannelMessages.Received(1).SendChannelMessageAsync(s_room, clientId, string.Empty, objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);

        using HttpClient httpFacebook = new(new FakeSidecarHandler());
        (AttachmentSessionService facebook, ISocketSession facebookSocket) = AttachmentService(ChannelKind.FacebookPage, httpFacebook);
        ChatMessageItem refused = await facebook.SendAsync(s_room, Guid.CreateVersion7(), file, string.Empty, null, [], false, default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, refused.DeliveryState);
        _ = await facebookSocket.Storage.DidNotReceiveWithAnyArgs().RequestObjectUploadAsync(default, default, default!, default!, default, default, default, default).ConfigureAwait(true);
        _ = await facebookSocket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SelectingAnUnreadZaloGroup_OnlyMovesTheReadCursor_AndSendsNoSeen()
    {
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
            MemberId = Guid.Parse("01930000-0000-7000-8000-00000000f510"),
            DisplayName = "Tôi",
        });
        _ = session.OmnichannelPermissions.Returns(OmnichannelPermissionSet.Create([OmnichannelPermissions.Read, OmnichannelPermissions.Handle]));
        ConversationRoomItem room = new()
        {
            RoomId = s_room,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            IsGroup = true,
            GroupMemberCount = 5,
            Title = "Nhóm",
            LastSeq = 2,
            LastReadSeq = 0,
            UnreadCount = 2,
            LastActivityAtUtc = s_now,
        };
        _ = session.LoadCachedRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([]));
        _ = session.LoadRoomsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ConversationRoomItem>>([room]));
        _ = session.LoadMessagesAsync(s_room, Arg.Any<CancellationToken>()).Returns(Task.FromResult<IReadOnlyList<ChatMessageItem>>([]));
        _ = session.LoadContactsAsync(Arg.Any<CancellationToken>()).Returns(Task.FromResult(ContactsSnapshot.Empty));
        WorkspaceViewModel vm = new(session, new SynchronousUIDispatcher(), new LocalizationService(), new InMemoryFilePickerService(), new FakeTimeProvider(s_now));
        await using (vm.ConfigureAwait(true))
        {
            await vm.InitializeAsync().ConfigureAwait(true);
            vm.Navigation.ActiveSection = WorkspaceSection.Omnichannel;

            await vm.SelectRoomAsync(s_room).ConfigureAwait(true);

            _ = await session.Received(1).MarkReadAsync(s_room, 2, Arg.Any<CancellationToken>()).ConfigureAwait(true);
            Assert.DoesNotContain(session.ReceivedCalls(), c => c.GetMethodInfo().Name.Contains("Seen", StringComparison.Ordinal));
            Assert.DoesNotContain(
                session.ReceivedCalls(),
                c => c.GetMethodInfo().Name.StartsWith("Send", StringComparison.Ordinal) && c.GetMethodInfo().Name != "SendTypingAsync");
        }
    }

    [Fact]
    public async Task QuoteReply_InZaloGroup_IsSentLikeAnyText()
    {
        ChannelRecallMenuTimelineTests.Harness h = await ChannelRecallMenuTimelineTests.Harness
            .CreateAsync(ChannelRecallMenuTimelineTests.Own(), ChannelKind.ZaloPersonal, group: true).ConfigureAwait(true);
        await using (h.Vm.ConfigureAwait(true))
        {
            GroupConversationComposerTests.ArrangeSend(h);
            QuoteReplyPreview quote = new(s_message, "Khách", "xin chào");
            h.Vm.MessageComposer.ActiveQuoteReply = quote;
            h.Vm.MessageComposer.ComposerText = "ok";

            await h.Vm.MessageComposer.SendMessageCommand.ExecuteAsync(null).ConfigureAwait(true);

            _ = await h.Session.Received(1).SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), "ok", quote, Arg.Any<bool>(),
                Arg.Any<IReadOnlyList<Guid>>(), Arg.Any<bool>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        }
    }

    private static async Task<(ChannelReactionSessionService Service, IChannelMessageSocketClient Socket)> ReactionServiceAsync(ChannelKind kind)
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = kind, IsGroup = true });
        ChatMessageItem message = new()
        {
            MessageId = s_message,
            RoomId = s_room,
            RoomSeq = 1,
            SenderId = Guid.NewGuid(),
            SenderName = "Lan",
            Body = "xin chào",
            DeliveryState = MessageDeliveryState.Sent,
            CreatedAtUtc = s_now.AddHours(-1),
        };
        await store.UpsertMessagesAsync(s_room, [new StoredMessage(message, 0, 0)]).ConfigureAwait(false);
        IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
        return (new ChannelReactionSessionService(socket, rooms, store, 50), socket);
    }

    private static (ChannelRecallSessionService Service, IChannelMessageSocketClient Socket) RecallService(ChannelKind kind)
    {
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = kind, IsGroup = true });
        IChannelMessageSocketClient socket = Substitute.For<IChannelMessageSocketClient>();
        return (new ChannelRecallSessionService(socket, rooms, new FakeTimeProvider(s_now)), socket);
    }

    private static (AttachmentSessionService Service, ISocketSession Socket) AttachmentService(ChannelKind kind, HttpClient http)
    {
        ISocketSession socket = Substitute.For<ISocketSession>();
        InMemoryLocalWorkspaceStore store = new("0123456789abcdef");
        ChannelRoomStore rooms = new(store);
        _ = rooms.Restore(ChannelRoomStoreTests.Room(s_room) with { ExternalChannel = kind, IsGroup = true });
        WorkspaceObjectTransferService transfer = new(socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
        return (new AttachmentSessionService(socket.Messages, socket.ChannelMessages, transfer, rooms, store, new FakeWorkspaceSessionState(), TimeProvider.System), socket);
    }
}
