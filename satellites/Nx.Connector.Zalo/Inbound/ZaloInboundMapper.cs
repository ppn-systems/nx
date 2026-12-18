// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Zalo.Internal;
using Nx.Connector.Zalo.Media;
using Nx.Abstractions.Persistence.Omnichannel;
using Nx.Domain.Identifiers;
using Nx.Infrastructure.Omnichannel;
using Zalo.Net.Contracts;

namespace Nx.Connector.Zalo.Inbound;

/// <summary>What happened to one delivered provider message.</summary>
internal enum InboundOutcome
{
    Enqueued,
    Duplicate,
    DroppedGroup,
}

/// <summary>
/// Maps <see cref="ZaloMessageEvent"/> to the versioned inbound payload and enqueues it. Replays are expected
/// (the listener replays history) and are absorbed by the unique provider event key, not by memory.
/// </summary>
internal sealed class ZaloInboundMapper
{
    private readonly IInboundEventStore _inboundEvents;
    private readonly ILogger _logger;
    private readonly ZaloMediaRehoster? _media;
    private readonly ZaloAvatarRefresher? _avatars;
    private long _enqueued;
    private long _duplicates;
    private long _droppedGroups;

    /// <param name="inboundEvents">Inbound event inbox store.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="media">Re-hosts attachments; when <see langword="null"/> attachments keep their type but no object (placeholder).</param>
    /// <param name="avatars">Keeps contact avatars re-hosted; optional.</param>
    public ZaloInboundMapper(IInboundEventStore inboundEvents, ILogger logger, ZaloMediaRehoster? media = null, ZaloAvatarRefresher? avatars = null)
    {
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(logger);
        _inboundEvents = inboundEvents;
        _logger = logger;
        _media = media;
        _avatars = avatars;
    }

    public long Enqueued => Interlocked.Read(ref _enqueued);

    public long Duplicates => Interlocked.Read(ref _duplicates);

    public long DroppedGroups => Interlocked.Read(ref _droppedGroups);

    /// <summary>Gets the idempotency key for a provider message.</summary>
    public static string ProviderEventKey(ZaloMessageEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return "msg:" + message.MsgId;
    }

    /// <summary>
    /// Maps a message to its version 2 payload; <see langword="null"/> for group threads (not supported in v1). Never copies <c>RawJson</c>
    /// and never carries a provider URL: <paramref name="rehosted"/> holds the already re-hosted attachments (empty ids when re-hosting
    /// was skipped or failed).
    /// </summary>
    public static ZaloInboundPayload? ToPayload(ZaloMessageEvent message, IReadOnlyList<ZaloInboundAttachment>? rehosted = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.ThreadType == ZaloThreadType.Group)
        {
            return null;
        }

        IReadOnlyList<ZaloInboundAttachment> attachments = rehosted ?? PlaceholderAttachments(message);

        _ = long.TryParse(message.TimestampMs, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp);
        return new ZaloInboundPayload(
            2,
            message.ThreadId ?? string.Empty,
            message.UidFrom ?? string.Empty,
            message.DisplayName ?? string.Empty,
            message.MsgId ?? string.Empty,
            message.CliMsgId ?? string.Empty,
            message.MsgType ?? string.Empty,
            timestamp,
            message.IsSelf,
            message.Content as string,
            attachments);
    }

    private static List<ZaloInboundAttachment> PlaceholderAttachments(ZaloMessageEvent message)
    {
        List<ZaloInboundAttachment> attachments = [];
        if (message.Attachments is { } provided)
        {
            foreach (ZaloAttachment attachment in provided)
            {
                attachments.Add(new ZaloInboundAttachment(string.Empty, attachment.FileName ?? string.Empty, attachment.Type ?? string.Empty));
            }
        }

        return attachments;
    }

    /// <summary>Converts a backfilled history entry into the live event shape so it takes the same dedupe path.</summary>
    public static ZaloMessageEvent FromHistory(ZaloHistoryMessage history)
    {
        ArgumentNullException.ThrowIfNull(history);
        return new ZaloMessageEvent(
            history.MsgId,
            history.CliMsgId,
            history.MsgType,
            history.SenderId,
            string.Empty,
            history.SenderName,
            history.ThreadId,
            history.IsGroup ? ZaloThreadType.Group : ZaloThreadType.User,
            history.Timestamp.ToString(CultureInfo.InvariantCulture),
            history.Content,
            [],
            history.IsSelf,
            null,
            [],
            false);
    }

    /// <summary>Maps and enqueues one message for the given account.</summary>
    public async Task<InboundOutcome> HandleAsync(
        OrganizationId organizationId,
        Guid channelAccountId,
        ZaloMessageEvent message,
        CancellationToken ct,
        ZaloSession? session = null)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.ThreadType == ZaloThreadType.Group)
        {
            long dropped = Interlocked.Increment(ref _droppedGroups);
            _logger.GroupDropped(channelAccountId, dropped);
            return InboundOutcome.DroppedGroup;
        }

        // Media work happens before the event insert; a duplicate insert may leave an orphan object, which is acceptable.
        IReadOnlyList<ZaloInboundAttachment>? rehosted = null;
        if (_media is not null && message.Attachments is { Count: > 0 } provided)
        {
            List<ZaloInboundAttachment> stored = new(provided.Count);
            foreach (ZaloAttachment attachment in provided)
            {
                stored.Add(await _media.RehostAttachmentAsync(organizationId, attachment, ct).ConfigureAwait(false));
            }

            rehosted = stored;
        }

        ZaloInboundPayload payload = ToPayload(message, rehosted)!;

        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        bool created = await _inboundEvents
            .TryEnqueueInboundEventAsync(organizationId, channelAccountId, ProviderEventKey(message), json, ct)
            .ConfigureAwait(false);
        if (created)
        {
            _ = Interlocked.Increment(ref _enqueued);
            if (_avatars is not null && session is not null && !message.IsSelf && !string.IsNullOrEmpty(message.ThreadId))
            {
                _ = _avatars.Enqueue(organizationId, channelAccountId, message.ThreadId, session);
            }

            return InboundOutcome.Enqueued;
        }

        _ = Interlocked.Increment(ref _duplicates);
        return InboundOutcome.Duplicate;
    }
}
