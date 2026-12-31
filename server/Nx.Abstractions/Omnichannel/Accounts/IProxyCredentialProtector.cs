// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>
/// Encrypts the user name and password of an egress proxy. The ciphertext is bound to the organization, the proxy, the
/// host and the port, so it cannot be moved to another row or sent to another address.
/// </summary>
public interface IProxyCredentialProtector
{
    /// <summary>Encrypts a user name and password.</summary>
    byte[] Protect(OrganizationId organizationId, Guid proxyId, string host, int port, string userName, string password);

    /// <summary>Decrypts; <see langword="false"/> for a wrong key, another binding or a damaged blob.</summary>
    bool TryUnprotect(
        OrganizationId organizationId,
        Guid proxyId,
        string host,
        int port,
        ReadOnlySpan<byte> blob,
        [NotNullWhen(true)] out string? userName,
        [NotNullWhen(true)] out string? password);
}
