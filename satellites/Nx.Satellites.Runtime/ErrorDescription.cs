// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Data.Common;
using System.Globalization;
using System.Net.Http;

namespace Nx.Satellites.Runtime;

/// <summary>
/// The only form in which an exception reaches a connector's log: type names, a database SqlState and an HTTP status.
/// The message and the stack trace can hold phone numbers, ids, message text or a URL with a token, so they are never read.
/// </summary>
public static class ErrorDescription
{
    /// <summary>Describes the outer exception and, for a chain, the innermost one.</summary>
    public static string Of(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        Exception innermost = exception;
        while (innermost.InnerException is { } inner)
        {
            innermost = inner;
        }

        return ReferenceEquals(innermost, exception) ? Describe(exception) : $"{Describe(exception)} > {Describe(innermost)}";
    }

    private static string Describe(Exception exception)
        => exception switch
        {
            DbException { SqlState: { } state } => $"{exception.GetType().Name} (SqlState {state})",
            HttpRequestException { StatusCode: { } status } => string.Create(CultureInfo.InvariantCulture, $"{exception.GetType().Name} (HTTP {(int)status})"),
            _ => exception.GetType().Name,
        };
}
