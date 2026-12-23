// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Globalization;
using System.Net;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Nx.Domain.Push;
using Nx.FCM.Delivery;
using Nx.FCM.Payload;

namespace Nx.FCM.Providers.Wns;

/// <summary>Sends toast notifications to Windows channel URIs through WNS.</summary>
internal sealed class WnsSender : IPushSender
{
    private readonly HttpClient _http;
    private readonly IAccessTokenSource _tokens;

    public WnsSender(HttpClient http, IAccessTokenSource tokens)
    {
        _http = http;
        _tokens = tokens;
    }

    public PushProvider Provider => PushProvider.Wns;

    public async Task<PushSendResult> SendAsync(PushMessage message, PushDeviceRecord device, CancellationToken ct)
    {
        // SSRF guard: the channel URI is client supplied; never contact anything but *.notify.windows.com over https.
        if (!WnsChannelUri.IsValid(device.Token))
        {
            return new PushSendResult(PushDeviceOutcome.InvalidToken, 0, "invalid_channel_uri");
        }

        string bearer = await _tokens.GetTokenAsync(ct).ConfigureAwait(false);
        using HttpRequestMessage request = new(HttpMethod.Post, device.Token)
        {
            Content = new StringContent(BuildToastXml(message), Encoding.UTF8, "text/xml"),
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", bearer);
        _ = request.Headers.TryAddWithoutValidation("X-WNS-Type", "wns/toast");
        _ = request.Headers.TryAddWithoutValidation("X-WNS-TTL", ((long)PushWorker.MaxJobAge.TotalSeconds).ToString(CultureInfo.InvariantCulture));

        using HttpResponseMessage response = await _http.SendAsync(request, ct).ConfigureAwait(false);
        int status = (int)response.StatusCode;
        if (response.IsSuccessStatusCode)
        {
            return PushSendResult.Accepted(status);
        }

        if (response.StatusCode is HttpStatusCode.NotFound or HttpStatusCode.Gone)
        {
            return new PushSendResult(PushDeviceOutcome.InvalidToken, status, "channel_expired");
        }

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            _tokens.Invalidate();
            return new PushSendResult(PushDeviceOutcome.Retry, status, "auth_expired");
        }

        if (status == 406)
        {
            return new PushSendResult(PushDeviceOutcome.Retry, status, "throttled");
        }

        return ProviderHttp.TransientOrNull(response) ?? new PushSendResult(PushDeviceOutcome.Rejected, status, $"http_{status}");
    }

    internal static string BuildToastXml(PushMessage message)
    {
        StringBuilder launch = new();
        foreach (System.Collections.Generic.KeyValuePair<string, string> pair in message.Data)
        {
            if (launch.Length > 0)
            {
                _ = launch.Append('&');
            }

            _ = launch.Append(pair.Key).Append('=').Append(Uri.EscapeDataString(pair.Value));
        }

        return $"<toast launch=\"{Escape(launch.ToString())}\"><visual><binding template=\"ToastGeneric\"><text>{Escape(message.Title)}</text><text>{Escape(message.Body)}</text></binding></visual></toast>";
    }

    private static string Escape(string value)
        => value.Replace("&", "&amp;", StringComparison.Ordinal)
            .Replace("<", "&lt;", StringComparison.Ordinal)
            .Replace(">", "&gt;", StringComparison.Ordinal)
            .Replace("\"", "&quot;", StringComparison.Ordinal);
}
