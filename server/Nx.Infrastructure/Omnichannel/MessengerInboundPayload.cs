// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Versioned JSON payload the Sidecar Messenger webhook writes into <c>omni_inbound_event.payload</c>.
/// Normalized shape only: the raw provider JSON (<c>object</c>, <c>entry</c>, <c>messaging</c>) is never stored.
/// </summary>
/// <param name="V">Payload schema version (<see cref="Version1"/> staged by the Sidecar, <see cref="Version2"/> after the connector re-hosted the attachment).</param>
/// <param name="PageId">Facebook Page id that received the message.</param>
/// <param name="Psid">Page-scoped id of the sender.</param>
/// <param name="Mid">Provider message id; also the idempotency key of the inbox row.</param>
/// <param name="TimestampMs">Provider timestamp in Unix milliseconds.</param>
/// <param name="Kind">Payload kind (<see cref="KindMessage"/>).</param>
/// <param name="Text">Message text; <see langword="null"/> when the message has none. Never logged.</param>
/// <param name="Attachments">Attachments as reported by the provider.</param>
/// <param name="ReplyToMid">Provider id of the quoted message, or empty.</param>
public sealed record MessengerInboundPayload(
    int V,
    string PageId,
    string Psid,
    string Mid,
    long TimestampMs,
    string Kind,
    string? Text,
    IReadOnlyList<MessengerInboundAttachment> Attachments,
    string ReplyToMid = "")
{
    /// <summary>Payload schema version 1: attachments still carry the time-limited provider URL.</summary>
    public const int Version1 = 1;

    /// <summary>Payload schema version 2: attachments are re-hosted (object id only) and no provider URL remains.</summary>
    public const int Version2 = 2;

    /// <summary><see cref="Kind"/> of a customer message.</summary>
    public const string KindMessage = "message";
}

/// <summary>
/// One attachment carried by <see cref="MessengerInboundPayload"/>.
/// </summary>
/// <param name="Type">Provider attachment type (for example <c>image</c>); kept even when re-hosting failed.</param>
/// <param name="Url">Time-limited provider CDN URL (version 1 only; <see langword="null"/> and therefore omitted from the JSON in version 2). Never logged.</param>
/// <param name="FileName">Generated file name of the stored object (version 2); Meta supplies none.</param>
/// <param name="ObjectId">Committed <c>OmniMedia</c> storage object (version 2), or <see cref="System.Guid.Empty"/> when re-hosting failed or was skipped.</param>
/// <param name="ContentType">Sniffed MIME type of the stored object (version 2).</param>
/// <param name="SizeBytes">Stored size in bytes (version 2).</param>
public sealed record MessengerInboundAttachment(
    string Type,
    string? Url,
    string FileName = "",
    System.Guid ObjectId = default,
    string ContentType = "",
    long SizeBytes = 0);
