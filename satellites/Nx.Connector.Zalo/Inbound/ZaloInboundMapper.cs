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
using Nx.Abstractions.Persistence;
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
    private readonly IOmnichannelStore _store;
    private readonly ILogger _logger;
    private long _enqueued;
    private long _duplicates;
    private long _droppedGroups;

    public ZaloInboundMapper(IOmnichannelStore store, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(logger);
        _store = store;
        _logger = logger;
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

    /// <summary>Maps a message to its payload; <see langword="null"/> for group threads (not supported in v1). Never copies <c>RawJson</c>.</summary>
    public static ZaloInboundPayload? ToPayload(ZaloMessageEvent message)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (message.ThreadType == ZaloThreadType.Group)
        {
            return null;
        }

        List<ZaloInboundAttachment> attachments = [];
        if (message.Attachments is { } provided)
        {
            foreach (ZaloAttachment attachment in provided)
            {
                attachments.Add(new ZaloInboundAttachment(attachment.Url ?? string.Empty, attachment.FileName ?? string.Empty, attachment.Type ?? string.Empty));
            }
        }

        _ = long.TryParse(message.TimestampMs, NumberStyles.None, CultureInfo.InvariantCulture, out long timestamp);
        return new ZaloInboundPayload(
            1,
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
        CancellationToken ct)
    {
        ZaloInboundPayload? payload = ToPayload(message);
        if (payload is null)
        {
            long dropped = Interlocked.Increment(ref _droppedGroups);
            _logger.GroupDropped(channelAccountId, dropped);
            return InboundOutcome.DroppedGroup;
        }

        string json = JsonSerializer.Serialize(payload, OmnichannelPayloadJsonContext.Default.ZaloInboundPayload);
        bool created = await _store
            .TryEnqueueInboundEventAsync(organizationId, channelAccountId, ProviderEventKey(message), json, ct)
            .ConfigureAwait(false);
        if (created)
        {
            _ = Interlocked.Increment(ref _enqueued);
            return InboundOutcome.Enqueued;
        }

        _ = Interlocked.Increment(ref _duplicates);
        return InboundOutcome.Duplicate;
    }
}
