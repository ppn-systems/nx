// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Diagnostics.CodeAnalysis;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Omnichannel.Contacts;
using Nx.Abstractions.Omnichannel.Conversations;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Omnichannel.Routing;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Inbox;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Application.Omnichannel.Deals;
using Nx.Contracts.Omnichannel.Conversations;
using Nx.Domain.Identifiers;
using Nx.Domain.Omnichannel.Contacts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Inbound;
using Nx.Domain.Omnichannel.Messaging;

namespace Nx.Application.Omnichannel.Inbound;

/// <summary>Auto-assign trigger plus realtime publish of one committed inbound message (see <see cref="IInboundMessageFanOut"/>).</summary>
public sealed class InboundMessageFanOut : IInboundMessageFanOut
{
    private static readonly Action<ILogger, Guid, Guid, string, Exception?> s_dealNotOpened = LoggerMessage.Define<Guid, Guid, string>(
        LogLevel.Warning,
        new EventId(2272, "DealNotOpened"),
        "A deal could not be opened OrganizationId={OrganizationId}, ConversationId={ConversationId}, SqlState={SqlState}.");

    private readonly IConversationStore _conversations;
    private readonly IChannelMessageStore _messages;
    private readonly IConversationRealtimeNotifier _realtime;
    private readonly IContactRealtimeNotifier _contacts;
    private readonly IDealRealtimeNotifier _deals;
    private readonly ILogger _logger;
    private readonly IRoutingService _routing;
    private readonly IInboxStore _inbox;

    /// <summary>Initializes a new <see cref="InboundMessageFanOut"/>.</summary>
    public InboundMessageFanOut(
        IConversationStore conversations,
        IChannelMessageStore messages,
        IConversationRealtimeNotifier realtime,
        IContactRealtimeNotifier contacts,
        IDealRealtimeNotifier deals,
        ILogger logger,
        IRoutingService routing,
        IInboxStore inbox)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(realtime);
        ArgumentNullException.ThrowIfNull(contacts);
        ArgumentNullException.ThrowIfNull(deals);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(routing);
        ArgumentNullException.ThrowIfNull(inbox);

        _conversations = conversations;
        _messages = messages;
        _realtime = realtime;
        _contacts = contacts;
        _deals = deals;
        _logger = logger;
        _routing = routing;
        _inbox = inbox;
    }

    /// <inheritdoc />
    public async Task PublishCommittedAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct = default)
    {
        if (result.Placement == InboundPlacement.Prepended)
        {
            // Older than everything stored: the message event, so an open client can render the row, and the summary only
            // when this message moved the reply window. No routing or contact publish.
            await this.PublishPrependedAsync(organizationId, result, ct).ConfigureAwait(false);
            return;
        }

        if (!result.Created)
        {
            // Only the conversation's row changed, as when a stranger became a friend without an open card.
            if (result.SummaryChanged)
            {
                await this.PublishSummaryAsync(organizationId, result, ct).ConfigureAwait(false);
            }

            return;
        }

        bool taken = false;
        if (result.Kind == ChannelConversationKind.Direct && !result.FromAccount)
        {
            // Groups are receive-only: never auto-distributed. Nobody waits after the account's own message.
            taken = await this.RouteAsync(organizationId, result, ct).ConfigureAwait(false);
        }

        await this.PublishMessageAndSummaryAsync(organizationId, result, ct).ConfigureAwait(false);
        // Only those who could see the conversation as it was last published are told, and only after the message, which
        // nothing may hold up. Those the reopening cleared are told unless routing gave it back to them. A conversation
        // this message created was never published unassigned, so only its assignee has seen it.
        if (result.ClearedAssignees is { Count: > 0 } cleared)
        {
            await this.PublishRemovalAsync(organizationId, result.ConversationId, cleared, ct).ConfigureAwait(false);
        }
        else if (taken && result.Seq > 1)
        {
            await this.PublishRemovalAsync(organizationId, result.ConversationId, [], ct).ConfigureAwait(false);
        }

        if (result.ContactChanged)
        {
            await this.PublishContactAsync(organizationId, result, ct).ConfigureAwait(false);
        }

        if (result.DealFailure is { } failure)
        {
            s_dealNotOpened(_logger, organizationId.Value, result.ConversationId, failure, null);
        }

        // After the message, which nothing may hold up. The contact's other rows show the step of the new deal too.
        if (result.OpenedDeal is { } deal)
        {
            await DealPublishing
                .PublishAsync(_inbox, _deals, _logger, organizationId, deal.ContactId, [deal], conversationsChanged: true)
                .ConfigureAwait(false);
        }
    }

    // Automatic distribution runs only when this call created a customer's row (exactly-once effect); an already
    // assigned conversation is left alone by the service, so replays and follow-up messages never re-route.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "A routing failure must not stop inbound processing; the routing worker retries queued conversations.")]
    private async Task<bool> RouteAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            return await _routing.RouteConversationAsync(organizationId, result.ConversationId, ct).ConfigureAwait(false) is not null;
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "route");
            return false;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishPrependedAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            ChannelMessageRecord? message = await _messages
                .GetMessageBySeqAsync(organizationId, result.ConversationId, result.Seq, ct)
                .ConfigureAwait(false);
            if (message is null)
            {
                return;
            }

            ConversationSummary? summary = result.FromAccount
                ? null
                : await this.ReadSummaryAsync(organizationId, result, ct).ConfigureAwait(false);

            // A prepended row is older than every stored one, so the conversation's last inbound time is its own only when
            // it is what set it.
            if (summary?.Conversation.LastInboundAt == message.CreatedAt)
            {
                await _realtime.PublishMessageAndConversationAsync(organizationId, message, summary, ct).ConfigureAwait(false);
            }
            else
            {
                await _realtime.PublishChannelMessageAsync(organizationId, message, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "publish");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishMessageAndSummaryAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            ChannelMessageRecord? message = await _messages
                .GetMessageBySeqAsync(organizationId, result.ConversationId, result.Seq, ct)
                .ConfigureAwait(false);
            ConversationSummary? summary = await this.ReadSummaryAsync(organizationId, result, ct).ConfigureAwait(false);
            await _realtime.PublishMessageAndConversationAsync(organizationId, message, summary, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "publish");
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishSummaryAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            if (await this.ReadSummaryAsync(organizationId, result, ct).ConfigureAwait(false) is { } summary)
            {
                await _realtime.PublishConversationChangedAsync(organizationId, summary, ct).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "publish");
        }
    }

    // A failed summary read must not keep the message from being published.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task<ConversationSummary?> ReadSummaryAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            return await _conversations
                .GetConversationSummaryAsync(organizationId, MemberId.Empty, result.ConversationId, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "publish");
            return null;
        }
    }

    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through the sync operations.")]
    private async Task PublishRemovalAsync(OrganizationId organizationId, Guid conversationId, IReadOnlyList<Guid> cleared, CancellationToken ct)
    {
        try
        {
            await ConversationRemovalPublishing
                .PublishAsync(_conversations, _realtime, organizationId, conversationId, cleared, ct)
                .ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, conversationId, "removal");
        }
    }

    // Published once, after commit and after the message publish, only when this call changed the detected phone or the name.
    // Neither the phone nor any name reaches a log line.
    [SuppressMessage(
        "Design",
        "CA1031:Do not catch general exception types",
        Justification = "Realtime push is best-effort; clients converge through GetContact.")]
    private async Task PublishContactAsync(OrganizationId organizationId, ApplyInboundResult result, CancellationToken ct)
    {
        try
        {
            ConversationRecord? conversation = await _conversations
                .GetConversationAsync(organizationId, result.ConversationId, ct)
                .ConfigureAwait(false);
            ContactProfile? contact = conversation is null
                ? null
                : await _inbox.GetContactAsync(organizationId, conversation.ContactId, ct).ConfigureAwait(false);
            if (contact is null)
            {
                return;
            }

            IReadOnlyList<ConversationSummary> rows = await _inbox
                .ListConversationSummariesAsync(organizationId, MemberId.Empty, contact.ConversationIds, ct)
                .ConfigureAwait(false);
            await _contacts.PublishChannelContactChangedAsync(organizationId, contact, rows, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not (OperationCanceledException or OutOfMemoryException))
        {
            _logger.InboundFanOutFailed(ex, organizationId.Value, result.ConversationId, "contact_publish");
        }
    }
}
