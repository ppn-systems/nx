// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Versioned JSON payload the Zalo connector writes into <c>omni_inbound_event.payload</c>.
/// <c>Nx.Host</c> parses the same shape; raw provider JSON is never included.
/// </summary>
/// <param name="V">Payload schema version 1 (provider attachment URLs) or 2 (re-hosted attachments, no provider URL).</param>
/// <param name="ThreadId">Provider thread (conversation) identifier.</param>
/// <param name="UidFrom">Provider uid of the sender.</param>
/// <param name="DisplayName">Sender display name as reported by the provider.</param>
/// <param name="MsgId">Provider message identifier.</param>
/// <param name="CliMsgId">Provider client message identifier.</param>
/// <param name="MsgType">Provider message type; kept even when the content is not text.</param>
/// <param name="TimestampMs">Provider timestamp in Unix milliseconds (0 when unknown).</param>
/// <param name="IsSelf">True when the message was sent by the connected account itself.</param>
/// <param name="Text">Message text; <see langword="null"/> when the content is not plain text.</param>
/// <param name="Attachments">Attachments: provider references in version 1, re-hosted objects in version 2.</param>
/// <param name="Kind">Version 3: <c>message</c> (or empty), <c>recall</c> or <c>reaction</c>.</param>
/// <param name="TargetMsgId">Version 3 recall and reaction: provider id of the target message.</param>
/// <param name="Reaction">Version 3 reaction: the <c>Reaction</c> contract value.</param>
/// <param name="IsGroup">The frame belongs to a group conversation (<paramref name="ThreadId"/> is the group id and <paramref name="UidFrom"/> the sender); omitted when false.</param>
/// <param name="GroupName">Group title from the connector's cached group list; <see langword="null"/> (omitted from the JSON, so a direct payload keeps its shape) when unknown.</param>
/// <param name="GroupMemberCount">Group member count from the same list; <c>0</c> when unknown.</param>
public sealed record ZaloInboundPayload(
    int V,
    string ThreadId,
    string UidFrom,
    string DisplayName,
    string MsgId,
    string CliMsgId,
    string MsgType,
    long TimestampMs,
    bool IsSelf,
    string? Text,
    IReadOnlyList<ZaloInboundAttachment> Attachments,
    string Kind = "",
    string TargetMsgId = "",
    int Reaction = 0,
    bool IsGroup = false,
    string? GroupName = null,
    int GroupMemberCount = 0)
{
    /// <summary><see cref="Kind"/> of a customer message (also the meaning of an empty kind and of versions 1 and 2).</summary>
    public const string KindMessage = "message";

    /// <summary><see cref="Kind"/> of a customer recall (undo) of <see cref="TargetMsgId"/> (version 3).</summary>
    public const string KindRecall = "recall";

    /// <summary><see cref="Kind"/> of a customer reaction to <see cref="TargetMsgId"/> (version 3); <see cref="Reaction"/> is the contract value.</summary>
    public const string KindReaction = "reaction";
}

/// <summary>
/// One attachment carried by <see cref="ZaloInboundPayload"/>. Version 1 carries <paramref name="Url"/> only; version 2 carries
/// <paramref name="ObjectId"/>, <paramref name="ContentType"/> and <paramref name="SizeBytes"/> and an empty (omitted) <paramref name="Url"/>.
/// </summary>
/// <param name="Url">Provider URL (version 1 only; always empty in version 2 because provider URLs carry tokens and expire).</param>
/// <param name="FileName">Provider file name.</param>
/// <param name="Type">Provider attachment type (for example <c>chat.photo</c>); kept even when re-hosting failed.</param>
/// <param name="ObjectId">Committed <c>OmniMedia</c> storage object (version 2), or <see cref="System.Guid.Empty"/> when re-hosting failed.</param>
/// <param name="ContentType">Sniffed MIME type of the stored object (version 2).</param>
/// <param name="SizeBytes">Stored size in bytes (version 2).</param>
public sealed record ZaloInboundAttachment(
    string Url,
    string FileName,
    string Type,
    System.Guid ObjectId = default,
    string ContentType = "",
    long SizeBytes = 0);
