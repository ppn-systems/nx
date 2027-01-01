// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.IO;
using System.Net.Http;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Authentication;
using System.Threading.Tasks;
using Nx.Abstractions.Omnichannel.Commands;
using Nx.Satellites.Runtime.Outbound;
using Zalo.Net.Contracts;
using Zalo.Net.Contracts.Exceptions;

namespace Nx.Connector.Zalo.Commands;

/// <summary>
/// Says why the provider ended a sign-in, as a reason of <see cref="ConnectorCommandReasons"/>: it was not reached, or it
/// said no. Null when neither can be told. Nothing the provider wrote is kept.
/// </summary>
internal static class ZaloSignInReason
{
    /// <summary>The reason for what the library kept of a sign-in it gave up on.</summary>
    public static string? Of(ZaloLoginFailure? failure)
        => failure switch
        {
            null => null,
            { HttpStatus: >= 500 } => ConnectorCommandReasons.ProviderUnreachable,
            { HttpStatus: >= 400 } or { ErrorCode: not null } => ConnectorCommandReasons.ProviderRefused,
            { ErrorType: nameof(ZaloApiException) } => ConnectorCommandReasons.ProviderRefused,
            {
                ErrorType: nameof(HttpRequestException) or nameof(HttpIOException) or nameof(IOException) or nameof(SocketException)
                    or nameof(WebSocketException) or nameof(AuthenticationException) or nameof(TimeoutException)
                    or nameof(TaskCanceledException) or nameof(OperationCanceledException)
            } => ConnectorCommandReasons.ProviderUnreachable,
            _ => null,
        };

    /// <summary>The reason for a provider call that threw.</summary>
    public static string? Of(Exception failure)
        => failure switch
        {
            ZaloApiException api => api.HttpStatus >= 500 ? ConnectorCommandReasons.ProviderUnreachable : ConnectorCommandReasons.ProviderRefused,
            HttpRequestException { StatusCode: { } status } => (int)status is >= 400 and < 500 ? ConnectorCommandReasons.ProviderRefused : ConnectorCommandReasons.ProviderUnreachable,
            HttpRequestException or IOException or SocketException or WebSocketException or AuthenticationException
                or TimeoutException or OperationCanceledException or ProviderCallTimedOutException => ConnectorCommandReasons.ProviderUnreachable,
            _ => null,
        };
}
