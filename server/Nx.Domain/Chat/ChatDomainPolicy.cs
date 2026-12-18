// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System;
using System.Collections.Generic;
using System.Text;
using Nx.Contracts.Chat;
using Nx.Contracts.Common;
using Nx.Domain.Identifiers;

namespace Nx.Domain.Chat;

/// <summary>
/// Pure domain invariants, limits, canonical DM ordering, and redaction policies for internal chat.
/// </summary>
public static class ChatDomainPolicy
{
    /// <summary>Maximum UTF-8 byte length of a message body (8 KB).</summary>
    public const int MaxMessageBodyUtf8Bytes = 8_192;

    /// <summary>Maximum character length of a channel name.</summary>
    public const int MaxRoomNameLength = 120;

    /// <summary>Maximum character length of a channel topic.</summary>
    public const int MaxRoomTopicLength = 500;

    /// <summary>Maximum number of structured direct mentions per message.</summary>
    public const int MaxMentionsPerMessage = 50;

    /// <summary>Member count threshold above which <c>@all</c> requires moderator/owner privileges.</summary>
    public const int LargeChannelMemberThreshold = 500;

    /// <summary>Default <c>SyncRoom</c> page size.</summary>
    public const int DefaultSyncLimit = 200;

    /// <summary>Maximum <c>SyncRoom</c> page size.</summary>
    public const int MaxSyncLimit = 500;

    /// <summary>Default <c>GetRoomHistory</c> page size.</summary>
    public const int DefaultHistoryLimit = 50;

    /// <summary>Maximum <c>GetRoomHistory</c> page size.</summary>
    public const int MaxHistoryLimit = 200;

    /// <summary>Returns canonical UUID byte ordering for a 1-1 direct-room member pair.</summary>
    public static (MemberId Low, MemberId High) OrderDirectPairCanonical(MemberId first, MemberId second)
    {
        Span<byte> bytesA = stackalloc byte[16];
        Span<byte> bytesB = stackalloc byte[16];
        _ = first.Value.TryWriteBytes(bytesA, bigEndian: true, out _);
        _ = second.Value.TryWriteBytes(bytesB, bigEndian: true, out _);
        return bytesA.SequenceCompareTo(bytesB) <= 0 ? (first, second) : (second, first);
    }

    /// <summary>Returns <see langword="true"/> if <paramref name="body"/> is non-whitespace and within <see cref="MaxMessageBodyUtf8Bytes"/>.</summary>
    public static bool IsValidMessageBody(string? body)
        => !string.IsNullOrWhiteSpace(body) && Encoding.UTF8.GetByteCount(body) <= MaxMessageBodyUtf8Bytes;

    /// <summary>Attempts to normalize and validate channel name and topic strings.</summary>
    public static bool TryNormalizeChannelMetadata(
        string? rawName,
        string? rawTopic,
        out string name,
        out string? topic)
    {
        string trimmedName = (rawName ?? string.Empty).Trim();
        string trimmedTopic = (rawTopic ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedName)
            || trimmedName.Length > MaxRoomNameLength
            || trimmedTopic.Length > MaxRoomTopicLength)
        {
            name = string.Empty;
            topic = null;
            return false;
        }

        name = trimmedName;
        topic = string.IsNullOrEmpty(trimmedTopic) ? null : trimmedTopic;
        return true;
    }

    /// <summary>
    /// Resolves the non-member error status without leaking private channel existence (<see cref="OpStatus.NotFound"/>).
    /// </summary>
    public static OpStatus ResolveNonMemberStatus(RoomKind roomKind)
        => roomKind == RoomKind.PublicChannel ? OpStatus.Forbidden : OpStatus.NotFound;

    /// <summary>Clamps requested page limit to <c>1..maxLimit</c> using <paramref name="defaultLimit"/> when non-positive.</summary>
    public static int ClampPageLimit(int requested, int defaultLimit, int maxLimit)
        => requested <= 0 ? defaultLimit : Math.Min(requested, maxLimit);

    /// <summary>Redacts message body and mention metadata on recalled messages before serialization.</summary>
    public static IReadOnlyList<MessageRecord> SanitizeRecalledMessages(IReadOnlyList<MessageRecord> messages)
    {
        ArgumentNullException.ThrowIfNull(messages);

        bool needsSanitize = false;
        for (int i = 0; i < messages.Count; i++)
        {
            if (messages[i].RecalledAt is not null && messages[i].Body is not null)
            {
                needsSanitize = true;
                break;
            }
        }

        if (!needsSanitize)
        {
            return messages;
        }

        MessageRecord[] sanitized = new MessageRecord[messages.Count];
        for (int i = 0; i < messages.Count; i++)
        {
            MessageRecord m = messages[i];
            sanitized[i] = m.RecalledAt is not null && m.Body is not null
                ? m with { Body = null, MentionIds = [] }
                : m;
        }

        return sanitized;
    }
}
