// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Accounts;
using Nx.Abstractions.Persistence.Omnichannel.Conversations;
using Nx.Abstractions.Persistence.Omnichannel.Messaging;
using Nx.Abstractions.Persistence.Omnichannel.Routing;
using Nx.Application.Omnichannel.Routing;
using Nx.Application.Storage;
using Nx.Contracts.Common;
using Nx.Contracts.Omnichannel.Routing;
using Nx.Contracts.Omnichannel.Accounts;
using Nx.Contracts.Omnichannel.Capabilities;
using Nx.Domain.Identifiers;
using Nx.Domain.Identity.Roles;
using Nx.Domain.Omnichannel.Accounts;
using Nx.Domain.Omnichannel.Conversations;
using Nx.Domain.Omnichannel.Messaging;
using Nx.Domain.Storage;

namespace Nx.Application.Omnichannel.Messaging;

/// <summary>Omnichannel outbound message service: agent replies and internal notes. Permissions are re-checked for every operation.</summary>
public sealed class OutboundMessageService : IOutboundMessageService
{
    private readonly IConversationStore _conversations;
    private readonly IChannelMessageStore _messages;
    private readonly IOutboundMessageStore _outbound;
    private readonly IMediaObjectStore _media;
    private readonly IChannelAccountStore _accounts;
    private readonly IAutoAssignStore _autoAssign;
    private readonly MediaAccess _mediaAccess;
    private readonly CallerAccessGuard _guard;
    private readonly ConversationEventPublisher _publisher;
    private readonly ILogger _logger;
    private readonly IGroupParticipantStore _participants;
    private readonly TimeProvider _time;

    /// <summary>Initializes a new <see cref="OutboundMessageService"/>.</summary>
    public OutboundMessageService(
        IConversationStore conversations,
        IChannelMessageStore messages,
        IOutboundMessageStore outbound,
        IMediaObjectStore media,
        IChannelAccountStore accounts,
        IAutoAssignStore autoAssign,
        MediaAccess mediaAccess,
        CallerAccessGuard guard,
        ConversationEventPublisher publisher,
        ILogger logger,
        IGroupParticipantStore participants,
        TimeProvider time)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(outbound);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(autoAssign);
        ArgumentNullException.ThrowIfNull(mediaAccess);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(logger);
        ArgumentNullException.ThrowIfNull(participants);
        ArgumentNullException.ThrowIfNull(time);

        _conversations = conversations;
        _messages = messages;
        _outbound = outbound;
        _media = media;
        _accounts = accounts;
        _autoAssign = autoAssign;
        _mediaAccess = mediaAccess;
        _guard = guard;
        _publisher = publisher;
        _logger = logger;
        _participants = participants;
        _time = time;
    }

    /// <inheritdoc />
    public async Task<AppendMessageResult> SendChannelMessageAsync(
        RequestContext context,
        SendChannelMessageCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string body = command.Body?.Trim() ?? string.Empty;
        bool hasAttachment = command.AttachmentObjectId != Guid.Empty;
        if (!OutboundMessageRules.IsValidSend(command.ConversationId, command.ClientMessageId, body, hasAttachment, command.QuotedMessageId != Guid.Empty))
        {
            return Failed(OpStatus.Invalid);
        }

        // Only an image or PDF the organization already holds (an agent upload or re-hosted provider media) may be sent; an
        // object of another organization is invisible to the tenant-scoped lookup and therefore invalid.
        ChannelAttachment? attachment = hasAttachment
            ? await this.ResolveOutboundAttachmentAsync(context, command.AttachmentObjectId, ct).ConfigureAwait(false)
            : null;

        RoutedConversation? routed = await _guard.FindVisibleAsync(context, command.ConversationId, ct).ConfigureAwait(false);
        if (routed is null)
        {
            return Failed(OpStatus.NotFound);
        }

        ConversationRecord conversation = routed.Conversation;

        // Everything that can reject the send runs before the claim; the claim is the first side effect.
        bool needsClaim = !CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.MayAssign(context);
        if (needsClaim)
        {
            // Self-claim inbox: the first agent who replies to an unassigned conversation becomes its assignee.
            bool firstReplier = conversation.AssigneeMemberIds.Count == 0
                && routed is { Mode: RoutingMode.SelfClaim, AutoAssignFirstReplier: true };
            if (!firstReplier)
            {
                return Failed(OpStatus.Forbidden);
            }
        }

        // What can have changed since a send was stored (the file, the account, the quoted message, the reply window, a mentioned
        // person) must not answer a repeat of it (its reply was lost) with "nothing was stored": see RefuseUnlessStoredAsync.
        if (hasAttachment && attachment is null)
        {
            return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Invalid), ct).ConfigureAwait(false);
        }

        ChannelAccountRecord? account = await _accounts
            .GetChannelAccountAsync(context.OrganizationId, conversation.ChannelAccountId, ct)
            .ConfigureAwait(false);
        if (account is null)
        {
            return Failed(OpStatus.NotFound);
        }

        if (account.State != ChannelAccountState.Active)
        {
            return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Unavailable), ct).ConfigureAwait(false);
        }

        // The channel capability row decides whether this conversation kind may be addressed; refuse before any claim.
        if (!ConversationOutboundPolicy.AcceptsAgentOutbound(conversation.Kind, ChannelCapabilitiesTable.For(account.Kind), AgentOutboundAction.Send))
        {
            return Failed(OpStatus.Invalid);
        }

        Guid? quotedMessageId = null;
        if (command.QuotedMessageId != Guid.Empty)
        {
            // A quote must target a delivered, non-recalled, non-note message of the same conversation that the provider can address.
            ChannelMessageRecord? quoted = await _messages
                .GetMessageAsync(context.OrganizationId, command.QuotedMessageId, ct)
                .ConfigureAwait(false);
            if (quoted is null || !OutboundMessageRules.IsQuotable(quoted, conversation.Id, ChannelCapabilitiesTable.For(account.Kind)))
            {
                return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Invalid), ct).ConfigureAwait(false);
            }

            quotedMessageId = quoted.Id;
        }

        // A provider that accepts replies only for a while after the customer's last message would fail the job later.
        if (!ReplyWindowPolicy.AllowsReply(ChannelCapabilitiesTable.For(account.Kind), conversation.LastInboundAt, _time.GetUtcNow()))
        {
            return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Conflict) with { ReplyWindowClosed = true }, ct).ConfigureAwait(false);
        }

        // Mentions are refused unless the channel can deliver them, the conversation is a group, the message is plain text whose
        // offsets still hold (no trim, no attachment, no quote) and every addressed person is a known sender of this very conversation.
        if (command.Mentions is { Count: > 0 })
        {
            if (!ChannelCapabilitiesTable.For(account.Kind).Mentions
                || !ConversationOutboundPolicy.IsGroup(conversation.Kind)
                || hasAttachment
                || command.QuotedMessageId != Guid.Empty
                || !string.Equals(command.Body, body, StringComparison.Ordinal)
                || !OutboundMentionRules.IsWellFormed(body, command.Mentions)
                || !await this.AreAllKnownSendersAsync(context, conversation.Id, command.Mentions, ct).ConfigureAwait(false))
            {
                return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Invalid), ct).ConfigureAwait(false);
            }
        }

        // A text the platform cannot take would only fail in the connector, after it was stored and the conversation
        // stopped waiting. It is counted as the connectors count it: the trimmed body, in UTF-16 code units.
        if (ChannelCapabilitiesTable.For(account.Kind).MaxTextChars is int maxTextChars && body.Length > maxTextChars)
        {
            return await this.RefuseUnlessStoredAsync(context, command, Failed(OpStatus.Invalid), ct).ConfigureAwait(false);
        }

        // The channel decides which attachment kinds, sizes and captions it can deliver; refuse before the claim side effect.
        // A caption the channel cannot carry with its file is delivered as a second, ordered text job of the same message.
        bool splitCaption = false;
        if (attachment is not null)
        {
            OutboundContentDecision decision = OutboundContentPolicy.Evaluate(
                ChannelCapabilitiesTable.For(account.Kind),
                attachment.ContentType,
                attachment.SizeBytes,
                body.Length);
            if (decision == OutboundContentDecision.Rejected)
            {
                return Failed(OpStatus.Invalid);
            }

            splitCaption = decision == OutboundContentDecision.AcceptedWithSplitCaption;
        }

        if (needsClaim)
        {
            (OpStatus claimed, IReadOnlyList<Guid>? replaced) = await ConversationClaim
                .TryClaimAsync(_conversations, _autoAssign, context.OrganizationId, conversation, context.MemberId, ct)
                .ConfigureAwait(false);
            if (claimed != OpStatus.Ok)
            {
                return Failed(claimed == OpStatus.Conflict ? OpStatus.Forbidden : claimed);
            }

            await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversation.Id).ConfigureAwait(false);
            if (replaced is not null)
            {
                await _publisher.PublishConversationRemovedAsync(context.OrganizationId, conversation.Id, replaced).ConfigureAwait(false);
            }
        }

        AppendOutboundResult? appended = await _outbound
            .AppendOutboundMessageAsync(
                context.OrganizationId,
                conversation.Id,
                command.ClientMessageId,
                context.MemberId,
                body,
                attachment,
                quotedMessageId,
                splitCaption,
                command.Mentions ?? [],
                ct)
            .ConfigureAwait(false);
        return await this.FinishAppendAsync(context, conversation.Id, appended).ConfigureAwait(false);
    }

    // The answer to a send that is refused now: the stored message when its client id has one already, else the refusal.
    // Runs only after the caller's access to the conversation was checked.
    private async Task<AppendMessageResult> RefuseUnlessStoredAsync(
        RequestContext context,
        SendChannelMessageCommand command,
        AppendMessageResult refusal,
        CancellationToken ct)
    {
        AppendOutboundResult? stored = await _outbound
            .FindByClientMessageIdAsync(context.OrganizationId, command.ConversationId, command.ClientMessageId, ct)
            .ConfigureAwait(false);
        return stored is null
            ? refusal
            : await this.FinishAppendAsync(context, command.ConversationId, stored).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<AppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.RequirePermissionAsync(context, Permissions.OmnichannelNoteWrite, ct).ConfigureAwait(false);
        if (gate == OpStatus.Ok && !context.Permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            gate = OpStatus.Forbidden;
        }

        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string trimmed = body?.Trim() ?? string.Empty;
        if (!OutboundMessageRules.IsValidNote(conversationId, clientMessageId, trimmed))
        {
            return Failed(OpStatus.Invalid);
        }

        if (!await _guard.CanSeeConversationAsync(context, conversationId, ct).ConfigureAwait(false))
        {
            return Failed(OpStatus.NotFound);
        }

        AppendOutboundResult? appended = await _outbound
            .AppendInternalNoteAsync(context.OrganizationId, conversationId, clientMessageId, context.MemberId, trimmed, ct)
            .ConfigureAwait(false);
        return await this.FinishAppendAsync(context, conversationId, appended).ConfigureAwait(false);
    }

    private async Task<bool> AreAllKnownSendersAsync(RequestContext context, Guid conversationId, IReadOnlyList<ChannelMention> mentions, CancellationToken ct)
    {
        string[] distinct = [.. mentions.Select(static m => m.ProviderUserId).Distinct(StringComparer.Ordinal)];
        IReadOnlyList<string> known = await _participants
            .FilterKnownSendersAsync(context.OrganizationId, conversationId, distinct, ct)
            .ConfigureAwait(false);
        return distinct.All(id => known.Contains(id, StringComparer.Ordinal));
    }

    private async Task<ChannelAttachment?> ResolveOutboundAttachmentAsync(RequestContext context, Guid objectId, CancellationToken ct)
    {
        StorageObjectRecord? stored = await _media.GetMediaObjectAsync(context.OrganizationId, objectId, ct).ConfigureAwait(false);
        bool usable = stored is not null && OutboundMessageRules.IsSendableStoredAttachment(stored, context.MemberId);
        // An omni-media object is sendable only by a caller who may read it (a visible conversation references it); denial stays
        // Invalid so it is indistinguishable from an unknown id.
        if (usable && OutboundMessageRules.RequiresMediaReadCheck(stored!)
            && !await _mediaAccess.CanReadAsync(context, new StorageObjectId(objectId), ct).ConfigureAwait(false))
        {
            usable = false;
        }

        return usable ? new ChannelAttachment(objectId, stored!.OriginalFileName, stored.ContentType, stored.SizeBytes) : null;
    }

    private static AppendMessageResult Failed(OpStatus status) => new(status, Guid.Empty, 0, 0);

    private async Task<AppendMessageResult> FinishAppendAsync(
        RequestContext context,
        Guid conversationId,
        AppendOutboundResult? appended)
    {
        if (appended is not { } result)
        {
            return Failed(OpStatus.NotFound);
        }

        if (result.AttachmentUnavailable)
        {
            return Failed(OpStatus.Invalid);
        }

        // The row is stored: a caller who stops waiting here still has their message sent and shown.
        ChannelMessageRecord? message = await _messages
            .GetMessageBySeqAsync(context.OrganizationId, conversationId, result.Seq, CancellationToken.None)
            .ConfigureAwait(false);
        if (message is null)
        {
            return Failed(OpStatus.Fault);
        }

        _logger.ReplyQueued(context.OrganizationId.Value, conversationId, result.Seq, result.Created);

        // Commit first, fan out second, and only when this call created the row (exactly-once effects).
        if (result.Created)
        {
            await _publisher.PublishMessageAsync(context.OrganizationId, message).ConfigureAwait(false);
            await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversationId).ConfigureAwait(false);
        }

        return new AppendMessageResult(OpStatus.Ok, message.Id, message.Seq, message.CreatedAt.ToUnixTimeMilliseconds());
    }
}
