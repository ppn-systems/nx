// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Nalix.Abstractions.Networking.Protocols;
using Nalix.SDK.Options;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Chat.Messages;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Xunit;

namespace Nx.UI.Tests.Composer.Sending;

/// <summary>A refused send says whether the same message can succeed later.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class SendRefusalTests : IAsyncDisposable
{
    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private readonly DiskLocalWorkspaceStore _store = MemoryStore.Open("0123456789abcdef");
    private readonly ChatMessageSendService _service;

    public SendRefusalTests()
        => _service = new ChatMessageSendService(_socket.Messages, _socket.ChannelMessages, _store, TimeProvider.System, new FakeWorkspaceSessionState(), new ChannelRoomStore(_store));

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync().ConfigureAwait(false);
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    [Theory]
    [InlineData(OpStatus.RateLimited, true)]
    [InlineData(OpStatus.Unavailable, true)]
    [InlineData(OpStatus.Fault, true)]
    [InlineData(OpStatus.Unauthorized, true)]
    [InlineData(OpStatus.Forbidden, false)]
    [InlineData(OpStatus.Invalid, false)]
    [InlineData(OpStatus.NotFound, false)]
    public async Task ARefusingReply_MarksWhetherItCanPass(OpStatus status, bool transient)
    {
        _ = this.Arrange().Returns(Task.FromResult(new SendMessageOutcome(status, Guid.Empty, 0, 0)));

        ChatMessageItem sent = await this.SendAsync().ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        Assert.Equal(transient, sent.IsRefusalTransient);
    }

    [Theory]
    [InlineData(ProtocolReason.RATE_LIMITED, true)]
    [InlineData(ProtocolReason.OVERLOADED, true)]
    [InlineData(ProtocolReason.FORBIDDEN, false)]
    public async Task ADirectiveRejection_IsARefusedMessageRatherThanAnError(ProtocolReason reason, bool transient)
    {
        _ = this.Arrange().ThrowsAsync(new RequestRejectedException(reason, ProtocolAdvice.RETRY, 0x2010, 7, TimeSpan.FromSeconds(1), 3));

        ChatMessageItem sent = await this.SendAsync().ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        Assert.Equal(transient, sent.IsRefusalTransient);
    }

    [Theory]
    [InlineData(OpStatus.Unauthorized, false, true)]
    [InlineData(OpStatus.RateLimited, true, true)]
    [InlineData(OpStatus.Forbidden, false, false)]
    public async Task ARefusedCustomerMessageOrNote_SaysWhetherItCanPass(OpStatus status, bool note, bool transient)
    {
        SendChannelMessageOutcome refusal = new(status, Guid.Empty, 0, 0);
        _ = _socket.ChannelMessages.SendChannelMessageAsync(
                Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(refusal));
        _ = _socket.ChannelMessages.AddInternalNoteAsync(Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<CancellationToken>())
            .Returns(Task.FromResult(refusal));

        ChatMessageItem sent = await _service.SendChannelAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "hi", null, note, [], default).ConfigureAwait(true);

        Assert.Equal(transient, sent.IsRefusalTransient);
    }

    // No answer is not a refusal: it reaches the composer, which shows the message as not confirmed.
    [Fact]
    public async Task ATimeout_IsNotTurnedIntoARefusal()
    {
        _ = this.Arrange().ThrowsAsync(new TimeoutException());

        _ = await Assert.ThrowsAsync<TimeoutException>(this.SendAsync).ConfigureAwait(true);
    }

    private Task<SendMessageOutcome> Arrange()
        => _socket.Messages.SendMessageAsync(
            Arg.Any<Guid>(), Arg.Any<Guid>(), Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<Guid[]?>(), Arg.Any<bool>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>());

    private Task<ChatMessageItem> SendAsync()
        => _service.SendInternalAsync(Guid.CreateVersion7(), Guid.CreateVersion7(), "hi", null, false, [], false, default);
}
