// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using NSubstitute;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Messages;
using Nx.Shell.Services.Composer;
using Nx.Shell.Services.Omnichannel;
using Nx.Socket.Connection.Abstractions;
using Nx.Socket.Omnichannel.Messages;
using Nx.UI.Core.Messages;
using Nx.UI.Storage.LocalStore;
using Nx.UI.Tests.Fixtures;
using Nx.UI.ViewModels.Workspace.Composer;
using Xunit;

namespace Nx.UI.Tests.Composer.Suggestions;

/// <summary>The customer send carries the picked mentions to the socket and refuses a list the server would reject, before any socket call.</summary>
[SuppressMessage(
    "Reliability",
    "CA2000:Dispose objects before losing scope",
    Justification = "NSubstitute doubles and in-memory stores hold no unmanaged resources.")]
public sealed class ChatMessageSendServiceMentionTests : IAsyncDisposable
{
    private static readonly Guid s_conversation = Guid.Parse("01930000-0000-7000-8000-00000000f402");

    private readonly ISocketSession _socket = Substitute.For<ISocketSession>();
    private readonly DiskLocalWorkspaceStore _store = MemoryStore.Open("0123456789abcdef");
    private readonly ChatMessageSendService _service;

    public ChatMessageSendServiceMentionTests()
        => _service = new ChatMessageSendService(_socket.Messages, _socket.ChannelMessages, _store, TimeProvider.System, new FakeWorkspaceSessionState(), new ChannelRoomStore(_store));

    public async ValueTask DisposeAsync()
    {
        await _store.DisposeAsync().ConfigureAwait(false);
        await _socket.DisposeAsync().ConfigureAwait(false);
    }

    [Fact]
    public async Task SendChannel_WithMentions_PassesThemToTheSocket()
    {
        Guid clientId = this.ArrangeSend(OpStatus.Ok);
        IReadOnlyList<ChannelMentionWire> mentions = Spans(2);

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, clientId, "@a @b hi", null, false, mentions, default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await _socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "@a @b hi", Arg.Is<Guid?>(o => o == null), mentions, Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SendChannel_WithExactlyMaxMentions_Sends()
    {
        Guid clientId = this.ArrangeSend(OpStatus.Ok);

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, clientId, "hi", null, false, Spans(ComposerLimits.MaxChannelMentions), default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        _ = await _socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "hi", Arg.Is<Guid?>(o => o == null), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SendChannel_WithMoreThanMaxMentions_FailsWithoutASocketCall()
    {
        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, Guid.CreateVersion7(), "hi", null, false, Spans(ComposerLimits.MaxChannelMentions + 1), default).ConfigureAwait(true);

        this.AssertRefused(sent);
    }

    [Fact]
    public async Task SendChannel_InternalNoteWithMentions_FailsWithoutASocketCall()
    {
        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, Guid.CreateVersion7(), "ghi chú", null, true, Spans(1), default).ConfigureAwait(true);

        this.AssertRefused(sent);
        _ = await _socket.ChannelMessages.DidNotReceiveWithAnyArgs().AddInternalNoteAsync(default, default, default!, default).ConfigureAwait(true);
    }

    [Fact]
    public async Task SendChannel_QuoteWithMentions_FailsWithoutASocketCall()
    {
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Khách", "câu hỏi");

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, Guid.CreateVersion7(), "hi", quote, false, Spans(1), default).ConfigureAwait(true);

        this.AssertRefused(sent);
    }

    [Fact]
    public async Task SendChannel_WithoutMentions_PassesAnEmptyList()
    {
        Guid clientId = this.ArrangeSend(OpStatus.Ok);

        _ = await _service.SendChannelAsync(s_conversation, clientId, "hi", null, false, [], default).ConfigureAwait(true);

        _ = await _socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "hi", Arg.Is<Guid?>(o => o == null), Arg.Is<IReadOnlyList<ChannelMentionWire>>(m => m.Count == 0), Arg.Any<Guid?>(), Arg.Any<CancellationToken>()).ConfigureAwait(true);
    }

    [Fact]
    public async Task SendChannel_RefusedByTheServer_DoesNotCacheTheMessage()
    {
        Guid clientId = this.ArrangeSend(OpStatus.Invalid);

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, clientId, "@a hi", null, false, Spans(1), default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        Assert.Equal(MessageFailureReason.None, sent.FailureReason);
        Assert.Empty(await _store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true));
    }

    [Theory]
    [InlineData(OpStatus.Ok, MessageDeliveryState.Sent, 1, MessageFailureReason.None)]
    [InlineData(OpStatus.Invalid, MessageDeliveryState.Failed, 0, MessageFailureReason.QuoteRefused)]
    [InlineData(OpStatus.Forbidden, MessageDeliveryState.Failed, 0, MessageFailureReason.None)]
    public async Task SendChannel_WithAQuote_PutsItOnThePacket_AndARefusalShowsAsFailed(OpStatus status, MessageDeliveryState state, int cached, MessageFailureReason reason)
    {
        Guid clientId = this.ArrangeSend(status);
        QuoteReplyPreview quote = new(Guid.CreateVersion7(), "Khách", "câu hỏi");

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, clientId, "hi", quote, false, [], default).ConfigureAwait(true);

        _ = await _socket.ChannelMessages.Received(1).SendChannelMessageAsync(s_conversation, clientId, "hi", null, Arg.Any<IReadOnlyList<ChannelMentionWire>>(), quote.TargetMessageId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        Assert.Equal(state, sent.DeliveryState);
        Assert.Equal(reason, sent.FailureReason);
        Assert.False(sent.IsRefusalTransient);
        Assert.Equal(quote, sent.QuoteReply);
        Assert.Equal(cached, (await _store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true)).Count);
    }

    [Fact]
    public async Task SendChannel_ANote_ShowsAndStoresNoQuote()
    {
        Guid clientId = Guid.CreateVersion7();
        _ = _socket.ChannelMessages.AddInternalNoteAsync(s_conversation, clientId, "ghi chú", Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(OpStatus.Ok, Guid.CreateVersion7(), 9, 1_700_000_000_000));

        ChatMessageItem sent = await _service.SendChannelAsync(s_conversation, clientId, "ghi chú", new QuoteReplyPreview(Guid.CreateVersion7(), "Khách", "câu hỏi"), true, [], default).ConfigureAwait(true);

        Assert.Equal(MessageDeliveryState.Sent, sent.DeliveryState);
        Assert.Null(sent.QuoteReply);
        Assert.Null(Assert.Single(await _store.LoadMessagesAsync(s_conversation, 10).ConfigureAwait(true)).QuoteReply);
    }

    private static List<ChannelMentionWire> Spans(int count)
        => [.. Enumerable.Range(0, count).Select(i => new ChannelMentionWire { ProviderUserId = "uid-" + i, Offset = 0, Length = 2 })];

    private Guid ArrangeSend(OpStatus status)
    {
        Guid clientId = Guid.CreateVersion7();
        _ = _socket.ChannelMessages.SendChannelMessageAsync(s_conversation, clientId, Arg.Any<string>(), Arg.Any<Guid?>(), Arg.Any<IReadOnlyList<ChannelMentionWire>>(), Arg.Any<Guid?>(), Arg.Any<CancellationToken>())
            .Returns(new SendChannelMessageOutcome(status, Guid.CreateVersion7(), 9, 1_700_000_000_000));
        return clientId;
    }

    private void AssertRefused(ChatMessageItem sent)
    {
        Assert.Equal(MessageDeliveryState.Failed, sent.DeliveryState);
        _ = _socket.ChannelMessages.DidNotReceiveWithAnyArgs().SendChannelMessageAsync(default, default, default!, default, default!, default);
    }
}
