// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using System.Globalization;
using System.Linq;
using Amazon.Runtime;

namespace Nx.Satellites.Media.Internal;

/// <summary>
/// Reads a storage failure for the log and for the cleanup decision: type names, the bucket's HTTP status and error code and a
/// SqlState. The message and the stack trace can hold a key, a URL or personal data, so they are never read.
/// </summary>
internal static class MediaErrorDescription
{
    private const int MaxCodeLength = 64;

    /// <summary>Describes the failure and, for a chain, its innermost cause.</summary>
    public static string Of(Exception exception)
    {
        // The store's own wrapper says nothing: start at what it wraps.
        Exception outer = exception is MediaStorageException { InnerException: { } wrapped } ? wrapped : exception;
        Exception innermost = outer;
        while (innermost.InnerException is { } inner)
        {
            innermost = inner;
        }

        return ReferenceEquals(innermost, outer) ? Describe(outer) : $"{Describe(outer)} > {Describe(innermost)}";
    }

    /// <summary>Whether the bucket answered that it did not take the file.</summary>
    public static bool IsRefusedByBucket(MediaStorageException exception)
        => exception.InnerException is AmazonServiceException service && (int)service.StatusCode is >= 400 and < 500;

    /// <summary>
    /// Whether the server answered with an error that proves the record was not written. A connection failure, a shutdown, an
    /// unknown completion, an I/O or an internal failure proves nothing of the kind.
    /// </summary>
    public static bool IsRefusedByDatabase(DbException exception)
        => exception.SqlState is { Length: 5 } state
            && !state.StartsWith("08", StringComparison.Ordinal)
            && !state.StartsWith("57", StringComparison.Ordinal)
            && !state.StartsWith("58", StringComparison.Ordinal)
            && !state.StartsWith("XX", StringComparison.Ordinal)
            && state != "40003";

    private static string Describe(Exception exception)
        => exception switch
        {
            AmazonServiceException service => string.Create(
                CultureInfo.InvariantCulture,
                $"{service.GetType().Name} (HTTP {(int)service.StatusCode}, code {Code(service.ErrorCode)})"),
            DbException { SqlState: { } state } => $"{exception.GetType().Name} (SqlState {state})",
            _ => exception.GetType().Name,
        };

    // A self-hosted bucket chooses its own codes: only a short plain word is repeated.
    private static string Code(string? code)
        => code is { Length: > 0 and <= MaxCodeLength } && code.All(char.IsAsciiLetterOrDigit) ? code : "other";
}
