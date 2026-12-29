// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Nx.Connector.Messenger.Internal;

namespace Nx.Connector.Messenger.Graph;

/// <summary>
/// Graph Send API client. The Page token travels only in the <c>Authorization</c> header, never in the URL;
/// no log line or exception message produced here contains the token, the request body or the response body.
/// </summary>
internal sealed class MessengerGraphClient : IMessengerGraphClient
{
    private const string UsageHeader = "X-Business-Use-Case-Usage";

    // Far above any pause the sender honours; only keeps a wild header value inside an int.
    private const int MaxStatedMinutes = 100_000;

    private readonly HttpClient _http;
    private readonly string _version;
    private readonly ILogger _logger;

    public MessengerGraphClient(HttpClient http, string version, ILogger logger)
    {
        ArgumentNullException.ThrowIfNull(http);
        ArgumentException.ThrowIfNullOrEmpty(version);
        ArgumentNullException.ThrowIfNull(logger);
        _http = http;
        _version = version;
        _logger = logger;
    }

    public Task<GraphSendResult> SendTextAsync(string pageId, string pageAccessToken, string psid, string text, Guid jobId, CancellationToken ct)
        => this.PostTextAsync(pageId, pageAccessToken, psid, text, null, jobId, ct);

    public Task<GraphSendResult> SendReplyAsync(string pageId, string pageAccessToken, string psid, string text, string replyToMessageId, Guid jobId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(replyToMessageId);
        return this.PostTextAsync(pageId, pageAccessToken, psid, text, new GraphReplyTo { MessageId = replyToMessageId }, jobId, ct);
    }

    private async Task<GraphSendResult> PostTextAsync(string pageId, string pageAccessToken, string psid, string text, GraphReplyTo? replyTo, Guid jobId, CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(pageAccessToken);
        if (!IsDigits(pageId))
        {
            throw new ArgumentException("The page id must be digits only.", nameof(pageId));
        }

        GraphSendRequest payload = new()
        {
            Recipient = new GraphRecipient { Id = psid },
            Message = new GraphMessage { Text = text, Metadata = "nx:" + jobId.ToString("D") },
            ReplyTo = replyTo,
        };
        string json = JsonSerializer.Serialize(payload, MessengerGraphJsonContext.Default.GraphSendRequest);

        using HttpRequestMessage request = new(HttpMethod.Post, _version + "/" + pageId + "/messages")
        {
            Content = new StringContent(json, Encoding.UTF8, "application/json"),
        };
        return await this.PostAsync(request, pageAccessToken, ct).ConfigureAwait(false);
    }

    public async Task<GraphSendResult> SendAttachmentAsync(
        string pageId,
        string pageAccessToken,
        string psid,
        bool isImage,
        byte[] bytes,
        string fileName,
        string contentType,
        Guid jobId,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrEmpty(pageAccessToken);
        ArgumentNullException.ThrowIfNull(bytes);
        if (!IsDigits(pageId))
        {
            throw new ArgumentException("The page id must be digits only.", nameof(pageId));
        }

        GraphAttachmentMessage message = new()
        {
            Attachment = new GraphAttachment { Type = isImage ? "image" : "file" },
            Metadata = "nx:" + jobId.ToString("D"),
        };
        using StringContent recipient = new(JsonSerializer.Serialize(new GraphRecipient { Id = psid }, MessengerGraphJsonContext.Default.GraphRecipient), Encoding.UTF8);
        using StringContent messagingType = new("RESPONSE", Encoding.UTF8);
        using StringContent messagePart = new(JsonSerializer.Serialize(message, MessengerGraphJsonContext.Default.GraphAttachmentMessage), Encoding.UTF8);
        using ByteArrayContent file = new(bytes);
        file.Headers.ContentType = MediaTypeHeaderValue.Parse(contentType);
        using MultipartFormDataContent form = [];
        form.Add(recipient, "recipient");
        form.Add(messagingType, "messaging_type");
        form.Add(messagePart, "message");
        form.Add(file, "filedata", fileName);

        using HttpRequestMessage request = new(HttpMethod.Post, _version + "/" + pageId + "/messages") { Content = form };
        return await this.PostAsync(request, pageAccessToken, ct).ConfigureAwait(false);
    }

    // One response path for text and attachment calls so the two cannot drift.
    private async Task<GraphSendResult> PostAsync(HttpRequestMessage request, string pageAccessToken, CancellationToken ct)
    {
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", pageAccessToken);

        // Absolute from the start: HttpClient keeps this instance, and a followed redirect replaces it.
        Uri target = new(_http.BaseAddress!, request.RequestUri!);
        request.RequestUri = target;

        HttpResponseMessage answer;
        try
        {
            answer = await _http.SendAsync(request, HttpCompletionOption.ResponseContentRead, ct).ConfigureAwait(false);
        }
        catch (HttpRequestException ex) when (!ReferenceEquals(request.RequestUri, target))
        {
            // The message had already been written when the redirect came, so this fault cannot say that nothing was sent.
            throw new HttpRequestException(HttpRequestError.Unknown, "A redirected request failed.", ex);
        }

        using HttpResponseMessage response = answer;
        int status = (int)response.StatusCode;
        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);

        if (response.IsSuccessStatusCode)
        {
            GraphSendResponse? ok = TryParse(body, MessengerGraphJsonContext.Default.GraphSendResponse);
            if (ok?.MessageId is { Length: > 0 } messageId)
            {
                return new GraphSendResult(true, messageId, status, 0, 0);
            }

            // 2xx without a message id: the page may have accepted it; report an unmapped, unknown outcome.
            _logger.GraphRejected(status, 0, 0);
            return new GraphSendResult(false, string.Empty, status, 0, 0);
        }

        GraphErrorBody? error = TryParse(body, MessengerGraphJsonContext.Default.GraphErrorResponse)?.Error;
        int code = error?.Code ?? 0;
        int subcode = error?.ErrorSubcode ?? 0;
        _logger.GraphRejected(status, code, subcode);
        int minutes = RegainAccessMinutes(response);
        if (minutes > 0)
        {
            _logger.GraphUsageWait(minutes);
        }

        return new GraphSendResult(false, string.Empty, status, code, subcode, minutes);
    }

    // The header is outside input: {"<business id>":[{"estimated_time_to_regain_access":<minutes>, ...}]}. The longest wait
    // of all entries counts; anything else, a broken header included, is 0.
    private static int RegainAccessMinutes(HttpResponseMessage response)
    {
        if (!response.Headers.TryGetValues(UsageHeader, out IEnumerable<string>? values))
        {
            return 0;
        }

        double longest = 0;
        foreach (string value in values)
        {
            Dictionary<string, List<GraphUsageEntry>>? usage = TryParse(value, MessengerGraphJsonContext.Default.DictionaryStringListGraphUsageEntry);
            if (usage is null)
            {
                continue;
            }

            foreach (List<GraphUsageEntry>? entries in usage.Values)
            {
                foreach (GraphUsageEntry? entry in entries ?? [])
                {
                    longest = Math.Max(longest, entry?.EstimatedMinutesToRegainAccess ?? 0);
                }
            }
        }

        return (int)Math.Ceiling(Math.Min(longest, MaxStatedMinutes));
    }

    private static T? TryParse<T>(string body, System.Text.Json.Serialization.Metadata.JsonTypeInfo<T> info)
        where T : class
    {
        if (string.IsNullOrWhiteSpace(body))
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize(body, info);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool IsDigits(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return false;
        }

        foreach (char c in value)
        {
            if (c is < '0' or > '9')
            {
                return false;
            }
        }

        return true;
    }
}
