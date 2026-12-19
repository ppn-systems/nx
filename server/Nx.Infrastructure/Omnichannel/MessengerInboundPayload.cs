// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Versioned JSON payload the Sidecar Messenger webhook writes into <c>omni_inbound_event.payload</c>.
/// Normalized shape only: the raw provider JSON (<c>object</c>, <c>entry</c>, <c>messaging</c>) is never stored.
/// </summary>
/// <param name="V">Payload schema version (<see cref="Version1"/>).</param>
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
    /// <summary>Payload schema version 1.</summary>
    public const int Version1 = 1;

    /// <summary><see cref="Kind"/> of a customer message.</summary>
    public const string KindMessage = "message";
}

/// <summary>
/// One attachment carried by <see cref="MessengerInboundPayload"/>.
/// </summary>
/// <param name="Type">Provider attachment type (for example <c>image</c>).</param>
/// <param name="Url">Time-limited provider CDN URL; a later Host/connector step must re-host it. Never logged.</param>
public sealed record MessengerInboundAttachment(string Type, string Url);
