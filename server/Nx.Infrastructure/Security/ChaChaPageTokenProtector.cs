// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Text;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Encrypts Facebook Page access tokens with <see cref="ChaChaSecretBox"/> under <c>NX_PAGE_TOKEN_KEY</c> and the label
/// <c>nx:facebook-page-token:v1</c>; associated data binds organization and account.
/// </summary>
public sealed class ChaChaPageTokenProtector : IPageTokenProtector, IDisposable
{
    private readonly ChaChaSecretBox _box;
    private bool _disposed;

    private ChaChaPageTokenProtector(ChaChaSecretBox box) => _box = box;

    /// <summary>Creates a protector from the base64 master key; returns <see langword="false"/> unless it decodes to exactly 32 bytes.</summary>
    public static bool TryCreate(string? base64MasterKey, out ChaChaPageTokenProtector? protector)
    {
        protector = null;
        ChaChaSecretBox? box = null;
        try
        {
            if (ChaChaSecretBox.TryCreate(base64MasterKey, "nx:facebook-page-token:v1", out box))
            {
                protector = new ChaChaPageTokenProtector(box!);
                box = null; // Ownership moved to the protector.
            }
        }
        finally
        {
            box?.Dispose();
        }

        return protector is not null;
    }

    /// <inheritdoc />
    public byte[] Protect(OrganizationId organizationId, Guid channelAccountId, string pageAccessToken)
    {
        ArgumentNullException.ThrowIfNull(pageAccessToken);
        ObjectDisposedException.ThrowIf(_disposed, this);

        byte[] plaintext = Encoding.UTF8.GetBytes(pageAccessToken);
        try
        {
            return _box.Protect(plaintext, AssociatedData(organizationId, channelAccountId));
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public bool TryUnprotect(OrganizationId organizationId, Guid channelAccountId, ReadOnlySpan<byte> blob, out string? pageAccessToken)
    {
        byte[]? plaintext = _box.Unprotect(blob, AssociatedData(organizationId, channelAccountId));
        if (plaintext is null)
        {
            pageAccessToken = null;
            return false;
        }

        pageAccessToken = Encoding.UTF8.GetString(plaintext);
        MemorySecurity.ZeroMemory(plaintext);
        return true;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _disposed = true;
        _box.Dispose();
    }

    private static byte[] AssociatedData(OrganizationId organizationId, Guid channelAccountId)
        => Encoding.UTF8.GetBytes(string.Concat("nx-facebook-page-token:v1:", organizationId.Value.ToString("D"), ":", channelAccountId.ToString("D")));
}
