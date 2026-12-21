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

    /// <summary>A backfilled non-text history entry; skipped because its content is unparsed provider JSON.</summary>
    SkippedHistory,
}

/// <summary>
/// Maps <see cref="ZaloMessageEvent"/> to the versioned inbound payload and enqueues it. Replays are expected
/// (the listener replays history) and are absorbed by the unique provider event key, not by memory.
/// </summary>
internal sealed class ZaloInboundMapper
{
    private readonly IInboundEventStore _inboundEvents;
    private readonly ZaloMediaRehoster? _media;
    private readonly ZaloAvatarRefresher? _avatars;
    private readonly ZaloContentShapeLog? _shapeLog;
    private readonly ZaloGroupDirectory? _groups;

    /// <param name="inboundEvents">Inbound event inbox store.</param>
    /// <param name="logger">Logger.</param>
    /// <param name="media">Re-hosts attachments; when <see langword="null"/> attachments keep their type but no object (placeholder).</param>
    /// <param name="avatars">Keeps contact avatars re-hosted; optional.</param>
    /// <param name="shapeLog">Names-only shape log of unclassified content; optional (default off).</param>
    /// <param name="groups">Cached group titles and member counts for group frames; optional (a group frame is then enqueued without them).</param>
    public ZaloInboundMapper(IInboundEventStore inboundEvents, ILogger logger, ZaloMediaRehoster? media = null, ZaloAvatarRefresher? avatars = null, ZaloContentShapeLog? shapeLog = null, ZaloGroupDirectory? groups = null)
    {
        ArgumentNullException.ThrowIfNull(inboundEvents);
        ArgumentNullException.ThrowIfNull(logger);
        _inboundEvents = inboundEvents;
        _media = media;
        _avatars = avatars;
        _shapeLog = shapeLog;
        _groups = groups;
    }

    /// <summary>Gets the idempotency key for a provider message.</summary>
    public static string ProviderEventKey(ZaloMessageEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        return "msg:" + message.MsgId;
    }

    /// <summary>
    /// Maps a message to its version 2 payload; <see langword="null"/> for skipped history entries. A group frame keeps the group id in
    /// <c>ThreadId</c> and the sender in <c>UidFrom</c>/<c>DisplayName</c>; <paramref name="group"/> supplies its title and member count. Never copies <c>RawJson</c>
    /// and never carries a provider URL: <paramref name="rehosted"/> holds the already re-hosted attachments (empty ids when re-hosting
    /// was skipped or failed).
    /// </summary>
    public static ZaloInboundPayload? ToPayload(ZaloMessageEvent message, IReadOnlyList<ZaloInboundAttachment>? rehosted = null, ZaloGroupMeta? group = null)
    {
        ArgumentNullException.ThrowIfNull(message);

        ZaloClassifiedContent classified = ZaloContentClassifier.Classify(message);
        if (classified.Kind == ZaloContentKind.SkippedHistory)
        {
            return null;
        }

        IReadOnlyList<ZaloInboundAttachment> attachments = rehosted ?? PlaceholderAttachments(classified.Attachments);

        _ = long.TryParse(message.TimestampMs, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp);
        return new ZaloInboundPayload(
            2,
            message.ThreadId ?? string.Empty,
            message.UidFrom ?? string.Empty,
            message.DisplayName ?? string.Empty,
            message.MsgId ?? string.Empty,
            message.CliMsgId ?? string.Empty,
            classified.MsgType,
            timestamp,
            message.IsSelf,
            classified.Text,
            attachments,
            IsGroup: ZaloThreadTypes.IsGroup(message.ThreadType),
            GroupName: group?.Name,
            GroupMemberCount: group?.MemberCount ?? 0);
    }

    private static List<ZaloInboundAttachment> PlaceholderAttachments(IReadOnlyList<ZaloAttachment> provided)
    {
        List<ZaloInboundAttachment> attachments = [];
        foreach (ZaloAttachment attachment in provided)
        {
            attachments.Add(new ZaloInboundAttachment(string.Empty, attachment.FileName ?? string.Empty, attachment.Type ?? string.Empty));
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
            ZaloThreadTypes.ForConversation(history.IsGroup),
            history.Timestamp.ToString(CultureInfo.InvariantCulture),
            new ZaloHistoryContent(history.Content ?? string.Empty),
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
        bool isGroup = ZaloThreadTypes.IsGroup(message.ThreadType);

        ZaloClassifiedContent classified = ZaloContentClassifier.Classify(message);
        _shapeLog?.Record(message, classified);
        if (classified.Kind == ZaloContentKind.SkippedHistory)
        {
            return InboundOutcome.SkippedHistory;
        }

        // Media work happens before the event insert; a duplicate insert may leave an orphan object, which is acceptable.
        IReadOnlyList<ZaloInboundAttachment>? rehosted = null;
        if (_media is not null && classified.Attachments is { Count: > 0 } provided)
        {
            List<ZaloInboundAttachment> stored = new(provided.Count);
            foreach (ZaloAttachment attachment in provided)
            {
                stored.Add(await _media.RehostAttachmentAsync(organizationId, attachment, ct).ConfigureAwait(false));
            }

            rehosted = stored;
        }

        // The group list is cached per account (never fetched per message); a missing session or directory enqueues without meta.
        ZaloGroupMeta? meta = isGroup && _groups is not null && session is not null
            ? await _groups.GetAsync(channelAccountId, message.ThreadId ?? string.Empty, session, ct).ConfigureAwait(false)
            : null;
        ZaloInboundPayload payload = ToPayload(message, rehosted, meta)!;

        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        bool created = await _inboundEvents
            .TryEnqueueInboundEventAsync(organizationId, channelAccountId, ProviderEventKey(message), json, ct)
            .ConfigureAwait(false);
        if (created)
        {
            if (!isGroup && _avatars is not null && session is not null && !message.IsSelf && !string.IsNullOrEmpty(message.ThreadId))
            {
                _ = _avatars.Enqueue(organizationId, channelAccountId, message.ThreadId, session);
            }

            if (isGroup && _avatars is not null && meta?.AvatarUrl is { Length: > 0 } groupAvatar && !string.IsNullOrEmpty(message.ThreadId))
            {
                _ = _avatars.EnqueueGroup(organizationId, channelAccountId, message.ThreadId, groupAvatar);
            }

            return InboundOutcome.Enqueued;
        }

        return InboundOutcome.Duplicate;
    }
}
