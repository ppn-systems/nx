// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;

namespace Nx.Satellites.Http;

/// <summary>
/// Downloads provider media with an SSRF guard: HTTPS only, host must end with a caller-supplied allowlisted suffix on every redirect hop,
/// every resolved address must be public, the body is streamed under a hard size cap and the whole request has a timeout.
/// Redirects are followed manually so each hop is validated; the production handler also re-validates the address at connect time.
/// </summary>
public sealed class GuardedMediaDownloader : IDisposable
{
    private const int MaxRedirects = 3;

    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _hostSuffixes;
    private readonly long _maxBytes;
    private readonly TimeSpan _timeout;
    private readonly ContentTypeSniffer _sniffer;
    private readonly Func<string, CancellationToken, Task<IPAddress[]>> _resolver;

    /// <summary>Initializes a new instance of the <see cref="GuardedMediaDownloader"/> class.</summary>
    /// <param name="hostSuffixes">Allowed host suffixes, matched on a label boundary at every hop.</param>
    /// <param name="maxBytes">Maximum body size.</param>
    /// <param name="timeout">Whole-request timeout.</param>
    /// <param name="sniffer">Maps downloaded bytes to a content type.</param>
    /// <param name="handler">Optional handler (tests); the guarded handler is used when null.</param>
    /// <param name="resolver">Optional DNS resolver (tests).</param>
    public GuardedMediaDownloader(
        IReadOnlyList<string> hostSuffixes,
        long maxBytes,
        TimeSpan timeout,
        ContentTypeSniffer sniffer,
        HttpMessageHandler? handler = null,
        Func<string, CancellationToken, Task<IPAddress[]>>? resolver = null)
    {
        ArgumentNullException.ThrowIfNull(hostSuffixes);
        ArgumentNullException.ThrowIfNull(sniffer);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(maxBytes, 0);
        _sniffer = sniffer;
        _hostSuffixes = hostSuffixes;
        _maxBytes = maxBytes;
        _timeout = timeout;
        _resolver = resolver ?? ResolveAsync;
#pragma warning disable CA2000 // The HttpClient owns the handler (disposeHandler: true).
        _http = new HttpClient(handler ?? CreateGuardedHandler(), disposeHandler: true) { Timeout = Timeout.InfiniteTimeSpan };
#pragma warning restore CA2000
    }

    /// <summary>Gets the maximum body size accepted.</summary>
    public long MaxBytes => _maxBytes;

    /// <summary>Downloads <paramref name="url"/> within the guard; never throws for provider-side failures.</summary>
    /// <param name="url">The absolute HTTPS URL.</param>
    /// <param name="ct">Cancellation token.</param>
    /// <returns>The bytes or a failure code.</returns>
    public async Task<MediaDownloadResult> DownloadAsync(string url, CancellationToken ct)
    {
        using CancellationTokenSource timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_timeout);
        try
        {
            return await this.FollowAsync(url, timeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return MediaDownloadResult.Fail(MediaDownloadFailure.Timeout);
        }
        catch (Exception ex) when (IsBlocked(ex))
        {
            return MediaDownloadResult.Fail(MediaDownloadFailure.PrivateAddress);
        }
        catch (Exception ex) when (ex is HttpRequestException or IOException or SocketException)
        {
            return MediaDownloadResult.Fail(MediaDownloadFailure.Transport);
        }
    }

    /// <summary>
    /// Returns whether an address must never be fetched: every IANA special-purpose range. IPv4: 0/8, 10/8, 100.64/10, 127/8,
    /// 169.254/16, 172.16/12, 192.0.0/24, 192.0.2/24, 192.168/16, 198.18/15, 198.51.100/24, 203.0.113/24, 224/4, 240/4 (including
    /// 255.255.255.255). IPv6: ::/128, ::1, IPv4-mapped (checked as IPv4), IPv4-compatible, 64:ff9b::/96, fc00::/7, fe80::/10,
    /// ff00::/8, 2001:db8::/32.
    /// </summary>
    /// <param name="address">The address to test.</param>
    /// <returns><see langword="true"/> when the address is forbidden.</returns>
    public static bool IsForbiddenAddress(IPAddress address)
    {
        ArgumentNullException.ThrowIfNull(address);
        if (address.IsIPv4MappedToIPv6)
        {
            address = address.MapToIPv4();
        }

        byte[] b = address.GetAddressBytes();
        if (b.Length == 16)
        {
            bool zeroPrefix96 = true;
            for (int i = 0; i < 12; i++)
            {
                zeroPrefix96 &= b[i] == 0;
            }

            return zeroPrefix96 // ::/128, ::1 and the deprecated IPv4-compatible ::a.b.c.d
                || (b[0] == 0x00 && b[1] == 0x64 && b[2] == 0xFF && b[3] == 0x9B && IsZero(b, 4, 8)) // 64:ff9b::/96
                || (b[0] & 0xFE) == 0xFC // fc00::/7
                || (b[0] == 0xFE && (b[1] & 0xC0) == 0x80) // fe80::/10
                || b[0] == 0xFF // ff00::/8
                || (b[0] == 0x20 && b[1] == 0x01 && b[2] == 0x0D && b[3] == 0xB8); // 2001:db8::/32
        }

        return b[0] == 0
            || b[0] == 10
            || (b[0] == 100 && (b[1] & 0xC0) == 64)
            || b[0] == 127
            || (b[0] == 169 && b[1] == 254)
            || (b[0] == 172 && (b[1] & 0xF0) == 16)
            || (b[0] == 192 && b[1] == 0 && b[2] is 0 or 2)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 198 && (b[1] & 0xFE) == 18)
            || (b[0] == 198 && b[1] == 51 && b[2] == 100)
            || (b[0] == 203 && b[1] == 0 && b[2] == 113)
            || b[0] >= 224;
    }

    /// <summary>Returns whether <paramref name="host"/> equals or is a subdomain of one of <paramref name="suffixes"/>.</summary>
    /// <param name="host">The host to test.</param>
    /// <param name="suffixes">The allowlisted suffixes.</param>
    /// <returns><see langword="true"/> when the host is allowed.</returns>
    public static bool IsAllowedHost(string host, IReadOnlyList<string> suffixes)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(suffixes);
        for (int i = 0; i < suffixes.Count; i++)
        {
            string suffix = suffixes[i].TrimStart('.');
            if (host.Equals(suffix, StringComparison.OrdinalIgnoreCase)
                || host.EndsWith("." + suffix, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    /// <inheritdoc />
    public void Dispose() => _http.Dispose();

    // SocketsHttpHandler wraps what the connect callback throws, so look through the inner exceptions.
    private static bool IsBlocked(Exception ex)
    {
        for (Exception? current = ex; current is not null; current = current.InnerException)
        {
            if (current is BlockedAddressException)
            {
                return true;
            }
        }

        return false;
    }

    private async Task<MediaDownloadResult> FollowAsync(string url, CancellationToken ct)
    {
        string current = url;
        for (int hop = 0; hop <= MaxRedirects; hop++)
        {
            MediaDownloadFailure check = await this.ValidateAsync(current, ct).ConfigureAwait(false);
            if (check != MediaDownloadFailure.None)
            {
                return MediaDownloadResult.Fail(check);
            }

            using HttpRequestMessage request = new(HttpMethod.Get, current);
            using HttpResponseMessage response = await _http
                .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct)
                .ConfigureAwait(false);

            if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Found or HttpStatusCode.SeeOther
                or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
            {
                Uri? location = response.Headers.Location;
                if (location is null)
                {
                    return MediaDownloadResult.Fail(MediaDownloadFailure.HttpStatus, (int)response.StatusCode);
                }

                current = location.IsAbsoluteUri ? location.AbsoluteUri : new Uri(new Uri(current), location).AbsoluteUri;
                continue;
            }

            if (!response.IsSuccessStatusCode)
            {
                return MediaDownloadResult.Fail(MediaDownloadFailure.HttpStatus, (int)response.StatusCode);
            }

            if (response.Content.Headers.ContentLength is { } declared && declared > _maxBytes)
            {
                return MediaDownloadResult.Fail(MediaDownloadFailure.TooLarge);
            }

            return await this.ReadCappedAsync(response, ct).ConfigureAwait(false);
        }

        return MediaDownloadResult.Fail(MediaDownloadFailure.TooManyRedirects);
    }

    private async Task<MediaDownloadFailure> ValidateAsync(string url, CancellationToken ct)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out Uri? uri))
        {
            return MediaDownloadFailure.InvalidUrl;
        }

        if (uri.Scheme != Uri.UriSchemeHttps)
        {
            return MediaDownloadFailure.SchemeNotAllowed;
        }

        if (!string.IsNullOrEmpty(uri.UserInfo) || !IsAllowedHost(uri.IdnHost, _hostSuffixes))
        {
            return MediaDownloadFailure.HostNotAllowed;
        }

        IPAddress[] addresses = await _resolver(uri.IdnHost, ct).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            return MediaDownloadFailure.Transport;
        }

        for (int i = 0; i < addresses.Length; i++)
        {
            if (IsForbiddenAddress(addresses[i]))
            {
                return MediaDownloadFailure.PrivateAddress;
            }
        }

        return MediaDownloadFailure.None;
    }

    private async Task<MediaDownloadResult> ReadCappedAsync(HttpResponseMessage response, CancellationToken ct)
    {
        Stream body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
        await using (body.ConfigureAwait(false))
        {
            using MemoryStream buffer = new();
            byte[] chunk = new byte[16 * 1024];
            while (true)
            {
                int read = await body.ReadAsync(chunk, ct).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                if (buffer.Length + read > _maxBytes)
                {
                    return MediaDownloadResult.Fail(MediaDownloadFailure.TooLarge);
                }

                await buffer.WriteAsync(chunk.AsMemory(0, read), ct).ConfigureAwait(false);
            }

            byte[] bytes = buffer.ToArray();
            if (bytes.Length == 0)
            {
                return MediaDownloadResult.Fail(MediaDownloadFailure.EmptyBody);
            }

            return new MediaDownloadResult(MediaDownloadFailure.None, bytes, _sniffer(bytes));
        }
    }

    private static bool IsZero(byte[] bytes, int start, int count)
    {
        for (int i = start; i < start + count; i++)
        {
            if (bytes[i] != 0)
            {
                return false;
            }
        }

        return true;
    }

    private static async Task<IPAddress[]> ResolveAsync(string host, CancellationToken ct)
        => await Dns.GetHostAddressesAsync(host, ct).ConfigureAwait(false);

    /// <summary>
    /// Connects to <paramref name="endPoint"/> after re-resolving it and refusing every forbidden address (the pre-flight check can race a
    /// DNS change). Throws <see cref="BlockedAddressException"/>, a permanent failure, when any resolved address is forbidden.
    /// </summary>
    internal static async ValueTask<Stream> ConnectGuardedAsync(
        DnsEndPoint endPoint,
        Func<string, CancellationToken, Task<IPAddress[]>> resolver,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(endPoint);
        ArgumentNullException.ThrowIfNull(resolver);
        IPAddress[] addresses = await resolver(endPoint.Host, ct).ConfigureAwait(false);
        if (addresses.Length == 0)
        {
            throw new HttpRequestException("No address.");
        }

        for (int i = 0; i < addresses.Length; i++)
        {
            if (IsForbiddenAddress(addresses[i]))
            {
                throw new BlockedAddressException();
            }
        }

#pragma warning disable CA2000 // Ownership passes to the NetworkStream; disposed on failure below.
        Socket socket = new(SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
#pragma warning restore CA2000
        try
        {
            await socket.ConnectAsync(addresses, endPoint.Port, ct).ConfigureAwait(false);
            return new NetworkStream(socket, ownsSocket: true);
        }
        catch
        {
            socket.Dispose();
            throw;
        }
    }

    internal static SocketsHttpHandler CreateGuardedHandler()
        => new()
        {
            AllowAutoRedirect = false,
            UseProxy = false,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            ConnectCallback = static async (context, ct) => await ConnectGuardedAsync(context.DnsEndPoint, ResolveAsync, ct).ConfigureAwait(false),
        };
}
