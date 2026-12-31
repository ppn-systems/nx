// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// The one versioned JSON payload every connector (and the webhook that stages for a connector) writes into
/// <c>omni_inbound_event.payload</c>. Producers put all platform knowledge into these neutral fields, so <c>Nx.Host</c> applies
/// every platform the same way; raw provider JSON is never included.
/// </summary>
/// <param name="V">Payload schema version; only <see cref="CurrentVersion"/> is accepted.</param>
/// <param name="ThreadId">Provider thread (conversation) identifier.</param>
/// <param name="MessageId">Provider message identifier.</param>
/// <param name="ClientMessageId">Provider client message identifier, or empty.</param>
/// <param name="QuotedMessageId">Provider identifier of the quoted message, or empty.</param>
/// <param name="ContactName">Name of the contact of a direct thread, or empty when the provider gives none.</param>
/// <param name="TimestampMs">Provider timestamp in Unix milliseconds (0 when unknown).</param>
/// <param name="IsSelf">True when the message was sent by the connected account itself.</param>
/// <param name="Text">Message text; <see langword="null"/> when the content is not plain text. Never logged.</param>
/// <param name="Placeholder">Body stored when there is neither text nor a stored attachment: one of <c>MessagePlaceholders</c>.</param>
/// <param name="Attachments">Attachments of the message.</param>
/// <param name="IsGroup">The message belongs to a group conversation (<paramref name="ThreadId"/> is the group id).</param>
/// <param name="GroupName">Group title, or <see langword="null"/> when unknown.</param>
/// <param name="GroupMemberCount">Group member count, or 0 when unknown.</param>
/// <param name="SenderId">Groups only: provider user id of the sender.</param>
/// <param name="SenderName">Groups only: display name of the sender.</param>
/// <param name="Poll">The poll of a group the message is about, or <see langword="null"/>; <paramref name="Text"/> is then the question.</param>
/// <param name="Friend">
/// What the event tells about a friend request or friendship of a direct thread, or <see langword="null"/>. Only with it may
/// <paramref name="MessageId"/> be empty; <paramref name="Text"/> is then the greeting.
/// </param>
public sealed record InboundEventPayload(
    int V,
    string ThreadId,
    string MessageId,
    string ClientMessageId = "",
    string QuotedMessageId = "",
    string ContactName = "",
    long TimestampMs = 0,
    bool IsSelf = false,
    string? Text = null,
    string Placeholder = "",
    IReadOnlyList<InboundEventAttachment>? Attachments = null,
    bool IsGroup = false,
    string? GroupName = null,
    int GroupMemberCount = 0,
    string SenderId = "",
    string SenderName = "",
    InboundEventPoll? Poll = null,
    InboundEventFriend? Friend = null)
{
    /// <summary>The only accepted schema version; no older payload used this number, so an old row is dead-lettered instead of misread.</summary>
    public const int CurrentVersion = 4;
}

/// <summary>The poll an event of a group is about.</summary>
/// <param name="ProviderPollId">Provider poll id.</param>
/// <param name="Created">Whether the event creates the poll. Any other event carries no sender: that person would be a voter.</param>
public sealed record InboundEventPoll(long ProviderPollId, bool Created);

/// <summary>What an event tells about a friend request or friendship.</summary>
/// <param name="Kind">1 requested, 2 withdrawn, 3 rejected, 4 became friends, 5 no longer friends.</param>
/// <param name="Actor">Which side did it: 0 not told, 1 the person, 2 the connected account.</param>
/// <param name="ControlId">The provider's id of the event, or empty.</param>
public sealed record InboundEventFriend(int Kind, int Actor = 0, string ControlId = "");

/// <summary>One attachment carried by <see cref="InboundEventPayload"/>.</summary>
/// <param name="Type">Provider attachment type; kept even when re-hosting failed.</param>
/// <param name="FileName">File name of the attachment, or empty.</param>
/// <param name="ObjectId">Committed <c>OmniMedia</c> storage object, or <see cref="Guid.Empty"/> when there is none.</param>
/// <param name="ContentType">Sniffed MIME type of the stored object.</param>
/// <param name="SizeBytes">Stored size in bytes.</param>
/// <param name="SourceUrl">
/// Time-limited provider URL. It exists only while a row awaits media re-hosting (<see langword="null"/> and therefore omitted from
/// the JSON otherwise) and is never logged.
/// </param>
public sealed record InboundEventAttachment(
    string Type,
    string FileName = "",
    Guid ObjectId = default,
    string ContentType = "",
    long SizeBytes = 0,
    string? SourceUrl = null);
