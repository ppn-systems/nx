// Copyright (c) 2026 PPN Systems. All rights reserved.
// Licensed under the Business Source License 1.1. See LICENSE in the repository root.

using System;
using System.Security.Cryptography;
using System.Text;

namespace Nx.Install.Domain;

/// <summary>The identity of a brand's MSI. <c>scripts/build-windows-msi.ps1</c> computes the same value.</summary>
public static class MsiIdentity
{
    /// <summary>The UpgradeCode, which the small MSI keeps from the earlier MSI that held the whole app.</summary>
    public static Guid UpgradeCode(string brandSlug)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brandSlug);
        Span<byte> bytes = stackalloc byte[16];
        SHA256.HashData(Encoding.UTF8.GetBytes("ppn-systems.nx.msi." + brandSlug)).AsSpan(0, 16).CopyTo(bytes);
        bytes[6] = (byte)((bytes[6] & 0x0F) | 0x40);
        bytes[8] = (byte)((bytes[8] & 0x3F) | 0x80);
        return new Guid(bytes);
    }
}
