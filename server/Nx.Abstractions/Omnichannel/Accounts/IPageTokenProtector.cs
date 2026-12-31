// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using Nx.Domain.Identifiers;

namespace Nx.Abstractions.Omnichannel.Accounts;

/// <summary>Encrypts and decrypts the access token of a channel account, binding the blob to its organization and channel account.</summary>
public interface IPageTokenProtector
{
    /// <summary>Encrypts the token into an authenticated blob.</summary>
    byte[] Protect(OrganizationId organizationId, Guid channelAccountId, string pageAccessToken);

    /// <summary>Decrypts a blob; returns <see langword="false"/> (never throws) for any invalid, tampered or foreign blob.</summary>
    bool TryUnprotect(OrganizationId organizationId, Guid channelAccountId, ReadOnlySpan<byte> blob, out string? pageAccessToken);
}
