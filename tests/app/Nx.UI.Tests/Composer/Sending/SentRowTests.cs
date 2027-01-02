// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Contracts.Storage;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.Socket.Storage;
using Nx.UI.Core.Workspace;
using Nx.UI.Core.Messages;
using Nx.UI.Core.Rooms;
using Nx.UI.Core.Text;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>The row a send gives back is the one the server's copy will look like.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class SentRowTests : IAsyncDisposable
{
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private readonly LocalWorkspaceStore _store = MemoryStore.Open("0123456789abcdef");
    private readonly FakeWorkspaceSessionState _state = new();

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync().ConfigureAwait(false);
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task ATextInAnInternalRoom_HasTheSendersColour()
    {
        // A member whose colour is not the first one, which is what a row without a colour shows.
        Guid member = Guid.CreateVersion7();
        while (AvatarPalette.FromId(member) == 0)
        {
            member = Guid.CreateVersion7();
        }

        _state.Account = _state.Account with { MemberId = member };
        _ = _socket.Messages.SendMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 3, 1_700_000_000_000));
        ChatMessageSendService service = new(_socket.Messages, _socket.ChannelMessages, _store, TimeProvider.System, _state, new ChannelRoomStore(_store));

        ChatMessageItem sent = await service.SendInternalAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "hello", null, false, [], false, default).ConfigureAwait(true);

        Assert.Equal(AvatarPalette.FromId(member), sent.SenderColorIndex);
    }

    // The same answer, to the text and to the file: only what carried a quote says the quote was refused.
    [Theory]
    [InlineData(false, MessageFailureReason.QuoteRefused)]
    [InlineData(true, MessageFailureReason.None)]
    public async Task AQuoteIsCalledRefused_OnlyWhenItWentWithTheReply(bool withFile, MessageFailureReason expected)
    {
        Guid conversation = Guid.CreateVersion7();
        ChannelRoomStore rooms = new(_store);
        _ = rooms.Restore(new ConversationRoomItem
        {
            RoomId = conversation,
            Section = WorkspaceSection.Omnichannel,
            Kind = ConversationKind.ExternalCustomer,
            ExternalChannel = ChannelKind.ZaloPersonal,
            Title = "Khách",
        });
        _ = _socket.ChannelMessages.SendChannelMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Invalid, Guid.Empty, 0, 0));
        this.ArrangeUpload(Guid.CreateVersion7());
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "An", "earlier");

        ChatMessageItem sent;
        if (withFile)
        {
            using HttpClient http = new(new FakeSidecarHandler());
            using WorkspaceObjectTransferService transfer = new(_socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
            AttachmentSessionService files = new(_socket.Messages, _socket.ChannelMessages, transfer, rooms, _store, _state, TimeProvider.System);
            PickedMediaFile file = Pdf();

            // A repeat: a first send of a file with a quote is refused on the device.
            sent = await files.RepeatAttachmentMessageAsync(conversation, Guid.CreateVersion7(), file, string.Empty, quote, [], false).ConfigureAwait(true);
        }
        else
        {
            ChatMessageSendService texts = new(_socket.Messages, _socket.ChannelMessages, _store, TimeProvider.System, _state, rooms);
            sent = await texts.SendChannelAsync(conversation, Guid.CreateVersion7(), "hello", quote, false, [], default).ConfigureAwait(true);
        }

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        Assert.Equal(expected, sent.FailureReason);
    }

    // The store is on disk and opened again, with nothing from the server in between.
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task AFileSentInAnInternalRoom_IsStillThereAfterARestart(bool forwarded)
    {
        Guid room = Guid.CreateVersion7();
        Guid messageId = Guid.CreateVersion7();
        DirectoryInfo folder = Directory.CreateTempSubdirectory("nx-sent-file-");
        try
        {
            this.ArrangeUpload(Guid.CreateVersion7());
            _ = _socket.Messages.SendMessageAsync(
                    Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                    Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(new SendMessageOutcome(OpStatus.Ok, messageId, 4, 1_700_000_000_000));
            string path = Path.Combine(folder.FullName, "store-1");
            LocalWorkspaceStore store = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", path).ConfigureAwait(true);
            try
            {
                using HttpClient http = new(new FakeSidecarHandler());
                using WorkspaceObjectTransferService transfer = new(_socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), http));
                AttachmentSessionService files = new(_socket.Messages, _socket.ChannelMessages, transfer, new ChannelRoomStore(store), store, _state, TimeProvider.System);
                _ = forwarded
                    ? await files.ForwardAttachmentMessageAsync(room, Guid.CreateVersion7(), ChatAttachmentPreview.Create(Guid.CreateVersion7(), "report.pdf", "application/pdf", 10), string.Empty, default).ConfigureAwait(true)
                    : await files.SendAttachmentMessageAsync(room, Guid.CreateVersion7(), Pdf(), string.Empty, new QuoteReplyPreview(Guid.CreateVersion7(), "An", "earlier"), [], false).ConfigureAwait(true);
            }
            finally
            {
                await store.DisposeAsync().ConfigureAwait(true);
            }

            LocalWorkspaceStore reopened = await LocalWorkspaceStore.OpenOnDiskAsync("0123456789abcdef", path).ConfigureAwait(true);
            ChatMessageItem kept = Assert.Single(await reopened.LoadMessagesAsync(room, 10).ConfigureAwait(true));
            await reopened.DisposeAsync().ConfigureAwait(true);

            Assert.Equal(messageId, kept.MessageId);
            Assert.Equal("report.pdf", kept.Attachment?.FileName);

            // A colleague's name is never written inside a quote, as for a text.
            Assert.Equal(forwarded ? null : _state.QuoteAuthorFallback, kept.QuoteReply?.AuthorName);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    private static PickedMediaFile Pdf() => new() { FileName = "report.pdf", ContentType = "application/pdf", Data = new byte[10] };

    private void ArrangeUpload(Guid objectId)
    {
        _ = _socket.Storage.RequestObjectUploadTicketAsync(
                Arg.Any<StorageObjectPurpose>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<string>(),
                Arg.Any<long>(), Arg.Any<int>(), Arg.Any<int>(), Arg.Any<CancellationToken>())
            .Returns(new ObjectUploadTicketOutcome(OpStatus.Ok, objectId, "https://sidecar.example.test", "ticket"));
        _ = _socket.Storage.CompleteObjectUploadAsync(objectId, Arg.Any<CancellationToken>()).Returns(OpStatus.Ok);
    }
}
