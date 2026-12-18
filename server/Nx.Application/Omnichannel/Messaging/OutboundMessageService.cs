// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Abstractions.Context;
using Nx.Abstractions.Omnichannel;
using Nx.Abstractions.Persistence;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Application.Omnichannel.Routing;
using Nx.Contracts.Common;
using Nx.Domain.Identity;
using Nx.Contracts.Omnichannel;
using Nx.Contracts.Storage;
using Nx.Domain.Omnichannel;
using Nx.Domain.Storage;

namespace Nx.Application.Omnichannel.Messaging;

/// <summary>Omnichannel outbound message service: agent replies and internal notes. Permissions are re-checked for every operation.</summary>
public sealed class OutboundMessageService : IOutboundMessageService
{
    private const int MaxBodyLength = 4000;

    private readonly IConversationStore _conversations;
    private readonly IMessageStore _messages;
    private readonly IOutboundMessageStore _outbound;
    private readonly IMediaObjectStore _media;
    private readonly IChannelAccountStore _accounts;
    private readonly IOmniRoutingStore? _routing;
    private readonly CallerAccessGuard _guard;
    private readonly ConversationEventPublisher _publisher;
    private readonly ILogger _logger;

    /// <summary>Initializes a new <see cref="OutboundMessageService"/>.</summary>
    public OutboundMessageService(
        IConversationStore conversations,
        IMessageStore messages,
        IOutboundMessageStore outbound,
        IMediaObjectStore media,
        IChannelAccountStore accounts,
        IOmniRoutingStore? routing,
        CallerAccessGuard guard,
        ConversationEventPublisher publisher,
        ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(conversations);
        ArgumentNullException.ThrowIfNull(messages);
        ArgumentNullException.ThrowIfNull(outbound);
        ArgumentNullException.ThrowIfNull(media);
        ArgumentNullException.ThrowIfNull(accounts);
        ArgumentNullException.ThrowIfNull(guard);
        ArgumentNullException.ThrowIfNull(publisher);
        ArgumentNullException.ThrowIfNull(logger);

        _conversations = conversations;
        _messages = messages;
        _outbound = outbound;
        _media = media;
        _accounts = accounts;
        _routing = routing;
        _guard = guard;
        _publisher = publisher;
        _logger = logger;
    }

    /// <inheritdoc />
    public async Task<OmniAppendMessageResult> SendReplyAsync(
        RequestContext context,
        SendOmniReplyCommand command,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(command);

        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelConversationHandle, ct).ConfigureAwait(false);
        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string body = command.Body?.Trim() ?? string.Empty;
        bool hasAttachment = command.AttachmentObjectId != Guid.Empty;
        if (command.ConversationId == Guid.Empty
            || command.ClientMessageId == Guid.Empty
            || body.Length > MaxBodyLength
            || (body.Length == 0 && !hasAttachment)
            || (hasAttachment && command.QuotedMessageId != Guid.Empty))
        {
            return Failed(OpStatus.Invalid);
        }

        // Only an image the organization already holds (an agent upload or re-hosted provider media) may be sent; an
        // object of another organization is invisible to the tenant-scoped lookup and therefore invalid.
        OmniAttachment? attachment = null;
        if (hasAttachment)
        {
            attachment = await this.ResolveOutboundImageAsync(context, command.AttachmentObjectId, ct).ConfigureAwait(false);
            if (attachment is null)
            {
                return Failed(OpStatus.Invalid);
            }
        }

        OmniConversationRecord? conversation = await _conversations
            .GetConversationAsync(context.OrganizationId, command.ConversationId, ct)
            .ConfigureAwait(false);
        if (conversation is null || !await _guard.CanSeeAsync(context, conversation, ct).ConfigureAwait(false))
        {
            return Failed(OpStatus.NotFound);
        }

        Guid? quotedMessageId = null;
        if (command.QuotedMessageId != Guid.Empty)
        {
            // A quote must target a delivered, non-recalled, non-note message of the same conversation that the provider can address.
            OmniMessageRecord? quoted = await _messages
                .GetMessageAsync(context.OrganizationId, command.QuotedMessageId, ct)
                .ConfigureAwait(false);
            if (quoted is null || !MessageActionService.IsQuotable(quoted, conversation.Id))
            {
                return Failed(OpStatus.Invalid);
            }

            quotedMessageId = quoted.Id;
        }

        if (!CallerAccessGuard.IsAssignee(conversation, context) && !CallerAccessGuard.HasAssign(context))
        {
            // Self-claim inbox: the first agent who replies to an unassigned conversation becomes its assignee.
            bool firstReplier = conversation.AssigneeMemberIds.Count == 0
                && await _guard.IsFirstReplierClaimEnabledAsync(context, conversation, ct).ConfigureAwait(false);
            if (!firstReplier)
            {
                return Failed(OpStatus.Forbidden);
            }

            OpStatus claimed = await OmniClaim
                .TryClaimAsync(_conversations, _routing!, context.OrganizationId, conversation, context.MemberId, ct)
                .ConfigureAwait(false);
            if (claimed != OpStatus.Ok)
            {
                return Failed(claimed == OpStatus.Conflict ? OpStatus.Forbidden : claimed);
            }

            await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversation.Id, ct).ConfigureAwait(false);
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
            return Failed(OpStatus.Unavailable);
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
                ct)
            .ConfigureAwait(false);
        return await this.FinishAppendAsync(context, conversation.Id, appended, ct).ConfigureAwait(false);
    }

    /// <inheritdoc />
    public async Task<OmniAppendMessageResult> AddInternalNoteAsync(
        RequestContext context,
        Guid conversationId,
        Guid clientMessageId,
        string body,
        CancellationToken ct = default)
    {
        OpStatus gate = await _guard.GateAsync(context, Permissions.OmnichannelNoteWrite, ct).ConfigureAwait(false);
        if (gate == OpStatus.Ok && !context.Permissions.HasPermission(Permissions.OmnichannelConversationRead))
        {
            gate = OpStatus.Forbidden;
        }

        if (gate != OpStatus.Ok)
        {
            return Failed(gate);
        }

        string trimmed = body?.Trim() ?? string.Empty;
        if (conversationId == Guid.Empty || clientMessageId == Guid.Empty || trimmed.Length is 0 or > MaxBodyLength)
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
        return await this.FinishAppendAsync(context, conversationId, appended, ct).ConfigureAwait(false);
    }

    private async Task<OmniAttachment?> ResolveOutboundImageAsync(RequestContext context, Guid objectId, CancellationToken ct)
    {
        StorageObjectRecord? stored = await _media.GetMediaObjectAsync(context.OrganizationId, objectId, ct).ConfigureAwait(false);
        bool usable = stored is { Status: StorageObjectStatus.Committed }
            && stored.ContentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase)
            && (stored.Purpose == StorageObjectPurpose.OmniMedia
                || (stored.Purpose == StorageObjectPurpose.ChatAttachment && stored.RoomId is null));
        return usable ? new OmniAttachment(objectId, stored!.OriginalFileName, stored.ContentType, stored.SizeBytes) : null;
    }

    private static OmniAppendMessageResult Failed(OpStatus status) => new(status, Guid.Empty, 0, 0);

    private async Task<OmniAppendMessageResult> FinishAppendAsync(
        RequestContext context,
        Guid conversationId,
        AppendOutboundResult? appended,
        CancellationToken ct)
    {
        if (appended is not { } result)
        {
            return Failed(OpStatus.NotFound);
        }

        OmniMessageRecord? message = await _messages
            .GetMessageBySeqAsync(context.OrganizationId, conversationId, result.Seq, ct)
            .ConfigureAwait(false);
        if (message is null)
        {
            return Failed(OpStatus.Fault);
        }

        _logger.ReplyQueued(context.OrganizationId.Value, conversationId, result.Seq, result.Created);

        // Commit first, fan out second, and only when this call created the row (exactly-once effects).
        if (result.Created)
        {
            await _publisher.PublishMessageAsync(context.OrganizationId, message, ct).ConfigureAwait(false);
            await _publisher.PublishConversationChangedAsync(context.OrganizationId, conversationId, ct).ConfigureAwait(false);
        }

        return new OmniAppendMessageResult(OpStatus.Ok, message.Id, message.Seq, message.CreatedAt.ToUnixTimeMilliseconds());
    }
}
