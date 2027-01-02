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
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.Socket.Storage;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Workspace;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Contacts;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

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
            .Returns(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 7, 1_700_000_000_000));

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.txt", "text/plain"), " cap ", new QuoteReplyPreview(Guid.CreateVersion7(), "Lan", "noi dung"), [], false).ConfigureAwait(true);

        Assert.Equal(objectId, sent.Attachment!.ObjectId);
        Assert.Equal("cap", sent.Body);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await f.Socket.Storage.Received(1).RequestObjectUploadTicketAsync(StorageObjectPurpose.ChatAttachment, s_room, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Messages.Received(1).SendMessageAsync(s_room, clientId, "cap", Arg.Any<Guid?>(), null, false, objectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default).ConfigureAwait(true);

        // The row is kept, and no quoted name reaches the store with it.
        ChatMessageItem stored = Assert.Single(await f.Store.LoadMessagesAsync(s_room, 10).ConfigureAwait(true));
        Assert.Equal("quoted", stored.QuoteReply?.AuthorName);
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

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, clientId, file, "  ", null, [], false).ConfigureAwait(true);

        _ = await f.Socket.Storage.Received(1).RequestObjectUploadTicketAsync(StorageObjectPurpose.ChatAttachment, Guid.Empty, Arg.Any<string>(), Arg.Any<string>(), Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, string.Empty, objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Messages.DidNotReceiveWithAnyArgs().SendMessageAsync(default, default, default!, default, default, default, default, default).ConfigureAwait(true);
        Assert.Equal(objectId, sent.Attachment!.ObjectId);
        Assert.Equal(string.Empty, sent.Body);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        Assert.Equal(s_conversation, sent.RoomId);

        ChatMessageItem stored = Assert.Single(await f.Store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true));
        Assert.Equal(sent.MessageId, stored.MessageId);
        Assert.Equal(objectId, stored.Attachment!.ObjectId);
    }

    [Fact]
    public async Task ChannelRoom_WithQuote_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "A", "x");

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, Guid.CreateVersion7(), Png(10), string.Empty, quote, [], false).ConfigureAwait(true);

        f.AssertRefused(sent);
    }

    [Theory]
    [InlineData("unsupported kind")]
    [InlineData("over the size cap")]
    [InlineData("caption over 2000")]
    public async Task ChannelRoom_WhatMessengerCannotTake_FailsWithoutNetworkCall(string what)
    {
        using Fixture f = new();
        f.Channel(ChannelKind.FacebookPage);
        PickedMediaFile file = what switch
        {
            "unsupported kind" => ContactAndManagementBehaviourTests.File("a.webp", "image/webp"),
            "over the size cap" => Png((20 * 1024 * 1024) + 1),
            _ => Png(10),
        };
        string caption = what == "caption over 2000" ? new string('a', ChannelCapabilitiesTable.For(ChannelKind.FacebookPage).MaxTextChars!.Value + 1) : string.Empty;

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, Guid.CreateVersion7(), file, caption, null, [], false).ConfigureAwait(true);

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

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, clientId, Png(10), "  chú thích ", null, [], false).ConfigureAwait(true);

        // One packet carries file and caption: the server splits it into ordered jobs, the client shows one bubble.
        _ = await f.Socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "chú thích", objectId, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal("chú thích", sent.Body);
        Assert.Equal(objectId, sent.Attachment!.ObjectId);
    }

    [Fact]
    public async Task ChannelRoom_AlreadyUnavailable_FailsWithoutNetworkCall()
    {
        using Fixture f = new();
        f.Channel(ChannelKind.ZaloPersonal);
        _ = f.Rooms.Restore(f.Rooms[s_conversation] with { IsExternalSendUnavailable = true });

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false).ConfigureAwait(true);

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

        ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(s_conversation, clientId, Png(10), string.Empty, null, [], false).ConfigureAwait(true);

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
        _ = f.Socket.Storage.RequestObjectUploadTicketAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(status, Guid.Empty, string.Empty, string.Empty));

        foreach (Guid room in new[] { s_conversation, s_room })
        {
            ChatMessageItem sent = await f.Service.SendAttachmentMessageAsync(room, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false).ConfigureAwait(true);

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
            .Returns(new SendMessageOutcome(status, Guid.Empty, 0, 0));

        ChatMessageItem customer = await f.Service.SendAttachmentMessageAsync(s_conversation, customerId, Png(10), string.Empty, null, [], false).ConfigureAwait(true);
        ChatMessageItem internalFile = await f.Service.SendAttachmentMessageAsync(s_room, Guid.CreateVersion7(), Png(10), string.Empty, null, [], false).ConfigureAwait(true);
        ChatMessageItem forwarded = await f.Service.ForwardAttachmentMessageAsync(s_room, Guid.CreateVersion7(), ChatAttachmentPreview.Create(objectId, "a.png", "image/png", 10), string.Empty, default).ConfigureAwait(true);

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

        ChatMessageItem sent = await f.Service.RepeatAttachmentMessageAsync(s_conversation, clientId, Png(10), string.Empty, null, [], false).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
    }

    [Fact]
    public async Task SendAttachmentMessage_NonImage_PassesNullPreviewBytes()
    {
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.ArrangeUpload(Guid.CreateVersion7());
        _ = f.Socket.Messages.SendMessageAsync(
                s_room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 7, 1_700_000_000_000));

        ChatMessageItem document = await f.Service
            .SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.pdf", "application/pdf"), string.Empty, null, [], false)
            .ConfigureAwait(true);
        ChatMessageItem image = await f.Service
            .SendAttachmentMessageAsync(s_room, clientId, ContactAndManagementBehaviourTests.File("a.png", "image/png"), string.Empty, null, [], false)
            .ConfigureAwait(true);

        Assert.Null(document.Attachment!.ImageBytes);
        Assert.Equal("a.pdf", document.Body);
        Assert.NotNull(image.Attachment!.ImageBytes);
    }

    private static PickedMediaFile Png(int size) => new() { FileName = "a.png", ContentType = "image/png", Data = new byte[size] };

    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient _http = new(new FakeSidecarHandler());

        public Fixture()
        {
            this.Socket = Substitute.For<ISocketSession>();
            this.Store = MemoryStore.Open("0123456789abcdef");
            this.Rooms = new ChannelRoomStore(this.Store);
            this.Transfer = new WorkspaceObjectTransferService(this.Socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), _http));
            this.Service = new AttachmentSessionService(this.Socket.Messages, this.Socket.ChannelMessages, this.Transfer, this.Rooms, this.Store, new FakeWorkspaceSessionState(), TimeProvider.System);
        }

        public ISocketSession Socket { get; }

        public LocalWorkspaceStore Store { get; }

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
            _ = this.Socket.Storage.RequestObjectUploadTicketAsync(
                    Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                    Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
                .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket"));
            _ = this.Socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
        }

        public void ArrangeChannelSend(Guid clientId, OpStatus status)
            => _ = this.Socket.ChannelMessages.SendChannelMessageAsync(s_conversation, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(new SendChannelMessageOutcome(status, Guid.CreateVersion7(), 9, 1_700_000_000_000));

        public void AssertRefused(ChatMessageItem sent)
        {
            Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
            _ = this.Socket.Storage.DidNotReceiveWithAnyArgs().RequestObjectUploadTicketAsync(default, default, default!, default!, default, default, default, default);
            _ = this.Socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default);
        }

        public void Dispose()
        {
            this.Transfer.Dispose();
            _http.Dispose();
        }
    }
}
