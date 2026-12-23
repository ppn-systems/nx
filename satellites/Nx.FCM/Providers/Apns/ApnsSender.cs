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

namespace Nx.FCM.Providers.Apns;

/// <summary>Sends alert pushes to macOS devices through APNs token-based HTTP/2.</summary>
internal sealed class ApnsSender : IPushSender
{
    private readonly HttpClient _http;
    private readonly ApnsJwtProvider _jwt;
    private readonly string _topic;
    private readonly string _host;
    private readonly TimeProvider _timeProvider;

    public ApnsSender(HttpClient http, ApnsJwtProvider jwt, string bundleId, bool useSandbox, TimeProvider timeProvider)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bundleId);
        _http = http;
        _jwt = jwt;
        _topic = bundleId;
        _timeProvider = timeProvider;
        _host = useSandbox ? "api.sandbox.push.apple.com" : "api.push.apple.com";
    }

    public PushProvider Provider => PushProvider.Apns;

    public async Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct)
    {
        if (!IsHexToken(device.Token))
        {
            return new PushSendResult(PushDeviceOutcome.InvalidToken, 0, "malformed_token");
        }

        using HttpRequestMessage request = new(HttpMethod.Post, new Uri($"https://{_host}/3/device/{device.Token}"))
        {
            Version = HttpVersion.Version20,
            VersionPolicy = HttpVersionPolicy.RequestVersionOrHigher,
            Content = new ByteArrayContent(BuildBody(message)),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("bearer", _jwt.GetToken());
        _ = request.Headers.TryAddWithoutValidation("apns-topic", _topic);
        _ = request.Headers.TryAddWithoutValidation("apns-push-type", "alert");
        _ = request.Headers.TryAddWithoutValidation("apns-priority", "10");
        long expiration = (_timeProvider.GetUtcNow() + PushWorker.MaxJobAge).ToUnixTimeSeconds();
        _ = request.Headers.TryAddWithoutValidation("apns-expiration", expiration.ToString(CultureInfo.InvariantCulture));
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");

        using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            return PushSendResult.Accepted(status);
        }

        if (response.StatusCode == HttpStatusCode.Gone)
        {
            return new PushSendResult(PushDeviceOutcome.InvalidToken, status, "unregistered");
        }

        string reason = await ReadReasonAsync(response, ct).ConfigureAwait(false);
        if (status == 400 && reason == "BadDeviceToken")
        {
            return new PushSendResult(PushDeviceOutcome.InvalidToken, status, "bad_device_token");
        }

        if (status == 403 && reason is "ExpiredProviderToken" or "InvalidProviderToken")
        {
            _jwt.Invalidate();
            return new PushSendResult(PushDeviceOutcome.Retry, status, "auth_expired");
        }

        if (ProviderHttp.TransientOrNull(response) is { } transient)
        {
            return transient;
        }

        return new PushSendResult(PushDeviceOutcome.Rejected, status, $"http_{status}");
    }

    internal static byte[] BuildBody(PushMessage message)
    {
        ArrayBufferWriter<byte> buffer = new(384);
        using (Utf8JsonWriter json = new(buffer))
        {
            json.WriteStartObject();
            json.WriteStartObject("aps");
            json.WriteStartObject("alert");
            json.WriteString("title", message.Title);
            json.WriteString("body", message.Body);
            json.WriteEndObject();
            json.WriteString("sound", "default");
            json.WriteNumber("mutable-content", 1);
            json.WriteEndObject();
            foreach (System.Collections.Generic.KeyValuePair<string, string> pair in message.Data)
            {
                json.WriteString(pair.Key, pair.Value);
            }

            json.WriteEndObject();
        }

        return buffer.WrittenSpan.ToArray();
    }

    private static bool IsHexToken(string token)
    {
        if (token.Length is < 8 or > 200)
        {
            return false;
        }

        foreach (char c in token)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<string> ReadReasonAsync(HttpResponseMessage response, CancellationToken ct)
    {
        try
        {
            string body = await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using JsonDocument doc = JsonDocument.Parse(body);
            return doc.RootElement.TryGetProperty("reason", out JsonElement reason) ? reason.GetString() ?? string.Empty : string.Empty;
        }
        catch (JsonException)
        {
            return string.Empty;
        }
    }
}
