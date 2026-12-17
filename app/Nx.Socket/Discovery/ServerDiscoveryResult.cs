// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Apache License, Version 2.0.

using Nx.Contracts.Common.Discovery;

namespace Nx.Socket.Discovery;

/// <summary>
/// Result of fetching and validating a server's <c>/.well-known/nx-chat</c> discovery document.
/// </summary>
/// <param name="IsSuccess">Whether the server is valid and compatible with this client.</param>
/// <param name="Error">Specific failure reason when <paramref name="IsSuccess"/> is <see langword="false"/>.</param>
/// <param name="Document">Validated discovery document on success; otherwise <see langword="null"/>.</param>
/// <param name="RequiredWireVersion">Server's required wire protocol version on mismatch.</param>
/// <param name="Detail">Optional diagnostic message.</param>
public sealed record ServerDiscoveryResult(
    bool IsSuccess,
    DiscoveryError Error,
    ServerDiscoveryDocument? Document,
    ushort? RequiredWireVersion = null,
    string? Detail = null)
{
    internal static ServerDiscoveryResult Success(ServerDiscoveryDocument document)
        => new(true, DiscoveryError.None, document, document.WireProtocolVersion);

    internal static ServerDiscoveryResult Failure(DiscoveryError error, string? detail = null)
        => new(false, error, null, null, detail);

    internal static ServerDiscoveryResult Mismatch(ushort requiredVersion)
        => new(false, DiscoveryError.ProtocolVersionMismatch, null, requiredVersion);
}
