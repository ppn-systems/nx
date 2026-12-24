// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nx.Sidecar.Serialization;

/// <summary>Minimal read model of a Meta Messenger webhook POST body; only the members the Sidecar copies are declared.</summary>
internal sealed record MessengerWebhookEnvelope(
    [property: JsonPropertyName("object")] string? Object,
    List<MessengerWebhookEntry>? Entry);

internal sealed record MessengerWebhookEntry(string? Id, List<MessengerWebhookEvent>? Messaging);

internal sealed record MessengerWebhookEvent(
    MessengerWebhookParty? Sender,
    MessengerWebhookParty? Recipient,
    long Timestamp,
    MessengerWebhookMessage? Message);

internal sealed record MessengerWebhookParty(string? Id);

internal sealed record MessengerWebhookMessage(
    string? Mid,
    string? Text,
    [property: JsonPropertyName("is_echo")] bool IsEcho,
    [property: JsonPropertyName("app_id")] JsonElement AppId,
    List<MessengerWebhookAttachment>? Attachments,
    [property: JsonPropertyName("reply_to")] MessengerWebhookReplyTo? ReplyTo);

internal sealed record MessengerWebhookAttachment(string? Type, MessengerWebhookAttachmentPayload? Payload);

internal sealed record MessengerWebhookAttachmentPayload(string? Url);

internal sealed record MessengerWebhookReplyTo(string? Mid);
