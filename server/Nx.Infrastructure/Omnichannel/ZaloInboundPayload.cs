// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Collections.Generic;

namespace Nx.Infrastructure.Omnichannel;

/// <summary>
/// Versioned JSON payload the Zalo connector writes into <c>omni_inbound_event.payload</c>.
/// <c>Nx.Host</c> parses the same shape; raw provider JSON is never included.
/// </summary>
/// <param name="V">Payload schema version (currently 1).</param>
/// <param name="ThreadId">Provider thread (conversation) identifier.</param>
/// <param name="UidFrom">Provider uid of the sender.</param>
/// <param name="DisplayName">Sender display name as reported by the provider.</param>
/// <param name="MsgId">Provider message identifier.</param>
/// <param name="CliMsgId">Provider client message identifier.</param>
/// <param name="MsgType">Provider message type; kept even when the content is not text.</param>
/// <param name="TimestampMs">Provider timestamp in Unix milliseconds (0 when unknown).</param>
/// <param name="IsSelf">True when the message was sent by the connected account itself.</param>
/// <param name="Text">Message text; <see langword="null"/> when the content is not plain text.</param>
/// <param name="Attachments">Provider attachment references (re-hosting happens in a later step).</param>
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
    IReadOnlyList<ZaloInboundAttachment> Attachments);

/// <summary>One provider attachment reference carried by <see cref="ZaloInboundPayload"/>.</summary>
/// <param name="Url">Provider URL.</param>
/// <param name="FileName">Provider file name.</param>
/// <param name="Type">Provider attachment type (for example <c>chat.photo</c>).</param>
public sealed record ZaloInboundAttachment(string Url, string FileName, string Type);
