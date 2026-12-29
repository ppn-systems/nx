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
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Abstractions;
using Nx.Socket.Chat;
using Nx.Socket.Omnichannel;
using Nx.Socket.Storage;
using Nx.UI.Core.Models;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Contacts;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer;

/// <summary>Direct tests of <see cref="AttachmentSessionService"/>: the internal-chat path is unchanged and customer rooms upload roomless.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; the transfer service is disposed by the test.")]
public sealed class AttachmentSessionServiceTests
{
    private static readonly Guid s_room = SessionHarness.Room;
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-00000000f401");

    [Fact]
    public async Task ChatRoom_UploadsWithRoomIdAndSendsThroughChatPort()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.ArrangeUpload(objectId);
        _ = f.Socket.Messages.SendMessageAsync(
                s_room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, s_room, clientId, Guid.CreateVersion7(), 7, 1_700_000_000_000));

        ChatMessageItem sent = await f.Service.SendAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.txt", "text/plain"), " cap ", new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "noi dung"), [], false, default).ConfigureAwait(true);

        Assert.Equal(objectId, sent.Attachment!.ObjectId);
        Assert.Equal("cap", sent.Body);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await f.Socket.Storage.Received(1).RequestObjectUploadAsync(StorageObjectPurpose.ChatAttachment, s_room, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Messages.Received(1).SendMessageAsync(s_room, clientId, "cap", Arg.Any<Guid?>(), null, false, objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default).ConfigureAwait(true);

        // Sending into an internal room writes no row, so no quoted name reaches the store.
        Assert.Empty(await f.Store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
    }

    [Fact]
    public async Task ChannelRoom_UploadsRoomlessAndSendsThroughOmnichannelPort()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        f.ArrangeUpload(objectId);
        f.ArrangeChannelSend(clientId, OpStatus.Ok);
        PickedMediaFile file = Png(1024);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, file, "  ", null, [], false, default).ConfigureAwait(true);

        _ = await f.Socket.Storage.Received(1).RequestObjectUploadAsync(StorageObjectPurpose.ChatAttachment, Guid.Empty, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, string.Empty, objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Messages.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default, default, default).ConfigureAwait(true);
        Assert.Equal(objectId, sent.Attachment!.ObjectId);
        Assert.Equal(string.Empty, sent.Body);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        Assert.Equal(s_conversation, sent.RoomId);
    }

    [Fact]
    public async Task ChannelRoom_WithQuote_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "A", "x");

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, Guid.CreateVersion7(), Png(10), string.Empty, quote, [], false, default).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Fact]
    public async Task ChannelRoom_UnsupportedKind_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.FacebookPage);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, Guid.CreateVersion7(), ContactAndManagementBehaviourTests.File("a.webp", "image/webp"), string.Empty, null, [], false, default).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Fact]
    public async Task ChannelRoom_OverCap_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.FacebookPage);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, Guid.CreateVersion7(), Png((20 * 1024 * 1024) + 1), string.Empty, null, [], false, default).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Fact]
    public async Task ChannelRoom_CaptionOnCaptionlessKind_SendsOnceWithCaption()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.FacebookPage);
        f.ArrangeUpload(objectId);
        f.ArrangeChannelSend(clientId, OpStatus.Ok);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, Png(10), "  chú thích ", null, [], false, default).ConfigureAwait(true);

        // One packet carries file and caption: the server splits it into ordered jobs, the client shows one bubble.
        _ = await f.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "chú thích", objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("chú thích", sent.Body);
        Assert.Equal(objectId, sent.Attachment!.ObjectId);
    }

    [Fact]
    public async Task ChannelRoom_MessengerCaptionOver2000_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.FacebookPage);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, Guid.CreateVersion7(), Png(10), new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value + 1), null, [], false, default).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Fact]
    public async Task ChannelRoom_AlreadyUnavailable_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        _ = f.Rooms.Restore(f.Rooms[s_conversation] with { IsExternalSendUnavailable = true });

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Fact]
    public async Task ChannelRoom_SendUnavailable_MarksRoomUnavailable()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        f.ArrangeUpload(objectId);
        f.ArrangeChannelSend(clientId, OpStatus.Unavailable);
        ConversationRoomItem? raised = null;
        f.Rooms.RoomChanged += room => raised = room;

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        Assert.True(f.Rooms[s_conversation].IsExternalSendUnavailable);
        Assert.NotNull(raised);
        Assert.Empty(await f.Store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(OpStatus.Fault, true)]
    [InlineData(OpStatus.Unauthorized, true)]
    [InlineData(OpStatus.Invalid, false)]
    [InlineData(OpStatus.Forbidden, false)]
    [InlineData(OpStatus.Conflict, true)]
    public async Task ARefusedUpload_IsAFailedRowThatSaysWhetherItCanPass(OpStatus status, bool transient)
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        _ = f.Socket.Storage.RequestObjectUploadAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(status, Guid.Empty, string.Empty, string.Empty, 0));

        foreach (Guid room in new[] { s_conversation, s_room })
        {
            ChatMessageItem sent = await f.Service.SendAsync(room, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);

            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.Equal(transient, sent.IsRefusalTransient);
            Assert.Equal(status == OpStatus.Conflict ? MessageFailureReason.StorageFull : MessageFailureReason.None, sent.FailureReason);
        }

        _ = await f.Socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default).ConfigureAwait(true);
        _ = await f.Socket.Messages.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default, default, default).ConfigureAwait(true);
    }

    [Theory]
    [InlineData(OpStatus.Unauthorized, true)]
    [InlineData(OpStatus.RateLimited, true)]
    [InlineData(OpStatus.Invalid, false)]
    public async Task ARefusedAttachmentSend_SaysWhetherItCanPass(OpStatus status, bool transient)
    {
        Guid objectId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        f.ArrangeUpload(objectId);
        Guid customerId = Guid.CreateVersion7();
        f.ArrangeChannelSend(customerId, status);
        _ = f.Socket.Messages.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(status, Guid.Empty, Guid.Empty, Guid.Empty, 0, 0));

        ChatMessageItem customer = await f.Service.SendAsync(s_conversation, customerId, Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);
        ChatMessageItem internalFile = await f.Service.SendAsync(s_room, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);
        ChatMessageItem forwarded = await f.Service.ForwardAsync(s_room, Guid.CreateVersion7(), ChatAttachmentPreview.Create(objectId, "a.png", "image/png", 10), string.Empty, default).ConfigureAwait(true);

        Assert.All([customer, internalFile, forwarded], sent =>
        {
            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            Assert.Equal(transient, sent.IsRefusalTransient);
        });
    }

    [Fact]
    public async Task ARepeat_IsLeftToTheServer_WhereAFirstSendIsRefusedOnTheDevice()
    {
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        _ = f.Rooms.Restore(f.Rooms[s_conversation] with { IsExternalSendUnavailable = true });
        f.ArrangeUpload(Guid.CreateVersion7());
        f.ArrangeChannelSend(clientId, OpStatus.Ok);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, Png(10), string.Empty, null, [], false, default, repeat: true).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
    }

    [Fact]
    public async Task ChannelRoom_Success_UpsertsMessageIntoStore()
    {
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        f.ArrangeUpload(objectId);
        f.ArrangeChannelSend(clientId, OpStatus.Ok);

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, Png(10), string.Empty, null, [], false, default).ConfigureAwait(true);

        ChatMessageItem stored = Assert.Single(await f.Store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true));
        Assert.Equal(sent.MessageId, stored.MessageId);
        Assert.Equal(objectId, stored.Attachment!.ObjectId);
    }

    // The one way a quoted file reaches the socket: a first send is held back, a repeat leaves the answer to the server.
    [Fact]
    public async Task Repeat_OfAQuotedFileToACustomer_PutsTheQuoteOnThePacket()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        Guid objectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        f.ArrangeUpload(objectId);
        f.ArrangeChannelSend(clientId, OpStatus.Invalid);
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Khách", "câu hỏi");

        ChatMessageItem sent = await f.Service.SendAsync(s_conversation, clientId, Png(16), "chú thích", quote, [], false, CancellationToken.None, repeat: true).ConfigureAwait(true);

        _ = await f.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "chú thích", objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), quote.TargetMessageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
    }

    private static PickedMediaFile Png(int size) => new() { FileName = "a.png", ContentType = "image/png", Data = new byte[size] };

    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient _http = new(new FakeSidecarHandler());

        public Fixture()
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.Store = new InMemoryLocalWorkspaceStore("0123456789abcdef");
            this.Rooms = new ChannelRoomStore(this.Store);
            this.Transfer = new WorkspaceObjectTransferService(this.Socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), _http));
            this.Service = new AttachmentSessionService(this.Socket.Messages, this.Socket.ChannelMessages, this.Transfer, this.Rooms, this.Store, new FakeWorkspaceSessionState(), TimeProvider.System);
        }

        public ISocketSession Socket { get; }

        public InMemoryLocalWorkspaceStore Store { get; }

        public ChannelRoomStore Rooms { get; }

        public WorkspaceObjectTransferService Transfer { get; }

        public AttachmentSessionService Service { get; }

        public void Channel(ChannelKind? kind)
            => _ = this.Rooms.Restore(new ConversationRoomItem
            {
                RoomId = s_conversation,
                Section = WorkspaceSection.Omnichannel,
                Kind = ConversationKind.ExternalCustomer,
                ExternalChannel = kind,
                Title = "Khách",
            });

        public void ArrangeUpload(Guid objectId)
        {
            _ = this.Socket.Storage.RequestObjectUploadAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket", 0));
            _ = this.Socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        }

        public void ArrangeChannelSend(Guid clientId, OpStatus status)
            => _ = this.Socket.ChannelMessages.SendChannelMessageAsync(s_conversation, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(new SendChannelMessageOutcome(status, Guid.CreateVersion7(), 9, 1_700_000_000_000));

        public void AssertRefused(ChatMessageItem sent)
        {
            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            _ = this.Socket.Storage.DidNotReceiveWithAnyArgs().RequestObjectUploadAsync(default, default, default!, default!, default, default, default, default);
            _ = this.Socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default);
        }

        public void Dispose()
        {
            this.Transfer.Dispose();
            _http.Dispose();
        }
    }
}
