// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Shell.Services.Storage;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer.Attachments;

/// <summary>Forwarding a stored attachment sends its object id without any upload.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources; the transfer service is disposed by the test.")]
public sealed class AttachmentForwardSessionServiceTests
{
    private static readonly Guid s_room = SessionHarness.Room;

    [Fact]
    public async Task Forward_SendsAttachmentObjectIdWithoutUpload()
    {
        Guid sourceObjectId = Guid.CreateVersion7();
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.ArrangeSend(clientId, OpStatus.Ok);

        ChatMessageItem sent = await f.Service.ForwardAttachmentMessageAsync(s_room, clientId, Source(sourceObjectId), " cap ", default).ConfigureAwait(true);

        _ = await f.Socket.Messages.Received(1).SendMessageAsync(s_room, clientId, "cap", null, null, false, sourceObjectId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        _ = await f.Socket.Storage.DidNotReceiveWithAnyArgs().RequestObjectUploadTicketAsync(default, default, default!, default!, default, default, default, default).ConfigureAwait(true);
        Assert.Equal(clientId, sent.Attachment!.ObjectId);
        Assert.Equal("report.pdf", sent.Attachment.FileName);
        Assert.Equal("application/pdf", sent.Attachment.ContentType);
        Assert.Equal(2048, sent.Attachment.SizeBytes);
        Assert.Equal("cap", sent.Body);
        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
    }

    [Fact]
    public async Task Forward_BlankCaption_UsesFileNameAsBody()
    {
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.ArrangeSend(clientId, OpStatus.Ok);

        ChatMessageItem sent = await f.Service.ForwardAttachmentMessageAsync(s_room, clientId, Source(Guid.CreateVersion7()), "   ", default).ConfigureAwait(true);

        Assert.Equal("report.pdf", sent.Body);
    }

    [Fact]
    public async Task Forward_ServerRefusal_ReturnsFailedDeliveryState()
    {
        Guid clientId = Guid.CreateVersion7();
        using Fixture f = new();
        f.ArrangeSend(clientId, OpStatus.Forbidden);

        ChatMessageItem sent = await f.Service.ForwardAttachmentMessageAsync(s_room, clientId, Source(Guid.CreateVersion7()), "cap", default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
    }

    private static ChatAttachmentPreview Source(Guid objectId)
        => ChatAttachmentPreview.Create(objectId, "report.pdf", "application/pdf", 2048, null, 0, 0);

    private sealed class Fixture : IDisposable
    {
        private readonly HttpClient _http = new(new FakeSidecarHandler());

        public Fixture()
        {
            this.Socket = Substitute.For<ISocketSession>();
            LocalWorkspaceStore store = MemoryStore.Open("0123456789abcdef");
            this.Transfer = new WorkspaceObjectTransferService(this.Socket.Storage, new SidecarStorageHttpClient(SessionHarness.RandomScope(), _http));
            this.Service = new AttachmentSessionService(this.Socket.Messages, this.Socket.ChannelMessages, this.Transfer, new ChannelRoomStore(store), store, new FakeWorkspaceSessionState(), TimeProvider.System);
        }

        public ISocketSession Socket { get; }

        public WorkspaceObjectTransferService Transfer { get; }

        public AttachmentSessionService Service { get; }

        public void ArrangeSend(Guid clientId, OpStatus status)
            => _ = this.Socket.Messages.SendMessageAsync(
                    s_room, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(),
                    Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
                .Returns(new SendMessageOutcome(status, Guid.CreateVersion7(), 7, 1_700_000_000_000));

        public void Dispose()
        {
            this.Transfer.Dispose();
            _http.Dispose();
        }
    }
}
