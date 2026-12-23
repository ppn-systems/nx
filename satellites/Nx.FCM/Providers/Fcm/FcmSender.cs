// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Buffers;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Push;
using Nx.FCM.Delivery;
using Nx.FCM.Payload;

namespace Nx.FCM.Providers.Fcm;

/// <summary>Sends FCM HTTP v1 messages for Android and iOS devices.</summary>
internal sealed class FcmSender : IPushSender
{
    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;
    private readonly Uri _endpoint;
    private readonly TimeProvider _timeProvider;

    public FcmSender(HttpClient http, IAccessTokenSource tokens, string projectId, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(projectId);
        _http = http;
        _tokens = tokens;
        _timeProvider = timeProvider;
        _endpoint = new Uri($"https://fcm.googleapis.com/v1/projects/{Uri.EscapeDataString(projectId)}/messages:send");
    }

    public PushProvider Provider => PushProvider.Fcm;

    public async Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct)
    {
        string bearer = await _tokens.GetTokenAsync(ct).ConfigureAwait(false);
        using HttpRequestMessage request = new(HttpMethod.Post, _endpoint)
        {
            Content = new ByteArrayContent(BuildBody(message, device, _timeProvider.GetUtcNow())),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            return PushSendResult.Accepted(status);
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            _tokens.Invalidate();
            return new PushSendResult(PushDeviceOutcome.Retry, status, "auth_expired");
        }

        if (ProviderHttp.TransientOrNull(response) is { } transient)
        {
            return transient;
        }

        string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        return IsDeadToken(body)
            ? new PushSendResult(PushDeviceOutcome.InvalidToken, status, "unregistered")
            : new PushSendResult(PushDeviceOutcome.Rejected, status, $"http_{status}");
    }

    internal static byte[] BuildBody(PushMessage message, PushDeviceRecord device, DateTimeOffset now)
    {
        ArrayBufferWriter<byte> buffer = new(512);
        using (Utf8JsonWriter json = new(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("message");
            json.WriteString("token", device.Token);

            json.WriteStartObject("notification");
            json.WriteString("title", message.Title);
            json.WriteString("body", message.Body);
            json.WriteEndObject();

            json.WriteStartObject("data");
            foreach (System.Collections.Generic.KeyValuePair<string, string> pair in message.Data)
            {
                json.WriteString(pair.Key, pair.Value);
            }

            json.WriteEndObject();

            if (device.Platform == PushPlatform.Android)
            {
                json.WriteStartObject("android");
                json.WriteString("priority", "high");
                json.WriteString("ttl", string.Create(CultureInfo.InvariantCulture, $"{(long)PushWorker.MaxJobAge.TotalSeconds}s"));
                json.WriteStartObject("notification");
                json.WriteString("channel_id", "nx_messages");
                json.WriteEndObject();
                json.WriteEndObject();
            }
            else
            {
                json.WriteStartObject("apns");
                json.WriteStartObject("headers");
                json.WriteString("apns-push-type", "alert");
                json.WriteString("apns-expiration", (now + PushWorker.MaxJobAge).ToUnixTimeSeconds().ToString(CultureInfo.InvariantCulture));
                json.WriteEndObject();
                json.WriteStartObject("payload");
                json.WriteStartObject("aps");
                json.WriteNumber("mutable-content", 1);
                json.WriteEndObject();
                json.WriteEndObject();
                json.WriteEndObject();
            }

            json.WriteEndObject();
            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    /// <summary>Only <c>UNREGISTERED</c> / <c>NOT_FOUND</c> mean a dead token; every other 4xx (e.g. INVALID_ARGUMENT) does not.</summary>
    internal static bool IsDeadToken(string responseBody)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(responseBody);
            if (!doc.RootElement.TryGetProperty("error", out JsonElement error))
            {
                return false;
            }

            if (error.TryGetProperty("status", out JsonElement status) && status.GetString() == "NOT_FOUND")
            {
                return true;
            }

            if (error.TryGetProperty("details", out JsonElement details) && details.ValueKind == JsonValueKind.Array)
            {
                foreach (JsonElement detail in details.EnumerateArray())
                {
                    if (detail.TryGetProperty("errorCode", out JsonElement code) && code.GetString() is "UNREGISTERED" or "NOT_FOUND")
                    {
                        return true;
                    }
                }
            }
        }
        catch (JsonException)
        {
            // Non-JSON error body: not a recognizable dead-token signal.
        }

        return false;
    }
}
