// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

namespace Nx.Socket.Connection;

/// <summary>Request timeouts shared by the connection and the feature clients.</summary>
internal static class RequestTimeouts
{
    public const int Default = 10_000;
    public const int SignOut = 3_000;
}

/// <summary>Retry policy applied to a request by <see cref="SocketSession"/>.</summary>
internal enum RequestRetryMode
{
    /// <summary>Fail fast on rejection; never retry.</summary>
    None,

    /// <summary>
    /// Safe to send twice on one connection: the SDK retries timeouts and retryable rejections within a bounded budget,
    /// never a broken connection.
    /// </summary>
    Idempotent,

    /// <summary>
    /// A read that writes nothing. Retried like <see cref="Idempotent"/>, and when its connection is lost it is sent once
    /// more on the next one of the same session that is signed in as the same member, within the same deadline.
    /// </summary>
    PureRead,
}
