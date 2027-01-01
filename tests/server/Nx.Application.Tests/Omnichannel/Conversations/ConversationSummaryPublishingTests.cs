// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using NSubstitute;
using NSubstitute.ExceptionExtensions;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Application.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Server.TestDoubles.Omnichannel;
using Xunit;

namespace Nx.Application.Tests.Omnichannel.Conversations;

/// <summary>Pins the read-then-publish behaviour (and the differing cancellation handling) of the two plain conversation publishers.</summary>
public sealed class ConversationSummaryPublishingTests
{
    private readonly OrganizationId _organization = OrganizationId.NewVersion7();
    private readonly Guid _conversationId = Guid.CreateVersion7();
    private readonly IConversationStore _conversations = Substitute.For<IConversationStore>();
    private readonly RecordingOmnichannelRealtimeNotifier _realtime = new();
    private readonly CapturingLogger _logger = new();

    [Fact]
    public async Task ConversationEventPublisher_PublishConversationChanged_ReadsWithMemberIdEmptyAndPublishesOnce()
    {
        ConversationSummary summary = this.Arrange();

        await new ConversationEventPublisher(_conversations, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        _ = await _conversations.Received(1).GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        (OrganizationId organization, ConversationSummary published) = Assert.Single(_realtime.Conversations);
        Assert.Equal(_organization, organization);
        Assert.Same(summary, published);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task RoutingEventPublisher_PublishConversationChanged_ReadsWithMemberIdEmptyAndPublishesOnce()
    {
        ConversationSummary summary = this.Arrange();

        await new RoutingEventPublisher(_conversations, _realtime, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        _ = await _conversations.Received(1).GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).ConfigureAwait(true);
        (OrganizationId organization, ConversationSummary published) = Assert.Single(_realtime.Conversations);
        Assert.Equal(_organization, organization);
        Assert.Same(summary, published);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task ConversationEventPublisher_ReadThrows_LogsEvent2213_AndDoesNotThrow()
    {
        _ = this.ArrangeThrowing(new InvalidOperationException("boom"));

        await new ConversationEventPublisher(_conversations, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        this.AssertLoggedOnce2213();
        Assert.Empty(_realtime.Conversations);
    }

    [Fact]
    public async Task RoutingEventPublisher_ReadThrows_LogsEvent2213_AndDoesNotThrow()
    {
        _ = this.ArrangeThrowing(new InvalidOperationException("boom"));

        await new RoutingEventPublisher(_conversations, _realtime, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        this.AssertLoggedOnce2213();
        Assert.Empty(_realtime.Conversations);
    }

    [Fact]
    public async Task ConversationEventPublisher_Cancelled_IsSwallowed()
    {
        _ = this.ArrangeThrowing(new OperationCanceledException());

        await new ConversationEventPublisher(_conversations, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        this.AssertLoggedOnce2213();
        Assert.Empty(_realtime.Conversations);
    }

    [Fact]
    public async Task RoutingEventPublisher_Cancelled_Propagates()
    {
        _ = this.ArrangeThrowing(new OperationCanceledException());

        _ = await Assert.ThrowsAsync<OperationCanceledException>(
            () => new RoutingEventPublisher(_conversations, _realtime, _realtime, _logger)
                .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None)).ConfigureAwait(true);

        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task ConversationEventPublisher_UnknownConversation_PublishesNothing()
    {
        _ = _conversations.GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).Returns((ConversationSummary?)null);

        await new ConversationEventPublisher(_conversations, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.Conversations);
        Assert.Empty(_logger.Entries);
    }

    [Fact]
    public async Task RoutingEventPublisher_UnknownConversation_PublishesNothing()
    {
        _ = _conversations.GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).Returns((ConversationSummary?)null);

        await new RoutingEventPublisher(_conversations, _realtime, _realtime, _logger)
            .PublishConversationChangedAsync(_organization, _conversationId, CancellationToken.None).ConfigureAwait(true);

        Assert.Empty(_realtime.Conversations);
        Assert.Empty(_logger.Entries);
    }

    private ConversationSummary Arrange()
    {
        ConversationSummary summary = new()
        {
            Conversation = new ConversationRecord
            {
                OrganizationId = _organization,
                Id = _conversationId,
                ChannelAccountId = Guid.CreateVersion7(),
                ContactId = Guid.CreateVersion7(),
                ProviderThreadId = "thread",
                State = Nx.Contracts.Omnichannel.Conversations.ConversationState.Open,
            },
        };
        _ = _conversations.GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).Returns(summary);
        return summary;
    }

    private bool ArrangeThrowing(Exception exception)
    {
        _ = _conversations.GetConversationSummaryAsync(_organization, MemberId.Empty, _conversationId, Arg.Any<CancellationToken>()).ThrowsAsync(exception);
        return true;
    }

    private void AssertLoggedOnce2213()
    {
        LogRecord entry = Assert.Single(_logger.Entries);
        Assert.Equal(2213, entry.EventId.Id);
        Assert.Contains(_organization.Value.ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(_conversationId.ToString(), entry.Message, StringComparison.OrdinalIgnoreCase);
    }

    private sealed record LogRecord(EventId EventId, LogLevel Level, string Message, Exception? Exception);

    private sealed class CapturingLogger : ILogger
    {
        private readonly List<LogRecord> _entries = [];

        public IReadOnlyList<LogRecord> Entries => [.. this._entries];

        public IDisposable? BeginScope<TState>(TState state)
            where TState : notnull
            => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => this._entries.Add(new LogRecord(eventId, logLevel, formatter(state, exception), exception));
    }
}
