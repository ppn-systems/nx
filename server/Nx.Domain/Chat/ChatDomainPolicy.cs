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

    /// <summary>Maximum character length of a personal conversation label name.</summary>
    public const int MaxLabelNameLength = 40;

    /// <summary>Maximum number of personal conversation labels per member.</summary>
    public const int MaxLabelsPerMember = 32;

    /// <summary>Maximum number of member ids accepted in one create-channel or add-members request (default; the owner may change it).</summary>
    public const int MaxMemberIdsPerRequest = 200;

    /// <summary>Maximum trimmed character length of a <c>SearchRoomMessages</c> query (default; the owner may change it).</summary>
    public const int MaxSearchQueryLength = 200;

    /// <summary>Maximum number of rooms one conversation label may be applied to in a single upsert (default; the owner may change it).</summary>
    public const int MaxRoomsPerLabel = 1_000;

    /// <summary>Maximum valid palette color index (<c>0..7</c>) for conversation labels.</summary>
    public const byte MaxLabelColorIndex = 7;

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

    /// <summary>Default <c>SearchRoomMessages</c> page size.</summary>
    public const int DefaultSearchLimit = 50;

    /// <summary>Maximum <c>SearchRoomMessages</c> page size.</summary>
    public const int MaxSearchLimit = 100;

    /// <summary>Time after creation during which a message author may recall their own message (constant; not yet organization-configurable).</summary>
    public static readonly TimeSpan AuthorRecallWindow = TimeSpan.FromHours(24);

    /// <summary>Returns <see langword="true"/> if an author recall at <paramref name="now"/> is still inside <see cref="AuthorRecallWindow"/>; a future <paramref name="createdAt"/> counts as inside.</summary>
    public static bool IsWithinAuthorRecallWindow(DateTimeOffset createdAt, DateTimeOffset now)
        => now - createdAt <= AuthorRecallWindow;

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

    /// <summary>Returns <see langword="true"/> if the message body (allowing empty body when an attachment is present) fits within <see cref="MaxMessageBodyUtf8Bytes"/>.</summary>
    public static bool IsValidMessagePayload(string? body, bool hasAttachment)
        => hasAttachment
            ? Encoding.UTF8.GetByteCount(body ?? string.Empty) <= MaxMessageBodyUtf8Bytes
            : IsValidMessageBody(body);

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

    /// <summary>Validates and trims a personal conversation label display name.</summary>
    public static bool TryNormalizeLabelName(string? raw, out string normalized)
    {
        string trimmed = (raw ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmed) || trimmed.Length > MaxLabelNameLength)
        {
            normalized = string.Empty;
            return false;
        }

        normalized = trimmed;
        return true;
    }

    /// <summary>Maximum character length of a board item title.</summary>
    public const int MaxBoardTitleLength = 120;

    /// <summary>Maximum character length of a board item body.</summary>
    public const int MaxBoardContentLength = 2_000;

    /// <summary>Clamps a conversation label palette color index to <c>0..7</c>.</summary>
    public static byte ClampLabelColorIndex(byte colorIndex)
        => Math.Min(colorIndex, MaxLabelColorIndex);

    /// <summary>Returns true when <paramref name="disappearingSeconds"/> is <c>0</c>, 1 day, 7 days, or 30 days.</summary>
    public static bool IsValidDisappearingSeconds(int disappearingSeconds)
        => disappearingSeconds is 0 or 86_400 or 604_800 or 2_592_000;

    /// <summary>Attempts to normalize and validate a room board note or reminder.</summary>
    public static bool TryNormalizeBoardItem(
        string? rawTitle,
        string? rawContent,
        out string title,
        out string content)
    {
        string trimmedTitle = (rawTitle ?? string.Empty).Trim();
        string trimmedContent = (rawContent ?? string.Empty).Trim();
        if (string.IsNullOrEmpty(trimmedTitle)
            || trimmedTitle.Length > MaxBoardTitleLength
            || trimmedContent.Length > MaxBoardContentLength)
        {
            title = string.Empty;
            content = string.Empty;
            return false;
        }

        title = trimmedTitle;
        content = trimmedContent;
        return true;
    }

    /// <summary>Filters out messages cleared by the member or past their disappearing-message expiration timestamp.</summary>
    public static IReadOnlyList<MessageRecord> FilterVisibleMessages(
        RoomMemberRecord membership,
        IReadOnlyList<MessageRecord> messages,
        DateTimeOffset nowUtc)
    {
        ArgumentNullException.ThrowIfNull(membership);
        ArgumentNullException.ThrowIfNull(messages);

        if (messages.Count == 0)
        {
            return messages;
        }

        List<MessageRecord>? filtered = null;
        for (int i = 0; i < messages.Count; i++)
        {
            MessageRecord m = messages[i];
            bool hiddenByClear = membership.ClearedBeforeSeq > 0 && m.RoomSeq <= membership.ClearedBeforeSeq;
            bool expired = m.ExpiresAt is { } exp && exp <= nowUtc;
            if (!hiddenByClear && !expired)
            {
                filtered?.Add(m);
                continue;
            }

            if (filtered is null)
            {
                filtered = new List<MessageRecord>(messages.Count);
                for (int j = 0; j < i; j++)
                {
                    filtered.Add(messages[j]);
                }
            }
        }

        return filtered ?? messages;
    }

    /// <summary>Computes disappearing message expiration timestamp from <paramref name="disappearingSeconds"/>.</summary>
    public static DateTimeOffset? ComputeExpiresAt(int disappearingSeconds, DateTimeOffset nowUtc)
        => disappearingSeconds > 0 ? nowUtc.AddSeconds(disappearingSeconds) : null;

    /// <summary>Derives <see cref="RoomPostPolicy"/> from <paramref name="memberPermissions"/>.</summary>
    public static RoomPostPolicy DerivePostPolicy(RoomMemberPermissions memberPermissions)
        => memberPermissions.HasFlag(RoomMemberPermissions.SendMessages)
            ? RoomPostPolicy.AllMembers
            : RoomPostPolicy.ModeratorsOnly;

    /// <summary>Converts wire mute timestamp (<c>0</c> = unmuted, <c>&lt; 0</c> = indefinite, <c>&gt; 0</c> = UTC ms) to domain <see cref="DateTimeOffset"/>; returns <see langword="false"/> above the representable range.</summary>
    public static bool TryFromWireMutedUntilUnixMs(long mutedUntilUnixMs, out DateTimeOffset? mutedUntil)
    {
        if (mutedUntilUnixMs < 0)
        {
            mutedUntil = DateTimeOffset.MaxValue;
            return true;
        }

        return Nx.Domain.Common.WireTimestamp.TryFromOptionalUnixMs(mutedUntilUnixMs, out mutedUntil);
    }

    /// <summary>Returns <see langword="true"/> when <paramref name="value"/> sets no bits outside <see cref="RoomMemberPermissions.All"/>.</summary>
    public static bool IsValidMemberPermissions(RoomMemberPermissions value)
        => (value & ~RoomMemberPermissions.All) == 0;

    /// <summary>Converts domain <see cref="DateTimeOffset"/> mute timestamp back to wire format.</summary>
    public static long ToWireMutedUntilUnixMs(DateTimeOffset? mutedUntil)
        => mutedUntil is null
            ? 0L
            : (mutedUntil.Value == DateTimeOffset.MaxValue ? -1L : mutedUntil.Value.ToUnixTimeMilliseconds());
}
