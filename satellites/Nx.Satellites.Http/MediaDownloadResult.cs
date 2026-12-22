// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System.Net.Http;

namespace Nx.Satellites.Http;

/// <summary>Why a media download was refused or failed. Codes only: URLs carry tokens and are never logged.</summary>
public enum MediaDownloadFailure
{
    /// <summary>No failure.</summary>
    None = 0,

    /// <summary>The URL is not an absolute URI.</summary>
    InvalidUrl,

    /// <summary>The URL scheme is not HTTPS.</summary>
    SchemeNotAllowed,

    /// <summary>The host is not on the allowlist or the URL carries user info.</summary>
    HostNotAllowed,

    /// <summary>A resolved address is in a forbidden range.</summary>
    PrivateAddress,

    /// <summary>The body exceeds the size cap.</summary>
    TooLarge,

    /// <summary>The server answered with a non-success status.</summary>
    HttpStatus,

    /// <summary>More than the allowed number of redirects.</summary>
    TooManyRedirects,

    /// <summary>The download timed out.</summary>
    Timeout,

    /// <summary>A transport error occurred.</summary>
    Transport,

    /// <summary>The body type does not match what was expected.</summary>
    TypeMismatch,

    /// <summary>The body is empty.</summary>
    EmptyBody,

    /// <summary>The body type is not supported.</summary>
    UnsupportedType,
}

/// <summary>Outcome of one download: the bytes (with a sniffed content type) or a failure code.</summary>
/// <param name="Failure">The failure code.</param>
/// <param name="Bytes">The downloaded body.</param>
/// <param name="ContentType">The sniffed content type.</param>
/// <param name="HttpStatusCode">The HTTP status code, when one applies.</param>
public sealed record MediaDownloadResult(MediaDownloadFailure Failure, byte[] Bytes, string ContentType, int HttpStatusCode = 0)
{
    /// <summary>Gets whether the download succeeded.</summary>
    public bool IsSuccess => this.Failure == MediaDownloadFailure.None;

    /// <summary>
    /// Gets whether a later attempt can succeed: timeouts, transport errors and HTTP 408/429/5xx. Everything else (bad URL, blocked host or
    /// address, size, redirects, other 4xx, type mismatch, empty body) is permanent.
    /// </summary>
    public bool IsTransient => this.Failure switch
    {
        MediaDownloadFailure.Timeout or MediaDownloadFailure.Transport => true,
        MediaDownloadFailure.HttpStatus => this.HttpStatusCode is 408 or 429 or >= 500,
        MediaDownloadFailure.None or MediaDownloadFailure.InvalidUrl or MediaDownloadFailure.SchemeNotAllowed
            or MediaDownloadFailure.HostNotAllowed or MediaDownloadFailure.PrivateAddress or MediaDownloadFailure.TooLarge
            or MediaDownloadFailure.TooManyRedirects or MediaDownloadFailure.TypeMismatch or MediaDownloadFailure.EmptyBody
            or MediaDownloadFailure.UnsupportedType => false,
        _ => false,
    };

    /// <summary>Creates a failed result.</summary>
    /// <param name="failure">The failure code.</param>
    /// <param name="httpStatus">The HTTP status code, when one applies.</param>
    /// <returns>The failed result.</returns>
    public static MediaDownloadResult Fail(MediaDownloadFailure failure, int httpStatus = 0) => new(failure, [], string.Empty, httpStatus);
}

/// <summary>Raised by the connect-time guard when a host resolves to a forbidden address; never retried.</summary>
public sealed class BlockedAddressException : HttpRequestException
{
    /// <summary>Initializes a new instance of the <see cref="BlockedAddressException"/> class.</summary>
    public BlockedAddressException()
        : base("Blocked address.")
    {
    }
}
