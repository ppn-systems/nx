// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text;
using Nalix.Codec.Security.Primitives;
using Nx.Abstractions.Omnichannel.Accounts;
using Nx.Domain.Identifiers;

namespace Nx.Infrastructure.Security;

/// <summary>
/// Encrypts egress proxy credentials with <see cref="ChaChaSecretBox"/> under <c>NX_CHANNEL_PROXY_KEY</c>. The Host
/// writes them and a connector reads them. The plaintext is the user name, one zero byte and the password.
/// </summary>
public sealed class ChaChaProxyCredentialProtector : IProxyCredentialProtector, IDisposable
{
    private readonly ChaChaSecretBox _box;

    private ChaChaProxyCredentialProtector(ChaChaSecretBox box) => _box = box;

    /// <summary>Creates a protector from the base64 master key; returns <see langword="false"/> unless it decodes to exactly 32 bytes.</summary>
    public static bool TryCreate(string? base64MasterKey, out ChaChaProxyCredentialProtector? protector)
    {
        protector = null;
        ChaChaSecretBox? box = null;
        try
        {
            if (ChaChaSecretBox.TryCreate(base64MasterKey, "nx:egress-proxy-credentials:v1", out box))
            {
                protector = new ChaChaProxyCredentialProtector(box!);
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
    public byte[] Protect(OrganizationId organizationId, Guid proxyId, string host, int port, string userName, string password)
    {
        ArgumentNullException.ThrowIfNull(host);
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);

        byte[] plaintext = Encoding.UTF8.GetBytes(string.Concat(userName, "\0", password));
        try
        {
            return _box.Protect(plaintext, AssociatedData(organizationId, proxyId, host, port));
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public bool TryUnprotect(
        OrganizationId organizationId,
        Guid proxyId,
        string host,
        int port,
        ReadOnlySpan<byte> blob,
        [NotNullWhen(true)] out string? userName,
        [NotNullWhen(true)] out string? password)
    {
        userName = null;
        password = null;
        byte[]? plaintext = _box.Unprotect(blob, AssociatedData(organizationId, proxyId, host, port));
        if (plaintext is null)
        {
            return false;
        }

        try
        {
            int separator = Array.IndexOf(plaintext, (byte)0);
            if (separator <= 0)
            {
                return false;
            }

            userName = Encoding.UTF8.GetString(plaintext, 0, separator);
            password = Encoding.UTF8.GetString(plaintext, separator + 1, plaintext.Length - separator - 1);
            return true;
        }
        finally
        {
            MemorySecurity.ZeroMemory(plaintext);
        }
    }

    /// <inheritdoc />
    public void Dispose() => _box.Dispose();

    private static byte[] AssociatedData(OrganizationId organizationId, Guid proxyId, string host, int port)
        => Encoding.UTF8.GetBytes(string.Create(
            CultureInfo.InvariantCulture,
            $"nx-egress-proxy:v1:{organizationId.Value:D}:{proxyId:D}:{port}:{host}"));
}
