// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Connector.Messenger.Graph;

/// <summary>Result of one Graph Send API call.</summary>
/// <param name="Delivered">Meta accepted the message and returned a message id.</param>
/// <param name="MessageId">Graph <c>message_id</c> when delivered, otherwise empty.</param>
/// <param name="HttpStatus">HTTP status code of the response.</param>
/// <param name="ErrorCode">Graph error code, or 0 when the body carried none.</param>
/// <param name="ErrorSubcode">Graph error subcode, or 0.</param>
/// <param name="RegainAccessMinutes">Minutes until Meta stops throttling, from the usage header of a refusal; 0 when it named none.</param>
internal readonly record struct GraphSendResult(bool Delivered, string MessageId, int HttpStatus, int ErrorCode, int ErrorSubcode, int RegainAccessMinutes = 0);

/// <summary>Sends a text message or one file to a Facebook Page conversation through the Graph Send API.</summary>
internal interface IMessengerGraphClient
{
    /// <summary>Sends <paramref name="text"/> from <paramref name="pageId"/> to the user <paramref name="psid"/>.</summary>
    Task<GraphSendResult> SendTextAsync(string pageId, string pageAccessToken, string psid, string text, Guid jobId, CancellationToken ct);

    /// <summary>Sends <paramref name="text"/> as a reply that quotes the message <paramref name="replyToMessageId"/> (Meta's <c>mid</c>).</summary>
    Task<GraphSendResult> SendReplyAsync(string pageId, string pageAccessToken, string psid, string text, string replyToMessageId, Guid jobId, CancellationToken ct);

    /// <summary>
    /// Uploads <paramref name="bytes"/> and sends them as one attachment in a single multipart call. <paramref name="fileName"/> must be
    /// ASCII-only and <paramref name="contentType"/> the sniffed type; the file is never reusable on Meta.
    /// </summary>
    Task<GraphSendResult> SendAttachmentAsync(string pageId, string pageAccessToken, string psid, bool isImage, byte[] bytes, string fileName, string contentType, Guid jobId, CancellationToken ct);
}
