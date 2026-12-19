// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using System.Text.Json.Serialization;

namespace Nx.Connector.Messenger.Graph;

internal sealed class GraphRecipient
{
    [JsonPropertyName("id")]
    public string Id { get; init; } = string.Empty;
}

internal sealed class GraphMessage
{
    [JsonPropertyName("text")]
    public string Text { get; init; } = string.Empty;

    /// <summary>Carries only <c>nx:&lt;jobId&gt;</c>, never message text.</summary>
    [JsonPropertyName("metadata")]
    public string Metadata { get; init; } = string.Empty;
}

internal sealed class GraphAttachmentPayload
{
    /// <summary>Always false: an uploaded file must not stay reusable on Meta.</summary>
    [JsonPropertyName("is_reusable")]
    public bool IsReusable { get; init; }
}

internal sealed class GraphAttachment
{
    [JsonPropertyName("type")]
    public string Type { get; init; } = "file";

    [JsonPropertyName("payload")]
    public GraphAttachmentPayload Payload { get; init; } = new();
}

internal sealed class GraphAttachmentMessage
{
    [JsonPropertyName("attachment")]
    public GraphAttachment Attachment { get; init; } = new();

    /// <summary>Carries only <c>nx:&lt;jobId&gt;</c>, never a file name or text.</summary>
    [JsonPropertyName("metadata")]
    public string Metadata { get; init; } = string.Empty;
}

internal sealed class GraphSendRequest
{
    [JsonPropertyName("recipient")]
    public GraphRecipient Recipient { get; init; } = new();

    [JsonPropertyName("messaging_type")]
    public string MessagingType { get; init; } = "RESPONSE";

    [JsonPropertyName("message")]
    public GraphMessage Message { get; init; } = new();
}

internal sealed class GraphSendResponse
{
    [JsonPropertyName("recipient_id")]
    public string? RecipientId { get; init; }

    [JsonPropertyName("message_id")]
    public string? MessageId { get; init; }
}

internal sealed class GraphErrorBody
{
    [JsonPropertyName("message")]
    public string? Message { get; init; }

    [JsonPropertyName("type")]
    public string? Type { get; init; }

    [JsonPropertyName("code")]
    public int Code { get; init; }

    [JsonPropertyName("error_subcode")]
    public int ErrorSubcode { get; init; }

    [JsonPropertyName("fbtrace_id")]
    public string? FbTraceId { get; init; }
}

internal sealed class GraphErrorResponse
{
    [JsonPropertyName("error")]
    public GraphErrorBody? Error { get; init; }
}
